using System.Text.Json;
using System.Text.Json.Nodes;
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
    [Arguments("stale-generation", "inconclusive")]
    [Arguments("sibling-stack", "inconclusive")]
    [Arguments("duplicate-candidate", "inconclusive")]
    [Arguments("unprepared", "inconclusive")]
    [Arguments("missing-wrapper", "inconclusive")]
    [Arguments("middle-pile", "passed")]
    [Arguments("wrong-cell", "inconclusive")]
    [Arguments("wrong-mass", "inconclusive")]
    [Arguments("wrong-temperature", "failed")]
    [Arguments("failed-before-reversal", "failed")]
    [Arguments("extra-tag", "failed")]
    [Arguments("two-pile-empty", "passed")]
    [Arguments("two-pile-forbidden", "failed")]
    [Arguments("two-pile-forbidden-before-reversal", "failed")]
    [Arguments("two-pile-missing", "inconclusive")]
    [Arguments("two-pile-missing-observer-version", "inconclusive")]
    [Arguments("two-pile-wrong-mass", "inconclusive")]
    [Arguments("two-pile-wrong-bin", "inconclusive")]
    [Arguments("two-pile-late", "passed")]
    [Arguments("two-pile-historical-missing", "passed")]
    public async Task Evaluate_RequiresIndependentCopiedSettingsAndAnOrderedSweepLeadingToTheDelivery(string trial, string expected)
    {
        var plan = new StorageBinPlan(0, 40, 301, 11, 298, 12, 299, 250, 295, 90, true, true);
        bool middle = trial is "middle-pile" or "wrong-cell" or "wrong-mass" or "wrong-temperature" or "failed-before-reversal";
        if (middle) plan = plan with { FallbackSourceId = 13, FallbackSourceCell = 300 };
        bool newCoverage = trial.StartsWith("two-pile-", StringComparison.Ordinal) && trial != "two-pile-historical-missing";
        if (newCoverage) plan = plan with { FallbackEvidenceVersion = StorageBinFallback.CurrentEvidenceVersion };
        var filters = new { sourceBefore = new[] { "Ceramic" }, receiverBefore = new[] { "Ceramic" },
            sourceAfter = new[] { "Ceramic" }, receiverAfter = trial == "extra-tag" ? new[] { "Ceramic", "SandStone" } : ["Ceramic"] };
        var copy = JsonSerializer.SerializeToElement(new { definition = "StorageLocker", sourceId = 40, sourceCell = 301,
            boundedFilters = filters, disabledFilters = filters,
            receiverId = trial == "same-target" ? 40 : 51, receiverCell = 304, world = 0, boundedCopy = true, disabledCopy = true,
            receiverBeforeHigh = 0, ordinaryFiltersVerified = true, sourceCopyLow = 250, sourceCopyHigh = 295, copiedLow = 250, copiedHigh = trial == "stale-copy" ? 0 : 295,
            independentLow = 250, independentHigh = 295, sourceAfterLow = middle ? 295 : 254, sourceAfterHigh = 336,
            clearedLow = 250, clearedHigh = 0, independentClearedHigh = 0, clearSourceHigh = 0, clearSourceLow = 250,
            independentClearedLow = 250, sourceAfterClearLow = middle ? 295 : 254, sourceAfterClearHigh = 336 });
        int pile = middle ? 13 : 11, target = middle ? 40 : 51;
        var delivery = new { source = pile, nativeTakeStore = true, worker = 7, chore = 14, world = 0, item = 72,
            cell = trial == "wrong-cell" ? 70 : middle ? 301 : 304, phase = "bounded", assignmentPhase = "bounded",
            kg = trial == "wrong-mass" ? 80.0 : 45.0, kelvin = trial is "wrong-temperature" or "failed-before-reversal" ? 400.0 : middle ? 300.1 : 253.2,
            binId = target, generation = trial == "stale-generation" ? 91 : 90, pickedItem = pile,
            selectedLineage = trial != "sibling-stack", choreStart = 101.1, time = 102.0, beforeKg = 0.0, afterKg = 45.0 };
        var alternate = delivery with { binId = trial == "two-pile-wrong-bin" ? 51 : 40, cell = 301,
            kg = trial == "two-pile-wrong-mass" ? 80.0 : 45.0, time = trial == "two-pile-late" ? 191.0 : 103.0 };
        var alternateRows = trial is "two-pile-forbidden" or "two-pile-forbidden-before-reversal" or
            "two-pile-wrong-mass" or "two-pile-wrong-bin" or "two-pile-late" ? new[] { alternate } : [];
        var boundedRow = JsonSerializer.SerializeToNode(new { startTime = 100.0, endTime = trial == "two-pile-late" ? 192.0 : 110.0, ready = true, lost = false,
            world = 0, cell = 304, binId = 51, acceptsCeramic = true, lowK = 250, highK = 295, phase = "bounded",
            copySettings = copy, decisions = Array.Empty<object>(),
            sweeps = new[] { new { source = pile, worker = trial == "wrong-worker" ? 8 : 7, chore = trial == "wrong-chore" ? 15 : 14,
                fromBin = middle ? 51 : 40, toBin = target, fromOrder = 1, toOrder = 2, sameRange = trial != "different-range",
                poolMatches = trial == "duplicate-candidate" ? 2 : 1, nativePrepare = trial != "unprepared", wrapperId = trial == "missing-wrapper" ? -1 : 25,
                contextAdded = trial != "no-native-choice", selectedAndAssigned = true, generation = 90,
                pickedItem = pile, kelvin = middle ? 300.2 : 253.2, time = 100.4 } },
            transfers = middle ? [] : new[] { delivery }, fallbackTransfers = middle ? new[] { delivery } : alternateRows })!.AsObject();
        if (newCoverage && trial != "two-pile-missing-observer-version")
            boundedRow["fallbackEvidenceVersion"] = StorageBinFallback.CurrentEvidenceVersion;
        if (trial is "two-pile-missing" or "two-pile-historical-missing") boundedRow.Remove("fallbackTransfers");
        var bounded = JsonSerializer.SerializeToElement(boundedRow);
        var outcome = trial is "failed-before-reversal" or "two-pile-forbidden-before-reversal" ? StorageBinDelivery.Evaluate(plan, bounded, null, 0, 99)
            : StorageBinFallback.EvaluateCopyAndSweep(plan, copy, bounded);
        await Assert.That(outcome.Status).IsEqualTo(expected);
    }
}
