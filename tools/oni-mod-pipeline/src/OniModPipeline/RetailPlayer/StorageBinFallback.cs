using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Independent copy semantics and causal ordered sweep checks for the two-bin fixture.</summary>
internal static class StorageBinFallback
{
    internal const string Scenario = "storage-bin-fallback-copy";

    internal static bool ValidBoundedCopy(StorageBinPlan p, JsonElement c) =>
        SmokeEvidence.Text(c, "definition") == "StorageLocker" && c.GetProperty("sourceId").GetInt32() == p.BinId &&
        c.GetProperty("sourceCell").GetInt32() == p.Cell && c.GetProperty("world").GetInt32() == p.World &&
        c.GetProperty("receiverId").GetInt32() >= 0 && c.GetProperty("receiverId").GetInt32() != p.BinId &&
        c.GetProperty("receiverCell").GetInt32() >= 0 && c.GetProperty("receiverCell").GetInt32() != p.Cell &&
        c.GetProperty("boundedCopy").GetBoolean() && c.GetProperty("ordinaryFiltersVerified").GetBoolean() &&
        OnlyCeramic(c.GetProperty("boundedFilters")) &&
        c.GetProperty("receiverBeforeHigh").GetInt32() == 0 &&
        c.GetProperty("sourceCopyLow").GetInt32() == p.LowK && c.GetProperty("sourceCopyHigh").GetInt32() == p.HighK &&
        c.GetProperty("copiedLow").GetInt32() == p.LowK && c.GetProperty("copiedHigh").GetInt32() == p.HighK &&
        c.GetProperty("independentLow").GetInt32() == p.LowK && c.GetProperty("independentHigh").GetInt32() == p.HighK &&
        c.GetProperty("sourceAfterLow").GetInt32() < c.GetProperty("sourceAfterHigh").GetInt32() &&
        (c.GetProperty("sourceAfterLow").GetInt32() != p.LowK || c.GetProperty("sourceAfterHigh").GetInt32() != p.HighK);

    internal static SmokeVerdict EvaluateCopyAndSweep(StorageBinPlan p, JsonElement copy, JsonElement bounded)
    {
        if (!ValidBoundedCopy(p, copy) || !OnlyCeramic(copy.GetProperty("disabledFilters")) || !copy.GetProperty("disabledCopy").GetBoolean() ||
            copy.GetProperty("clearedLow").GetInt32() != p.LowK || copy.GetProperty("clearedHigh").GetInt32() != 0 ||
            copy.GetProperty("independentClearedHigh").GetInt32() != 0 || copy.GetProperty("clearSourceHigh").GetInt32() != 0 ||
            copy.GetProperty("clearSourceLow").GetInt32() != p.LowK || copy.GetProperty("independentClearedLow").GetInt32() != p.LowK ||
            copy.GetProperty("sourceAfterClearLow").GetInt32() != copy.GetProperty("sourceAfterLow").GetInt32() ||
            copy.GetProperty("sourceAfterClearHigh").GetInt32() != copy.GetProperty("sourceAfterHigh").GetInt32())
            return new("failed", "Native Copy Settings did not preserve distinct receiver identity and the bounded and disabled ranges.");
        int receiver = copy.GetProperty("receiverId").GetInt32(), sourceLow = copy.GetProperty("sourceAfterLow").GetInt32();
        int sourceHigh = copy.GetProperty("sourceAfterHigh").GetInt32();
        double start = bounded.GetProperty("startTime").GetDouble(), end = Math.Min(start + p.PhaseSeconds, bounded.GetProperty("endTime").GetDouble());
        foreach (var sweep in bounded.GetProperty("sweeps").EnumerateArray())
        {
            double k = sweep.GetProperty("kelvin").GetDouble(), chosen = sweep.GetProperty("time").GetDouble();
            int worker = sweep.GetProperty("worker").GetInt32(), chore = sweep.GetProperty("chore").GetInt32();
            if (!double.IsFinite(chosen) || chosen < start || chosen > end || !StorageBinDelivery.Allows(p, k) ||
                (sourceLow <= Math.Truncate(k) && Math.Truncate(k) < sourceHigh) ||
                !sweep.GetProperty("sameRange").GetBoolean() || !sweep.GetProperty("contextAdded").GetBoolean() ||
                !sweep.GetProperty("selectedAndAssigned").GetBoolean() || sweep.GetProperty("generation").GetInt32() <= 0 ||
                sweep.GetProperty("pickedItem").GetInt32() < 0 ||
                sweep.GetProperty("source").GetInt32() != p.ColdId || sweep.GetProperty("fromBin").GetInt32() != p.BinId ||
                sweep.GetProperty("toBin").GetInt32() != receiver || sweep.GetProperty("fromOrder").GetInt32() < 0 ||
                sweep.GetProperty("toOrder").GetInt32() <= sweep.GetProperty("fromOrder").GetInt32() || worker < 0 || chore < 0) continue;
            foreach (var deposit in bounded.GetProperty("transfers").EnumerateArray())
            {
                double time = deposit.GetProperty("time").GetDouble(), begun = deposit.GetProperty("choreStart").GetDouble();
                if (deposit.GetProperty("source").GetInt32() == p.ColdId && deposit.GetProperty("nativeTakeStore").GetBoolean() &&
                    deposit.GetProperty("worker").GetInt32() == worker && deposit.GetProperty("chore").GetInt32() == chore &&
                    deposit.GetProperty("selectedLineage").GetBoolean() &&
                    deposit.GetProperty("generation").GetInt32() == sweep.GetProperty("generation").GetInt32() &&
                    deposit.GetProperty("pickedItem").GetInt32() == sweep.GetProperty("pickedItem").GetInt32() &&
                    deposit.GetProperty("binId").GetInt32() == receiver && chosen <= begun && begun <= time && time <= end &&
                    deposit.GetProperty("afterKg").GetDouble() > deposit.GetProperty("beforeKg").GetDouble())
                    return new("passed", "The native sweep rejected the first bin and supplied the copied receiver. Clearing via Copy Settings restored hot delivery there.");
            }
        }
        return new("inconclusive", "The native sweep did not establish a rejected-first, accepted-second path tied to the completed Duplicant errand.");
    }

    private static bool OnlyCeramic(JsonElement filters)
    {
        static HashSet<string> Read(JsonElement items) => items.EnumerateArray().Select(item =>
            item.GetString() ?? throw new InvalidDataException("Invalid ordinary material tag.")).ToHashSet(StringComparer.Ordinal);
        var expected = Read(filters.GetProperty("receiverBefore"));
        expected.Add("Ceramic");
        return expected.SetEquals(Read(filters.GetProperty("sourceBefore"))) &&
            expected.SetEquals(Read(filters.GetProperty("sourceAfter"))) && expected.SetEquals(Read(filters.GetProperty("receiverAfter")));
    }
}
