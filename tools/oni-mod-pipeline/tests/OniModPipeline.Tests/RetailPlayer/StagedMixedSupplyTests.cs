using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StagedMixedSupplyTests
{
    // Same physical shape as the retained Glass delivery: 5 kg included and 995 kg from the registered donor.
    // The protocol-3 source sets, native event links and thermal custody below are synthetic.
    internal static (SaveReloadPlan Plan, JsonElement Facts, JsonElement Checkpoint) CreateHeldCase(string kind,
        string? sourceHash = null, string? sentinelHash = null)
    {
        var (original, observed, disk) = SaveReloadEvidenceTests.CreateGuardedPersistenceCase(kind, sourceHash, sentinelHash);
        var plan = original with { StageRefusalProtocol = SaveReloadEvidence.CurrentStageProtocol, HoldRefusalTemperature = true };
        var facts = JsonNode.Parse(observed.GetRawText())!.AsObject();
        var supply = facts["supply"]!;
        for (int i = 0; i < 2; i++)
        {
            var choice = facts["boarding"]![i == 0 ? "binSource" : "tileSource"]!;
            JsonNode prep = choice["preparation"]!, decision = supply["filterDecisions"]![i]!;
            int margin = i == 0 ? 120 : 48, high = choice["highK"]!.GetValue<int>();
            prep["elementHighTransitionK"] = high + 200;
            prep["exclusionMarginK"] = margin; prep["excludedAppliedK"] = high + margin;
            prep["excludedAfterK"] = high + margin - 0.1; choice["excluded"]!["kelvin"] = high + margin - 0.1;
            foreach (string prefix in new[] { "included", "excluded" })
            {
                prep[prefix + "AmbientK"] = 301.4; prep[prefix + "FloorK"] = 303.2; prep[prefix + "Liquid"] = false;
            }
            decision["pickupCell"] = prep["excludedCell"]!.DeepClone(); decision["kelvin"] = high + margin - 2;
            decision["pickupAmbientK"] = 300.2; decision["pickupFloorK"] = 303.2; decision["pickupLiquid"] = false;
            prep["excludedThermalHold"] = JsonSerializer.SerializeToNode(new { source = prep["excluded"]!.GetValue<int>(),
                targetId = choice["id"]!.GetValue<int>(), world = choice["world"]!.GetValue<int>(), cell = prep["excludedCell"]!.GetValue<int>(),
                kg = 5, custodyVerified = true, startedAt = 23.5, firstTick = 23.5, lastTick = 26, firstFrame = 100, lastFrame = 109,
                count = 3, appliedK = high + margin, firstReadbackK = high + margin, lastReadbackK = high + margin,
                stoppedAt = 28, stopReason = "refusal-observed" });
        }
        supply["transfers"]![0]!["time"] = 28.5;
        var tile = facts["boarding"]!["tileSource"]!;
        var input = tile["preparation"]!;
        int parcel = tile["source"]!.GetValue<int>(), donor = input["source"]!.GetValue<int>();
        supply["stagedTakes"] = JsonSerializer.SerializeToNode(new object[]
        {
            new { item = donor, takenItem = 950, source = donor, originalRan = true, takeSequence = 4, lineageAbsorbSequence = 0,
                time = 29.0, inputKg = 2149, takenKg = 995, remainingKg = 1154, kelvin = 309.1, pickupCell = 515, pickupAmbientK = 288, pickupFloorK = 298, pickupLiquid = false },
            new { item = parcel, takenItem = parcel, source = -1, originalRan = true, takeSequence = 6, lineageAbsorbSequence = 5,
                time = 29.9, inputKg = 1000, takenKg = 1000, remainingKg = 0, kelvin = 309.056854, pickupCell = 512, pickupAmbientK = 290, pickupFloorK = 291, pickupLiquid = false }
        });
        supply["stagedAbsorbs"] = JsonSerializer.SerializeToNode(new[] { new { receiver = parcel, donor = 950, receiverSource = parcel,
            donorSource = donor, receiverPossibleSources = new[] { parcel }, donorPossibleSources = new[] { donor },
            receiverKg = 5, donorKg = 995, receiverGuarded = false, donorGuarded = false, time = 29.5,
            originalRan = true, donorAbsorbed = true, receiverAfterKg = 1000, absorbSequence = 5 } });
        var mixed = supply["transfers"]![1]!;
        mixed["source"] = -1; mixed["possibleSources"] = new JsonArray(parcel, donor); mixed["lineageAbsorbSequence"] = 5;
        mixed["nativeStoreCaller"] = "Delivery.Complete"; mixed["item"] = parcel; mixed["kelvin"] = 309.056854;
        mixed["kg"] = 1000; mixed["beforeKg"] = 0; mixed["afterKg"] = 1000; mixed["filterEventSequence"] = 7;
        return (plan, JsonSerializer.SerializeToElement(facts), disk);
    }

    [Test]
    [Arguments("complete", "passed")]
    [Arguments("conserved-child", "passed")]
    [Arguments("no-hold-authorized", "passed")]
    [Arguments("unpermitted-hold", "failed")]
    [Arguments("foreign-absorb", "inconclusive")]
    [Arguments("excluded-mixed", "inconclusive")]
    [Arguments("unknown-input", "inconclusive")]
    [Arguments("excluded-exact-input", "inconclusive")]
    [Arguments("wrong-take-root", "inconclusive")]
    [Arguments("old-diagnostic-only", "inconclusive")]
    [Arguments("wrong-witness", "inconclusive")]
    [Arguments("unbound-child", "inconclusive")]
    [Arguments("wrong-witness-mass", "inconclusive")]
    [Arguments("partial-absorb", "inconclusive")]
    [Arguments("non-native-take", "inconclusive")]
    [Arguments("unbalanced-take", "inconclusive")]
    [Arguments("missing-take-climate", "inconclusive")]
    [Arguments("conflicting-source", "failed")]
    [Arguments("overdraw-donor", "failed")]
    [Arguments("old-before-refusal", "inconclusive")]
    [Arguments("not-registered", "inconclusive")]
    [Arguments("wrong-store", "inconclusive")]
    [Arguments("missing-ambient", "failed")]
    [Arguments("liquid", "failed")]
    [Arguments("wrong-margin", "failed")]
    [Arguments("bad-hold-root", "failed")]
    [Arguments("bad-hold-floor", "failed")]
    [Arguments("bad-readback", "failed")]
    [Arguments("too-many-samples", "failed")]
    [Arguments("beyond-horizon", "failed")]
    [Arguments("no-custody", "failed")]
    [Arguments("hold-past-take", "failed")]
    [Arguments("hold-past-refusal", "failed")]
    [Arguments("false-budget-stop", "failed")]
    [Arguments("hold-without-native-refusal", "inconclusive")]
    public async Task RecheckHonorsMeasuredAncestryAndThermalCustody(string trial, string expected)
    {
        var (plan, observed, disk) = CreateHeldCase("current");
        var facts = JsonNode.Parse(observed.GetRawText())!.AsObject();
        JsonNode supply = facts["supply"]!, tile = facts["boarding"]!["tileSource"]!, prep = tile["preparation"]!;
        JsonNode hold = prep["excludedThermalHold"]!, absorb = supply["stagedAbsorbs"]![0]!, take = supply["stagedTakes"]![0]!;
        JsonNode lastTake = supply["stagedTakes"]![1]!, transfer = supply["transfers"]![1]!, refusal = supply["filterDecisions"]![1]!;
        int excluded = prep["excluded"]!.GetValue<int>();
        switch (trial)
        {
            case "conserved-child":
                lastTake["takenItem"] = 962; lastTake["takenKg"] = 400; lastTake["remainingKg"] = 600;
                transfer["item"] = 962; transfer["kg"] = 400; transfer["afterKg"] = 400; break;
            case "no-hold-authorized":
                plan = plan with { HoldRefusalTemperature = false };
                prep.AsObject().Remove("excludedThermalHold"); facts["boarding"]!["binSource"]!["preparation"]!.AsObject().Remove("excludedThermalHold"); break;
            case "unpermitted-hold": plan = plan with { HoldRefusalTemperature = false }; break;
            case "foreign-absorb": absorb["donor"] = 999; break;
            case "excluded-mixed": transfer["possibleSources"]![1] = excluded; break;
            case "unknown-input": absorb["receiverPossibleSources"] = new JsonArray(999); break;
            case "excluded-exact-input": absorb["donorSource"] = excluded; break;
            case "wrong-take-root": take["source"] = excluded; break;
            case "old-diagnostic-only": transfer.AsObject().Remove("possibleSources"); transfer.AsObject().Remove("lineageAbsorbSequence"); break;
            case "wrong-witness": transfer["lineageAbsorbSequence"] = 44; break;
            case "unbound-child": transfer["item"] = 962; break;
            case "wrong-witness-mass": absorb["receiverAfterKg"] = 700; break;
            case "partial-absorb": absorb["donorAbsorbed"] = false; break;
            case "non-native-take": take["originalRan"] = false; break;
            case "unbalanced-take": take["remainingKg"] = 2000; break;
            case "missing-take-climate": take.AsObject().Remove("pickupAmbientK"); break;
            case "conflicting-source": transfer["source"] = prep["source"]!.DeepClone(); break;
            case "overdraw-donor":
                var extra = transfer.DeepClone().AsObject(); extra.Remove("possibleSources"); extra.Remove("lineageAbsorbSequence");
                extra["source"] = prep["source"]!.DeepClone(); extra["item"] = 952; extra["beforeKg"] = 0; extra["afterKg"] = 700;
                extra["kg"] = 700; extra["filterEventSequence"] = 8; extra["time"] = 31; supply["transfers"]!.AsArray().Add(extra);
                prep["beforeKg"] = 1510; prep["afterKg"] = 1500; prep["donorUnreservedKg"] = 1500;
                take["inputKg"] = 1500; take["remainingKg"] = 505; break;
            case "old-before-refusal":
                refusal["time"] = 31; refusal["filterEventSequence"] = 8; hold["stoppedAt"] = 31; break;
            case "not-registered": prep["donorRegistered"] = false; break;
            case "wrong-store": transfer["nativeStoreCaller"] = "other"; break;
            case "missing-ambient": prep.AsObject().Remove("excludedAmbientK"); break;
            case "liquid": prep["includedLiquid"] = true; break;
            case "wrong-margin": facts["boarding"]!["binSource"]!["preparation"]!["exclusionMarginK"] = 48; break;
            case "bad-hold-root": hold["source"] = 999; break;
            case "bad-hold-floor": hold["cell"] = 999; break;
            case "bad-readback": hold["lastReadbackK"] = 301; break;
            case "too-many-samples": hold["count"] = 721; break;
            case "beyond-horizon": hold["lastTick"] = 200; hold["stoppedAt"] = 201; break;
            case "no-custody": hold["custodyVerified"] = false; break;
            case "hold-past-take": take["item"] = excluded; take["time"] = 26; break;
            case "hold-past-refusal": hold["stoppedAt"] = 29; break;
            case "false-budget-stop": hold["stopReason"] = "hold-budget"; break;
            case "hold-without-native-refusal": supply["filterDecisions"]!.AsArray().RemoveAt(1); break;
        }
        var result = SaveReloadEvidence.Evaluate(plan, JsonSerializer.SerializeToElement(facts), disk, 764961,
            SaveReloadEvidence.EvaluationVersion(plan));
        await Assert.That(result.ReloadedFilter!.Status).IsEqualTo(expected).Because(result.ReloadedFilter.Reason);
        if (expected == "passed") await Assert.That(result.ReloadedFilter.Reason).Contains("native mixture of the included parcel and registered donor after refusal");
    }
}
