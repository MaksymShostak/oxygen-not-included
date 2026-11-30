using System.Diagnostics;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>The active account's exclusive writer publishes a private, expiring authorization for its companion.</summary>
internal sealed class RetailAttemptLease : IDisposable
{
    private readonly FileStream stream;

    internal RetailAttemptLease(string path)
    {
        SmokeWorkspace.CheckPath(path);
        stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
    }

    internal void Reconcile(string? confirmedAttempt)
    {
        if (stream.Length == 0)
        {
            if (confirmedAttempt != null) throw new InvalidDataException("There is no previous attempt to reconcile.");
            return;
        }
        if (stream.Length > 4096) throw new InvalidDataException("Invalid QA profile lease; inspect it before recovery.");
        stream.Position = 0;
        using var record = JsonDocument.Parse(stream);
        string? prior = SmokeEvidence.Text(record.RootElement, "attemptId");
        if (!Guid.TryParseExact(prior, "N", out _) || prior != confirmedAttempt)
            throw new InvalidDataException($"Check that the previous QA player has ended, then pass --reconcile-attempt {prior}.");
        Clear();
    }

    internal void Arm(string attempt, string nonce, Process host, DateTime expires, string scope)
    {
        Write(new { schemaVersion = 1, state = "armed", attemptId = attempt, nonce,
            hostProcessId = host.Id, hostStartedMs = new DateTimeOffset(host.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(),
            sessionId = host.SessionId, deadlineUtc = expires, profileScope = scope });
    }

    internal void RequireRecovery(string attempt) => Write(new { schemaVersion = 1, state = "recovery", attemptId = attempt });

    internal void Clear()
    {
        stream.SetLength(0);
        stream.Flush(true);
    }

    private void Write(object record)
    {
        stream.Position = 0;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record);
        stream.Write(bytes);
        stream.SetLength(bytes.Length);
        stream.Flush(true);
    }

    public void Dispose() => stream.Dispose();
}
