using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class ConstructionDeliveryTests
{
    private static ConstructionPlan Plan(bool enabled) => new(new string('c', 32), enabled, 0, 40, 11, 21, 12, 22, 13, 23, 45);

    [Test]
    [Arguments(true, "native", "passed")]
    [Arguments(false, "native", "passed")]
    [Arguments(true, "hot-deposit", "failed")]
    [Arguments(false, "cold-only", "inconclusive")]
    [Arguments(true, "no-refusal", "inconclusive")]
    [Arguments(true, "unrelated-worker", "inconclusive")]
    [Arguments(true, "other-blueprint", "inconclusive")]
    [Arguments(true, "pending-restart", "inconclusive")]
    [Arguments(true, "same-site-wrong-bounds", "failed")]
    [Arguments(true, "wrong-recipe", "failed")]
    [Arguments(true, "reserved-pile", "failed")]
    [Arguments(false, "completion-only", "inconclusive")]
    [Arguments(true, "short-window", "inconclusive")]
    [Arguments(false, "hot-and-unattributed", "passed")]
    [Arguments(false, "unattributed-only", "inconclusive")]
    [Arguments(true, "unattributed-forbidden", "failed")]
    [Arguments(false, "cleanup-failure", "failed")]
    public async Task Evaluate_RequiresEffectiveStartupAndAttributedConstructionSupply(bool enabled, string trial, string expected)
    {
        var (p, settings, row) = CreateConstructionCase(enabled, trial);
        var result = ConstructionDelivery.Evaluate(p, settings, row, 0, 97);
        await Assert.That(result.Status).IsEqualTo(expected);
        if (trial == "hot-and-unattributed")
            await Assert.That(ConstructionDelivery.Evaluate(p, settings, row, 0, 97, 1).Status).IsEqualTo("inconclusive");
    }

    internal static (ConstructionPlan Plan, JsonElement Settings, JsonElement Observations) CreateConstructionCase(bool enabled, string trial)
    {
        var p = Plan(enabled);
        var runtime = new { enabled, lowK = 223, highK = 318 };
        var settings = new { runtime, saved = runtime with { enabled = trial == "pending-restart" ? !enabled : enabled }, currentSchema = true };
        var site = new { siteId = 50, cell = 40, world = 0, constructable = true, definition = "InsulationTile", selectedTag = "Ceramic",
            recipeKg = trial == "wrong-recipe" ? 200 : 400, lowK = enabled ? 223 : 0, highK = enabled && trial != "same-site-wrong-bounds" ? 318 : 0, priority = new[] { 1, 5 } };
        var piles = new[] { p.ColdId, p.MiddleId, p.HotId }.Select((id, i) => new { source = id, cell = 21 + i, world = 0, time = 98,
            beforeKg = 1000, afterKg = i == 2 ? 1000 : 100, reservedBefore = trial == "reserved-pile" ? 1 : 0, reservedAfter = 0,
            unreservedBeforeKg = 1000, unreservedAfterKg = i == 2 ? 1000 : 100, kelvin = new[] { 253, 300, 336 }[i], status = i == 2 ? "observed" : "applied" }).ToArray();
        bool hot = (enabled && trial == "hot-deposit") || (!enabled && trial != "cold-only");
        string phase = enabled ? "bounded" : "relaxed";
        var move = new { phase, assignmentPhase = phase, binId = 50, cell = 40, world = 0, source = hot ? 13 : 11, item = 88,
            nativeTakeStore = true, element = "Ceramic", worker = trial == "unrelated-worker" ? -1 : 25, chore = 45, kg = 100, beforeKg = 0, afterKg = 100,
            kelvin = hot ? 336 : 253, choreStart = 100, time = 110, constructionSite = trial == "other-blueprint" ? site with { siteId = 51 } : site };
        var decision = new { time = 102, source = 13, kelvin = 336, binId = 50, world = 0, cell = 40, originalRan = true,
            beforeProduct = true, afterProduct = false, allowed = false, constructionSite = site };
        var sample = move with { source = -1, item = 77, beforeKg = 100, afterKg = 200, kelvin = 320 };
        var moves = trial switch { "completion-only" => [], "hot-and-unattributed" or "unattributed-forbidden" => new[] { move, sample },
            "unattributed-only" => [sample], _ => [move] };
        var row = JsonSerializer.SerializeToElement(new { ready = true, lost = false, cleanupFailed = trial == "cleanup-failure", startTime = 99, endTime = enabled && trial != "short-window" ? 144 : 120,
            setup = new { nativeTryPlace = true, selectedBlueprint = "InsulationTile", initialSiteKg = 0, settings, site, workers = new[] { 25 }, piles, fetchListCompleteTime = 109 },
            decisions = trial == "no-refusal" || !enabled ? [] : new[] { decision }, transfers = moves });
        return (p, JsonSerializer.SerializeToElement(settings), row);
    }

    [Test]
    [Arguments(false, "single", "passed")]
    [Arguments(false, "cumulative", "passed")]
    [Arguments(false, "exact-bound", "inconclusive")]
    [Arguments(false, "within-tolerance", "inconclusive")]
    [Arguments(false, "cold-mixed-mass", "inconclusive")]
    [Arguments(false, "tiny-hot-cold-origin", "inconclusive")]
    [Arguments(false, "cool-deposit", "inconclusive")]
    [Arguments(false, "without-hot-root", "inconclusive")]
    [Arguments(false, "unattributed", "inconclusive")]
    [Arguments(false, "foreign-root", "inconclusive")]
    [Arguments(false, "duplicate-root", "inconclusive")]
    [Arguments(false, "single-root-list", "inconclusive")]
    [Arguments(false, "conflicting-source", "inconclusive")]
    [Arguments(false, "wrong-item-element", "inconclusive")]
    [Arguments(false, "missing-native-store", "inconclusive")]
    [Arguments(false, "overlap", "inconclusive")]
    [Arguments(false, "gap", "inconclusive")]
    [Arguments(false, "repeated-item", "inconclusive")]
    [Arguments(false, "reversed-time", "inconclusive")]
    [Arguments(false, "wrong-site", "inconclusive")]
    [Arguments(true, "single", "passed")]
    [Arguments(true, "exact-bound", "passed")]
    [Arguments(true, "over-bound", "inconclusive")]
    [Arguments(true, "hot-possible", "inconclusive")]
    [Arguments(true, "no-refusal", "inconclusive")]
    [Arguments(true, "hot-temperature", "failed")]
    public async Task MixedDeposits_RequireBoundedKnownRootsAndDistinctPhysicalTransfers(bool enabled, string trial, string expected)
    {
        var (plan, settings, original) = CreateConstructionCase(enabled, trial == "no-refusal" ? "no-refusal" : "native");
        var row = JsonNode.Parse(original.GetRawText())!.AsObject();
        var template = row["transfers"]![0]!.AsObject();
        int[] roots = enabled && trial != "hot-possible" || trial == "without-hot-root"
            ? [plan.ColdId, plan.MiddleId] : [plan.ColdId, plan.MiddleId, plan.HotId];
        double mass = trial switch { "exact-bound" => 200, "within-tolerance" => 200.01, "over-bound" => 200.01,
            "cumulative" or "overlap" or "gap" or "repeated-item" or "reversed-time" => 120,
            "tiny-hot-cold-origin" or "cold-mixed-mass" => 1, _ => enabled ? 135 : 400 };
        int k = enabled && trial != "hot-temperature" || trial == "cool-deposit" ? 280 : 327;
        JsonObject Deposit(double before, double kg, int item, int time, int temperature)
        {
            var move = template.DeepClone().AsObject();
            move["beforeKg"] = before; move["afterKg"] = before + kg; move["kg"] = kg;
            move["time"] = time; move["kelvin"] = temperature; move["item"] = item; move["source"] = -1;
            move["possibleSources"] = JsonSerializer.SerializeToNode(roots);
            return move;
        }
        var first = Deposit(0, mass, 88, 110, k);
        var moves = new JsonArray(first);
        switch (trial)
        {
            case "cumulative": case "overlap": case "gap": case "repeated-item": case "reversed-time":
                moves.Add(Deposit(trial == "overlap" ? 0 : trial == "gap" ? mass + 5 : mass, 110,
                    trial == "repeated-item" ? 88 : 89, trial == "reversed-time" ? 109 : 111, k));
                break;
            case "tiny-hot-cold-origin": case "cold-mixed-mass":
                if (trial == "tiny-hot-cold-origin") { first["source"] = plan.ColdId; first.Remove("possibleSources"); }
                moves.Add(Deposit(mass, 250, 89, 111, 280));
                break;
            case "foreign-root": first["possibleSources"] = new JsonArray(plan.HotId, 999); break;
            case "duplicate-root": first["possibleSources"] = new JsonArray(plan.HotId, plan.HotId); break;
            case "single-root-list": first["possibleSources"] = new JsonArray(plan.HotId); break;
            case "conflicting-source": first["source"] = plan.HotId; break;
            case "unattributed": first.Remove("possibleSources"); break;
            case "wrong-item-element": first["element"] = "Dirt"; break;
            case "wrong-site": first["constructionSite"]!["cell"] = 999; break;
            case "missing-native-store": first["nativeTakeStore"] = false; break;
        }
        row["transfers"] = moves;
        var observations = JsonSerializer.SerializeToElement(row);
        await Assert.That(ConstructionDelivery.Evaluate(plan, settings, observations, 0, 97).Status).IsEqualTo(expected);
        if (trial == "single")
            await Assert.That(ConstructionDelivery.Evaluate(plan, settings, observations, 0, 97,
                ConstructionDelivery.DirectSourceEvaluationVersion).Status).IsEqualTo("inconclusive");
    }

    [Test]
    [Arguments("cold-hot", 100.01, "inconclusive")]
    [Arguments("cold-hot", 100.02, "passed")]
    [Arguments("middle-hot", 100.01, "inconclusive")]
    [Arguments("middle-hot", 100.02, "passed")]
    [Arguments("same-subset", 60, "passed")]
    [Arguments("other-subset", 60, "inconclusive")]
    [Arguments("broader-roots", 60, "inconclusive")]
    [Arguments("cool-second", 60, "inconclusive")]
    [Arguments("unknown-then-middle-hot", 200, "passed")]
    [Arguments("union", 90, "passed")]
    public async Task DisabledConstruction_BoundsEachCompleteHotTemperatureRootSet(string trial, double firstMass, string expected)
    {
        var (plan, settings, original) = CreateConstructionCase(false, "native");
        var row = JsonNode.Parse(original.GetRawText())!.AsObject();
        var template = row["transfers"]![0]!.AsObject();
        double siteMass = 0;
        var moves = new JsonArray();
        void Add(double kg, int temperature, params int[] roots)
        {
            var move = template.DeepClone().AsObject();
            move["beforeKg"] = siteMass;
            siteMass += kg;
            move["afterKg"] = siteMass;
            move["kg"] = kg;
            move["item"] = 88 + moves.Count;
            move["time"] = 110 + moves.Count;
            move["source"] = -1;
            move["kelvin"] = temperature;
            if (roots.Length != 0) move["possibleSources"] = JsonSerializer.SerializeToNode(roots);
            moves.Add(move);
        }
        if (trial == "unknown-then-middle-hot")
        {
            Add(firstMass, 337);
            Add(200, 319, plan.MiddleId, plan.HotId);
        }
        else
        {
            Add(firstMass, 329, trial == "middle-hot" ? plan.MiddleId : plan.ColdId, plan.HotId);
            switch (trial)
            {
                case "same-subset": Add(50, 329, plan.ColdId, plan.HotId); break;
                case "other-subset": Add(50, 329, plan.MiddleId, plan.HotId); break;
                case "broader-roots": Add(50, 329, plan.ColdId, plan.MiddleId, plan.HotId); break;
                case "cool-second": Add(50, 280, plan.ColdId, plan.HotId); break;
                case "union":
                    Add(90, 329, plan.MiddleId, plan.HotId);
                    Add(30, 329, plan.ColdId, plan.MiddleId, plan.HotId);
                    break;
            }
        }
        row["transfers"] = moves;
        var observed = JsonSerializer.SerializeToElement(row);
        await Assert.That(ConstructionDelivery.Evaluate(plan, settings, observed, 0, 97).Status).IsEqualTo(expected);
        await Assert.That(ConstructionDelivery.Evaluate(plan, settings, observed, 0, 97, ConstructionDelivery.MixedSourceEvaluationVersion).Status)
            .IsEqualTo(trial == "union" ? "passed" : "inconclusive");
    }

    [Test]
    [Arguments("matched", true)]
    [Arguments("different-comparison", false)]
    [Arguments("same-process", false)]
    [Arguments("different-priority", false)]
    [Arguments("different-loadout", false)]
    public async Task Compare_MatchesBothIndependentProcessesAndFixtureControls(string trial, bool valid)
    {
        JsonElement Arm(bool enabled)
        {
            var p = Plan(enabled);
            if (trial == "different-comparison" && !enabled) p = p with { ComparisonId = new string('b', 32) };
            return JsonSerializer.SerializeToElement(new { constructionPlan = p, runId = enabled ? "on" : "off", attemptId = enabled ? "a" : "b",
                processId = enabled || trial == "same-process" ? 10 : 20, processStartedUtc = "2026-11-30T12:00:00Z",
                candidateDigest = "candidate", candidateRunId = "release", fixtureSha256 = "save", inventoryAttemptId = "basis", gameBuild = 764961,
                observedGameSha256 = "game", expectedGameSha256 = "game", expectedCompanionSha256 = "qa", expectedProductSha256 = "product", launchMode = "unattended",
                playerMode = "windowed", profileScope = "isolated", activeMods = enabled && trial == "different-loadout" ? new[] { "other" } : ["same"],
                activeDlc = new[] { "base" }, status = "passed",
                construction = new { setup = new { site = new { priority = trial == "different-priority" && !enabled ? 9 : 5 }, workers = new[] { 25 } } } }, RetailPlayerJson.Options);
        }
        bool paired;
        var pass = new SmokeVerdict("passed", "Synthetic arm passed.");
        try { paired = ConstructionDelivery.Compare(Arm(true), Arm(false), pass, pass).Status == "passed"; }
        catch (InvalidDataException) { paired = false; }
        await Assert.That(paired).IsEqualTo(valid);
        if (trial == "matched")
            await Assert.That(ConstructionDelivery.Compare(Arm(true), Arm(false), new("failed", "Forbidden delivery."), new("inconclusive", "No control.")).Status).IsEqualTo("failed");
    }
}
