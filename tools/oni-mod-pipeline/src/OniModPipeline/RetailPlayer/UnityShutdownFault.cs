using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Minimal Application Error evidence for the 2026.12.12 maintainer decision. The confirmed
/// Windows fault is in PlatformAccessibilityManager::StaticDestroy during RuntimeCleanup.
/// The exit code alone is common to unrelated crashes. Keep the actual process verdict intact.
/// </summary>
internal sealed record UnityShutdownFault(long EventRecordId, Guid ReportId, int ProcessId,
    DateTimeOffset ProcessStartedUtc, DateTimeOffset OccurredUtc, string ModuleName,
    string ModuleVersion, string ModuleTimestamp, string ExceptionCode, string FaultingOffset)
{
    internal const string Issue = "UUM-146676";
    internal const string Engine = "6000.3.17f1 (cf0352b38e81)";
    internal const int AccessViolation = -1073741819;
    private const string RuntimeHash = "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5";
    private const string Run = "20261212T152221.4252400Z-3dca4efdb554971d";
    private const string Digest = "00feab1a4dc335b39f74469e8ae075ee47b86f1429d3f04c00f96e83a179d448";
    private const string Provenance = "5746b3b6507aeea5cf616fe41c990a42e949e102a0cbd93c2a86e97e5c4b3d22";
    private const string Product = "db63ef40e5e19ca52610bde9124304ad7dc148afc840755d06cf2590fc338983";
    private const string Companion = "93417a007501b0138c2952dcb60009746cb7e88d920c2993330c0537a043d9ab";

    // Scope expires with the single reviewed package. Its provenance hash also binds the authoring revision.
    private static bool IsEligible(JsonElement record)
    {
        if (SmokeEvidence.Text(record, "candidateRunId") != Run || SmokeEvidence.Text(record, "candidateDigest") != Digest ||
            SmokeEvidence.Text(record, "buildProvenanceSha256") != Provenance ||
            SmokeEvidence.Text(record, "expectedProductSha256") != Product ||
            SmokeEvidence.Text(record, "expectedCompanionSha256") != Companion ||
            SmokeEvidence.Text(record, "observedGameSha256") != RuntimeHash ||
            SmokeEvidence.Text(record, "expectedGameSha256") != RuntimeHash ||
            SmokeEvidence.Text(record, "candidateBuildReferenceSha256") != RuntimeHash ||
            SmokeEvidence.Text(record, "launchMode") != "unattended" || SmokeEvidence.Text(record, "playerMode") != "windowed" ||
            SmokeEvidence.Text(record, "phase") != "complete" || SmokeEvidence.Text(record, "status") != "failed" ||
            record.GetProperty("gameBuild").GetInt32() != 766861)
            return false;

        var terminal = RetailTerminalEvidence.Read(record);
        if (terminal.EvidenceVersion != RetailTerminalEvidence.CurrentVersion || terminal.OriginalV2Result != null ||
            terminal.ExitCode != AccessViolation || !terminal.HasVerifiedCleanup || !terminal.ObservedLogMarkers ||
            record.GetProperty("fixtureIdentityMatched").ValueKind != JsonValueKind.True)
            return false;

        string? scenario = SmokeEvidence.Text(record, "scenario");
        if (scenario is not (SaveReloadEvidence.Scenario or StorageBinDelivery.Scenario or StorageBinFixtureEvidence.Scenario
            or ConstructionDelivery.Scenario or SideScreenEvidence.Scenario))
            return false;
        if (SmokeRuntimeIdentity.NeedsPrivateHistory(SmokeEvidence.Text(record, "profileScope") == "isolated", scenario == SaveReloadEvidence.Scenario) &&
            (!record.TryGetProperty("privateHistoryThroughQuit", out var history) || history.ValueKind != JsonValueKind.True ||
             !record.TryGetProperty("privateHistoryProtocol", out var protocol) || protocol.ValueKind != JsonValueKind.Number ||
             !protocol.TryGetInt32(out int version) || version != 1))
            return false;
        // The inventory is a prerequisite. Its measured "unavailable" outcome can still identify
        // the ceramic stacks for the explicit enable-in-copy operation, just as on a clean exit.
        string? observed = record.GetProperty("scenarioVerdict").Deserialize<SmokeVerdict>(RetailPlayerJson.Options)?.Status;
        return observed == "passed" || scenario == StorageBinFixtureEvidence.Scenario && observed == "unavailable";
    }

    internal bool Matches(JsonElement record, SessionLogReview.Evidence log)
    {
        if (!IsEligible(record) || !log.KnownUnityBuild || log.Status != "passed" || log.DiagnosisCount != 0 ||
            log.MixedAttempts || log.QuitLine <= log.CompletionLine || log.CompletionLine <= log.TicksLine)
            return false;
        double elapsed = record.GetProperty("elapsedSeconds").GetDouble();
        return MatchesProcess(record.GetProperty("processId").GetInt32(), record.GetProperty("processStartedUtc").GetDateTimeOffset()) &&
            double.IsFinite(elapsed) && (OccurredUtc - record.GetProperty("armedUtc").GetDateTimeOffset()).TotalSeconds <= elapsed;
    }

    internal bool Matches(RetailAcceptanceCandidate candidate, RetailAcceptanceRun run) =>
        candidate.RunId == Run && candidate.ContentDigest == Digest && candidate.ProvenanceSha256 == Provenance &&
        candidate.ProductSha256 == Product && candidate.BuildReferenceSha256 == RuntimeHash &&
        run.Player.GameBuild == 766861 && run.Player.GameSha256 == RuntimeHash && run.Player.CompanionSha256 == Companion &&
        MatchesProcess(run.ProcessId, run.StartedUtc);

    private bool MatchesProcess(int pid, DateTimeOffset started) =>
        EventRecordId > 0 && ReportId != Guid.Empty && ProcessId > 0 && ProcessId == pid &&
        ProcessStartedUtc == started && OccurredUtc >= ProcessStartedUtc &&
        ModuleName == "UnityPlayer.dll" && ModuleVersion == "6000.3.17.850" && ModuleTimestamp == "6a16aa52" &&
        ExceptionCode == "c0000005" && FaultingOffset == "0000000000b1b0a1";

    internal bool MatchesMedia(WorkshopMediaScene.MediaQuit quit) =>
        quit.GameBuild == 766861 && quit.GameSha256 == RuntimeHash &&
        MatchesProcess(quit.ProcessId, quit.StartedUtc) &&
        quit.StartedUtc <= quit.RequestedUtc && quit.RequestedUtc <= OccurredUtc && OccurredUtc <= quit.ExitedUtc;

    internal static UnityShutdownFault? ObserveMedia(WorkshopMediaScene.MediaQuit quit)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return ReadEvent(quit.ProcessId, quit.StartedUtc); }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static UnityShutdownFault? Observe(JsonElement record)
    {
        if (!OperatingSystem.IsWindows() || !IsEligible(record)) return null;
        try
        {
            return ReadEvent(record.GetProperty("processId").GetInt32(),
                record.GetProperty("processStartedUtc").GetDateTimeOffset());
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException)
        {
            // Access to local error reports is optional. Without a match the original failure stands.
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static UnityShutdownFault? ReadEvent(int pid, DateTimeOffset started)
    {
        // Windows stores the faulting process (not the event writer) as UInt32 PID and FILETIME.
        string query = FormattableString.Invariant($"*[System[Provider[@Name='Application Error'] and EventID=1000] and EventData[Data[@Name='ProcessId']='0x{pid:x}' and Data[@Name='ProcessCreationTime']='0x{started.ToFileTime():x}']]");
        using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query) { ReverseDirection = true });
        using var entry = reader.ReadEvent();
        if (entry == null) return null;
        using var extra = reader.ReadEvent();
        if (extra != null || entry.Version != 0 || entry.RecordId is not long id ||
            entry.TimeCreated is not DateTime occurred || entry.ProviderId != new Guid("a0e9b465-b939-57d7-b27d-95d8e925ff57"))
            return null;

        var fields = entry.Properties;
        if (fields.Count < 13 || fields[0].Value is not "OxygenNotIncluded.exe" ||
            fields[1].Value is not "6000.3.17.850" || fields[2].Value is not "6a16a62d" ||
            fields[8].Value is not int process || process != pid ||
            fields[9].Value is not ulong created || created != (ulong)started.ToFileTime() ||
            !Guid.TryParse(fields[12].Value?.ToString(), out var report))
            return null;
        return new(id, report, pid, started, occurred.ToUniversalTime(), fields[3].Value?.ToString() ?? "",
            fields[4].Value?.ToString() ?? "", fields[5].Value?.ToString() ?? "",
            fields[6].Value?.ToString() ?? "", fields[7].Value?.ToString() ?? "");
    }
}
