using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SessionLogReviewTests
{
    [Test]
    [Arguments("complete", "passed")]
    [Arguments("rotated", "inconclusive")]
    [Arguments("missing-quit", "inconclusive")]
    [Arguments("stale", "inconclusive")]
    [Arguments("runtime-disabled", "failed")]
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
        if (example == "third-party-exception") selected.Insert(5, "InvalidOperationException: sensitive diagnostic text");
        if (example == "foreign-quit") selected.Add("[ONI Player Tests] quitting verified fixture " + new string('b', 32));
        if (example == "companion-exception") selected.Insert(3, "[ONI Player Tests] fixture load controls unavailable: InvalidOperationException");
        using var temp = new TemporaryDirectory();
        var path = temp.GetPath("Player.log"); await File.WriteAllLinesAsync(path, selected);
        var original = await SessionLogReview.ReadAsync(path, id, SideScreenEvidence.Scenario, CancellationToken.None);
        if (example == "different-bytes") await File.AppendAllTextAsync(path, "extra bytes");
        var actual = await SessionLogReview.ReadAsync(path, id, SideScreenEvidence.Scenario, CancellationToken.None);
        var record = JsonSerializer.SerializeToElement(new { phase = "complete", terminalAcknowledged = true, workingCopyVerified = true, gameExitCode = 0,
            sessionLog = example == "historical" ? null : original }, StorageBinDelivery.Wire);
        await Assert.That(SessionLogReview.VerifyBinding(record, actual).Status).IsEqualTo(expected);
        await Assert.That(JsonSerializer.Serialize(actual)).DoesNotContain("sensitive diagnostic text");
    }
}
