using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Independent roles and whole-Kelvin thresholds fixed before starting a delivery trial.</summary>
internal sealed record StorageBinPlan(int World, int BinId, int Cell, int ColdId, int ColdCell, int HotId, int HotCell,
    int LowK, int HighK, int PhaseSeconds, bool EnableCeramic, bool AddFallback = false, int FallbackSourceId = -1, int FallbackSourceCell = -1,
    bool IsStorageTile = false, bool PlaceTile = false, int TileEvidenceVersion = 0, ColdControlMass? ColdControl = null)
{
    internal bool UsesIntermediate => FallbackSourceId >= 0;

    internal void Validate()
    {
        if (World < 0 || (PlaceTile ? BinId != -1 || !IsStorageTile || !EnableCeramic : BinId < 0) || (IsStorageTile && AddFallback) ||
            (TileEvidenceVersion != 0 && (!IsStorageTile || TileEvidenceVersion is not (2 or 3))) ||
            (ColdControl is { } mass && (!IsStorageTile || TileEvidenceVersion < 2 || !float.IsFinite(mass.BeforeKg) ||
                !(mass.AfterKg > 0 && mass.AfterKg < mass.BeforeKg))) ||
            Cell < 0 || ColdId < 0 || HotId < 0 || ColdId == HotId || ColdCell < 0 || HotCell < 0 ||
            LowK < 0 || HighK > 10000 || HighK <= LowK || PhaseSeconds <= 0 ||
            (UsesIntermediate ? !AddFallback || FallbackSourceCell < 0 || FallbackSourceId == ColdId || FallbackSourceId == HotId
                : FallbackSourceId != -1 || FallbackSourceCell != -1))
            throw new InvalidDataException("Invalid Storage Bin fixture roles, limits or simulation deadline.");
    }
}

internal sealed record StorageBinSelection(string InventoryPath, int Cell, int LowK, int HighK, int PhaseSeconds, bool EnableCeramic,
    bool AddFallback = false, bool UseIntermediate = false, bool IsStorageTile = false, bool AllowTilePlacement = false, float? ColdControlKg = null)
{
    internal (StorageBinPlan Plan, string InventoryAttempt) Read(RetailPlayerInputs inputs, SmokeWorkspace workspace)
    {
        var path = Path.GetFullPath(InventoryPath);
        SmokeWorkspace.CheckPath(path);
        // Read the producer mode and the record under one file lease. Both supported launch modes can supply measurements.
        using var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ModInstallation.ModInstaller.ReadJsonFile<JsonElement>(path);
        string launch = SmokeEvidence.Text(header, "launchMode") ?? "";
        var record = SmokeResultReader.Read(path, inputs.Candidate.ContentDigest, inputs.Fixture.Sha256, launch,
            workspace.Scope is "shared-profile-storage-bin-fallback" or "shared-profile-storage-tile" ? "shared-profile-storage-bin" : workspace.Scope, StorageBinFixtureEvidence.Scenario);
        if (SmokeEvidence.Text(record, "status") is not ("passed" or "unavailable") ||
            SmokeEvidence.Text(record, "observedGameSha256") != workspace.GameHash ||
            SmokeEvidence.Text(record, "expectedProductSha256") != workspace.ProductHash)
            throw new InvalidDataException("Select a completed inventory for this exact game, product and fixture.");
        var facts = record.GetProperty("storageBinFixture");
        int world = facts.GetProperty("world").GetInt32();
        if (facts.GetProperty("liveDuplicants").GetInt32() < 1 || facts.GetProperty("looseCeramicStacks").GetInt32() < 2)
            throw new InvalidDataException("The selected fixture lacks a living Duplicant or two loose ceramic stacks.");
        int target = IsStorageTile ? StorageTileDelivery.Select(facts, world, Cell, EnableCeramic, AllowTilePlacement) : SelectBin(facts, world);
        var cold = facts.GetProperty("coldest"); var hot = facts.GetProperty("hottest");
        int intermediateId = -1, intermediateCell = -1;
        if (UseIntermediate)
        {
            if (!AddFallback || !facts.TryGetProperty("ceramicExamples", out var examples))
                throw new InvalidDataException("An intermediate sweep needs a two-bin trial and a measured inventory of ceramic piles.");
            int hotK = (int)hot.GetProperty("kelvin").GetDouble();
            var candidates = examples.EnumerateArray().Where(p => p.GetProperty("kg").GetDouble() > 0 &&
                p.GetProperty("kelvin").GetDouble() >= HighK && p.GetProperty("kelvin").GetDouble() < hotK)
                .OrderBy(p => p.GetProperty("id").GetInt32()).ToArray();
            if (candidates.Length == 0) throw new InvalidDataException("No measured third ceramic pile falls between the copied cutoff and the hot control.");
            intermediateId = candidates[0].GetProperty("id").GetInt32();
            intermediateCell = candidates[0].GetProperty("cell").GetInt32();
        }
        var mass = ColdControlKg is { } requestedKg ? new ColdControlMass(cold.GetProperty("kg").GetSingle(), requestedKg) : null;
        var plan = new StorageBinPlan(world, target, Cell, cold.GetProperty("id").GetInt32(),
            cold.GetProperty("cell").GetInt32(), hot.GetProperty("id").GetInt32(), hot.GetProperty("cell").GetInt32(),
            LowK, HighK, PhaseSeconds, EnableCeramic, AddFallback, intermediateId, intermediateCell, IsStorageTile, target == -1, IsStorageTile ? 3 : 0, mass);
        plan.Validate();
        if (!StorageBinDelivery.Allows(plan, cold.GetProperty("kelvin").GetDouble()) ||
            StorageBinDelivery.Allows(plan, hot.GetProperty("kelvin").GetDouble()))
            throw new InvalidDataException("The selected range must admit the cold control and exclude the hot source.");
        return (plan, record.GetProperty("attemptId").GetString()!);
    }

    private int SelectBin(JsonElement facts, int world)
    {
        var bins = facts.GetProperty("binExamples").EnumerateArray().Where(b => b.GetProperty("cell").GetInt32() == Cell).ToArray();
        JsonElement bin;
        if (bins.Length == 1) bin = bins[0];
        else if (bins.Length == 0 && facts.GetProperty("eligibleBin") is { ValueKind: JsonValueKind.Object } unique &&
                 unique.GetProperty("cell").GetInt32() == Cell) bin = unique;
        else throw new InvalidDataException("The designated cell must identify one measured standard Storage Bin.");
        if (!StorageBinFixtureEvidence.IsStandardBin(bin, world))
            throw new InvalidDataException("The standard bin must have working temperature controls and positive capacity.");
        if (!bin.GetProperty("acceptsCeramic").GetBoolean() && !EnableCeramic)
            throw new InvalidDataException("Ceramic is excluded by the bin's ordinary filter. Enabling it in the copy requires explicit opt-in.");
        return bin.GetProperty("id").GetInt32();
    }
}

