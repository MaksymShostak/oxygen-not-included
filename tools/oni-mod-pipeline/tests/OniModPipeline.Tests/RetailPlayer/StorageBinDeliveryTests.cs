using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StorageBinDeliveryTests
{
    [Test]
    [Arguments("complete", "passed")]
    [Arguments("hot-delivered", "failed")]
    [Arguments("worker-missing", "inconclusive")]
    [Arguments("no-refusal", "inconclusive")]
    [Arguments("unrelated-reversal", "inconclusive")]
    [Arguments("no-mass", "inconclusive")]
    [Arguments("lost", "inconclusive")]
    public async Task Evaluate_RequiresActualWorkerMassTransferRefusalAndReversal(string trial, string expected)
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 90, true);
        object Move(int root, double k, double mass, bool relaxed = false) => new { source = root, item = root + 100, kelvin = k, kg = 10,
            worker = trial == "worker-missing" ? -1 : 77, chore = 810, choreStart = relaxed ? 111 : 101, time = relaxed ? 114 : 104,
            beforeKg = 0, afterKg = mass, binId = 40, world = 0, phase = relaxed ? "relaxed" : "bounded" };
        JsonElement Row(bool relaxed) => JsonSerializer.SerializeToElement(new { ready = true, lost = trial == "lost",
            phase = relaxed ? "relaxed" : "bounded", binId = 40, world = 0, cell = 301,
            lowK = 250, highK = relaxed ? 0 : 295, startTime = relaxed ? 110 : 100, endTime = relaxed ? 116 : 106, acceptsCeramic = true,
            decisions = !relaxed && trial != "no-refusal" ? new[] { new { source = 12, kelvin = 335.0, allowed = false, time = 102 } } : [],
            transfers = relaxed ? new[] { Move(trial == "unrelated-reversal" ? 99 : 12, 335, 10, true) } :
                (trial == "hot-delivered" ? new[] { Move(11, 277, 10), Move(12, 335, 10) } : [Move(11, 277, trial == "no-mass" ? 0 : 10)]) });
        await Assert.That(StorageBinDelivery.Evaluate(plan, Row(false), Row(true)).Status).IsEqualTo(expected);
    }
}
