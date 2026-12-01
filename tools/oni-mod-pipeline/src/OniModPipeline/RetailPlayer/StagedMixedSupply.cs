using System.Text.Json;
using static MaksymShostak.OniModPipeline.RetailPlayer.StagedRefusalEvidence;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Replay native takes and absorbs starting with only the included parcel and the permitted registered donor.</summary>
internal static class StagedMixedSupply
{
    internal sealed record Contribution(double MinimumParcel, double MinimumDonor);
    private sealed record Stack(double Mass, double ParcelCapacity, double DonorCapacity, int Absorb);
    private enum EventKind { Take, Absorb, Deposit, Decision }
    private sealed record Event(int Sequence, EventKind Kind, JsonElement Row);

    internal static Dictionary<int, Contribution> Read(JsonElement supply, int target, int parcel, int donor, double donorKg,
        double offeredAt, double end)
    {
        var credited = new Dictionary<int, Contribution>();
        var events = new List<Event>();
        bool Add(string field, string sequence, EventKind kind, int limit)
        {
            if (!supply.TryGetProperty(field, out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > limit) return false;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || Integer(row, sequence) is not > 0) return false;
                events.Add(new(Integer(row, sequence), kind, row));
            }
            return true;
        }
        if (!Add("stagedTakes", "takeSequence", EventKind.Take, 24) || !Add("stagedAbsorbs", "absorbSequence", EventKind.Absorb, 16) ||
            !Add("transfers", "filterEventSequence", EventKind.Deposit, 96) || !Add("filterDecisions", "filterEventSequence", EventKind.Decision, 128) ||
            events.Select(e => e.Sequence).Distinct().Count() != events.Count) return credited;
        var stacks = new Dictionary<int, Stack> { [parcel] = new(5, 5, 0, 0), [donor] = new(donorKg, 0, donorKg, 0) };
        double lastTime = double.NegativeInfinity;
        bool ExactRootAgrees(JsonElement row, string field, Stack stack)
        {
            if (!row.TryGetProperty(field, out var raw) || raw.ValueKind != JsonValueKind.Number || !raw.TryGetInt32(out int id)) return false;
            return id == -1 || id == parcel && stack.ParcelCapacity > 0 && stack.DonorCapacity == 0 ||
                id == donor && stack.DonorCapacity > 0 && stack.ParcelCapacity == 0;
        }
        bool RootsMatch(JsonElement row, string field, Stack stack)
        {
            if (!row.TryGetProperty(field, out var roots) || roots.ValueKind != JsonValueKind.Array) return false;
            int count = 0;
            bool p = false, d = false;
            foreach (var value in roots.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int id)) return false;
                if (id == parcel) p = true; else if (id == donor) d = true; else return false;
                count++;
            }
            return p == (stack.ParcelCapacity > 0) && d == (stack.DonorCapacity > 0) && count == (p ? 1 : 0) + (d ? 1 : 0);
        }
        foreach (var observed in events.OrderBy(e => e.Sequence))
        {
            var row = observed.Row;
            double time = Number(row, "time");
            if (!double.IsFinite(time) || time < lastTime) return [];
            lastTime = time;
            if (time < offeredAt || time > end) continue;
            if (observed.Kind == EventKind.Decision) continue;
            if (observed.Kind == EventKind.Take)
            {
                int item = Integer(row, "item"), taken = Integer(row, "takenItem");
                stacks.Remove(item, out var input);
                bool collision = item != taken && stacks.Remove(taken);
                if (input == null || collision || taken < 0 || !Is(row, "originalRan", true) || !(Number(row, "kelvin") >= 0) ||
                    Integer(row, "pickupCell") < 0 || !(Number(row, "pickupAmbientK") >= 0 && Number(row, "pickupFloorK") >= 0) ||
                    !(Is(row, "pickupLiquid", true) || Is(row, "pickupLiquid", false)) ||
                    !ExactRootAgrees(row, "source", input) ||
                    Integer(row, "lineageAbsorbSequence") != input.Absorb || !Close(Number(row, "inputKg"), input.Mass)) continue;
                double kg = Number(row, "takenKg"), remaining = Number(row, "remainingKg");
                if (!(kg > 0) || !(item == taken ? remaining == 0 : remaining > 0) || !Close(kg + remaining, input.Mass)) continue;
                Stack Part(double part) => new(part, Math.Min(input.ParcelCapacity, part), Math.Min(input.DonorCapacity, part), input.Absorb);
                stacks[taken] = Part(kg);
                if (item != taken) stacks[item] = Part(remaining);
            }
            else if (observed.Kind == EventKind.Absorb)
            {
                int receiver = Integer(row, "receiver"), other = Integer(row, "donor");
                bool knownReceiver = stacks.Remove(receiver, out var a), knownOther = stacks.Remove(other, out var b);
                if (!knownReceiver || !knownOther || receiver == other || !Is(row, "originalRan", true) || !Is(row, "donorAbsorbed", true) ||
                    !Is(row, "receiverGuarded", false) || !Is(row, "donorGuarded", false) ||
                    !ExactRootAgrees(row, "receiverSource", a!) || !ExactRootAgrees(row, "donorSource", b!) ||
                    !RootsMatch(row, "receiverPossibleSources", a!) || !RootsMatch(row, "donorPossibleSources", b!) ||
                    !Close(Number(row, "receiverKg"), a!.Mass) || !Close(Number(row, "donorKg"), b!.Mass)) continue;
                double after = Number(row, "receiverAfterKg");
                if (!Close(after, a.Mass + b.Mass)) continue;
                stacks[receiver] = new(after, Math.Min(5, a.ParcelCapacity + b.ParcelCapacity),
                    Math.Min(donorKg, a.DonorCapacity + b.DonorCapacity), observed.Sequence);
            }
            else
            {
                int item = Integer(row, "item");
                if (!stacks.Remove(item, out var known) || Integer(row, "binId") != target || known.Absorb <= 0 ||
                    known.ParcelCapacity <= 0 || known.DonorCapacity <= 0 || !RootsMatch(row, "possibleSources", known) ||
                    Integer(row, "source") != -1 || Integer(row, "lineageAbsorbSequence") != known.Absorb ||
                    SmokeEvidence.Text(row, "nativeStoreCaller") != "Delivery.Complete" || !Is(row, "nativeTakeStore", true)) continue;
                double kg = Number(row, "kg");
                if (!Close(kg, known.Mass)) continue;
                credited.Add(observed.Sequence, new(Math.Max(0, kg - known.DonorCapacity), Math.Max(0, kg - known.ParcelCapacity)));
            }
        }
        return credited;
    }

    private static bool Close(double a, double b) => double.IsFinite(a) && double.IsFinite(b) && a > 0 && b > 0 &&
        Math.Abs(a - b) <= Math.Max(0.001, b * 0.0001);
}
