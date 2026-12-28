using System.Diagnostics;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>The account-local writer lock protects an atomically published game authorization and recovery record.</summary>
internal sealed partial class RetailAttemptLease : IDisposable
{
    private readonly FileStream writer;
    private readonly string registration;

    internal RetailAttemptLease(string path)
    {
        SmokeWorkspace.CheckPath(path);
        registration = RegistrationPath(path);
        SmokeWorkspace.CheckPath(registration);
        writer = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static string RegistrationPath(string path) => Path.Combine(Path.GetDirectoryName(path)!, "active-attempt.json");

    /// <summary>Observe an existing writer and both record formats. This snapshot cannot reserve the profile.</summary>
    internal static void RequireIdle(string path)
    {
        using var lease = ReadExisting(path);
        using var record = ReadExisting(RegistrationPath(path));
        RequireMediaIdle(lease, record);

        static FileStream? ReadExisting(string file)
        {
            SmokeWorkspace.CheckPath(file);
            try { return File.OpenRead(file); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }
    }

    /// <summary>Check both records on the caller's handles so an exclusive writer never reacquires its lock.</summary>
    private static void RequireMediaIdle(Stream? legacy, Stream? registration)
    {
        RequireIdleLegacyLease(legacy);
        if (registration != null && PriorAttempt(registration, requireUnambiguousIdle: true) != null)
            throw new InvalidDataException("A previous retail attempt needs recovery.");
    }

    /// <summary>The writer may be empty or retain a pre-split idle record, even during media recovery.</summary>
    private static void RequireIdleLegacyLease(Stream? legacy)
    {
        if (legacy is { Length: > 0 } && PriorAttempt(legacy, requireUnambiguousIdle: true) != null)
            throw new InvalidDataException("A previous retail attempt needs recovery.");
    }

    internal void Reconcile(string? confirmedAttempt)
    {
        string? prior = null;
        using (var file = OpenRegistration())
        {
            if (file != null) prior = PriorAttempt(file);
            else if (writer.Length != 0) prior = PriorAttempt(writer); // An interrupted pre-split lease remains recoverable.
        }
        if (prior == null)
        {
            if (confirmedAttempt != null) throw new InvalidDataException("There is no previous attempt to reconcile.");
            return;
        }
        if (prior != confirmedAttempt)
            throw new InvalidDataException($"Check that the previous QA player has ended, then pass --reconcile-attempt {prior}.");
        Clear();
    }

    private static string? PriorAttempt(Stream file, bool requireUnambiguousIdle = false)
    {
        if (file.Length is <= 0 or > 4096) throw new InvalidDataException("Invalid QA authorization record; inspect it before recovery.");
        file.Position = 0;
        using var document = JsonDocument.Parse(file, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var item = document.RootElement;
        if (item.GetProperty("schemaVersion").GetInt32() != 1) throw new InvalidDataException("Unknown QA authorization version.");
        if (SmokeEvidence.Text(item, "state") == "idle")
        {
            // Media inspection and recovery can rely only on the exact idle shape published by Clear.
            if (requireUnambiguousIdle && item.EnumerateObject().Count() != 2)
                throw new InvalidDataException("Ambiguous idle attempt record.");
            return null;
        }
        var prior = SmokeEvidence.Text(item, "attemptId");
        return Guid.TryParseExact(prior, "N", out _) ? prior : throw new InvalidDataException("Invalid prior QA attempt ID.");
    }

    internal void Arm(string attempt, string nonce, Process host, DateTime expires, string scope, string scenario = "smoke",
        JsonElement? storageBinPlan = null, JsonElement? constructionPlan = null, JsonElement? savePlan = null, string playerMode = "windowed") =>
        Publish(new { schemaVersion = 1, state = "armed", attemptId = attempt, nonce,
            hostProcessId = host.Id, hostStartedMs = new DateTimeOffset(host.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(),
            sessionId = host.SessionId, deadlineUtc = expires, profileScope = scope, scenario, playerMode, storageBinPlan, constructionPlan, savePlan });

    internal void RequireRecovery(string attempt) => Publish(new { schemaVersion = 1, state = "recovery", attemptId = attempt });

    internal void Clear()
    {
        Publish(new { schemaVersion = 1, state = "idle" });
        if (writer.Length != 0) { writer.SetLength(0); writer.Flush(true); }
    }

    private FileStream? OpenRegistration()
    {
        SmokeWorkspace.CheckPath(registration);
        try { return new FileStream(registration, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return null; }
    }

    private void Publish(object value)
    {
        // Even direct QA cleanup and arming must preserve a media obligation.
        using (var current = OpenRegistration())
            if (current != null) _ = PriorAttempt(current);
        PublishRecord(value);
    }

    /// <summary>Check any final preconditions after flushing, while the prepared record is still exclusive.</summary>
    private void PublishRecord(object value, Action? beforeRename = null)
    {
        ObjectDisposedException.ThrowIf(!writer.CanWrite, this);
        SmokeWorkspace.CheckPath(registration);
        string temporary = registration + "." + Guid.NewGuid().ToString("N") + ".partial";
        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, value);
            file.Flush(true);
            beforeRename?.Invoke();
        }
        // A crash on either side of the rename leaves one complete authorization as the recovery authority.
        File.Move(temporary, registration, overwrite: true);
    }

    public void Dispose() => writer.Dispose();
}
