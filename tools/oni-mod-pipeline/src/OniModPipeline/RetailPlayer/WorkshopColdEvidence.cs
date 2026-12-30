using System.Text.Json;
using static MaksymShostak.OniModPipeline.RetailPlayer.WorkshopBinEvidence;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind the same platform, access side, bin and two Dirt piles throughout a private cold-room proof.</summary>
internal sealed record WorkshopColdEvidence(int Cell, int BinId, int LadderStart, int ColdId, int HotId)
{
    internal const int Anchor = 137495;

    internal static WorkshopColdEvidence Read(JsonElement room, bool viewing)
    {
        RequireObject(room, 15);
        int cell = Integer(room, "cell"), bin = Integer(room, "binId");
        if (Integer(room, "world") != 0 || Integer(room, "anchorCell") != Anchor ||
            cell <= Anchor || (cell - Anchor) % 7 != 0 || bin < 0 ||
            Text(room, "prefab") != "StorageLocker" || Integer(room, "priority") != 9 ||
            Number(room, "capacityKg") != 1000 || Number(room, "storedKg") != 0 ||
            Member(room, "dirtEnabled").ValueKind != (viewing ? JsonValueKind.True : JsonValueKind.False) ||
            Integer(room, "filterCount") != (viewing ? 1 : 0))
            throw new InvalidDataException("Unexpected cold-room bin settings or location.");

        // Grid width varies. The bin sits seven rows above the fixture anchor, one row above the platform.
        int stride = (cell - Anchor) / 7;
        if (stride < 16) throw new InvalidDataException("Invalid cold-room grid width.");
        Cells(room, "floorCells", 15, cell - stride - 6, 1);
        Cells(room, "wheatCells", 3, cell - 5, 1);
        int ladder = Cells(room, "ladderCells", 8, null, stride);
        if (ladder != Anchor - 7 && ladder != Anchor + 9) throw new InvalidDataException("Unexpected ladder side.");
        int cold = Source(room, "cold", cell - 2, 253.15), hot = Source(room, "hot", cell + 2L, 368.15);
        if (cold == hot || cold == bin || hot == bin) throw new InvalidDataException("Duplicate cold-room identity.");
        return new(cell, bin, ladder, cold, hot);
    }

    private static int Cells(JsonElement room, string name, int count, int? start, int stride)
    {
        var cells = Member(room, name);
        if (cells.ValueKind != JsonValueKind.Array || cells.GetArrayLength() != count)
            throw new InvalidDataException($"Invalid Workshop {name}.");
        int index = 0;
        foreach (var item in cells.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int cell))
                throw new InvalidDataException($"Invalid Workshop {name} cell.");
            start ??= cell;
            if (cell != start.Value + (long)index++ * stride)
                throw new InvalidDataException($"Unexpected Workshop {name} layout.");
        }
        return start!.Value;
    }

    private static int Source(JsonElement room, string name, long cell, double temperature)
    {
        var source = Member(room, name);
        RequireObject(source, 5);
        int id = Integer(source, "id");
        if (id < 0 || Integer(source, "cell") != cell || Text(source, "element") != "Dirt" ||
            Number(source, "massKg") != 200 || Math.Abs(Number(source, "temperatureK") - temperature) > 0.01)
            throw new InvalidDataException($"Invalid {name} Dirt source.");
        return id;
    }

    private static double Number(JsonElement item, string name) =>
        Member(item, name) is { ValueKind: JsonValueKind.Number } number && number.TryGetDouble(out double value) &&
            double.IsFinite(value) ? value : throw new InvalidDataException($"Invalid Workshop {name}.");
}
