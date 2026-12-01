using System.Text.Json;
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
            nativeTakeStore = true, worker = trial == "unrelated-worker" ? -1 : 25, chore = 45, kg = 100, beforeKg = 0, afterKg = 100,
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
                construction = new { setup = new { site = new { priority = trial == "different-priority" && !enabled ? 9 : 5 }, workers = new[] { 25 } } } }, StorageBinDelivery.Wire);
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
