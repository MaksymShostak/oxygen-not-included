using System.Text.Json;
using MaksymShostak.OniModPipeline.ModInstallation;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Review each real process separately and preserve the difference between a measured log and one captured at shutdown.</summary>
internal static class GameplayLogSet
{
    internal sealed record Markers(int Initialized, int Prefabs, int Load, int Ticks, int Activity, int Complete, int Quit);
    internal sealed record Row(string Scenario, string Role, string AttemptId, int Pid, DateTimeOffset StartedUtc, string FixtureSha256,
        string ProductSha256, string CompanionSha256, string RuntimeSha256, int Build, string Launch, string Scope, string Gameplay,
        string Binding, string LogStatus, string? LogSha256, long Bytes, int Lines, int Diagnostics,
        IReadOnlyList<SessionLogReview.Diagnostic> DiagnosticLocations, string Status, string Reason,
        string? ConstructionComparison = null, Markers? MarkerLines = null);
    internal sealed record Report(string CandidateDigest, string Coverage, string Status, string Reason, string[] Missing, IReadOnlyList<Row> Processes, int SchemaVersion = 2);
    private static readonly string[] Required = ["bin", "tile", "construction-enabled", "construction-disabled", "side-screen", "save-reload"];

    internal static async Task<Report> ReadAsync(string candidate, string[] results, string[] logs, CancellationToken token)
    {
        if (results.Length is < 1 or > 32 || results.Length != logs.Length)
            throw new InvalidDataException("Pair each selected result with one log in the same order, up to 32 processes.");
        var rows = new List<Row>();
        var arms = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        for (int i = 0; i < results.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            string path = Path.GetFullPath(results[i]); SmokeWorkspace.CheckPath(path);
            using var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var header = ModInstaller.ReadJsonFile<JsonElement>(path);
            string Field(string name) => SmokeEvidence.Text(header, name) ?? throw new InvalidDataException("Missing process field " + name + ".");
            string scenario = Field("scenario"), launch = Field("launchMode"), scope = Field("profileScope"), fixture = Field("fixtureSha256");
            var record = SmokeResultReader.Read(path, candidate, fixture, launch, scope, scenario);
            if (SmokeEvidence.Text(record, "phase") != "complete" || !record.GetProperty("terminalAcknowledged").GetBoolean() ||
                record.GetProperty("gameExitCode").GetInt32() != 0 || !record.GetProperty("workingCopyVerified").GetBoolean() ||
                !record.GetProperty("observersDetached").GetBoolean())
                throw new InvalidDataException("A log-set member must identify a reconciled, closed player with a verified fixture.");
            string role = scenario switch
            {
                StorageBinDelivery.Scenario => "bin", StorageTileDelivery.Scenario => "tile", StorageBinFallback.Scenario => "fallback-copy",
                ConstructionDelivery.Scenario => record.GetProperty("constructionPlan").GetProperty("enabled").GetBoolean() ? "construction-enabled" : "construction-disabled",
                SideScreenEvidence.Scenario => "side-screen", SaveReloadEvidence.Scenario => "save-reload",
                SupportDialogEvidence.Scenario => "support-report", _ => throw new InvalidDataException("Unknown gameplay log-set role.")
            };
            if (scenario == ConstructionDelivery.Scenario) arms[Field("attemptId")] = record;
            var log = await SessionLogReview.ReadAsync(logs[i], Field("attemptId"), scenario, token).ConfigureAwait(false);
            var bound = SessionLogReview.VerifyBinding(record, log);
            bool captured = record.TryGetProperty("sessionLog", out var recorded) && recorded.ValueKind == JsonValueKind.Object &&
                SmokeEvidence.Text(recorded, "sha256") != null;
            rows.Add(new(scenario, role, Field("attemptId"), record.GetProperty("processId").GetInt32(), record.GetProperty("processStartedUtc").GetDateTimeOffset(),
                fixture, Field("expectedProductSha256"), Field("expectedCompanionSha256"), Field("expectedGameSha256"), record.GetProperty("gameBuild").GetInt32(),
                launch, scope, Field("status"), captured ? "captured-at-exit" : "inspected-after-run", log.Status, log.Sha256, log.Bytes,
                log.Lines, log.DiagnosisCount, log.Diagnostics, bound.Status, bound.Reason, scenario == ConstructionDelivery.Scenario ?
                    record.GetProperty("constructionPlan").GetProperty("comparisonId").GetString() : null,
                new(log.InitializationLine, log.PrefabsLine, log.LoadingLine, log.TicksLine, log.ActivityLine, log.CompletionLine, log.QuitLine)));
        }
        var report = Assemble(candidate, rows);
        foreach (var arm in rows.Where(r => r.Role == "construction-enabled"))
        {
            var other = rows.SingleOrDefault(r => r.Role == "construction-disabled" && r.ConstructionComparison == arm.ConstructionComparison);
            if (other == null) continue;
            ConstructionDelivery.RequireMatchingInputs(arms[arm.AttemptId], arms[other.AttemptId]);
            ConstructionDelivery.RequireMatchingNativeSetup(arms[arm.AttemptId], arms[other.AttemptId]);
        }
        return report;
    }

    internal static Report Assemble(string candidate, IReadOnlyList<Row> rows)
    {
        if (rows.Count == 0 || rows.Select(r => r.AttemptId).Distinct().Count() != rows.Count ||
            rows.Select(r => (r.Pid, r.StartedUtc)).Distinct().Count() != rows.Count ||
            rows.Where(r => r.LogSha256 != null).GroupBy(r => r.LogSha256, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1) ||
            rows.Select(r => (r.RuntimeSha256, r.ProductSha256, r.Build)).Distinct().Count() != 1)
            throw new InvalidDataException("The selected cases reuse a process or log, or refer to different game or product bytes.");
        var on = rows.Where(r => r.Role == "construction-enabled").ToArray();
        var off = rows.Where(r => r.Role == "construction-disabled").ToArray();
        bool Pairs(Row a, Row b) => a.ConstructionComparison == b.ConstructionComparison && a.FixtureSha256 == b.FixtureSha256 &&
            a.CompanionSha256 == b.CompanionSha256 && a.Scope == b.Scope;
        if (on.Concat(off).Any(a => !Guid.TryParseExact(a.ConstructionComparison, "N", out _)) ||
            on.GroupBy(a => a.ConstructionComparison).Any(g => g.Count() != 1) || off.GroupBy(a => a.ConstructionComparison).Any(g => g.Count() != 1) ||
            (on.Length > 0 && off.Length > 0 && (on.Any(a => !off.Any(b => Pairs(a,b))) || off.Any(b => !on.Any(a => Pairs(a,b))))))
            throw new InvalidDataException("The selected construction arms lack an equivalent fixture, companion, scope and comparison identity.");
        string[] missing = Required.Except(rows.Select(r => r.Role)).ToArray();
        string status = rows.Any(r => r.Status == "failed") ? "failed" : rows.Any(r => r.Status != "passed") ? "inconclusive" :
            missing.Length > 0 ? "unavailable" : "passed";
        string reason = status switch { "passed" => "Every required case has a distinct reconciled process and a clean log captured at exit.",
            "failed" => "At least one bound process log failed verification.",
            "unavailable" => "Required gameplay log roles are missing.",
            _ => "At least one process lacks a shutdown-bound clean log. Each measured file has its own verdict." };
        return new(candidate, "independent-windowed-processes", status, reason, missing, rows);
    }
}
