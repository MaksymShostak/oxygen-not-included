using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Independent copy semantics and causal ordered sweep checks for the two-bin fixture.</summary>
internal static class StorageBinFallback
{
    internal const string Scenario = "storage-bin-fallback-copy";
    internal const int CurrentEvidenceVersion = 1;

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
        var copied = p with { BinId = receiver, Cell = copy.GetProperty("receiverCell").GetInt32() };
        var original = p with { LowK = sourceLow, HighK = sourceHigh };
        var first = p.UsesIntermediate ? copied : original;
        var target = p.UsesIntermediate ? original : copied;
        int pile = p.UsesIntermediate ? p.FallbackSourceId : p.ColdId;
        if (CheckOriginalDeposits(p, copy, bounded) is { } adverse) return adverse;
        var deposits = bounded.GetProperty(p.UsesIntermediate ? "fallbackTransfers" : "transfers");
        foreach (var sweep in bounded.GetProperty("sweeps").EnumerateArray())
        {
            double k = sweep.GetProperty("kelvin").GetDouble(), chosen = sweep.GetProperty("time").GetDouble();
            int worker = sweep.GetProperty("worker").GetInt32(), chore = sweep.GetProperty("chore").GetInt32();
            if (!double.IsFinite(chosen) || chosen < start || chosen > end || StorageBinDelivery.Allows(first, k) || !StorageBinDelivery.Allows(target, k) ||
                !sweep.GetProperty("sameRange").GetBoolean() || !sweep.GetProperty("contextAdded").GetBoolean() ||
                !sweep.GetProperty("selectedAndAssigned").GetBoolean() || sweep.GetProperty("generation").GetInt32() <= 0 ||
                !sweep.TryGetProperty("poolMatches", out var matches) || matches.GetInt32() != 1 ||
                !sweep.TryGetProperty("nativePrepare", out var prepare) || !prepare.GetBoolean() ||
                !sweep.TryGetProperty("wrapperId", out var wrapper) || wrapper.GetInt32() < 0 || sweep.GetProperty("pickedItem").GetInt32() < 0 ||
                sweep.GetProperty("source").GetInt32() != pile || sweep.GetProperty("fromBin").GetInt32() != first.BinId ||
                sweep.GetProperty("toBin").GetInt32() != target.BinId || sweep.GetProperty("fromOrder").GetInt32() < 0 ||
                sweep.GetProperty("toOrder").GetInt32() <= sweep.GetProperty("fromOrder").GetInt32() || worker < 0 || chore < 0) continue;
            foreach (var deposit in deposits.EnumerateArray())
            {
                double time = deposit.GetProperty("time").GetDouble(), begun = deposit.GetProperty("choreStart").GetDouble();
                if (deposit.GetProperty("source").GetInt32() == pile &&
                    deposit.GetProperty("worker").GetInt32() == worker && deposit.GetProperty("chore").GetInt32() == chore &&
                    deposit.GetProperty("selectedLineage").GetBoolean() &&
                    deposit.GetProperty("generation").GetInt32() == sweep.GetProperty("generation").GetInt32() &&
                    deposit.GetProperty("pickedItem").GetInt32() == sweep.GetProperty("pickedItem").GetInt32() &&
                    chosen <= begun && begun <= time && time <= end)
                    return new("passed", "A Duplicant supplied the compatible bin after the native sweep rejected the first destination. Copy Settings also restored hot delivery at the cleared receiver.");
            }
        }
        return new("inconclusive", "The native sweep did not establish a rejected-first, accepted-second path tied to the completed Duplicant errand.");
    }

    // A measured forbidden transfer is decisive even if the other bin never supplies its positive control.
    internal static SmokeVerdict? CheckOriginalDeposits(StorageBinPlan p, JsonElement copy, JsonElement bounded)
    {
        bool newCoverage = p.FallbackEvidenceVersion == CurrentEvidenceVersion;
        if (!newCoverage && !p.UsesIntermediate) return null;
        if (newCoverage && (!bounded.TryGetProperty("fallbackEvidenceVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int observedVersion) || observedVersion != p.FallbackEvidenceVersion ||
            !bounded.TryGetProperty("fallbackTransfers", out var reported) || reported.ValueKind != JsonValueKind.Array))
            return new("inconclusive", "The bounded trial did not confirm deposit observation on both bins.");

        var target = p with { LowK = copy.GetProperty("sourceAfterLow").GetInt32(), HighK = copy.GetProperty("sourceAfterHigh").GetInt32() };
        double start = bounded.GetProperty("startTime").GetDouble(), reportedEnd = bounded.GetProperty("endTime").GetDouble();
        double deadline = start + p.PhaseSeconds, end = Math.Min(deadline, reportedEnd);
        bool missingTransfer = false;
        foreach (var deposit in bounded.GetProperty("fallbackTransfers").EnumerateArray())
        {
            double completed = deposit.GetProperty("time").GetDouble();
            if (newCoverage && double.IsFinite(completed) && completed > deadline && completed <= reportedEnd) continue;
            if (!StorageBinDelivery.IsPhysicalDeposit(target, deposit, "bounded", start, end, start) ||
                SmokeEvidence.Text(deposit, "assignmentPhase") != "bounded") missingTransfer = true;
            else if (!StorageBinDelivery.Allows(target, deposit.GetProperty("kelvin").GetDouble()))
                return new("failed", "A Duplicant supplied ceramic outside the fallback bin's active range.");
        }
        return missingTransfer ? new("inconclusive", "A fallback-bin transfer could not be reconciled to its bin, errand, time or measured mass.") : null;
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
