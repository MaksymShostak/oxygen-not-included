using System.Text.Json;
using static MaksymShostak.OniModPipeline.RetailPlayer.WorkshopBinEvidence;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind the paused hover and both native Dirt deliveries to the original cold-room proof.</summary>
internal static class WorkshopHaulEvidence
{
    internal static void Require(WorkshopMediaScene.HaulSample sample, WorkshopColdEvidence room, long initialTimeBits,
        WorkshopMediaScene.HaulSample? bounded)
    {
        var facts = sample.Delivery;
        var hover = sample.Hover;
        if (sample.Step == 16)
        {
            Check(JsonElement.DeepEquals(facts, bounded!.Delivery) && JsonElement.DeepEquals(hover, bounded.Hover));
            return;
        }

        bool cleared = sample.Step == 18;
        double start = BitConverter.Int64BitsToDouble(initialTimeBits), end = BitConverter.Int64BitsToDouble(sample.TimeBits);
        RequireObject(facts, 18);
        Target(facts);
        double stored = Number(facts, "storedKg");
        Check(Integer(facts, "priority") == 9 && Number(facts, "capacityKg") == 1000 &&
            Close(stored, cleared ? 400 : 200) && Close(Number(facts, "freeKg"), 1000 - stored) &&
            Integer(facts, "filterCount") == 1 && Member(facts, "dirtEnabled").ValueKind == JsonValueKind.True &&
            Number(facts, "lowK") == 223 && Number(facts, "highK") == (cleared ? 0 : 278) &&
            Number(facts, "startTime") == start && Number(facts, "endTime") == end);

        var hot = Member(facts, "hot");
        var decisions = Rows(facts, "decisions");
        if (cleared)
        {
            start = BitConverter.Int64BitsToDouble(bounded!.TimeBits);
            Check(Number(facts, "clearTime") == start && hot.ValueKind == JsonValueKind.Null &&
                hover.ValueKind == JsonValueKind.Null && JsonElement.DeepEquals(decisions, Member(bounded.Delivery, "decisions")));
        }
        else
        {
            RequireObject(hot, 11);
            RequireObject(hover, 5);
            Check(Member(facts, "clearTime").ValueKind == JsonValueKind.Null && Number(hot, "massKg") == 200 &&
                Number(hot, "reservedKg") == 0 && Number(hot, "unreservedKg") == 200 &&
                Number(hot, "freeKg") >= 200 && Number(hot, "freeKg") <= Number(facts, "freeKg") &&
                Member(hot, "pileReachable").ValueKind == JsonValueKind.True &&
                Member(hot, "binReachable").ValueKind == JsonValueKind.True &&
                Integer(hot, "worker") == Integer(Rows(facts, "transfers").EnumerateArray().Last(), "worker") &&
                Number(hot, "temperatureK") > 278 && Number(hover, "temperatureK") == Number(hot, "temperatureK") &&
                HasDirtTemperature(Text(hover, "text")) && decisions.GetArrayLength() == 1);
            foreach (var pile in new[] { hot, hover })
                Check(Integer(pile, "id") == room.HotId && Integer(pile, "cell") == room.Cell + 2 && Text(pile, "element") == "Dirt");
            var decision = decisions[0];
            RequireObject(decision, 13);
            Target(decision);
            Check(Integer(decision, "source") == room.HotId && Integer(decision, "item") == room.HotId &&
                Integer(decision, "pickupCell") == room.Cell + 2 && Number(decision, "kg") == 200 &&
                Number(decision, "kelvin") > 278 && Number(decision, "time") >= start && Number(decision, "time") <= end &&
                Member(decision, "originalRan").ValueKind == JsonValueKind.True &&
                Member(decision, "beforeProduct").ValueKind == JsonValueKind.True &&
                Member(decision, "afterProduct").ValueKind == JsonValueKind.False &&
                Member(decision, "allowed").ValueKind == JsonValueKind.False);
        }

        // A worker can take several parcels. Only the native delivery takes pair with Store calls.
        int source = cleared ? room.HotId : room.ColdId;
        string phase = cleared ? "relaxed" : "bounded";
        var deliveries = new Queue<JsonElement>();
        double last = start;
        foreach (var take in Added("takes"))
        {
            RequireObject(take, 13);
            double kg = Number(take, "takenKg"), remaining = Number(take, "remainingKg"), time = Number(take, "time");
            Check(Integer(take, "source") == source && Integer(take, "item") >= 0 && Integer(take, "takenItem") >= 0 &&
                Integer(take, "pickupCell") >= 0 && kg > 0 && remaining >= 0 && Close(kg + remaining, Number(take, "inputKg")) &&
                Number(take, "inputKg") <= 200 && Temperature(take) && time >= last && time <= end &&
                Member(take, "originalRan").ValueKind == JsonValueKind.True);
            last = time;
            if (Member(take, "delivery").ValueKind == JsonValueKind.True) deliveries.Enqueue(take);
            else Check(Member(take, "delivery").ValueKind == JsonValueKind.False &&
                Integer(take, "worker") == -1 && Integer(take, "chore") == -1);
        }
        last = start;
        double mass = cleared ? Number(bounded!.Delivery, "storedKg") : 0;
        foreach (var transfer in Added("transfers"))
        {
            RequireObject(transfer, 19);
            Target(transfer);
            Check(deliveries.TryDequeue(out var take));
            double time = Number(transfer, "time"), kg = Number(transfer, "kg"), assigned = Number(transfer, "choreStart");
            Check(Text(transfer, "phase") == phase && Text(transfer, "assignmentPhase") == phase &&
                Member(transfer, "nativeTakeStore").ValueKind == JsonValueKind.True && Text(transfer, "element") == "Dirt" &&
                Integer(transfer, "assignmentWorld") == 0 && Integer(transfer, "workerWorldAtDeposit") == 0 &&
                Integer(transfer, "source") == source && Integer(transfer, "item") == Integer(take, "takenItem") &&
                Integer(transfer, "worker") >= 0 && Integer(transfer, "worker") == Integer(take, "worker") &&
                Integer(transfer, "chore") >= 0 && Integer(transfer, "chore") == Integer(take, "chore") &&
                assigned >= start && assigned <= Number(take, "time") && Number(take, "time") <= time && time >= last && time <= end &&
                Temperature(transfer) && kg > 0 && Close(kg, Number(take, "takenKg")) &&
                Close(Number(transfer, "beforeKg"), mass) && Close(Number(transfer, "afterKg") - mass, kg));
            last = time;
            mass = Number(transfer, "afterKg");
        }
        Check(deliveries.Count == 0 && Close(mass, stored));

        void Target(JsonElement row) => Check(Integer(row, "world") == 0 &&
            Integer(row, "binId") == room.BinId && Integer(row, "cell") == room.Cell);

        bool Temperature(JsonElement row) => cleared ? Number(row, "kelvin") > 278 : Number(row, "kelvin") is >= 223 and < 278;

        IEnumerable<JsonElement> Added(string name)
        {
            var rows = Rows(facts, name);
            int index = 0;
            if (bounded != null)
                foreach (var prior in Member(bounded.Delivery, name).EnumerateArray())
                    Check(index < rows.GetArrayLength() && JsonElement.DeepEquals(prior, rows[index++]));
            return rows.EnumerateArray().Skip(index);
        }
    }

