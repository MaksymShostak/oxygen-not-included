#nullable enable
using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Read native roles at explicit fixture boundaries without enumerating the world every frame.</summary>
    internal static class StorageBinFixture
    {
        internal static JObject Capture(Assembly product, int world)
        {
            var limits = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var low = limits.GetProperty("LowLimit") ?? throw new MissingMemberException("TemperatureLimit.LowLimit");
            var high = limits.GetProperty("HighLimit") ?? throw new MissingMemberException("TemperatureLimit.HighLimit");
            var ceramic = ElementLoader.FindElementByHash(SimHashes.Ceramic).tag;
            var examples = new JArray();
            JObject? selected = null;
            var otherStorage = new JArray();
            var tiles = new JArray();
            int tileCount = 0;
            int bins = 0, eligible = 0, allWorldBins = 0, allWorldBuildings = 0;
            foreach (var building in Components.BuildingCompletes.Items)
            {
                if (building == null || !building.gameObject.activeInHierarchy || building.Def == null) continue;
                allWorldBuildings++;
                var key = building.GetComponent<KPrefabID>();
                string definition = building.Def.PrefabID;
                bool standard = definition == StorageLockerConfig.ID;
                if (standard) allWorldBins++;
                if (key == null || !InWorld(building.gameObject, world, out int cell)) continue;
                if (!standard)
                {
                    if (definition == StorageTileConfig.ID)
                    {
                        tileCount++;
                        if (tiles.Count < 8) tiles.Add(StorageTileFixture.Observe(building, limits, ceramic));
                    }
                    if (otherStorage.Count < 8 && building.GetComponent<StorageLocker>() != null)
                        otherStorage.Add(new JObject { ["definition"] = definition, ["cell"] = cell, ["id"] = key.InstanceID });
                    continue;
                }
                bins++;
                var storage = building.GetComponent<Storage>();
                var locker = building.GetComponent<StorageLocker>();
                var filter = building.GetComponent<TreeFilterable>();
                var limit = building.gameObject.GetComponent(limits);
                bool accepts = filter != null && filter.ContainsTag(ceramic);
                float free = storage == null || locker == null ? 0 : Mathf.Max(0,
                    Mathf.Min(storage.RemainingCapacity(), locker.UserMaxCapacity - storage.MassStored()));
                var facts = new JObject { ["id"] = key.InstanceID, ["cell"] = cell, ["world"] = world,
                    ["definition"] = definition, ["prefabTag"] = key.PrefabTag.Name,
                    ["acceptsCeramic"] = accepts, ["hasLimit"] = limit != null, ["freeKg"] = free,
                    ["sweepOnly"] = storage != null && storage.GetOnlyFetchMarkedItems(),
                    ["ceramicKg"] = storage == null ? 0 : storage.GetMassAvailable(SimHashes.Ceramic),
                    ["lowK"] = limit == null ? JValue.CreateNull() : new JValue((int)low.GetValue(limit)),
                    ["highK"] = limit == null ? JValue.CreateNull() : new JValue((int)high.GetValue(limit)) };
                if (examples.Count < 8) examples.Add(facts);
                if (accepts && limit != null && free > 0 && key.InstanceID >= 0) { selected = facts; eligible++; }
            }

            int workers = 0, allWorkers = 0;
            foreach (var minion in Components.LiveMinionIdentities.Items)
            {
                if (minion == null || !minion.gameObject.activeInHierarchy) continue;
                allWorkers++;
                if (InWorld(minion.gameObject, world, out _)) workers++;
            }

            int sources = 0;
            double totalKg = 0;
            var sourceExamples = new JArray();
            Pickupable? cold = null, hot = null;
            float coldK = float.PositiveInfinity, hotK = float.NegativeInfinity;
            foreach (var item in Components.Pickupables.Items)
            {
                if (item == null || item.storage != null || item.KPrefabID == null || !item.gameObject.activeInHierarchy ||
                    !InWorld(item.gameObject, world, out _)) continue;
                var element = item.GetComponent<PrimaryElement>();
                if (element == null || element.ElementID != SimHashes.Ceramic || element.Mass <= 0) continue;
                float kelvin = element.Temperature;
                if (float.IsInfinity(kelvin) || float.IsNaN(kelvin)) throw new InvalidOperationException("Non-finite ceramic temperature.");
                sources++;
                totalKg += element.Mass;
                if (sourceExamples.Count < 8) sourceExamples.Add(Source(item));
                if (kelvin < coldK || (kelvin == coldK && cold != null && item.KPrefabID.InstanceID < cold.KPrefabID.InstanceID))
                { cold = item; coldK = kelvin; }
                if (kelvin > hotK || (kelvin == hotK && hot != null && item.KPrefabID.InstanceID < hot.KPrefabID.InstanceID))
                { hot = item; hotK = kelvin; }
            }
            return new JObject { ["world"] = world, ["time"] = GameClock.Instance.GetTimeAsDouble(), ["liveDuplicants"] = workers,
                ["allWorldLiveDuplicants"] = allWorkers, ["allWorldStandardBins"] = allWorldBins,
                ["allWorldCompletedBuildings"] = allWorldBuildings, ["otherStorageExamples"] = otherStorage,
                ["bins"] = bins, ["eligibleBins"] = eligible, ["binExamples"] = examples,
                ["eligibleBin"] = eligible == 1 ? (JToken?)selected : JValue.CreateNull(),
                ["looseCeramicStacks"] = sources, ["looseCeramicKg"] = totalKg,
                ["tileCount"] = tileCount, ["tileExamples"] = tiles, ["suggestedTileCell"] = tileCount == 0 && cold != null
                    ? StorageTileFixture.FindPlacementCell(world, examples.Count > 0 ? (int)examples[0]!["cell"]! : Grid.PosToCell(cold.gameObject)) : -1,
                ["coldest"] = Source(cold), ["hottest"] = Source(hot), ["ceramicExamples"] = sourceExamples };
        }

        private static JToken Source(Pickupable? item)
        {
            if (item == null) return JValue.CreateNull();
            var element = item.GetComponent<PrimaryElement>();
            return new JObject { ["id"] = item.KPrefabID.InstanceID, ["cell"] = Grid.PosToCell(item.gameObject),
                ["kelvin"] = element.Temperature, ["kg"] = element.Mass };
        }

        internal static bool InWorld(GameObject item, int expected, out int cell)
        {
            cell = Grid.PosToCell(item);
            return cell >= 0 && cell < Grid.CellCount && Grid.WorldIdx[cell] == expected;
        }
    }
}
