using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SaveReloadEvidenceTests
{
    [Test]
    [Arguments(null, null, null, "passed")]
    [Arguments(null, true, false, "invalid")]
    [Arguments("fetch-manager", null, null, "passed")]
    [Arguments("fetch-area-reach", true, false, "passed")]
    [Arguments("fetch-area-reach", null, false, "inconclusive")]
    [Arguments("fetch-area-reach", true, null, "inconclusive")]
    [Arguments("fetch-area-reach", false, false, "inconclusive")]
    [Arguments("fetch-area-reach", true, true, "inconclusive")]
    [Arguments("unrecognized", true, false, "invalid")]
    [Arguments("sweep-gate", true, false, "invalid")]
    public async Task ReloadedRefusal_ReplaysTheNativeEligibilityRouteForBothTargets(string? route, bool? loose, bool? marked, string expected)
    {
        var (plan, facts, disk) = CreatePersistenceCase("filter-controls-current");
        foreach (int target in new[] { 0, 1 })
        {
            var copy = JsonNode.Parse(facts.GetRawText())!.AsObject();
            var row = copy["supply"]!["filterDecisions"]![target]!.AsObject();
            if (route != null) row["eligibilityRoute"] = route;
            if (loose.HasValue) row["loosePickup"] = loose.Value;
            if (marked.HasValue) row["markedForMove"] = marked.Value;
            var observations = JsonSerializer.SerializeToElement(copy);
            SmokeVerdict Replay() => SaveReloadEvidence.Evaluate(plan, observations, disk, 764961,
                SaveReloadEvidence.EvaluationVersion(plan)).ReloadedFilter!;
            if (expected == "invalid")
                await Assert.That(() => Replay()).Throws<InvalidDataException>();
            else await Assert.That(Replay().Status).IsEqualTo(expected);
        }
    }

    [Test]
    public async Task Reassessment_ListsOnlyWorkersQualifyingForTheChosenTileAndMaterial()
    {
        var chosen = JsonSerializer.SerializeToElement(new { id = 21, world = 9, element = "Glass" });
        var transfers = new[] {
            JsonSerializer.SerializeToElement(new { worker = 42, binId = 21, element = "Glass", time = 30, assignmentWorld = 0, workerWorldAtDeposit = 9 }),
            JsonSerializer.SerializeToElement(new { worker = 43, binId = 21, element = "Glass", time = 30 }),
            JsonSerializer.SerializeToElement(new { worker = 44, binId = 21, element = "Copper", time = 30, assignmentWorld = 9, workerWorldAtDeposit = 9 }) };
        var accepted = transfers.Where(t => SaveReloadEvidence.SelectedTileDelivery(t, chosen, 40, 20, 2)).Select(t => t.GetProperty("worker").GetInt32());
        await Assert.That(accepted.SequenceEqual(new[] { 42 })).IsTrue();
    }

    [Test]
    public async Task PrivateBoarding_RequiresTheOperatorToSelectTheTileBeforeOpeningAnySave()
    {
        var selection = new SaveReloadSelection("current", 10, null, "never-open.sav", "", 45, BoardForSupply: true);
        var exception = await Assert.That(() => selection.Read(null!, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(exception!.Message).Contains("--tile-id");
    }

    [Test]
    [Arguments(false, true, false)]
    [Arguments(true, false, true)]
    public async Task RefusalQualification_RejectsMissingBoardingOrPreparationAuthorizationBeforeOpeningAnySave(bool board, bool verify, bool prepare)
    {
        var selection = new SaveReloadSelection("current", 10, 20, "never-open.sav", "", 45,
            BoardForSupply: board, VerifyReloadedFilter: verify, PrepareRefusalPiles: prepare);
        var exception = await Assert.That(() => selection.Read(null!, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(exception!.Message).Contains("private boarding");
    }

    [Test]
    [Arguments("natural", "passed")]
    [Arguments("prepared", "passed")]
    [Arguments("unapproved-preparation", "failed")]
    [Arguments("wrong-split-mass", "failed")]
    [Arguments("wrong-split-temperature", "failed")]
    [Arguments("undersized-split", "failed")]
    [Arguments("missing-prep-capacity", "inconclusive")]
    [Arguments("no-prep-headroom", "inconclusive")]
    [Arguments("full-at-tile-refusal", "inconclusive")]
    [Arguments("nonfinite-at-tile-refusal", "inconclusive")]
    [Arguments("missing-bin-decision-capacity", "inconclusive")]
    [Arguments("missing-tile-deposit-capacity", "inconclusive")]
    [Arguments("later-capacity", "passed")]
    [Arguments("prepared-missing-receipt", "failed")]
    [Arguments("no-tile-refusal", "inconclusive")]
    [Arguments("no-bin-refusal", "inconclusive")]
    [Arguments("other-destination", "inconclusive")]
    [Arguments("foreign-craft", "inconclusive")]
    [Arguments("tile-switch-pending", "inconclusive")]
    [Arguments("source-not-native-eligible", "inconclusive")]
    [Arguments("not-product-refusal", "failed")]
    [Arguments("overridden-product-refusal", "failed")]
    [Arguments("late-refusal", "inconclusive")]
    [Arguments("wrong-bin-pile", "inconclusive")]
    [Arguments("unattributed-tile-deposit", "inconclusive")]
    public async Task ReloadedFilter_RequiresSourceBoundRefusalAndDeliveryAtBothRestoredDestinations(string trial, string expected)
    {
        bool prepared = trial is "prepared" or "unapproved-preparation" or "wrong-split-mass" or "wrong-split-temperature" or "prepared-missing-receipt" or "undersized-split";
        var plan = new SaveReloadPlan("current", 764961, new string('a',64), new string('b',64), new string('c',64), new string('d',64),
            new SavedRole(10, 5, 6, true, 0, 303), [new SavedRole(20, 7, 8, true, 265, 300)], null, 45,
            HistoryProtocol: 2, BoardForSupply: true, VerifyReloadedFilter: true, PrepareRefusalPiles: prepared && trial != "unapproved-preparation");
        var bin = new { id = 10, world = 0, cell = 111, lowK = 245, highK = 315, craftId = -1 };
        var tile = new { id = 20, world = 9, cell = 505, lowK = 283, highK = 323, craftId = 50 };
        var reloaded = JsonSerializer.SerializeToElement(new { bin, tile });
        var binSource = new { id = 10, world = 0, cell = 112, source = 3, element = "SandStone", kelvin = 275, availableKg = 200, freeKg = 1100, offeredAt = 11, pairKind = "natural",
            excluded = new { source = 4, world = 0, cell = 113, element = "SandStone", kelvin = 324, availableKg = 10 } };
        int remaining = trial == "undersized-split" ? 1 : 995;
        object tileSource = new { id = 20, world = 9, cell = 500, source = 5, element = "Glass", kelvin = 300, availableKg = remaining,
            freeKg = trial == "no-prep-headroom" ? remaining : 1100, offeredAt = 23,
            pairKind = prepared ? "prepared" : "natural",
            excluded = new { source = 6, world = 9, cell = prepared ? 500 : 501, element = "Glass", kelvin = 331, availableKg = 5 } };
        if (prepared && trial != "prepared-missing-receipt")
        {
            var rawTileSource = JsonSerializer.SerializeToNode(tileSource)!.AsObject();
            rawTileSource["preparation"] = JsonSerializer.SerializeToNode(new { status = "applied", source = 5, split = 6, cell = 500, world = 9,
                time = 22, beforeKg = remaining + 5, afterKg = remaining, splitKg = trial == "wrong-split-mass" ? 6 : 5,
                beforeK = 300, afterK = 300, splitBeforeK = 300, splitAfterK = trial == "wrong-split-temperature" ? 332 : 331,
                reservedBefore = 0, reservedAfter = 0, splitReserved = 0 });
            tileSource = rawTileSource;
        }
        var boardingFields = JsonSerializer.SerializeToNode(new { enteredAt = 22, binSource, tileSource })!;
        if (trial == "missing-prep-capacity") boardingFields["tileSource"]!.AsObject().Remove("freeKg");
        var boarding = JsonSerializer.SerializeToElement(boardingFields);
        object State(bool isTile, bool decision)
        {
            var state = JsonSerializer.SerializeToNode(new { lowK = isTile ? tile.lowK : bin.lowK, highK = isTile ? tile.highK : bin.highK,
                grounded = true, settled = !isTile || trial != "tile-switch-pending", craftId = isTile && trial == "foreign-craft" ? 51 : 50,
                freeKg = isTile && decision && trial == "full-at-tile-refusal" ? 0 : 35 })!.AsObject();
            if ((!isTile && decision && trial == "missing-bin-decision-capacity") ||
                (isTile && !decision && trial == "missing-tile-deposit-capacity")) state.Remove("freeKg");
            if (isTile && decision && trial == "nonfinite-at-tile-refusal")
                state["freeKg"] = System.Text.Json.Nodes.JsonNode.Parse("1e400");
            return state;
        }
        object Decision(bool isTile) => new { binId = isTile && trial != "other-destination" ? tile.id : bin.id,
            world = isTile ? tile.world : bin.world, cell = isTile ? tile.cell : bin.cell, source = isTile ? 6 : 4,
            kelvin = isTile ? 331 : 324, element = isTile ? "Glass" : "SandStone", time = isTile && trial == "late-refusal" ? 41 : 26,
            originalRan = true, beforeProduct = !isTile || trial != "source-not-native-eligible", afterProduct = isTile && trial == "not-product-refusal",
            allowed = isTile && trial == "overridden-product-refusal", filterState = State(isTile, true) };
        object Deposit(bool isTile) => new { binId = isTile ? tile.id : bin.id, world = isTile ? tile.world : bin.world,
            cell = isTile ? tile.cell : bin.cell, source = isTile ? 5 : trial == "wrong-bin-pile" ? 99 : 3,
            kelvin = isTile ? 300 : 275, element = isTile ? "Glass" : "SandStone", time = 29, choreStart = 25,
            phase = "bounded", assignmentPhase = "bounded", assignmentWorld = 0, workerWorldAtDeposit = isTile ? 9 : 0,
            worker = isTile && trial == "unattributed-tile-deposit" ? -1 : 7, item = 11, chore = 8, kg = 20, beforeKg = 0, afterKg = 20,
            nativeTakeStore = true, filterState = State(isTile, false) };
        object[] decisions = trial switch { "no-bin-refusal" => [Decision(true)], "no-tile-refusal" => [Decision(false)], _ => [Decision(false), Decision(true)] };
        if (trial == "later-capacity")
        {
            var initiallyFull = JsonSerializer.SerializeToNode(Decision(true))!;
            initiallyFull["filterState"]!["freeKg"] = 0;
            initiallyFull["afterProduct"] = true;
            initiallyFull["allowed"] = true;
            initiallyFull["time"] = 25;
            decisions = [initiallyFull, .. decisions];
        }
        var supply = JsonSerializer.SerializeToElement(new { startTime = 10, endTime = 40, filterDecisions = decisions,
            transfers = new[] { Deposit(false), Deposit(true) } });

        await Assert.That(SaveReloadEvidence.CheckRestoredFilter(plan, boarding, reloaded, supply).Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments("both", "passed")]
    [Arguments("different-worker", "inconclusive")]
    [Arguments("takeoff", "failed")]
    [Arguments("unmarked-source", "inconclusive")]
    [Arguments("recalled-group", "failed")]
    [Arguments("other-occupant", "inconclusive")]
    [Arguments("game-scheduled-verified", "passed")]
    [Arguments("game-scheduled-unverified", "inconclusive")]
    public async Task Boarding_RequiresOneIdentifiedWorkerInsideTheSameGroundedCraft(string trial, string expected)
    {
        var bin = new { id = 10, world = 0, lowK = 245, highK = 315 };
        var tile = new { id = 20, world = 9, craftId = 50, lowK = 283, highK = 323 };
        var restored = JsonSerializer.SerializeToElement(new { lastTime = 40, bin, tile });
        var board = JsonSerializer.SerializeToElement(new { worker = 100, insideWorld = 9, outsideWorld = 0, enteredCell = 130, tileId = 20, craftId = 50,
            enteredAt = 60, startedAt = 42, initialMembers = trial == "recalled-group" ? 1 : 0, assignedMembers = trial == "recalled-group" ? 2 : 1,
            alreadyAssigned = false, order = "request-crew", groundedThroughout = trial != "takeoff",
            tileSource = new { source = 3, world = 9, id = 20, availableKg = 200, kelvin = 299, element = "Diamond" },
            binSource = new { source = trial == "unmarked-source" ? -1 : 4, world = 0, id = 10, availableKg = 200, kelvin = 293, element = "SandStone" } });
        bool gameScheduled = trial.StartsWith("game-scheduled-", StringComparison.Ordinal);
        var evidence = JsonSerializer.SerializeToElement(new { supplyOpportunities = new[] { new { id = 20, world = 9, sameWorldDuplicants = trial == "other-occupant" ? 1 : 0 } },
            supply = new { transfers = new[] {
            new { binId = 10, worker = 101, element = "SandStone", time = 67, assignmentWorld = 0, workerWorldAtDeposit = 0 },
            new { binId = 20, worker = trial == "different-worker" || gameScheduled ? 103 : 100, element = "Diamond", time = 70,
                assignmentWorld = 0, workerWorldAtDeposit = trial == "game-scheduled-unverified" ? -1 : 9 }} } });
        await Assert.That(SaveReloadEvidence.CheckBoarding(board, restored, evidence, new("passed", "Two observed deposits"), gameScheduled ? 2 : 1).Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments("complete", "passed", "passed", "passed")]
    [Arguments("current-exact-build", "passed", "passed", "passed")]
    [Arguments("current-different-build", "failed", "inconclusive", "inconclusive")]
    [Arguments("legacy-absent-tile", "passed", "passed", "passed")]
    [Arguments("incorrect-first-load", "failed", "inconclusive", "inconclusive")]
    [Arguments("wrong-checkpoint", "passed", "failed", "inconclusive")]
    [Arguments("same-generation", "passed", "failed", "inconclusive")]
    [Arguments("wrong-colony", "passed", "failed", "inconclusive")]
    [Arguments("stale-bin", "passed", "failed", "inconclusive")]
    [Arguments("parent-world", "passed", "failed", "inconclusive")]
    [Arguments("no-tile-opportunity", "passed", "passed", "inconclusive")]
    [Arguments("out-of-range", "passed", "passed", "failed")]
    [Arguments("launch-before-entry", "passed", "passed", "failed")]
    [Arguments("cross-world-job", "passed", "passed", "passed")]
    [Arguments("wrong-deposit-world", "passed", "passed", "inconclusive")]
    [Arguments("removed-world-version", "passed", "passed", "inconclusive")]
    [Arguments("missing-checkpoint-digest", "passed", "failed", "inconclusive")]
    [Arguments("write-other-session", "passed", "failed", "inconclusive")]
    [Arguments("wrong-terminal-scene", "passed", "failed", "inconclusive")]
    [Arguments("sentinel-stopped-on-mismatch", "passed", "failed", "inconclusive")]
    [Arguments("filter-controls-current", "passed", "passed", "passed")]
    [Arguments("filter-controls-legacy", "passed", "passed", "passed")]
    [Arguments("filter-controls-missing", "passed", "passed", "passed")]
    public async Task Evaluate_SeparatesProducerDataSerializedBytesAndSupplies(string test, string first, string roundTrip, string supplies)
    {
        var (p, facts, disk) = CreatePersistenceCase(test);
        bool filterControls = test.StartsWith("filter-controls-", StringComparison.Ordinal);
        var observed = SaveReloadEvidence.Evaluate(p, facts, disk, 764961, SaveReloadEvidence.EvaluationVersion(p));
        await Assert.That((observed.FirstLoad.Status, observed.RoundTrip.Status, observed.Deliveries.Status)).IsEqualTo((first, roundTrip, supplies));
        if (test == "current-different-build")
        {
            string? mismatch = p.ProducerBuildMismatch(764961);
            await Assert.That(mismatch).Contains("764025");
            await Assert.That(mismatch).Contains("764961");
            await Assert.That(observed.FirstLoad.Reason).IsEqualTo(mismatch);
            foreach (int historicalVersion in new[] { 1, 2 })
                await Assert.That(SaveReloadEvidence.Evaluate(p, facts, disk, 764961, historicalVersion).Combined.Status).IsEqualTo("passed");
        }
        else
            await Assert.That(p.ProducerBuildMismatch(764961)).IsNull();
        if (filterControls)
        {
            string expected = test == "filter-controls-missing" ? "inconclusive" : "passed";
            await Assert.That(observed.ReloadedFilter!.Status).IsEqualTo(expected);
            await Assert.That(observed.Combined.Status).IsEqualTo(expected);
            await Assert.That(() => SaveReloadEvidence.Evaluate(p, facts, disk, 764961, 3)).Throws<InvalidDataException>();
        }
    }

    internal static (SaveReloadPlan Plan, JsonElement Facts, JsonElement Checkpoint) CreatePersistenceCase(
        string test, string? sourceHash = null, string? sentinelHash = null)
    {
        string sha = sourceHash ?? new string('a',64), colony = new('b',64), other = new('c',64),
            otherSha = sentinelHash ?? new string('d',64), outputSha = new('e',64);
        var b = new SavedRole(10, 5, 6, true, 0, 303);
        var t = test is "legacy-absent-tile" or "filter-controls-legacy" ? new SavedRole(20, 7, 8, false, null, null) : new SavedRole(20, 7, 8, true, 265, 300);
        var p = new SaveReloadPlan("legacy", 679336, sha, colony, other, otherSha, b, [t], null, 30);
        bool filterControls = test.StartsWith("filter-controls-", StringComparison.Ordinal);
        if (test.StartsWith("current-", StringComparison.Ordinal))
            p = p with { Kind = "current", SourceBuild = test == "current-exact-build" ? 764961 : 764025 };
        if (test == "launch-before-entry") p = p with { HistoryProtocol = 2, BoardForSupply = true };
        if (filterControls) p = p with { HistoryProtocol = 2, BoardForSupply = true, VerifyReloadedFilter = true };
        if (test == "filter-controls-current") p = p with { Kind = "current", SourceBuild = 764961 };
        object Target(SavedRole role, bool tile, int lo, int hi, bool reload = false) => new { id = role.Id, prefab = tile ? "StorageTile" : "StorageLocker",
            x = role.X, y = role.Y, world = tile ? 3 : 0, cell = tile ? 505 : 111, component = true,
            moduleInterior = tile && !(reload && test == "parent-world"), craftId = tile ? 75 : -1,
            lowK = reload && !tile && test == "stale-bin" ? 0 : lo, highK = hi };
        var before = new { bin = Target(b,false, 0, test == "incorrect-first-load" ? 20 : 303), tile = Target(t,true,t.LowK ?? 0,t.HighK ?? 0),
            colony, loadedHash = sha, generation = 1, frame = 10, nativeGame = 101 };
        var written = new { bin = Target(b,false,245,315), tile = Target(t,true,283,323), colony, loadedHash = sha,
            generation = test == "write-other-session" ? 9 : 1, nativeGame = 101 };
        var sentinel = new { colony = test is "wrong-colony" or "sentinel-stopped-on-mismatch" ? colony : other, loadedHash = otherSha, generation = 2, nativeGame = 102,
            frame = 50, markedBinPresent = false, firstTime = 13, lastTime = 15, fromMenu = true };
        var reloaded = new { bin = Target(b,false,245,315,true), tile = Target(t,true,283,323,true), colony, loadedHash = outputSha, activeWorld = 0,
            generation = test == "same-generation" ? 2 : 3, frame = 80, nativeGame = 103, firstTime = 19, lastTime = 21, fromMenu = true };
        object State(bool tile) => new { settled = true, grounded = true, craftId = 75, lowK = tile ? 283 : 245, highK = tile ? 323 : 315, freeKg = 1000 };
        object Deposit(bool tile) => new { binId = tile ? 20 : 10, world = tile ? 3 : 0, cell = tile ? 505 : 111, element = "Ceramic",
            source = tile ? 5 : 3, filterState = State(tile),
            persistedLowK = tile ? 283 : 245, effectiveHighK = tile ? 323 : 315, phase = "bounded", assignmentPhase = "bounded",
            nativeTakeStore = true, worker = 14, chore = 85, item = 50, kg = 20, beforeKg = 100, afterKg = 120, kelvin = test == "out-of-range" ? 339 : 300,
            assignmentWorld = 0, workerWorldAtDeposit = tile && test is not ("wrong-deposit-world" or "removed-world-version") ? 3 : 0,
            choreStart = 25, time = 30 };
        object Source(bool tile) => new { id = tile ? 20 : 10, source = tile ? 5 : 3, world = tile ? 3 : 0,
            cell = 130, availableKg = 200, freeKg = 1000, kelvin = 300, element = "Ceramic", offeredAt = 24, pairKind = "natural",
            excluded = new { source = tile ? 6 : 4, world = tile ? 3 : 0, cell = 131, availableKg = 5, kelvin = 335, element = "Ceramic" } };
        object Decision(bool tile) => new { source = tile ? 6 : 4, binId = tile ? 20 : 10, world = tile ? 3 : 0,
            cell = tile ? 505 : 111, kelvin = 335, time = 28, element = "Ceramic", filterState = State(tile),
            originalRan = true, beforeProduct = true, afterProduct = false, allowed = false };
        object? boarding = filterControls ? new { worker = 14, insideWorld = 3, outsideWorld = 0, enteredCell = 130,
            tileId = 20, craftId = 75, enteredAt = 23, startedAt = 22, initialMembers = 0, assignedMembers = 1, alreadyAssigned = false,
            order = "move-one", groundedThroughout = true, binSource = Source(false), tileSource = Source(true) }
            : test == "launch-before-entry" ? new { groundedThroughout = false } : null;
        var facts = JsonSerializer.SerializeToElement(new { before, written, sentinel, reloaded, lastStage = test == "wrong-terminal-scene" ? "sentinel" : "checkpoint", terminalWorld = 0,
            checkpointSha256 = test == "missing-checkpoint-digest" ? null : outputSha, historyPrivate = true,
            boarding, workerWorldEvidenceVersion = filterControls || test is "cross-world-job" or "wrong-deposit-world" ? 1 : 0,
            supply = new { startTime = 23, endTime = 35, lost = false, transfers = test == "no-tile-opportunity" ? new[] { Deposit(false) } : [Deposit(false), Deposit(true)],
                filterDecisions = test == "filter-controls-missing" ? new[] { Decision(false) } : [Decision(false), Decision(true)] } });
        var disk = JsonSerializer.SerializeToElement(new { build = 764961, sha256 = test == "wrong-checkpoint" ? sha : outputSha, colonyIdentitySha256 = colony,
            targets = new[] { new { savedId = 10, x = 5, y = 6, prefab = "StorageLocker", hasStoredLimit = true, lowK = 245, highK = 315 },
                new { savedId = 20, x = 7, y = 8, prefab = "StorageTile", hasStoredLimit = true, lowK = 283, highK = 323 } } });
        if (test == "sentinel-stopped-on-mismatch") facts = JsonSerializer.SerializeToElement(new { before, written, sentinel, checkpointSha256 = outputSha });
        return (p, facts, disk);
    }
}
