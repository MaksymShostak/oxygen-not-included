using System.Text.Json;
using static MaksymShostak.OniModPipeline.RetailPlayer.WorkshopBinEvidence;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind the paused cabin tile or pre-placement material picker to its live temperature target.</summary>
internal sealed record WorkshopSubjectEvidence(int Cell, int TargetId, string Prefab, JsonElement Facts)
{
    internal static WorkshopSubjectEvidence Read(int protocol, int world, JsonElement facts)
    {
        RequireObject(facts, 9);
        if (protocol == 6)
        {
            int cell = Integer(facts, "cell"), tile = Integer(facts, "tileId");
            if (world != 9 || Integer(facts, "world") != world || cell < 0 || tile != 8198417 ||
                Integer(facts, "craftId") != 8180788 || Text(facts, "module") != "HabitatModuleMedium" ||
                Member(facts, "grounded").ValueKind != JsonValueKind.True ||
                Member(facts, "launchRequested").ValueKind != JsonValueKind.False ||
                Text(facts, "filter") != "Obsidian" || Integer(facts, "furnishings") <= 0)
                throw new InvalidDataException("Expected the furnished, grounded Proto cabin and its filtered Storage Tile.");
            return new(cell, tile, "StorageTile", facts.Clone());
        }

        if (protocol != 7 || world != 0)
            throw new InvalidDataException("Unexpected construction scene.");
        var settings = Member(facts, "settings");
        RequireObject(settings, 4);
        if (Text(settings, "settingsSource") != "options-file" || Member(settings, "currentSchema").ValueKind != JsonValueKind.True)
            throw new InvalidDataException("Expected current construction settings on disk.");
        foreach (string key in new[] { "runtime", "saved" })
        {
            var limits = Member(settings, key);
            RequireObject(limits, 3);
            if (Member(limits, "enabled").ValueKind != JsonValueKind.True ||
                Integer(limits, "lowK") != 223 || Integer(limits, "highK") != 318)
                throw new InvalidDataException("Expected enabled construction limits of 223 to 318 K at startup and on disk.");
        }

        int widget = Integer(facts, "widgetId"), target = Integer(facts, "targetId");
        var available = Member(facts, "availableKg");
        if (widget == 0 || target == 0 || widget == target || Text(facts, "selectedBlueprint") != "InsulationTile" ||
            Text(facts, "selectedTag") is not ("Ceramic" or "IgneousRock") || Integer(facts, "recipeKg") != 400 ||
            available.ValueKind != JsonValueKind.Number || !available.TryGetDouble(out double kg) || !double.IsFinite(kg) || kg < 400)
            throw new InvalidDataException("Expected the Insulated Tile editor and a selectable 400 kg material.");

        var before = Member(facts, "siteIdsBefore");
        var now = Member(facts, "siteIdsNow");
        if (before.ValueKind != JsonValueKind.Array || !JsonElement.DeepEquals(before, now))
            throw new InvalidDataException("Construction sites changed before placement.");
        foreach (var sites in new[] { before, now })
        {
            HashSet<int> seen = [];
            foreach (var id in sites.EnumerateArray())
                if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out int value) || value == 0 || !seen.Add(value))
                    throw new InvalidDataException("Invalid construction site inventory.");
        }
        return new(-1, target, "InsulationTile", facts.Clone());
    }
}
