using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SessionLogReviewTests
{
    [Test]
    [Arguments(false, "failed")]
    [Arguments(true, "inconclusive")]
    public async Task ReconcileWindowed_RequiresTheActualFaultToBelongToThisProcess(bool mixed, string expected)
    {
        const string id = "8948f40f011c4cc0bcac9415218c8f76";
        using var temp = new TemporaryDirectory();
        string file = temp.GetPath("Player.log");
        var lines = new List<string> { "Initialize engine version: 6000", "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
            "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]", "[ONI Player Tests] loading " + id,
            "[ONI Player Tests] first native tick " + id + " frame=5", "[ONI Player Tests] observed ticks " + id,
            "Delivery Temperature Limit [DTL-UI-DISABLED]", "[ONI Player Tests] quitting verified fixture " + id };
        if (mixed) lines.Add("Initialize engine version: 6000");
        await File.WriteAllLinesAsync(file, lines);
        var log = await SessionLogReview.ReadAsync(file, id, "smoke", CancellationToken.None);
        var closure = new RetailTerminalEvidence(0, true, true, true, false, log.HasTickPair, JsonSerializer.SerializeToElement(log, RetailPlayerJson.Options));
        await Assert.That(closure.Evaluate(new("passed", "Observed both ticks")).Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments("private", "passed")]
    [Arguments("other-attempt", "inconclusive")]
    [Arguments("neighbour-path", "inconclusive")]
    [Arguments("actual-fault", "failed")]
    public async Task SupportFailure_IsLimitedToTheExpectedPrivateWriterInterval(string trial, string status)
    {
        const string id = "8948f40f011c4cc0bcac9415218c8f76";
        const string prefix = "[ONI Player Tests] ";
        string folderId = trial == "other-attempt" ? new string('b', 32) : id;
        var log = new List<string> { "Initialize engine version: 6000", "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
            "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]", prefix + "loading " + id, prefix + "observed ticks " + id,
            prefix + "observing support report " + id, prefix + "beginning expected support writer failure " + id,
            "[WARNING] Delivery Temperature Limit [DTL-OPTIONS]: Local support report creation failed. System.IO.IOException: '/OniPlayerTests/attempts/" + folderId + "/support-qa/failed' already exists.",
            prefix + "observed expected support writer failure " + id, prefix + "observed support report " + id, prefix + "quitting verified fixture " + id };
        if (trial == "actual-fault") log.Insert(8, "Delivery Temperature Limit [DTL-GAMEPLAY-DISABLED]");
        if (trial == "neighbour-path") log[7] = log[7].Replace("/failed'", "/failed-other'");
        using var temp = new TemporaryDirectory();
        string file = temp.GetPath("Player.log"); await File.WriteAllLinesAsync(file, log);
        var actual = await SessionLogReview.ReadAsync(file, id, SupportDialogEvidence.Scenario, CancellationToken.None);
        await Assert.That(actual.Status).IsEqualTo(status);
    }

    [Test]
    [Arguments("complete", "passed")]
    [Arguments("rotated", "inconclusive")]
    [Arguments("missing-quit", "inconclusive")]
    [Arguments("stale", "inconclusive")]
    [Arguments("runtime-disabled", "failed")]
    [Arguments("input-screen-disabled-during-quit", "failed")]
    [Arguments("third-party-exception", "inconclusive")]
    [Arguments("different-bytes", "failed")]
    [Arguments("historical", "inconclusive")]
    [Arguments("foreign-quit", "inconclusive")]
    [Arguments("companion-exception", "failed")]
    public async Task ReadAndVerify_RequiresAnOrderedProcessBoundInterval(string example, string expected)
    {
        const string id = "12345678901234567890123456789012";
        string[] lines = ["Initialize engine version: 6000", "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
            "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]", "[ONI Player Tests] loading " + id, "[ONI Player Tests] observed ticks " + id,
            "[ONI Player Tests] observed side screen " + id, "[ONI Player Tests] quitting verified fixture " + id];
        var selected = lines.ToList();
        if (example == "rotated") selected.Add(lines[0]);
        if (example == "missing-quit") selected.RemoveAt(6);
        if (example == "stale") selected[3] = "[ONI Player Tests] loading " + new string('a', 32);
        if (example == "runtime-disabled") selected.Insert(5, "Delivery Temperature Limit [DTL-UI-DISABLED]");
        if (example == "input-screen-disabled-during-quit")
            selected.Add("[ERROR] Delivery Temperature Limit [DTL-UI-DISABLED]: OnDisable: System.NullReferenceException");
        if (example == "third-party-exception") selected.Insert(5, "InvalidOperationException: sensitive diagnostic text");
        if (example == "foreign-quit") selected.Add("[ONI Player Tests] quitting verified fixture " + new string('b', 32));
        if (example == "companion-exception") selected.Insert(3, "[ONI Player Tests] fixture load controls unavailable: InvalidOperationException");
        using var temp = new TemporaryDirectory();
        var path = temp.GetPath("Player.log"); await File.WriteAllLinesAsync(path, selected);
        var original = await SessionLogReview.ReadAsync(path, id, SideScreenEvidence.Scenario, CancellationToken.None);
        if (example == "different-bytes") await File.AppendAllTextAsync(path, "extra bytes");
        var actual = await SessionLogReview.ReadAsync(path, id, SideScreenEvidence.Scenario, CancellationToken.None);
        var record = JsonSerializer.SerializeToElement(new { phase = "complete", terminalAcknowledged = true, workingCopyVerified = true, gameExitCode = 0,
            sessionLog = example == "historical" ? null : original }, RetailPlayerJson.Options);
        await Assert.That(SessionLogReview.VerifyBinding(record, actual).Status).IsEqualTo(expected);
        await Assert.That(JsonSerializer.Serialize(actual)).DoesNotContain("sensitive diagnostic text");
    }
}
