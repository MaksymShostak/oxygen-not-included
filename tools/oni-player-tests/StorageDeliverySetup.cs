#nullable enable
using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    internal delegate void ObservePickupAssignment(FetchChore chore, Chore.Precondition.Context context,
        GameObject worker, int workerId, double time, bool hotRefusedAtAssignment);

    /// <summary>The caller selects the bin operation independently of optional assignment recording.</summary>
    internal sealed class StorageDeliverySetup
    {
        internal static StorageDeliverySetup Configure { get; } = new StorageDeliverySetup(false, null);
        internal bool InspectRestored { get; }
        internal ObservePickupAssignment? ObserveAssignment { get; }

        private StorageDeliverySetup(bool inspectRestored, ObservePickupAssignment? observe)
        {
            InspectRestored = inspectRestored;
            ObserveAssignment = observe;
        }

        internal static StorageDeliverySetup ForMoono(string stage, ObservePickupAssignment? observe) => stage switch
        {
            "delivery" => new StorageDeliverySetup(false, observe),
            "reload" => new StorageDeliverySetup(true, observe),
            _ => throw new InvalidOperationException("The selected stage cannot start a delivery.")
        };

        /// <summary>Check restored settings before installing hooks. Only configuration returns work for after installation.</summary>
        internal System.Action? Prepare(JObject plan, bool copy, bool tile, bool acceptsCeramic, object limit,
            System.Action onConfigured, System.Action addCeramic)
        {
            if (InspectRestored && (copy || tile || (bool?)plan["enableCeramic"] == true ||
                (bool?)plan["addFallback"] == true || (int?)plan["fallbackSourceId"] >= 0 ||
                (bool?)plan["isStorageTile"] == true || (bool?)plan["placeTile"] == true || plan["coldControl"] is JObject))
                throw new InvalidOperationException("A restored bin cannot request setup changes.");
            if (!acceptsCeramic && (InspectRestored || tile || (bool?)plan["enableCeramic"] != true))
                throw new InvalidOperationException("The destination excludes ceramic.");

            var type = limit.GetType();
            int low = (int)plan["lowK"]!, high = (int)plan["highK"]!;
            void ReadBack()
            {
                if ((int)type.GetProperty("LowLimit")!.GetValue(limit) != low || (int)type.GetProperty("HighLimit")!.GetValue(limit) != high)
                    throw new InvalidOperationException("The building did not apply the bounded range.");
            }
            if (InspectRestored)
            {
                ReadBack();
                return null;
            }
            return () =>
            {
                type.GetMethod("SetLowLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { low });
                type.GetMethod("SetHighLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { high });
                ReadBack();
                onConfigured();
                if (!acceptsCeramic) addCeramic();
            };
        }
    }
}
