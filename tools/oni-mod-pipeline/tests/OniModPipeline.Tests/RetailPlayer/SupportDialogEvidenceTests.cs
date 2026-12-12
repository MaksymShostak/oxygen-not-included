using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Cli;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SupportDialogEvidenceTests
{
    [Test]
    public async Task SupportCommand_RequiresItsOwnProfileSelection()
    {
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", "support-report", "--help"]);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput).Contains("--shared-profile-support");
        await Assert.That(result.StandardOutput).DoesNotContain("--shared-profile-smoke");
    }

    [Test]
    [Arguments("correct", true)]
    [Arguments("another-issue", false)]
    [Arguments("another-report", false)]
    [Arguments("extra-field", false)]
    [Arguments("unexpected-shortening", false)]
    public async Task CapturedUrl_RequiresOnlyTheFreshBoundedSummary(string variation, bool expected)
    {
        const string id = "113e5d38-e2a7-45b3-a0a5-18062a405741";
        const string start = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";
        const string summary = "- Report ID: `" + id + "`\n- Operator notes: one & two";
        string url = start + Uri.EscapeDataString(summary);
        if (variation == "another-issue") url = url.Replace("/issues/new", "/issues/1", StringComparison.Ordinal);
        if (variation == "another-report") url = start + Uri.EscapeDataString(summary.Replace(id, Guid.Empty.ToString(), StringComparison.Ordinal));
        if (variation == "extra-field") url += "&body=extra";
        if (variation == "unexpected-shortening") url = start + Uri.EscapeDataString(id + "… [summary shortened; full details are in the local report file]");
        await Assert.That(SupportDialogEvidence.ValidUrl(url, summary, id)).IsEqualTo(expected);
    }

    [Test]
    public async Task CapturedUrl_WhenEncodingExceedsTheLimit_RejectsAnUnnecessarilyShortPrefix()
    {
        const string id = "11de23a0695544c8ad44438c68102cf7";
        const string prefix = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";
        const string marker = "… [summary shortened; full details are in the local report file]";
        string summary = id + new string('&', 1800);
        int ampersands = (1800 - prefix.Length - Uri.EscapeDataString(id + marker).Length) / 3;
        string kept = id + new string('&', ampersands);
        await Assert.That(SupportDialogEvidence.ValidUrl(prefix + Uri.EscapeDataString(kept + marker), summary, id)).IsTrue();
        await Assert.That(SupportDialogEvidence.ValidUrl(prefix + Uri.EscapeDataString(kept[..^1] + marker), summary, id)).IsFalse();
    }

    [Test]
    [Arguments("standard", true)]
    [Arguments("changed-hash", false)]
    [Arguments("untracked-file", false)]
    [Arguments("report-id-mismatch", false)]
    [Arguments("unconsented-log", false)]
    public async Task Inspect_BindsOnePrivateReportToItsBytesAndVisibleIdentity(string trial, bool valid)
    {
        using var root = new TemporaryDirectory();
        const string id = "11de23a0695544c8ad44438c68102cf7";
        const string filename = "temperature-limit-support-20261201-11de23a0.json";
        string attempt = new('a', 32);
        var privateAttempt = root.GetPath(attempt);
        var stage = Path.Combine(privateAttempt, "support-qa", "standard");
        var folder = Directory.CreateDirectory(Path.Combine(stage, "DeliveryTemperatureLimit", "support-reports")).FullName;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2,
            reportId = trial == "report-id-mismatch" ? Guid.NewGuid().ToString("N") : id, reportKind = "standard",
            game = new { build = new { state = "available", value = "764025" } },
            generation = new { issueSummaryWasShortened = false } });
        if (trial == "unconsented-log")
            bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2, reportId = id, reportKind = "standard", playerLog = "unexpected content" });
        await File.WriteAllBytesAsync(Path.Combine(folder, filename), bytes);
        if (trial == "untracked-file") await File.WriteAllTextAsync(Path.Combine(folder, "stale.json"), "{}");
        string summary = "- Report ID: `" + id + "`\n- Local report file: `" + filename + "`\n- ONI build / branch: `764961` / `release`";
        await File.WriteAllTextAsync(Path.Combine(stage, "handoff.json"), JsonSerializer.Serialize(new { summary, writerSummary = summary, url = (string?)null }));
        var row = new { stage = "standard", file = filename, requestedLink = false, fileSha256 =
            trial == "changed-hash" ? new string('f', 64) : Convert.ToHexStringLower(SHA256.HashData(bytes)) };
        var facts = JsonSerializer.SerializeToElement(new { cases = new[] { row } });
        if (!valid)
        {
            await Assert.That(() => SupportDialogEvidence.Inspect(privateAttempt, attempt, facts)).Throws<InvalidDataException>();
            return;
        }
        var actual = SupportDialogEvidence.Inspect(privateAttempt, attempt, facts).Single();
        await Assert.That(actual.Id).IsEqualTo(id);
        await Assert.That(actual.SummaryMatches && actual.UrlMatches).IsTrue();
        await Assert.That(actual.LogState).IsEqualTo("not-included");
        var stored = JsonSerializer.SerializeToElement(actual, RetailPlayerJson.Options);
        await Assert.That(stored.GetProperty("reportBuild").GetInt32()).IsEqualTo(764025);
        await Assert.That(stored.GetProperty("summaryBuild").GetInt32()).IsEqualTo(764961);
        var record = JsonSerializer.SerializeToElement(new { attemptId = attempt, gameBuild = 764961, supportReport = facts });
        var reassessed = SupportDialogEvidence.Reassess(record, privateAttempt);
        await Assert.That(reassessed.RuntimeBuild!.Status).IsEqualTo("failed");
        await Assert.That(reassessed.Combined.Reason).IsEqualTo(reassessed.RuntimeBuild.Reason);
        await Assert.That(() => SupportDialogEvidence.Reassess(record, root.Path)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task MissingConsentObservation_CannotPassDefaultLocalCreation()
    {
        var raw = JsonSerializer.SerializeToElement(new { cases = Array.Empty<object>(), complete = true, handoffVerified = true });
        var result = SupportDialogEvidence.Evaluate(raw, []);
        await Assert.That(result.Combined.Status).IsEqualTo("inconclusive");
    }

    [Test]
    [Arguments(764961, 764961, true, "passed", "passed")]
    [Arguments(764025, 764961, true, "failed", "passed")]
    [Arguments(764961, 764025, true, "failed", "passed")]
    [Arguments(null, 764961, true, "failed", "passed")]
    [Arguments(764961, null, true, "failed", "passed")]
    [Arguments(764961, 764961, false, "passed", "failed")]
    public async Task CurrentAssessment_SeparatesReportedBuildFromCappedHandoff(
        int? jsonBuild, int? summaryBuild, bool capRecorded, string expectedBuildStatus, string expectedHandoff)
    {
        var (observations, files) = CompletedCases(jsonBuild, summaryBuild, capRecorded, includeCapped: true);
        var result = SupportDialogEvidence.Evaluate(observations, files, 764961, SupportDialogEvidence.CurrentEvaluationVersion);
        await Assert.That(result.RuntimeBuild!.Status).IsEqualTo(expectedBuildStatus);
        await Assert.That(result.Handoff.Status).IsEqualTo(expectedHandoff);
        await Assert.That(result.Local.Status).IsEqualTo("passed");
        await Assert.That(result.Extended.Status).IsEqualTo("passed");
        await Assert.That(result.Combined.Status).IsEqualTo(expectedBuildStatus == "passed" ? expectedHandoff : "failed");
    }

    [Test]
    public async Task ReassessHistoricalRun_IdentifiesMissingBuildAndCappedControlsAlongsideTheOriginalPasses()
    {
        var (observations, files) = CompletedCases(null, null, false, includeCapped: false);
        var original = SupportDialogEvidence.Evaluate(observations, files, 764961, 1);
        await Assert.That(original.Combined.Status).IsEqualTo("passed");
        await Assert.That(JsonSerializer.SerializeToElement(original, RetailPlayerJson.Options).TryGetProperty("runtimeBuild", out _)).IsFalse();
        var record = JsonSerializer.SerializeToElement(new { attemptId = Guid.NewGuid().ToString("N"), gameBuild = 764961,
            supportReport = observations, supportFiles = files.Select(f => f with { ReportBuild = null, SummaryBuild = null, IssueSummaryWasShortened = null }) },
            RetailPlayerJson.Options);
        var current = SupportDialogEvidence.Reassess(record, null);
        await Assert.That(current.Local.Status).IsEqualTo("passed");
        await Assert.That(current.Extended.Status).IsEqualTo("passed");
        await Assert.That(current.Handoff.Status).IsEqualTo("inconclusive");
        await Assert.That(current.RuntimeBuild!.Status).IsEqualTo("inconclusive");
        await Assert.That(current.Combined.Status).IsEqualTo("inconclusive");
    }

    private static (JsonElement Observations, List<SupportDialogEvidence.FileFacts> Files) CompletedCases(
        int? jsonBuild, int? summaryBuild, bool capRecorded, bool includeCapped)
    {
        string[] stages = includeCapped ? ["standard", "available", "missing", "shortened", "capped", "failed"] :
            ["standard", "available", "missing", "shortened", "failed"];
        var files = new List<SupportDialogEvidence.FileFacts>();
        var rows = new List<object>();
        foreach (string stage in stages)
        {
            bool include = stage != "standard";
            bool link = stage is "available" or "capped" or "failed";
            int calls = link && stage != "failed" ? 1 : 0;
            var row = new Dictionary<string, object> { ["stage"] = stage, ["include"] = include,
                ["requestedLink"] = link, ["startFrame"] = 1, ["endFrame"] = 2,
                ["logOpens"] = include ? 1 : 0, ["writerCalls"] = 1, ["handoffRequests"] = calls, ["browserCallbacks"] = calls,
                ["captureVerified"] = true, ["statusActive"] = true, ["statusMatches"] = true,
                ["detailsActive"] = true, ["detailsMatch"] = true, ["priorReportRetained"] = stage == "failed" };
            if (stage != "failed")
            {
                string hash = new('a', 64);
                row["fileSha256"] = hash;
                bool hasLog = stage is "available" or "capped" or "shortened";
                files.Add(new(stage, Guid.NewGuid().ToString("N"), include ? "extended-player-log" : "standard",
                    300, hash, hasLog ? "available" : include ? "unavailable" : "not-included", stage == "shortened", hasLog, hasLog,
                    stage == "shortened" ? 10 : hasLog ? 5 : 0, hasLog ? 5 : 0, true, true, link ? 1100 : 0,
                    stage == "standard" ? jsonBuild : 764961, stage == "standard" ? summaryBuild : 764961, stage == "capped" && capRecorded));
            }
            rows.Add(row);
        }
        var observations = JsonSerializer.SerializeToElement(new { cases = rows, complete = true, handoffVerified = true, defaultInclude = false });
        return (observations, files);
    }

    [Test]
    public async Task OriginalAssessment_PreservesTheThreeHistoricalVerdictsWithoutClaimingABuildMeasurement()
    {
        var observations = JsonSerializer.SerializeToElement(new { cases = Array.Empty<object>(), complete = false });
        var original = SupportDialogEvidence.Evaluate(observations, [], 764961, 1);
        var recorded = JsonSerializer.SerializeToElement(original, RetailPlayerJson.Options);
        await Assert.That(recorded.TryGetProperty("runtimeBuild", out _)).IsFalse();
        await Assert.That(SupportDialogEvidence.AssessRuntimeBuild([], 764961).Status).IsEqualTo("inconclusive");
    }
}
