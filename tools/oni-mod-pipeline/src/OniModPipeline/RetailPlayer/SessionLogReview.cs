using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One closed player's local log, reduced to identities, ordered marker lines and bounded diagnostic locations.</summary>
internal static partial class SessionLogReview
{
    internal sealed record Diagnostic(int Line, string Kind);
    internal sealed record Evidence(string Status, string Reason, string? Sha256, long Bytes, int Lines, int InitializationLine,
        int PrefabsLine, int LoadingLine, int TicksLine, int ActivityLine, int CompletionLine, int QuitLine,
        bool MixedAttempts, int DiagnosisCount, List<Diagnostic> Diagnostics)
    {
        internal bool HasTickPair => LoadingLine > 0 && TicksLine > LoadingLine && !MixedAttempts;
        // Reconstruct from the original bytes without changing the historical log envelope.
        internal bool KnownUnityBuild { get; init; }
    }

    private const int MaximumLogBytes = 32 * 1024 * 1024;
    private const string Prefix = "[ONI Player Tests] ";

    internal static async Task<Evidence> ReadAsync(string path, string attempt, string scenario, CancellationToken token)
    {
        if (!Guid.TryParseExact(attempt, "N", out _)) throw new InvalidDataException("A log review requires one exact attempt identity.");
        SmokeWorkspace.CheckPath(path);
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is <= 0 or > MaximumLogBytes) return Missing("The player log was empty or exceeded the 32 MiB review limit.");
            string hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)); file.Position = 0;
            using var reader = new StreamReader(file, new UTF8Encoding(false, true), true, leaveOpen: true);
            int lines = 0, init = 0, prefab = 0, load = 0, ticks = 0, activity = 0, complete = 0, quit = 0, diagnosticCount = 0;
            int lastException = -100, engines = 0; bool fatal = false, mixed = false;
            int faultStart = 0, expectedFault = 0, faultEnd = 0;
            bool knownUnityBuild = false;
            var locations = new List<Diagnostic>();
            void Note(int line, string kind)
            {
                diagnosticCount++;
                if (locations.Count < 24) locations.Add(new(line, kind));
            }
            void Mark(ref int first) { if (first != 0) mixed = true; else first = lines; }
            (string activityMarker, string completionMarker) = scenario switch
            {
                "smoke" => ("first native tick ", "observed ticks "),
                StorageBinFixtureEvidence.Scenario => ("observed ticks ", "observed storage inventory "),
                ConstructionDelivery.Scenario => ("observing construction ", "observed construction "),
                SideScreenEvidence.Scenario => ("observed ticks ", "observed side screen "),
                SupportDialogEvidence.Scenario => ("observing support report ", "observed support report "),
                SaveReloadEvidence.Scenario => ("wrote native checkpoint ", "observed save round trip "),
                StorageBinDelivery.Scenario or StorageTileDelivery.Scenario or StorageBinFallback.Scenario => ("bounded storage-bin trial ", "observed BinRelaxed "),
                _ => throw new InvalidDataException("Unknown gameplay log scenario.")
            };
            while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            {
                lines++;
                if (line.Length > 65536) return Missing("A log line exceeded the bounded diagnostic reader.");
                if (line.StartsWith(Prefix, StringComparison.Ordinal) && AttemptToken().Matches(line).Any(m => m.Value != attempt)) mixed = true;
                if (line.StartsWith("Initialize engine version:", StringComparison.Ordinal))
                {
                    engines++;
                    knownUnityBuild = line == "Initialize engine version: " + UnityShutdownFault.Engine;
                }
                if (line.Contains("Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]", StringComparison.Ordinal)) Mark(ref init);
                if (line.Contains("Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]", StringComparison.Ordinal)) Mark(ref prefab);
                if (line.StartsWith(Prefix + "loading ", StringComparison.Ordinal))
                {
                    if (line == Prefix + "loading " + attempt) Mark(ref load); else mixed = true;
                }
                if (line == Prefix + "observed ticks " + attempt) Mark(ref ticks);
                if (line == Prefix + activityMarker + attempt || (scenario == "smoke" && line.StartsWith(Prefix + activityMarker + attempt + " frame=", StringComparison.Ordinal))) Mark(ref activity);
                if (line == Prefix + completionMarker + attempt) Mark(ref complete);
                if (line == Prefix + "quitting verified fixture " + attempt) Mark(ref quit);
                if (scenario == SupportDialogEvidence.Scenario)
                {
                    if (line == Prefix + "beginning expected support writer failure " + attempt) Mark(ref faultStart);
                    if (line == Prefix + "observed expected support writer failure " + attempt) Mark(ref faultEnd);
                    string slashes = line.Replace('\\', '/');
                    if (faultStart > 0 && faultEnd == 0 && expectedFault == 0 &&
                        (line.Contains("[DTL-OPTIONS]: Local support report creation failed. System.IO.IOException:", StringComparison.Ordinal) ||
                         line.Contains("[DTL-OPTIONS]: Local support report creation failed. System.IO.DirectoryNotFoundException:", StringComparison.Ordinal)) &&
                        IsPrivateFailurePath(slashes, attempt) &&
                        !line.Contains("[FATAL]", StringComparison.OrdinalIgnoreCase))
                    { expectedFault = lines; continue; }
                }
                if (line.Contains("[DTL-GAMEPLAY-DISABLED]", StringComparison.Ordinal) || line.Contains("[DTL-UI-DISABLED]", StringComparison.Ordinal))
                { fatal = true; Note(lines, "product-disabled"); }
                else if (line.Contains("[FATAL]", StringComparison.OrdinalIgnoreCase) || line.Contains("Crash!!!", StringComparison.Ordinal))
                { fatal = true; Note(lines, "fatal-player-diagnostic"); }
                else if (line.StartsWith(Prefix, StringComparison.Ordinal) &&
                    (CompanionFailure().IsMatch(line) || line.Contains("ownership was not confirmed", StringComparison.Ordinal) ||
                     line.Contains("presentation did not match", StringComparison.Ordinal)))
                { fatal = true; Note(lines, "companion-diagnostic"); }
                else if (ExceptionText().IsMatch(line) || line.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase) ||
                    ((line.Contains("Harmony", StringComparison.OrdinalIgnoreCase) || line.Contains("Delivery Temperature Limit [DTL-", StringComparison.Ordinal)) &&
                     line.Contains("[WARNING]", StringComparison.OrdinalIgnoreCase)))
                {
                    lastException = lines; Note(lines, "requires-disposition");
                    if (line.Contains("DeliveryTemperatureLimit.", StringComparison.Ordinal) || line.StartsWith(Prefix, StringComparison.Ordinal)) fatal = true;
                }
                else if (lines - lastException <= 8 && line.TrimStart().StartsWith("at ", StringComparison.Ordinal) &&
                    (line.Contains("DeliveryTemperatureLimit.", StringComparison.Ordinal) || line.Contains("OniPlayerTests.", StringComparison.Ordinal)))
                { fatal = true; Note(lines, "product-or-companion-stack"); }
            }
            mixed |= engines != 1;
            bool scenarioOrder = scenario == "smoke" ? activity > load && complete == ticks && complete > activity :
                scenario is StorageBinFixtureEvidence.Scenario or SideScreenEvidence.Scenario ? activity == ticks && complete > activity :
                activity > ticks && complete > activity;
            if (scenario == SupportDialogEvidence.Scenario)
                scenarioOrder &= faultStart > activity && expectedFault > faultStart && faultEnd > expectedFault && complete > faultEnd;
            bool sequence = !mixed && init > 0 && prefab > init && load > prefab && ticks > load && scenarioOrder && quit > complete;
            bool attributableFault = fatal && !mixed && init > 0 && load > init && ticks > load;
            string state = attributableFault ? "failed" : sequence && diagnosticCount == 0 ? "passed" : "inconclusive";
            string reason = attributableFault ? "The log contains a product, companion or fatal player diagnostic." : !sequence ?
                "The full process interval or ordered scenario and shutdown markers could not be established." :
                diagnosticCount > 0 ? "One or more log diagnostics require disposition." : "The bound process log contains the complete scenario interval and no detected relevant error.";
            return new(state, reason, hash, file.Length, lines, init, prefab, load, ticks, activity, complete, quit, mixed, diagnosticCount, locations)
            { KnownUnityBuild = knownUnityBuild && engines == 1 };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { return Missing("The complete local UTF-8 player log could not be read."); }
    }

    private static Evidence Missing(string reason) => new("unavailable", reason, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, []);

    private static bool IsPrivateFailurePath(string line, string attempt)
    {
        string suffix = "/OniPlayerTests/attempts/" + attempt + "/support-qa/failed";
        int pos = line.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
        if (pos < 0) return false;
        string tail = line[(pos + suffix.Length)..];
        const string folder = "/DeliveryTemperatureLimit/support-reports";
        return tail.Length == 0 || tail[0] is '\'' or '"' || tail.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (tail.Length == folder.Length || tail[folder.Length] is '\'' or '"');
    }

    internal static bool HasBoundTickPair(System.Text.Json.JsonElement log)
    {
        int Line(string key) => log.TryGetProperty(key, out var n) && n.ValueKind == System.Text.Json.JsonValueKind.Number && n.TryGetInt32(out int value) ? value : 0;
        int bytes = Line("bytes"), lines = Line("lines"), loading = Line("loadingLine"), ticks = Line("ticksLine");
        return SmokeEvidence.Text(log, "sha256") is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit) &&
            log.TryGetProperty("mixedAttempts", out var mixed) && mixed.ValueKind == System.Text.Json.JsonValueKind.False &&
            bytes is > 0 and <= MaximumLogBytes && lines <= bytes &&
            loading > 0 && ticks > loading && ticks <= lines;
    }

    internal static SmokeVerdict VerifyBinding(System.Text.Json.JsonElement record, Evidence log, UnityShutdownFault? shutdown = null)
    {
        if (log.Sha256 == null) return new("unavailable", log.Reason);
        if (!record.TryGetProperty("sessionLog", out var captured) || captured.ValueKind != System.Text.Json.JsonValueKind.Object ||
            SmokeEvidence.Text(captured, "sha256") == null)
            return new("inconclusive", "This historical attempt did not capture a log digest at shutdown. The supplied content has been inspected separately.");
        if (!System.Text.Json.JsonElement.DeepEquals(captured, System.Text.Json.JsonSerializer.SerializeToElement(log, RetailPlayerJson.Options)))
            return new("failed", "The log bytes or reconstructed interval differ from the evidence captured when the player exited.");
        if (shutdown != null)
            return shutdown.Matches(record, log)
                ? new("passed", "Verified the completed scenario log and the known Unity accessibility shutdown fault. The process result remains failed.")
                : new("failed", "The process, log or Windows event does not match the approved shutdown exception.");
        if (SmokeEvidence.Text(record, "phase") != "complete" || !record.GetProperty("terminalAcknowledged").GetBoolean() ||
            record.GetProperty("gameExitCode").GetInt32() != 0 || !record.GetProperty("workingCopyVerified").GetBoolean())
            return new("inconclusive", "The process and fixture did not complete reconciliation for this log.");
        return new(log.Status, log.Reason);
    }

    [GeneratedRegex(@"\b(?:[A-Za-z_][\w.]{0,100}Exception|Exception)(?::|\s+in\b)", RegexOptions.CultureInvariant)]
    private static partial Regex ExceptionText();
    [GeneratedRegex(@"(?<![A-Fa-f0-9])[a-f0-9]{32}(?![A-Fa-f0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex AttemptToken();
    [GeneratedRegex(@"\b(?:[A-Za-z_][\w.]{0,100}Exception|unavailable|cleanup:)\b", RegexOptions.CultureInvariant)]
    private static partial Regex CompanionFailure();
}