internal static class StorageBinDelivery
{
    internal const string Scenario = "storage-bin-temperature-filter";
    internal static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web);
    internal static bool Allows(StorageBinPlan plan, double kelvin) =>
        double.IsFinite(kelvin) && kelvin >= 0 && plan.LowK <= Math.Truncate(kelvin) && Math.Truncate(kelvin) < plan.HighK;

    internal static SmokeVerdict Evaluate(StorageBinPlan plan, JsonElement bounded, JsonElement? relaxed, int observedWorld, double lastTick)
    {
        plan.Validate();
        if (plan.World != observedWorld || !double.IsFinite(lastTick) ||
            (bounded.GetProperty("ready").GetBoolean() && bounded.GetProperty("startTime").GetDouble() < lastTick))
            return new("failed", "The bounded observation is not in the confirmed world after the smoke ticks.");
        var receiverPlan = plan;
        if (plan.IsStorageTile && bounded.GetProperty("ready").GetBoolean())
        {
            if (!StorageTileDelivery.Matches(plan, bounded, lastTick)) return new("failed", "The designated Storage Tile or its effective Ceramic selection differs from the plan.");
            receiverPlan = plan with { BinId = bounded.GetProperty("binId").GetInt32() };
        }
        if (plan.AddFallback && bounded.GetProperty("ready").GetBoolean())
        {
            var copy = bounded.GetProperty("copySettings");
            if (!StorageBinFallback.ValidBoundedCopy(plan, copy))
                return new("failed", "The bounded receiver did not establish a genuine independent native copy.");
            receiverPlan = plan with { BinId = copy.GetProperty("receiverId").GetInt32(), Cell = copy.GetProperty("receiverCell").GetInt32() };
            if (plan.UsesIntermediate && StorageBinFallback.CheckOriginalDeposits(plan, copy, bounded) is { Status: "failed" } forbidden)
                return forbidden;
        }
        double depositedColdKg = 0;
        var first = CheckPhase(receiverPlan, bounded, false, lastTick, ref depositedColdKg);
        if (first.Status is "failed" or "unavailable") return first;
        if (relaxed == null) return first.Status == "passed" ? new("inconclusive", "The relaxed delivery control is missing.") : first;
        if (plan.IsStorageTile && relaxed.Value.GetProperty("ready").GetBoolean() &&
            (!StorageTileDelivery.Matches(plan, relaxed.Value, lastTick) ||
             !JsonElement.DeepEquals(bounded.GetProperty("tileSetup"), relaxed.Value.GetProperty("tileSetup"))))
            return new("failed", "The relaxed Storage Tile differs from the settled bounded target.");
        var second = CheckPhase(receiverPlan, relaxed.Value, true, bounded.GetProperty("startTime").GetDouble(), ref depositedColdKg);
        if (second.Status != "passed") return second;
        if (relaxed.Value.GetProperty("startTime").GetDouble() < bounded.GetProperty("endTime").GetDouble())
            return new("failed", "The relaxed trial overlaps the bounded evidence.");
        if (first.Status == "passed" && plan.AddFallback)
        {
            var copy = relaxed.Value.GetProperty("copySettings");
            var boundedCopy = bounded.GetProperty("copySettings");
            foreach (string key in new[] { "definition", "world", "sourceId", "sourceCell", "receiverId", "receiverCell", "boundedCopy",
                "receiverBeforeHigh", "sourceCopyLow", "sourceCopyHigh", "copiedLow", "copiedHigh", "independentLow",
                "independentHigh", "sourceAfterLow", "sourceAfterHigh", "ordinaryFiltersVerified", "boundedFilters" })
                if (!JsonElement.DeepEquals(copy.GetProperty(key), boundedCopy.GetProperty(key)))
                    return new("failed", "Bounded Copy Settings evidence changed between phases.");
            if (copy.GetProperty("receiverId").GetInt32() != receiverPlan.BinId || copy.GetProperty("receiverCell").GetInt32() != receiverPlan.Cell)
                return new("failed", "The relaxed Copy Settings receiver differs from the bounded receiver.");
            return StorageBinFallback.EvaluateCopyAndSweep(plan, copy, bounded);
        }
        if (first.Status == "passed" && plan.IsStorageTile)
            return new("passed", "A Duplicant supplied cold ceramic to the configured Storage Tile. The tile refused the hot source and received it after relaxation.");
        return first.Status == "passed"
            ? new("passed", "A Duplicant supplied the bounded bin with allowed ceramic. The hot source was refused and reached that bin after relaxation.")
            : first;
    }

    private static SmokeVerdict CheckPhase(StorageBinPlan plan, JsonElement row, bool relaxed, double earliestAssignment, ref double depositedColdKg)
    {
        if (Flag(row, "cleanupFailed")) return new("failed", "The QA delivery observers did not detach.");
        if (!row.GetProperty("ready").GetBoolean())
        {
            return new("unavailable", "The native fixture could not establish the phase: " + SmokeEvidence.Text(row, "reason"));
        }
        string phase = relaxed ? "relaxed" : "bounded";
        double start = row.GetProperty("startTime").GetDouble(), end = row.GetProperty("endTime").GetDouble();
        if (!double.IsFinite(start) || !double.IsFinite(end) || end < start || SmokeEvidence.Text(row, "phase") != phase ||
            row.GetProperty("binId").GetInt32() != plan.BinId || row.GetProperty("cell").GetInt32() != plan.Cell ||
            row.GetProperty("world").GetInt32() != plan.World || row.GetProperty("lowK").GetInt32() != plan.LowK ||
            row.GetProperty("highK").GetInt32() != (relaxed ? 0 : plan.HighK) || !row.GetProperty("acceptsCeramic").GetBoolean())
            return new("failed", "The observed Storage Bin, effective filter or phase differs from the independent plan.");
        bool lost = row.GetProperty("lost").GetBoolean(), moved = false, refused = false;
        double maximumColdKg = plan.ColdControl is { } prepared
            ? prepared.AfterKg + Math.Max(0.001, prepared.AfterKg * 0.0001) : double.PositiveInfinity;
        foreach (var decision in row.GetProperty("decisions").EnumerateArray())
        {
            double time = decision.GetProperty("time").GetDouble(), k = decision.GetProperty("kelvin").GetDouble();
            if (double.IsFinite(time) && time >= start && time <= end && time <= start + plan.PhaseSeconds && double.IsFinite(k) && k >= 0 &&
                decision.GetProperty("source").GetInt32() == plan.HotId && !Allows(plan, k) &&
                Flag(decision, "originalRan") && Flag(decision, "beforeProduct") &&
                decision.TryGetProperty("afterProduct", out var product) && product.ValueKind == JsonValueKind.False &&
                !decision.GetProperty("allowed").GetBoolean() &&
                decision.GetProperty("binId").GetInt32() == plan.BinId && decision.GetProperty("cell").GetInt32() == plan.Cell &&
                decision.GetProperty("world").GetInt32() == plan.World && StorageTileDelivery.ValidEventMaterial(plan, decision, relaxed)) refused = true;
        }
        foreach (var transfer in row.GetProperty("transfers").EnumerateArray())
        {
            double completed = transfer.GetProperty("time").GetDouble();
            // Reporting latency is outside the proof window for adverse and favorable observations alike.
            if (double.IsFinite(completed) && completed > start + plan.PhaseSeconds && completed <= end) continue;
            double k = transfer.GetProperty("kelvin").GetDouble();
            double choreStart = transfer.GetProperty("choreStart").GetDouble();
            int source = transfer.GetProperty("source").GetInt32();
            if (!IsPhysicalDeposit(plan, transfer, phase, start, end, earliestAssignment)) { lost = true; continue; }
            if (source == plan.ColdId && plan.ColdControl != null)
            {
                double kg = transfer.GetProperty("kg").GetDouble();
                if (kg > maximumColdKg) return new("failed", "A deposit attributed to the prepared cold pile exceeded its measured mass.");
                depositedColdKg += kg;
            }
            string? assignedPhase = SmokeEvidence.Text(transfer, "assignmentPhase") ?? SmokeEvidence.Text(transfer, "phase");
            if (assignedPhase != phase || choreStart < start)
            {
                // A real job selected under the old bounds may finish after relaxation. It supplies
                // neither the reversal nor evidence of a gap when the material was valid in both phases.
                if (relaxed && assignedPhase == "bounded" && choreStart <= start && Allows(plan, k)) continue;
                lost = true;
                continue;
            }
            if (!relaxed && !Allows(plan, k)) return new("failed", "A Duplicant delivered out-of-range ceramic to the bounded bin.");
            if (completed <= start + plan.PhaseSeconds && source == (relaxed ? plan.HotId : plan.ColdId) &&
                (relaxed ? !Allows(plan, k) : Allows(plan, k))) moved = true;
        }
        // Version 2 recorded individual transfers only. New trials also reconcile the shared pile budget.
        // A legitimate removal and redelivery could repeat a split. The trial observes deposits only.
        if (plan.TileEvidenceVersion >= 3 && depositedColdKg > maximumColdKg)
            return new("inconclusive", "The total deposited from the prepared cold pile exceeds its measured mass and requires evidence of removal and redelivery.");
        if (lost) return new("inconclusive", "An observation was lost or a ceramic transfer could not be attributed to its errand and mass delta.");
        if (!moved) return new("inconclusive", relaxed ? "No completed Duplicant delivery of the formerly excluded hot source was observed."
            : "No completed Duplicant delivery of the cold control was observed.");
        if (!relaxed && !refused) return new("inconclusive", "The bounded run did not observe the product narrow a true native decision to false for the hot source.");
        return new("passed", "Measured phase controls completed.");
    }

    internal static bool IsPhysicalDeposit(StorageBinPlan plan, JsonElement transfer, string phase, double start, double end, double earliestAssignment)
    {
        double before = transfer.GetProperty("beforeKg").GetDouble(), after = transfer.GetProperty("afterKg").GetDouble();
        double kg = transfer.GetProperty("kg").GetDouble(), k = transfer.GetProperty("kelvin").GetDouble();
        double choreStart = transfer.GetProperty("choreStart").GetDouble(), completed = transfer.GetProperty("time").GetDouble();
        return Flag(transfer, "nativeTakeStore") && StorageTileDelivery.ValidEventMaterial(plan, transfer, phase == "relaxed") && transfer.GetProperty("worker").GetInt32() >= 0 &&
            transfer.GetProperty("chore").GetInt32() >= 0 && transfer.GetProperty("cell").GetInt32() == plan.Cell &&
            transfer.GetProperty("item").GetInt32() >= 0 && SmokeEvidence.Text(transfer, "phase") == phase &&
            transfer.GetProperty("world").GetInt32() == plan.World && transfer.GetProperty("binId").GetInt32() == plan.BinId &&
            double.IsFinite(k) && k >= 0 && double.IsFinite(choreStart) && double.IsFinite(completed) &&
            choreStart >= earliestAssignment && completed >= start && completed >= choreStart && completed <= end &&
            double.IsFinite(kg) && kg > 0 && double.IsFinite(before) && before >= 0 && double.IsFinite(after) &&
            after > before && Math.Abs((after - before) - kg) <= Math.Max(0.001, kg * 0.0001);
    }

    private static bool Flag(JsonElement record, string key) => record.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

    internal static SmokeVerdict Reconcile(SmokeVerdict controls, int exitCode, bool copyMatches, bool logMarkers, bool observersDetached = true)
    {
        if (!observersDetached) return new("failed", "The QA player could not confirm observer cleanup.");
        if (!copyMatches) return new("failed", "The working save changed during the smoke.");
        if (exitCode != 0) return new("failed", "The identified player exited with an error.");
        if (!logMarkers && controls.Status == "passed") return new("inconclusive", "The player's log does not contain both smoke markers in order.");
        return controls;
    }
}