    // The player checks the exact localized temperature. Ignore native rich text and spacing here.
    private static bool HasDirtTemperature(string text)
    {
        var visible = new System.Text.StringBuilder();
        bool tag = false;
        foreach (char c in text)
        {
            if (c == '<') tag = true;
            else if (c == '>') tag = false;
            else if (!tag && !char.IsWhiteSpace(c)) visible.Append(c);
        }
        string plain = visible.ToString();
        return plain.Contains("Dirt", StringComparison.OrdinalIgnoreCase) &&
            (plain.Contains("\u00B0C", StringComparison.Ordinal) || plain.Contains("\u00BAC", StringComparison.Ordinal));
    }

    private static JsonElement Rows(JsonElement facts, string name)
    {
        var rows = Member(facts, name);
        Check(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() is > 0 and <= 48);
        return rows;
    }

    private static double Number(JsonElement row, string name) =>
        Member(row, name) is { ValueKind: JsonValueKind.Number } item && item.TryGetDouble(out double n) && double.IsFinite(n)
            ? n : throw new InvalidDataException($"Invalid Workshop {name}.");

    private static bool Close(double a, double b) => Math.Abs(a - b) <= Math.Max(0.001, Math.Abs(b) * 0.0001);

    private static void Check(bool valid)
    {
        if (!valid) throw new InvalidDataException("Inconsistent Workshop Dirt delivery evidence.");
    }
}
