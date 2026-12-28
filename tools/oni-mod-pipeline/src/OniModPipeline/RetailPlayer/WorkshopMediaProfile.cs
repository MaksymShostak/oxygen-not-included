using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.ModInstallation;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Verified rehearsal sources, including the complete inventories for both Local trees.</summary>
internal sealed record WorkshopMediaInputs(RetailPlayerInputs Sources, RetailAcceptanceCandidate Candidate,
    RetailFixtureManifest.Fixture Delivery, string Player, string CompanionBundle, string CompanionSha256,
    IReadOnlyList<ModInstaller.RuntimeFileIdentity> CompanionFiles);

/// <summary>Private inspection only. A later writer must acquire the lease and recheck all observations.</summary>
internal sealed record WorkshopMediaProfile(RetailProfilePaths Paths, GameInstallationCandidateSource Installations,
    Func<string, bool> CheckSession)
{
    internal static WorkshopMediaProfile Current()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return new(RetailProfilePaths.Current(), GameInstallationCandidateSource.CreateDefault(), CheckWindowsSession);
    }

    [SupportedOSPlatform("windows")]
    private static bool CheckWindowsSession(string steam)
    {
        using var host = Process.GetCurrentProcess();
        WindowsPlayerInventory.RequireClosed(host);
        return RetailLaunch.IsClientRunning(steam, host.SessionId);
    }

    internal async Task<bool> InspectAsync(WorkshopMediaInputs inputs, TextWriter output, TextWriter error, CancellationToken token)
    {
        string remedy = "Verify the selected game's unique Steam registration.";
        try
        {
            var steam = Path.Combine(RetailLaunch.RegisteredSteamRoot(inputs.Player, Installations), "steam.exe");
            remedy = "Close the ONI player in all sessions for this account and verify the current Steam client.";
            bool running = CheckSession(steam);
            remedy = "Check the profile lease and recover any previous attempt before retrying. Preserve its records.";
            RetailAttemptLease.RequireIdle(Path.Combine(Paths.LeaseRoot, "profile.lock"));
            remedy = "Resolve any pending resume or scripted startup in kplayerprefs.yaml or settings.yml before retrying.";
            RetailStartup.Verify(Path.GetDirectoryName(inputs.Player)!, Paths.KleiRoot);

            output.WriteLine("Private profile snapshot only. No backup, launch permission or qualification.");
            output.WriteLine($"Registered Steam {steam} (running in this session: {running}). Preserve the session and Cloud settings.");
            output.WriteLine($"Selected game {inputs.Player}. Candidate {inputs.Candidate.ContentDigest}.");
            output.WriteLine($"Keep attempts and recovery records under {Paths.LeaseRoot}. Recheck under the exclusive lease before staging.");

            remedy = "Check the managed Local installation identity for Delivery Temperature Limit.";
            var candidate = inputs.Sources.Candidate;
            if (candidate.Provenance.ManagedDirectoryName != RetailAcceptanceCandidate.ProductDirectoryName)
                throw new InvalidDataException();
            var product = await InspectTreeAsync(Paths.ProductDirectory, candidate.RuntimeFiles,
                SmokeWorkspace.ProductMarker(candidate), token).ConfigureAwait(false);
            var companion = await InspectTreeAsync(Paths.CompanionDirectory, inputs.CompanionFiles, null, token).ConfigureAwait(false);
            output.WriteLine($"Local product {product} at {Paths.ProductDirectory}");
            output.WriteLine($"Local companion {companion} at {Paths.CompanionDirectory}");
            output.WriteLine("Preserve exact trees. Stage absent trees only after approval and remove only verified creations.");
            bool conflict = product == "conflict" || companion == "conflict";
            if (conflict) error.WriteLine("Local tree conflict. Preserve occupied paths and reconcile the installation before staging.");

            var mods = Path.Combine(Paths.KleiRoot, "mods");
            var registry = Path.Combine(mods, "mods.json");
            remedy = $"Check registry access, DLC selections and interrupted mod loading at {registry}.";
            using (var file = InspectFile(registry, output))
                if (file != null) ReportRegistrations(file, output);
            output.WriteLine("A shoot requires only the two verified Local mods enabled. Back up and restore all original registry choices.");
            foreach (var path in new[]
            {
                Path.Combine(mods, "config", RetailAcceptanceCandidate.ProductDirectoryName, "config.json"),
                Path.Combine(Paths.KleiRoot, "kplayerprefs.yaml"),
                Path.Combine(Paths.PersistentData, "Player.log"),
                Path.Combine(Paths.PersistentData, "Player-prev.log")
            })
            {
                remedy = $"Verify access to the protected file at {path}.";
                using var file = InspectFile(path, output);
            }
            output.WriteLine("Preserve options. Back up preferences, active-save selection, Unity display values and rotating logs. Restore bytes or absence after exit.");
            output.WriteLine($"Inventory saves and history under {Paths.KleiRoot} before staging. Use only a verified private copy and compare originals after exit.");
            return !conflict;
        }
        catch (Exception problem) when (problem is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or JsonException or KeyNotFoundException or FormatException
            or Win32Exception or NotSupportedException or System.Security.SecurityException)
        {
            // Diagnostics may quote save names, JSON fragments, or an attempt nonce.
            error.WriteLine(remedy);
            return false;
        }
    }

    private static async Task<string> InspectTreeAsync(string path, IReadOnlyList<ModInstaller.RuntimeFileIdentity> files,
        OwnershipMarker? marker, CancellationToken token)
    {
        try
        {
            SmokeWorkspace.CheckPath(path);
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { return "absent"; }
            catch (DirectoryNotFoundException) { return "absent"; }
            await SmokeWorkspace.VerifyTreeAsync(path, files, marker, token).ConfigureAwait(false);
            return "exact";
        }
        catch (Exception problem) when (problem is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return "conflict";
        }
    }

    private static FileStream? InspectFile(string path, TextWriter output)
    {
        SmokeWorkspace.CheckPath(path);
        output.Write(path);
        try
        {
            var stream = File.OpenRead(path);
            output.WriteLine(" (readable)");
            return stream;
        }
        catch (Exception problem) when (problem is FileNotFoundException or DirectoryNotFoundException)
        {
            output.WriteLine(" (absent)");
            return null;
        }
    }

    private static void ReportRegistrations(Stream file, TextWriter output)
    {
        using var document = JsonDocument.Parse(file, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var registry = document.RootElement;
        if (registry.GetProperty("version").GetInt32() != 1 || registry.GetProperty("mod_load_in_progress").GetBoolean())
            throw new InvalidDataException();
        int product = 0, companion = 0, other = 0;
        foreach (var mod in registry.GetProperty("mods").EnumerateArray())
        {
            if (!mod.GetProperty("enabledForDlc").EnumerateArray().Any(id => id.GetString() == "EXPANSION1_ID")) continue;
            var label = mod.GetProperty("label");
            bool local = label.GetProperty("distribution_platform").GetInt32() == 0;
            var id = label.GetProperty("id").GetString();
            if (local && id == RetailAcceptanceCandidate.ProductDirectoryName && mod.GetProperty("staticID").GetString() == SmokeWorkspace.ProductId) product++;
            else if (local && id == "OniPlayerTests" && mod.GetProperty("staticID").GetString() == SmokeWorkspace.CompanionId) companion++;
            else other++;
        }
        output.WriteLine($"EXPANSION1_ID registrations (Local product {product}, Local companion {companion}, other {other})");
    }
}
