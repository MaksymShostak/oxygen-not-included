using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StorageTileDeliveryTests
{
    [Test]
    [Arguments("configured", "passed")]
    [Arguments("new", "passed")]
    [Arguments("wrong-prefab", "failed")]
    [Arguments("wrong-world", "failed")]
    [Arguments("wrong-cell", "failed")]
    [Arguments("pending-switch", "failed")]
    [Arguments("different-receiver", "failed")]
    [Arguments("invalid-site", "failed")]
    [Arguments("before-settlement", "failed")]
    [Arguments("forbidden-deposit", "failed")]
    [Arguments("no-native-refusal", "inconclusive")]
    [Arguments("missing-hot-delivery", "inconclusive")]
    [Arguments("extra-tag", "failed")]
    [Arguments("pending-at-deposit", "inconclusive")]
    [Arguments("pending-at-refusal", "inconclusive")]
    [Arguments("unrequested-resize", "failed")]
    [Arguments("resize-valid", "passed")]
    [Arguments("resize-missing", "failed")]
    [Arguments("resize-wrong-source", "failed")]
    [Arguments("resize-wrong-starting-mass", "failed")]
    [Arguments("resize-wrong-final-mass", "failed")]
    [Arguments("resize-no-headroom", "failed")]
    [Arguments("resize-after-start", "failed")]
    [Arguments("resize-oversized-deposit", "failed")]
    [Arguments("resize-exact-splits", "passed")]
    [Arguments("resize-excess-splits", "inconclusive")]
    [Arguments("resize-excess-across-phases", "inconclusive")]
    [Arguments("resize-reserved-before", "failed")]
    [Arguments("resize-reserved-after", "failed")]
    [Arguments("resize-legacy-version", "passed")]
    [Arguments("resize-legacy-excess-splits", "passed")]
    [Arguments("resize-attempt-incomplete", "failed")]
    [Arguments("resize-setup-range-at-refusal", "inconclusive")]
    [Arguments("resize-wrong-range-at-deposit", "inconclusive")]
    public async Task Evaluate_RequiresSettledCeramicAndRealDeliveriesOnTheSameTile(string trial, string expected)
    {
        bool created = trial is "new" or "invalid-site";
        var plan = new StorageBinPlan(0, created ? -1 : 40, 301, 11, 298, 12, 299, 250, 295, 90, true,
            IsStorageTile: true, PlaceTile: created, TileEvidenceVersion: trial.StartsWith("resize-legacy", StringComparison.Ordinal) ? 2 : 3);
        bool resized = trial.StartsWith("resize-", StringComparison.Ordinal);
        if (resized) plan = plan with { ColdControl = new ColdControlMass(1000, 200) };
        JsonElement Row(bool relaxed)
        {
            int id = relaxed && trial == "different-receiver" ? 41 : 40;
            int world = trial == "wrong-world" ? 1 : 0, cell = trial == "wrong-cell" ? 310 : 301;
            var resize = (resized || trial == "unrequested-resize") && trial != "resize-missing" ? new {
                source = trial == "resize-wrong-source" ? 12 : 11, world = 0, cell = 298,
                status = trial == "resize-attempt-incomplete" ? "attempted" : "applied", requestedKg = 200,
                beforeKg = trial == "resize-wrong-starting-mass" ? 900 : 1000, afterKg = trial == "resize-wrong-final-mass" ? 300 : 200,
                reservedBefore = trial == "resize-reserved-before" ? 50 : 0, unreservedBeforeKg = trial == "resize-reserved-before" ? 950 : 1000,
                reservedAfter = trial == "resize-reserved-after" ? 50 : 0, unreservedAfterKg = trial == "resize-reserved-after" ? 150 : 200,
                tileFreeKg = trial == "resize-no-headroom" ? 200 : 1000, kelvin = 253.2, time = trial == "resize-after-start" ? 102 : 99 } : null;
            var setup = new { id, created, siteVerified = created && trial != "invalid-site", initiallyPendingCeramic = false,
                initialEffective = !created, selectionRequested = created, setupLowK = 1, setupHighK = 1,
                settledTime = trial == "before-settlement" ? 105 : 99, coldControl = resize };
            var tile = new { definition = trial == "wrong-prefab" ? "StorageLocker" : "StorageTile", id, cell, world, hasLimit = true,
                pending = trial == "pending-switch", targetTag = "Ceramic", acceptsCeramic = true,
                acceptedTags = trial == "extra-tag" ? new[] { "Ceramic", "SandStone" } : ["Ceramic"] };
            object Material(bool pending, bool wrongBounds) => new { pending, targetTag = "Ceramic", acceptsCeramic = true,
                acceptedTags = new[] { "Ceramic" }, lowK = wrongBounds ? 1 : 250, highK = wrongBounds ? 1 : relaxed ? 0 : 295 };
            int kg = !relaxed && trial == "resize-oversized-deposit" ? 800 : 200;
            var delivery = new { source = relaxed ? 12 : 11, item = 88, kelvin = relaxed || trial == "forbidden-deposit" ? 336 : 253,
                kg, beforeKg = 0, afterKg = kg, worker = 71, chore = 89, choreStart = relaxed ? 111 : 101,
                time = relaxed ? 115 : 106, nativeTakeStore = true, phase = relaxed ? "relaxed" : "bounded", binId = id, cell, world,
                tileMaterial = Material(trial == "pending-at-deposit", trial == "resize-wrong-range-at-deposit") };
            var transfers = relaxed && trial == "missing-hot-delivery" ? [] : new[] { delivery };
            if (!relaxed && trial is "resize-exact-splits" or "resize-excess-splits" or "resize-legacy-excess-splits")
            {
                int splitKg = trial == "resize-exact-splits" ? 100 : 150;
                transfers = [delivery with { kg = splitKg, afterKg = splitKg },
                    delivery with { item = 89, kg = splitKg, beforeKg = splitKg, afterKg = splitKg * 2, time = 107 }];
            }
            if (relaxed && trial == "resize-excess-across-phases")
                transfers = [delivery with { source = 11, item = 90, kelvin = 253, kg = 50, beforeKg = 200, afterKg = 250, time = 114 },
                    delivery with { beforeKg = 250, afterKg = 250 + kg }];
            return JsonSerializer.SerializeToElement(new { ready = true, lost = false, phase = delivery.phase, binId = id, cell, world,
                startTime = relaxed ? 110 : 100, endTime = relaxed ? 118 : 108, lowK = 250, highK = relaxed ? 0 : 295, acceptsCeramic = true,
                tileSetup = setup, tileState = tile, transfers,
                decisions = new[] { new { source = 12, kelvin = 336, originalRan = true, beforeProduct = trial != "no-native-refusal",
                    afterProduct = false, allowed = false, binId = id, cell, world, time = relaxed ? 111 : 101,
                    tileMaterial = Material(trial == "pending-at-refusal", trial == "resize-setup-range-at-refusal") } } });
        }
        await Assert.That(StorageBinDelivery.Evaluate(plan, Row(false), Row(true), 0, 98).Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments("measured-empty", true)]
    [Arguments("different-cell", false)]
    [Arguments("placement-disabled", false)]
    [Arguments("ceramic-disabled", false)]
    [Arguments("existing-tiles", false)]
    public async Task Select_RequiresAnExplicitMeasuredSiteBeforeCreatingATile(string example, bool expected)
    {
        var inventory = JsonSerializer.SerializeToElement(new { tileExamples = Array.Empty<object>(), tileCount = example == "existing-tiles" ? 1 : 0, suggestedTileCell = 301 });
        bool selected;
        try
        {
            selected = StorageTileDelivery.Select(inventory, 0, example == "different-cell" ? 302 : 301,
                example != "ceramic-disabled", example != "placement-disabled") == -1;
        }
        catch (InvalidDataException) { selected = false; }
        await Assert.That(selected).IsEqualTo(expected);
    }
}
