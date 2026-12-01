using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SaveReloadEvidenceTests
{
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
    public async Task Evaluate_SeparatesProducerDataSerializedBytesAndSupplies(string test, string first, string roundTrip, string supplies)
    {
        string sha = new('a',64), colony = new('b',64), other = new('c',64), otherSha = new('d',64), outputSha = new('e',64);
        var b = new SavedRole(10, 5, 6, true, 0, 303);
        var t = test == "legacy-absent-tile" ? new SavedRole(20, 7, 8, false, null, null) : new SavedRole(20, 7, 8, true, 265, 300);
        var p = new SaveReloadPlan("legacy", 679336, sha, colony, other, otherSha, b, [t], null, 30);
        if (test.StartsWith("current-", StringComparison.Ordinal))
            p = p with { Kind = "current", SourceBuild = test == "current-exact-build" ? 764961 : 764025 };
        if (test == "launch-before-entry") p = p with { HistoryProtocol = 2, BoardForSupply = true };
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
        object Deposit(bool tile) => new { binId = tile ? 20 : 10, world = tile ? 3 : 0, cell = tile ? 505 : 111, element = "Ceramic",
            persistedLowK = tile ? 283 : 245, effectiveHighK = tile ? 323 : 315, phase = "bounded", assignmentPhase = "bounded",
            nativeTakeStore = true, worker = 14, chore = 85, item = 50, kg = 20, beforeKg = 100, afterKg = 120, kelvin = test == "out-of-range" ? 339 : 300,
            assignmentWorld = 0, workerWorldAtDeposit = tile && test is not ("wrong-deposit-world" or "removed-world-version") ? 3 : 0,
            choreStart = 25, time = 30 };
        var facts = JsonSerializer.SerializeToElement(new { before, written, sentinel, reloaded, lastStage = test == "wrong-terminal-scene" ? "sentinel" : "checkpoint", terminalWorld = 0,
            checkpointSha256 = test == "missing-checkpoint-digest" ? null : outputSha, historyPrivate = true,
            boarding = test == "launch-before-entry" ? new { groundedThroughout = false } : null,
            workerWorldEvidenceVersion = test is "cross-world-job" or "wrong-deposit-world" ? 1 : 0,
            supply = new { startTime = 23, endTime = 35, lost = false, transfers = test == "no-tile-opportunity" ? new[] { Deposit(false) } : [Deposit(false), Deposit(true)] } });
        var disk = JsonSerializer.SerializeToElement(new { build = 764961, sha256 = test == "wrong-checkpoint" ? sha : outputSha, colonyIdentitySha256 = colony,
            targets = new[] { new { savedId = 10, x = 5, y = 6, prefab = "StorageLocker", hasStoredLimit = true, lowK = 245, highK = 315 },
                new { savedId = 20, x = 7, y = 8, prefab = "StorageTile", hasStoredLimit = true, lowK = 283, highK = 323 } } });
        if (test == "sentinel-stopped-on-mismatch") facts = JsonSerializer.SerializeToElement(new { before, written, sentinel, checkpointSha256 = outputSha });
        var observed = SaveReloadEvidence.Evaluate(p, facts, disk, 764961, SaveReloadEvidence.CurrentEvaluationVersion);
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
    }
}
