using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class MoonoPickupEvidenceTests
{
    [Test]
    [Arguments("delivery")]
    [Arguments("reload")]
    [Arguments("cost-tie")]
    [Arguments("wrong-worker")]
    [Arguments("wrong-source")]
    [Arguments("missing-refusal")]
    [Arguments("changed-saved-bound")]
    [Arguments("filter-restaged")]
    [Arguments("lost-transfer")]
    public async Task VerdictRequiresNearerHotRejectionAndAnAttributedDeposit(string trial)
    {
        bool reload = trial != "delivery";
        var (basis, bounded, _) = StorageBinDeliveryTests.CreateDeliveryCase(
            trial == "missing-refusal" ? "no-refusal" : trial == "lost-transfer" ? "no-mass" : "complete");
        var plan = basis with { Cell = 137495, EnableCeramic = !reload || trial == "filter-restaged" };
        var observations = JsonNode.Parse(bounded.GetRawText())!.AsObject();
        observations["cell"] = plan.Cell;
        foreach (var row in observations["transfers"]!.AsArray().Concat(observations["decisions"]!.AsArray()))
            row!["cell"] = plan.Cell;
        observations["transfers"]![0]!["assignmentPhase"] = "bounded";
        observations["choices"] = JsonSerializer.SerializeToNode(new[]
        {
            new { worker = trial == "wrong-worker" ? 9 : 77, chore = 810, time = 101,
                hotId = plan.HotId, coldId = plan.ColdId, selected = trial == "wrong-source" ? plan.HotId : plan.ColdId,
                hotCost = trial == "cost-tie" ? 130 : 110, coldCost = 130, hotK = 335, coldK = 270, hotKg = 1000, coldKg = 1000 }
        });
        var frame = JsonSerializer.SerializeToElement(new
        {
            plan, observations,
            inventory = new
            {
                world = 0, time = 99,
                binExamples = new[] { new { id = plan.BinId, cell = plan.Cell, world = 0, definition = "StorageLocker",
                    hasLimit = true, freeKg = 1000, lowK = reload ? 250 : 0, highK = trial == "changed-saved-bound" ? 300 : reload ? 295 : 0,
                    acceptsCeramic = reload } },
                hottest = new { id = plan.HotId, cell = plan.HotCell, kg = 1000, kelvin = 335 },
                coldest = new { id = plan.ColdId, cell = plan.ColdCell, kg = 1000, kelvin = 270 }
            }
        }, StorageBinDelivery.Wire);

        void Verify() => MoonoPickupEvidence.VerifyDelivery(frame, reload ? plan.BinId : null);
        if (trial is "delivery" or "reload") Verify();
        else await Assert.That(Verify).ThrowsExactly<InvalidDataException>();
    }
}
