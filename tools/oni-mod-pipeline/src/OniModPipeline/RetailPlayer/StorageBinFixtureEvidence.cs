using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Evaluate native inventories independently of the mod's delivery predicate.</summary>
internal static class StorageBinFixtureEvidence
{
    internal const string Scenario = "storage-bin-fixture";

    internal static SmokeVerdict Evaluate(JsonElement facts, int world)
    {
        if (world < 0 || facts.GetProperty("world").GetInt32() != world)
            return new("failed", "Fixture inventory and simulation samples refer to different worlds.");
        var missing = new List<string>();
        if (facts.GetProperty("liveDuplicants").GetInt32() < 1) missing.Add("a living Duplicant in the bin's world");
        if (facts.GetProperty("eligibleBins").GetInt32() != 1)
            missing.Add("one identifiable Storage Bin accepting ceramic with free capacity and temperature controls");
        else
        {
            var bin = facts.GetProperty("eligibleBin");
            if (bin.GetProperty("world").GetInt32() != world || !bin.GetProperty("acceptsCeramic").GetBoolean() ||
                !bin.GetProperty("hasLimit").GetBoolean() || bin.GetProperty("freeKg").GetDouble() <= 0)
                return new("failed", "The selected Storage Bin contradicts the eligibility inventory.");
        }
        if (facts.GetProperty("looseCeramicStacks").GetInt32() < 2) missing.Add("two loose ceramic stacks");
        else
        {
            var cold = facts.GetProperty("coldest"); var hot = facts.GetProperty("hottest");
            double coldK = cold.GetProperty("kelvin").GetDouble(), hotK = hot.GetProperty("kelvin").GetDouble();
            if (cold.GetProperty("kg").GetDouble() <= 0 || hot.GetProperty("kg").GetDouble() <= 0 ||
                cold.GetProperty("id").GetInt32() == hot.GetProperty("id").GetInt32() ||
                !double.IsFinite(coldK) || !double.IsFinite(hotK) || Math.Truncate(hotK) <= Math.Truncate(coldK))
                missing.Add("distinct source stacks separable at a whole-Kelvin boundary");
        }
        return missing.Count == 0 ? new("passed", "Observed the Storage Bin fixture roles and temperature controls.")
            : new("unavailable", "Fixture needs " + string.Join(", ", missing) + ".");
    }
}
