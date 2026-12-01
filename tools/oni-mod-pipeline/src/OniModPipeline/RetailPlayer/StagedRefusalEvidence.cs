using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check the native split, positioning and settlement of two private post-reload control parcels.</summary>
internal static class StagedRefusalEvidence
{
    internal static int Integer(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : -1;

    internal static double Number(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) && double.IsFinite(n)
            ? n : double.NaN;

    internal static bool Is(JsonElement row, string name, bool expected) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);

    internal static bool ValidPreparation(StorageBinPlan role, bool tile, JsonElement chosen, JsonElement excluded, JsonElement receipt,
        double earliest, double offeredAt, HashSet<int> claimedSources, int protocol)
    {
        int donor = Integer(receipt, "source"), donorCell = Integer(receipt, "cell"), width = Integer(receipt, "gridWidth");
        double before = Number(receipt, "beforeKg"), after = Number(receipt, "afterKg"), beforeK = Number(receipt, "beforeK");
        double time = Number(receipt, "time"), settled = Number(receipt, "settledAt");
        string? element = SmokeEvidence.Text(chosen, "element");
        if (width <= 0 || donor < 0 || donorCell < 0 || role.ColdCell == role.HotCell || donorCell == role.ColdCell || donorCell == role.HotCell ||
            role.ColdCell == role.Cell || role.HotCell == role.Cell || Integer(receipt, "world") != role.World ||
            Integer(receipt, "donorAfterCell") != donorCell || Integer(receipt, "donorWorld") != role.World ||
            Integer(receipt, "donorAfterWorld") != role.World || !Is(receipt, "donorLoose", true) || SmokeEvidence.Text(receipt, "status") != "applied" ||
            Integer(chosen, "lowK") != role.LowK || Integer(chosen, "highK") != role.HighK ||
            SmokeEvidence.Text(receipt, "donorElement") != element || tile && element != "Glass" ||
            !tile && !Is(chosen, "sweepOnly", false) ||
            !(time >= earliest && settled > time && settled - time < 5 && offeredAt >= settled) ||
            !(before > 10 && after > 0 && Math.Abs(before - after - 10) <= 0.01) ||
            !(beforeK >= 0 && beforeK == Number(receipt, "donorAfterSplitK") && Number(receipt, "afterK") >= 0) ||
            Number(receipt, "reservedBefore") != 0 || Number(receipt, "reservedAfter") != 0 ||
            Integer(receipt, "localWorker") < 0 || !(Number(receipt, "competingEligibleKg") >= 0) ||
            !(Number(receipt, "donorUnreservedKg") >= 0 && Number(receipt, "donorUnreservedKg") <= after) ||
            !(Is(receipt, "donorRegistered", false) || Is(receipt, "donorRegistered", true) && Number(receipt, "donorUnreservedKg") == after &&
                StorageBinDelivery.Allows(role, beforeK) && StorageBinDelivery.Allows(role, Number(receipt, "afterK"))))
            return false;

        bool guarded = protocol >= SaveReloadEvidence.GuardedStageProtocol;
        int reachX = guarded ? (tile ? 12 : 18) : 4;
        int reachY = guarded ? (tile ? 10 : 8) : 3;
        bool NearTarget(int cell) => Math.Abs(cell % width - role.Cell % width) <= reachX && Math.Abs(cell / width - role.Cell / width) <= reachY;
        int dx = role.HotCell % width - role.ColdCell % width, dy = role.HotCell / width - role.ColdCell / width;
        if (!NearTarget(role.ColdCell) || !NearTarget(role.HotCell) || dx is < -3 or > 5 || dy is < -3 or > 5 ||
            guarded && Math.Max(Math.Abs(dx), Math.Abs(dy)) < 2)
            return false;
        int midpoint = role.LowK + (role.HighK - role.LowK) / 2, margin = 8;
        if (guarded)
        {
            double lowTransition = Number(receipt, "elementLowTransitionK"), highTransition = Number(receipt, "elementHighTransitionK");
            margin = Integer(receipt, "exclusionMarginK");
            int cap = !tile && protocol >= SaveReloadEvidence.CurrentStageProtocol ? 120 : 48;
            if (!Is(receipt, "guardsHeldAtOffer", true) || !(midpoint > lowTransition + 1 && highTransition > lowTransition) || margin < 24 ||
                margin != Math.Min(cap, Math.Floor(highTransition) - 6 - role.HighK)) return false;
        }

        bool Parcel(string prefix, int id, int cell, double temperature, JsonElement observed) =>
            Integer(receipt, prefix) == id && Integer(receipt, prefix + "Cell") == cell && Integer(receipt, prefix + "NativeCell") == cell &&
            Number(receipt, prefix + "Kg") == 5 && Number(observed, "availableKg") == 5 && Number(receipt, prefix + "Reserved") == 0 &&
            Number(receipt, prefix + "BeforeK") == beforeK && Number(receipt, prefix + "AppliedK") == temperature &&
            Number(receipt, prefix + "AfterK") == Number(observed, "kelvin") &&
            (prefix == "included" ? StorageBinDelivery.Allows(role, Number(observed, "kelvin")) : Number(observed, "kelvin") >= role.HighK) &&
            Is(receipt, prefix + "Marked", false) &&
            Is(receipt, prefix + "Supported", true) && Is(receipt, prefix + "Reachable", true) &&
            (!guarded || Is(receipt, prefix + "OccupancyFree", true) && Is(receipt, prefix + "ArmFree", true) && Is(receipt, prefix + "Guarded", true)) &&
            (protocol < SaveReloadEvidence.CurrentStageProtocol || Number(receipt, prefix + "AmbientK") >= 0 &&
                Number(receipt, prefix + "FloorK") >= 0 && Is(receipt, prefix + "Liquid", false));
        return Parcel("included", role.ColdId, role.ColdCell, midpoint, chosen) &&
            Parcel("excluded", role.HotId, role.HotCell, role.HighK + margin, excluded) &&
            claimedSources.Add(donor) && claimedSources.Add(role.ColdId) && claimedSources.Add(role.HotId);
    }

