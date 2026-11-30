using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StorageBinFixtureEvidenceTests
{
    [Test]
    [Arguments("ready", "passed")]
    [Arguments("no-worker", "unavailable")]
    [Arguments("two-bins", "unavailable")]
    [Arguments("one-stack", "unavailable")]
    [Arguments("same-range", "unavailable")]
    [Arguments("wrong-world", "failed")]
    [Arguments("disallowed-ceramic", "failed")]
    [Arguments("wrong-definition", "failed")]
    [Arguments("invalid-source", "failed")]
    [Arguments("pre-play", "failed")]
    public async Task Evaluate_RequiresIndependentNativeFixtureRoles(string trial, string status)
    {
        var facts = JsonSerializer.SerializeToElement(new { world = 0, time = trial == "pre-play" ? 1 : 11, liveDuplicants = trial == "no-worker" ? 0 : 2,
            bins = trial == "two-bins" ? 2 : 1, looseCeramicKg = 60,
            eligibleBins = trial == "two-bins" ? 2 : 1,
            eligibleBin = new { world = 0, id = 22, cell = 30, definition = trial == "wrong-definition" ? "StorageLockerSmart" : "StorageLocker",
                acceptsCeramic = trial != "disallowed-ceramic", hasLimit = true, freeKg = 500 },
            looseCeramicStacks = trial == "one-stack" ? 1 : 2,
            coldest = new { id = trial == "invalid-source" ? -1 : 291, cell = 28, kg = 58, kelvin = 295.2 },
            hottest = new { id = 312, cell = 29, kg = 2, kelvin = trial == "same-range" ? 295.8 : 335.4 } });
        await Assert.That(StorageBinFixtureEvidence.Evaluate(facts, trial == "wrong-world" ? 1 : 0, 10).Status).IsEqualTo(status);
    }
}
