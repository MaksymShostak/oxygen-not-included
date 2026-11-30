using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class GameplayLogSetTests
{
    [Test]
    [Arguments("complete", "passed")]
    [Arguments("different-processes-old-logs", "inconclusive")]
    [Arguments("missing-UI", "unavailable")]
    [Arguments("bound-error", "failed")]
    [Arguments("same-process", "rejected")]
    [Arguments("copied-log", "rejected")]
    [Arguments("different-build", "rejected")]
    [Arguments("different-comparison", "rejected")]
    [Arguments("extra-unpaired-arm", "rejected")]
    public async Task Set_DistinguishesProcessAndRoleCoverage(string trial, string expected)
    {
        string[] roles = ["bin", "tile", "construction-enabled", "construction-disabled", "side-screen", "save-reload"];
        var rows = roles.Select((r,i) => new GameplayLogSet.Row(r,r,Guid.NewGuid().ToString("N"), i + 10, DateTimeOffset.UnixEpoch, "fixture", "product",
            "companion","runtime",764961,"unattended","isolated","passed","captured-at-exit","passed","log" + i,1000,20,0,"passed","checked", new string('a',32))).ToList();
        if (trial == "different-processes-old-logs") rows[0] = rows[0] with { Binding = "inspected-after-run", Status = "inconclusive" };
        if (trial == "missing-UI") rows.RemoveAt(4);
        if (trial == "bound-error") rows[1] = rows[1] with { Status = "failed" };
        if (trial == "same-process") rows[1] = rows[1] with { Pid = rows[0].Pid };
        if (trial == "copied-log") rows[1] = rows[1] with { LogSha256 = rows[0].LogSha256 };
        if (trial == "different-build") rows[1] = rows[1] with { Build = 1 };
        if (trial == "different-comparison") rows[2] = rows[2] with { ConstructionComparison = new string('b', 32) };
        if (trial == "extra-unpaired-arm")
            rows.Add(rows[2] with { ConstructionComparison = new string('b',32), Pid = 32, AttemptId = Guid.NewGuid().ToString("N"), LogSha256 = "additional" });
        if (expected == "rejected")
            await Assert.That(() => GameplayLogSet.Assemble("candidate", rows)).Throws<InvalidDataException>();
        else
            await Assert.That(GameplayLogSet.Assemble("candidate", rows).Status).IsEqualTo(expected);
    }
}