    internal static bool ValidGuardCleanup(JsonElement cleanup, JsonElement boarding, int applied, int released, int gone)
    {
        if (!cleanup.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != applied)
            return false;
        var sources = new HashSet<int>();
        var roles = new HashSet<(int Target, string Role)>();
        int actualReleased = 0, actualGone = 0;
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) return false;
            int source = Integer(item, "source"), world = Integer(item, "world"), target = Integer(item, "targetId");
            string? role = SmokeEvidence.Text(item, "role");
            if (source < 0 || world < 0 || target < 0 || role is not ("included" or "excluded") || !sources.Add(source) || !roles.Add((target, role)) ||
                SmokeEvidence.Text(item, "reason") is not ("native-take" or "native-store" or "native-partial-merge" or "cleanup"))
                return false;
            bool matches = new[] { "binSource", "tileSource" }.Any(name => boarding.TryGetProperty(name, out var choice) &&
                choice.ValueKind == JsonValueKind.Object && Integer(choice, "id") == target && Integer(choice, "world") == world &&
                choice.TryGetProperty("preparation", out var receipt) && receipt.ValueKind == JsonValueKind.Object &&
                Integer(receipt, role) == source && Integer(receipt, "source") != source);
            if (!matches) return false;
            switch (SmokeEvidence.Text(item, "status"))
            {
                case "released": actualReleased++; break;
                case "gone": actualGone++; break;
                default: return false;
            }
        }
        return actualReleased == released && actualGone == gone;
    }

    internal static HashSet<int> UniqueEventSequences(JsonElement decisions, JsonElement transfers) =>
        decisions.EnumerateArray().Concat(transfers.EnumerateArray()).Select(row => Integer(row, "filterEventSequence"))
            .Where(n => n > 0).GroupBy(n => n).Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet();

    internal static bool ValidDecisionClimate(JsonElement row, StorageBinPlan role) => Integer(row, "pickupCell") == role.HotCell &&
        Number(row, "pickupAmbientK") >= 0 && Number(row, "pickupFloorK") >= 0 && Is(row, "pickupLiquid", false);

    internal static bool ValidThermalHold(SaveReloadPlan plan, StorageBinPlan role, JsonElement receipt, double offeredAt, JsonElement supply)
    {
        bool present = receipt.TryGetProperty("excludedThermalHold", out var hold);
        if (!plan.HoldRefusalTemperature) return !present;
        if (!present || hold.ValueKind != JsonValueKind.Object) return false;
        // The first protocol-3 producer kept identity in the enclosing measured preparation. An expanded identity must agree in full.
        if (new[] { "source", "targetId", "world", "cell", "kg", "custodyVerified" }.Any(name => hold.TryGetProperty(name, out _)) &&
            (Integer(hold, "source") != role.HotId || Integer(hold, "targetId") != role.BinId || Integer(hold, "world") != role.World ||
             Integer(hold, "cell") != role.HotCell || Number(hold, "kg") != 5 || !Is(hold, "custodyVerified", true))) return false;
        double started = Number(hold, "startedAt"), first = Number(hold, "firstTick"), last = Number(hold, "lastTick"), stopped = Number(hold, "stoppedAt");
        int count = Integer(hold, "count"), firstFrame = Integer(hold, "firstFrame"), lastFrame = Integer(hold, "lastFrame");
        double applied = Number(receipt, "excludedAppliedK");
        if (count is < 1 or > 720 || firstFrame < 0 || lastFrame < firstFrame || (long)lastFrame - firstFrame + 1 < count ||
            !(started >= Number(receipt, "settledAt") && started <= offeredAt && first == started && last >= first && stopped >= last &&
              last - started < Math.Min(plan.ObservationSeconds, 180)) ||
            (count == 1 ? first != last || firstFrame != lastFrame : last <= first) ||
            Number(hold, "appliedK") != applied || Number(hold, "firstReadbackK") != applied || Number(hold, "lastReadbackK") != applied ||
            SmokeEvidence.Text(hold, "stopReason") == "hold-budget" && count < 720 && stopped - started < Math.Min(plan.ObservationSeconds, 180) ||
            SmokeEvidence.Text(hold, "stopReason") is not ("refusal-observed" or "decision-observed" or "native-take" or "native-store" or
                "native-partial-merge" or "native-absorb" or "custody-lost" or "fixture-ended" or "hold-budget")) return false;
        bool BeforeUse(string field, params string[] identities) => supply.TryGetProperty(field, out var events) &&
            events.ValueKind == JsonValueKind.Array && events.EnumerateArray().All(row => row.ValueKind == JsonValueKind.Object &&
                (!identities.Any(key => Integer(row, key) == role.HotId) || stopped <= Number(row, "time")));
        return BeforeUse("stagedTakes", "item") && BeforeUse("stagedAbsorbs", "receiver", "donor") && BeforeUse("transfers", "item");
    }
}
