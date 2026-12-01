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
    [Arguments("native-reservation", "inconclusive")]
    [Arguments("another-store", "inconclusive")]
    [Arguments("late-transfer", "inconclusive")]
    [Arguments("different-simulation", "failed")]
    [Arguments("before-ticks", "failed")]
    [Arguments("allowed-carryover", "passed")]
    [Arguments("hot-carryover", "inconclusive")]
    public async Task Evaluate_RequiresActualWorkerMassTransferRefusalAndReversal(string trial, string expected)
    {
        var (plan, bounded, relaxed) = CreateDeliveryCase(trial);
        await Assert.That(StorageBinDelivery.Evaluate(plan, bounded, relaxed,
            trial == "different-simulation" ? 1 : 0, trial == "before-ticks" ? 105 : 99).Status).IsEqualTo(expected);
    }

    internal static (StorageBinPlan Plan, JsonElement Bounded, JsonElement Relaxed) CreateDeliveryCase(string trial)
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 90, true);
        object Move(int root, double k, double mass, bool relaxed = false) => new { source = root, item = root + 100, kelvin = k, kg = 10,
            worker = trial == "worker-missing" ? -1 : 77, chore = 810, choreStart = relaxed ? 111 : 101,
            time = relaxed && trial == "late-transfer" ? 205 : relaxed ? 114 : 104,
            nativeTakeStore = trial != "another-store", beforeKg = 0, afterKg = mass, binId = 40, cell = 301,
            world = 0, phase = relaxed ? "relaxed" : "bounded" };
        object Carry() => new { source = 44, item = 544, worker = 71, chore = 91, choreStart = 105, time = 112, phase = "relaxed",
            assignmentPhase = "bounded", nativeTakeStore = true, binId = 40, cell = 301, world = 0, kg = 10,
            kelvin = trial == "hot-carryover" ? 330 : 270, beforeKg = 0, afterKg = 10 };
        JsonElement Row(bool relaxed) => JsonSerializer.SerializeToElement(new { ready = true, lost = trial == "lost",
            phase = relaxed ? "relaxed" : "bounded", binId = 40, world = 0, cell = 301,
            lowK = 250, highK = relaxed ? 0 : 295, startTime = relaxed ? 110 : 100,
            endTime = relaxed && trial == "late-transfer" ? 207 : relaxed ? 116 : 106, acceptsCeramic = true,
            decisions = !relaxed && trial != "no-refusal" ? new[] { new { source = 12, kelvin = 335.0,
                beforeProduct = trial != "native-reservation", afterProduct = false, allowed = false, originalRan = true,
                binId = 40, cell = 301, world = 0, time = 102 } } : [],
            transfers = relaxed ? (trial is "allowed-carryover" or "hot-carryover" ? new[] { Carry(), Move(12, 335, 10, true) }
                : [Move(trial == "unrelated-reversal" ? 99 : 12, 335, 10, true)]) :
                (trial == "hot-delivered" ? new[] { Move(11, 277, 10), Move(12, 335, 10) } : [Move(11, 277, trial == "no-mass" ? 0 : 10)]) });
        return (plan, Row(false), Row(true));
    }

    [Test]
    [Arguments(0, true, true, "passed")]
    [Arguments(1, true, true, "failed")]
    [Arguments(0, false, true, "failed")]
    [Arguments(0, true, false, "inconclusive")]
    public async Task Reconcile_PreservesTheSeparateProcessSaveAndLogOutcomes(int exit, bool copy, bool markers, string expected)
    {
        var controls = new SmokeVerdict("passed", "All delivery controls completed.");
        var terminal = new RetailTerminalEvidence(exit, copy, true, true, false, markers, null);
        await Assert.That(terminal.Evaluate(controls).Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Evaluate_LateForbiddenOrUnattributedActivityCannotRewriteFrozenControls(bool qualifiedWorker)
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 10, true);
        object Transfer(int source, bool relaxed, double time, int worker) => new { source, item = source, worker, chore = 1,
            choreStart = relaxed ? 140 : 100, time, phase = relaxed ? "relaxed" : "bounded", nativeTakeStore = true,
            binId = 40, cell = 301, world = 0, kg = 10, kelvin = source == 11 ? 275 : 335, beforeKg = 0, afterKg = 10 };
        var first = JsonSerializer.SerializeToElement(new { ready = true, lost = false, phase = "bounded", world = 0, cell = 301, binId = 40,
            lowK = 250, highK = 295, startTime = 100, endTime = 135, acceptsCeramic = true,
            decisions = new[] { new { source = 12, kelvin = 335, beforeProduct = true, afterProduct = false, allowed = false,
                originalRan = true, binId = 40, cell = 301, world = 0, time = 105 } },
            transfers = new[] { Transfer(11, false, 107, 7), Transfer(12, false, 125, qualifiedWorker ? 7 : -1) } });
        var second = JsonSerializer.SerializeToElement(new { ready = true, lost = false, phase = "relaxed", world = 0, cell = 301, binId = 40,
            lowK = 250, highK = 0, startTime = 140, endTime = 148, acceptsCeramic = true, decisions = Array.Empty<object>(),
            transfers = new[] { Transfer(12, true, 144, 7) } });
        await Assert.That(StorageBinDelivery.Evaluate(plan, first, second, 0, 99).Status).IsEqualTo("passed");
    }
}
