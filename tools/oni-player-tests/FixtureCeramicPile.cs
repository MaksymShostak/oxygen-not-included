#nullable enable
using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    /// <summary>Bind a loose ceramic pile by saved identity and prepare only unreserved mass on the private colony.</summary>
    internal static class FixtureCeramicPile
    {
        internal static Pickupable Find(int id, int cell, int world)
        {
            var p = Components.Pickupables.Items.SingleOrDefault(item => item != null && item.KPrefabID != null && item.KPrefabID.InstanceID == id);
            if (p == null || p.storage != null || !StorageBinFixture.InWorld(p.gameObject, world, out int actual) || actual != cell ||
                p.GetComponent<PrimaryElement>()?.ElementID != SimHashes.Ceramic || p.GetComponent<PrimaryElement>().Mass <= 0 ||
                p.GetComponent<Clearable>() == null) throw new InvalidOperationException("A designated loose ceramic source changed.");
            return p;
        }

        // A null requested mass observes an unchanged source. An attempted write remains visible even if a game callback fails.
        internal static void Prepare(Pickupable source, int world, float original, float? requested, JObject receipt)
        {
            var element = source.GetComponent<PrimaryElement>();
            if (source.storage != null || element.ElementID != SimHashes.Ceramic || !StorageBinFixture.InWorld(source.gameObject, world, out int cell))
                throw new InvalidOperationException("The selected ceramic pile is no longer loose in the fixture world.");
            var id = source.KPrefabID.InstanceID;
            float before = element.Mass, kelvin = element.Temperature, reserved = source.ReservedAmount, available = source.UnreservedFetchAmount;
            receipt["source"] = id; receipt["cell"] = cell; receipt["world"] = world; receipt["kelvin"] = kelvin;
            receipt["time"] = GameClock.Instance.GetTimeAsDouble(); receipt["status"] = "not-applied";
            receipt["beforeKg"] = before; receipt["afterKg"] = before; receipt["reservedBefore"] = reserved; receipt["unreservedBeforeKg"] = available;
            if (before != original || reserved != 0 || available != before || (requested.HasValue && !(requested.Value > 0 && requested.Value < before)))
                throw new InvalidOperationException($"Cold or control pile {id} differs from its unreserved inventory: {before:R} kg, {available:R} kg available, {reserved:R} reserved.");
            if (!requested.HasValue)
            {
                receipt["reservedAfter"] = reserved; receipt["unreservedAfterKg"] = available; receipt["status"] = "observed";
                return;
            }
            receipt["requestedKg"] = requested.Value; receipt["afterKg"] = JValue.CreateNull(); receipt["status"] = "attempted";
            try { element.Mass = requested.Value; }
            finally
            {
                if (element != null) receipt["afterKg"] = element.Mass;
                if (source != null) { receipt["reservedAfter"] = source.ReservedAmount; receipt["unreservedAfterKg"] = source.UnreservedFetchAmount; }
            }
            if (element == null || source == null || element.Mass != requested || element.Temperature != kelvin || source.ReservedAmount != 0 ||
                source.UnreservedFetchAmount != requested || source.storage != null || source.KPrefabID.InstanceID != id ||
                !StorageBinFixture.InWorld(source.gameObject, world, out int afterCell) || afterCell != cell)
                throw new InvalidOperationException("The ceramic pile changed identity, temperature, mass or availability during preparation.");
            receipt["status"] = "applied";
        }
    }
}
