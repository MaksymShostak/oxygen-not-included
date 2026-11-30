using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StorageBinFallbackTests
{
    [Test]
    [Arguments("valid", "passed")]
    [Arguments("same-target", "failed")]
    [Arguments("stale-copy", "failed")]
    [Arguments("wrong-worker", "inconclusive")]
    [Arguments("wrong-chore", "inconclusive")]
    [Arguments("different-range", "inconclusive")]
    [Arguments("no-native-choice", "inconclusive")]
    public async Task Evaluate_RequiresIndependentCopiedSettingsAndAnOrderedSweepLeadingToTheDelivery(string trial, string expected)
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 90, true, true);
        var copy = JsonSerializer.SerializeToElement(new { definition = "StorageLocker", sourceId = 40, sourceCell = 301,
            receiverId = trial == "same-target" ? 40 : 51, receiverCell = 304, world = 0, boundedCopy = true, disabledCopy = true,
            receiverBeforeHigh = 0, sourceCopyLow = 250, sourceCopyHigh = 295, copiedLow = 250, copiedHigh = trial == "stale-copy" ? 0 : 295,
            independentLow = 250, independentHigh = 295, sourceAfterLow = 254, sourceAfterHigh = 336,
            clearedLow = 250, clearedHigh = 0, independentClearedHigh = 0, clearSourceHigh = 0, clearSourceLow = 250,
            independentClearedLow = 250, sourceAfterClearLow = 254, sourceAfterClearHigh = 336 });
        var bounded = JsonSerializer.SerializeToElement(new { startTime = 100.0, endTime = 110.0,
            sweeps = new[] { new { source = 11, worker = trial == "wrong-worker" ? 8 : 7, chore = trial == "wrong-chore" ? 15 : 14,
                fromBin = 40, toBin = 51, fromOrder = 1, toOrder = 2, sameRange = trial != "different-range",
                contextAdded = trial != "no-native-choice", kelvin = 253.2, time = 100.4 } },
            transfers = new[] { new { source = 11, nativeTakeStore = true, worker = 7, chore = 14,
                binId = 51, choreStart = 101.1, time = 102.0, beforeKg = 0.0, afterKg = 45.0 } } });
        await Assert.That(StorageBinFallback.EvaluateCopyAndSweep(plan, copy, bounded).Status).IsEqualTo(expected);
    }
}
