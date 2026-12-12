using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class MoonoPickupEvidenceTests
{
    [Test]
    [Arguments("delivery", "passed")]
    [Arguments("reload", "passed")]
    [Arguments("cost-tie", "inconclusive")]
    [Arguments("reserved-nearer-pile", "inconclusive")]
    [Arguments("different-priority", "inconclusive")]
    [Arguments("different-tags", "inconclusive")]
    [Arguments("late-refusal", "inconclusive")]
    [Arguments("later-in-same-tick", "inconclusive")]
    [Arguments("idle", "inconclusive")]
    [Arguments("missing-choice", "inconclusive")]
    [Arguments("wrong-worker", "inconclusive")]
    [Arguments("wrong-source", "invalid")]
    [Arguments("missing-refusal", "inconclusive")]
    [Arguments("changed-saved-bound", "invalid")]
    [Arguments("filter-restaged", "invalid")]
    [Arguments("lost-transfer", "inconclusive")]
    [Arguments("hot-delivered", "failed")]
    [Arguments("cleanup-failed", "failed")]
    public async Task VerdictRequiresNearerHotRejectionAndAnAttributedDeposit(string trial, string expected)
    {
        bool reload = trial != "delivery";
        var (basis, bounded, _) = StorageBinDeliveryTests.CreateDeliveryCase(
            trial == "missing-refusal" ? "no-refusal" : trial == "lost-transfer" ? "no-mass" : trial);
        var plan = basis with { Cell = 137495, EnableCeramic = !reload || trial == "filter-restaged" };
        var observations = JsonNode.Parse(bounded.GetRawText())!.AsObject();
        observations["cell"] = plan.Cell;
        foreach (var row in observations["transfers"]!.AsArray().Concat(observations["decisions"]!.AsArray()))
            row!["cell"] = plan.Cell;
        foreach (var transfer in observations["transfers"]!.AsArray()) transfer!["assignmentPhase"] = "bounded";
        if (trial != "late-refusal" && observations["decisions"]!.AsArray().Count > 0) observations["decisions"]![0]!["time"] = 101;
        if (trial is "idle" or "cleanup-failed") observations["transfers"] = new JsonArray();
        observations["cleanupFailed"] = trial == "cleanup-failed";
        observations["choices"] = JsonSerializer.SerializeToNode(new[]
        {
            new { worker = trial == "wrong-worker" ? 9 : 77, chore = 810, time = 101,
                hotId = plan.HotId, coldId = plan.ColdId, selected = trial == "wrong-source" ? plan.HotId : plan.ColdId,
                hotUnreservedKg = trial == "reserved-nearer-pile" ? 0 : 1000,
                hotRefusedAtAssignment = trial != "later-in-same-tick",
                hotPriority = 5, coldPriority = trial == "different-priority" ? 6 : 5,
                hotTagBitsHash = -109, coldTagBitsHash = trial == "different-tags" ? 109 : -109,
                hotCost = trial == "cost-tie" ? 130 : 110, coldCost = 130, hotK = 335, coldK = 270, hotKg = 1000, coldKg = 1000 }
        });
        if (trial is "idle" or "missing-choice") observations["choices"] = new JsonArray();
        var frame = JsonSerializer.SerializeToElement(new
        {
            plan,
            observations,
            inventory = new
            {
                world = 0,
                time = 99,
                binExamples = new[] { new { id = plan.BinId, cell = plan.Cell, world = 0, definition = "StorageLocker",
                    hasLimit = true, freeKg = 1000, lowK = reload ? 250 : 0, highK = trial == "changed-saved-bound" ? 300 : reload ? 295 : 0,
                    acceptsCeramic = reload } },
                hottest = new { id = plan.HotId, cell = plan.HotCell, kg = 1000, kelvin = 335 },
                coldest = new { id = plan.ColdId, cell = plan.ColdCell, kg = 1000, kelvin = 270 }
            }
        }, RetailPlayerJson.Options);

        SmokeVerdict Verify() => MoonoPickupEvidence.VerifyDelivery(frame, reload ? plan.BinId : null);
        if (expected == "invalid") await Assert.That(() => { Verify(); }).ThrowsExactly<InvalidDataException>();
        else await Assert.That(Verify().Status).IsEqualTo(expected);
    }

    [Test]
    [Arguments(1700, 1850, true, "passed")]
    [Arguments(1801, 1850, true, "inconclusive")]
    [Arguments(1700, 1799, true, "inconclusive")]
    [Arguments(1700, 1850, false, "inconclusive")]
    public async Task WarningMustRemainVisibleAcrossCapture(int first, int last, bool captured, string expected)
    {
        var frame = JsonSerializer.SerializeToElement(new { warningFirstFrame = first, warningLastFrame = last });
        await Assert.That(MoonoPickupEvidence.VerifyCapture(frame, captured).Status).IsEqualTo(expected);
    }

    [Test]
    public async Task PrivateCopyOfProtectedSaveCanBeDeletedWithoutChangingOriginal()
    {
        using var directory = new TemporaryDirectory();
        string source = directory.GetPath("protected.sav"), copy = directory.GetPath("colony.sav");
        File.WriteAllText(source, "original colony");
        File.SetAttributes(source, File.GetAttributes(source) | FileAttributes.ReadOnly);

        MoonoPickupWorkspace.Copy(source, copy);

        await Assert.That(File.ReadAllText(copy)).IsEqualTo("original colony");
        await Assert.That(new FileInfo(copy).IsReadOnly).IsFalse();
        File.Delete(copy);
        await Assert.That(File.Exists(copy)).IsFalse();
        await Assert.That(new FileInfo(source).IsReadOnly).IsTrue();
        await Assert.That(File.ReadAllText(source)).IsEqualTo("original colony");
    }
}
