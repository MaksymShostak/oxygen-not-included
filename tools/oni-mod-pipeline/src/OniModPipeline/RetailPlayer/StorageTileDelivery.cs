using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Source mass from the earlier fixture inventory and the requested smaller cold control.</summary>
internal sealed record ColdControlMass(float BeforeKg, float AfterKg);

/// <summary>Bind the ordinary tile and its settled single-material filter independently of the temperature rule.</summary>
internal static class StorageTileDelivery
{
    internal const string Scenario = "storage-tile-temperature-filter";

    internal static int Select(JsonElement facts, int world, int cell, bool selectCeramic, bool allowPlacement)
    {
        if (cell < 0 || !facts.TryGetProperty("tileExamples", out var examples))
            throw new InvalidDataException("Select an inventory that measured ordinary Storage Tiles and an exact tile cell.");
        var rows = examples.EnumerateArray().Where(t => t.GetProperty("cell").GetInt32() == cell).ToArray();
        if (rows.Length == 0 && !examples.EnumerateArray().Any() && facts.GetProperty("tileCount").GetInt32() == 0 &&
            allowPlacement && selectCeramic && facts.GetProperty("suggestedTileCell").GetInt32() == cell) return -1;
        if (rows.Length != 1) throw new InvalidDataException("Select a measured tile or explicitly allow the measured empty site when the world contains no tiles.");
        var row = rows[0];
        int id = row.GetProperty("id").GetInt32();
        double free = row.GetProperty("freeKg").GetDouble();
        if (id < 0 || SmokeEvidence.Text(row, "definition") != "StorageTile" || row.GetProperty("world").GetInt32() != world ||
            !row.GetProperty("hasLimit").GetBoolean() || !double.IsFinite(free) || free <= 0 ||
            (!Effective(row, exactTags: true) && (!selectCeramic || row.GetProperty("storedKg").GetDouble() != 0)))
            throw new InvalidDataException("The tile must have a limit, free capacity and either effective Ceramic or an empty store approved for selection.");
        return id;
    }

    internal static bool Matches(StorageBinPlan plan, JsonElement phase, double earliest)
    {
        var setup = phase.GetProperty("tileSetup"); var tile = phase.GetProperty("tileState");
        int id = tile.GetProperty("id").GetInt32();
        double settled = setup.GetProperty("settledTime").GetDouble();
        bool created = setup.GetProperty("created").GetBoolean(), requested = setup.GetProperty("selectionRequested").GetBoolean();
        return id >= 0 && id == phase.GetProperty("binId").GetInt32() && id == setup.GetProperty("id").GetInt32() &&
            (plan.PlaceTile ? created && setup.GetProperty("siteVerified").GetBoolean() : !created && id == plan.BinId) &&
            (requested ? plan.EnableCeramic : setup.GetProperty("initialEffective").GetBoolean() ||
                (plan.EnableCeramic && setup.GetProperty("initiallyPendingCeramic").GetBoolean())) &&
            (plan.TileEvidenceVersion == 0 || (setup.GetProperty("setupLowK").GetInt32() == 1 && setup.GetProperty("setupHighK").GetInt32() == 1)) &&
            double.IsFinite(settled) && settled >= earliest && settled <= phase.GetProperty("startTime").GetDouble() &&
            MatchesColdControl(plan, setup, settled, phase.GetProperty("startTime").GetDouble()) &&
            SmokeEvidence.Text(tile, "definition") == "StorageTile" && tile.GetProperty("world").GetInt32() == plan.World &&
            tile.GetProperty("cell").GetInt32() == plan.Cell && tile.GetProperty("hasLimit").GetBoolean() && Effective(tile, plan.TileEvidenceVersion >= 2);
    }

    internal static bool ValidEventMaterial(StorageBinPlan plan, JsonElement observed, bool relaxed) => plan.TileEvidenceVersion == 0 ||
        (observed.TryGetProperty("tileMaterial", out var material) && material.ValueKind == JsonValueKind.Object && Effective(material, exactTags: true) &&
            (plan.TileEvidenceVersion < 3 || (material.TryGetProperty("lowK", out var low) && low.GetInt32() == plan.LowK &&
                material.TryGetProperty("highK", out var high) && high.GetInt32() == (relaxed ? 0 : plan.HighK))));

    private static bool MatchesColdControl(StorageBinPlan plan, JsonElement setup, double settled, double start)
    {
        bool recorded = setup.TryGetProperty("coldControl", out var sample) && sample.ValueKind != JsonValueKind.Null;
        if (plan.ColdControl == null) return !recorded;
        if (!recorded || sample.ValueKind != JsonValueKind.Object) return false;
        double time = sample.GetProperty("time").GetDouble(), free = sample.GetProperty("tileFreeKg").GetDouble();
        bool unreserved = plan.TileEvidenceVersion < 3 || (SmokeEvidence.Text(sample, "status") == "applied" &&
            sample.GetProperty("requestedKg").GetSingle() == plan.ColdControl.AfterKg && sample.GetProperty("reservedBefore").GetSingle() == 0 &&
            sample.GetProperty("unreservedBeforeKg").GetSingle() == plan.ColdControl.BeforeKg && sample.GetProperty("reservedAfter").GetSingle() == 0 &&
            sample.GetProperty("unreservedAfterKg").GetSingle() == plan.ColdControl.AfterKg);
        return unreserved && sample.GetProperty("source").GetInt32() == plan.ColdId && sample.GetProperty("cell").GetInt32() == plan.ColdCell &&
            sample.GetProperty("world").GetInt32() == plan.World && StorageBinDelivery.Allows(plan, sample.GetProperty("kelvin").GetDouble()) &&
            sample.GetProperty("beforeKg").GetSingle() == plan.ColdControl.BeforeKg && sample.GetProperty("afterKg").GetSingle() == plan.ColdControl.AfterKg &&
            double.IsFinite(free) && free > plan.ColdControl.AfterKg && double.IsFinite(time) && time >= settled && time <= start;
    }

    private static bool Effective(JsonElement tile, bool exactTags) => SmokeEvidence.Text(tile, "targetTag") == "Ceramic" &&
        !tile.GetProperty("pending").GetBoolean() && tile.GetProperty("acceptsCeramic").GetBoolean() &&
        (!exactTags || (tile.TryGetProperty("acceptedTags", out var tags) && tags.ValueKind == JsonValueKind.Array &&
            tags.GetArrayLength() == 1 && tags[0].GetString() == "Ceramic"));
}
