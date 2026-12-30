#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>CHECK-02 staging on the guarded, paused private Blueprints load. No save or simulation steps.</summary>
    internal sealed class WorkshopColdRoom
    {
        private const int Anchor = 137495;
        private const float Cold = 253.15f, Hot = 368.15f;
        private readonly System.Action guard;
        private readonly int[] floor, wheat;
        private int[] ladder = Array.Empty<int>();
        private BuildingComplete bin = null!;
        private Pickupable cold = null!, hot = null!;
        private readonly List<GameObject> plants = new List<GameObject>();
        private static Tag Dirt => ElementLoader.FindElementByHash(SimHashes.Dirt).tag;

        internal int Cell { get; }
        internal string Stage { get; private set; } = "room-anchor";

        internal WorkshopColdRoom(System.Action guard)
        {
            this.guard = guard;
            Check();
            Components.BuildingCompletes.Items.Single(b => b != null && b.gameObject.activeInHierarchy &&
                b.Def?.PrefabID == StorageLockerConfig.ID && StorageBinFixture.InWorld(b.gameObject, 0, out int c) && c == Anchor);
            Cell = At(0, 7);
            floor = Enumerable.Range(-6, 15).Select(x => At(x, 6)).ToArray();
            wheat = new[] { Cell - 5, Cell - 4, Cell - 3 };
        }

        private void Check()
        {
            guard();
            if (ClusterManager.Instance.activeWorldId != 0) throw new InvalidOperationException("Workshop world changed.");
        }

        private static int At(int dx, int dy) => Grid.OffsetCell(Anchor, new CellOffset(dx, dy));

        private static bool Vacant(int cell)
        {
            if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != 0 || !Grid.IsVisible(cell) || Grid.Solid[cell]) return false;
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
                if (Grid.Objects[cell, layer] != null) return false;
            return true;
        }

        private static GameObject Build(string prefab, int cell)
        {
            var def = Assets.GetBuildingDef(prefab);
            if (!Vacant(cell)) throw new InvalidOperationException("Workshop placement is obstructed.");
            return def.Build(cell, Orientation.Neutral, null!, def.DefaultElements(), Cold, false, -1f);
        }

        private static Pickupable Pile(int cell, float temperature, float offsetX = 0f)
        {
            if (!Vacant(cell)) throw new InvalidOperationException("Workshop source is obstructed.");
            // The paused scene shows the spawn position before gravity settles the pile.
            var position = Grid.CellToPosCCC(cell, Grid.SceneLayer.Ore) + new Vector3(offsetX, -0.18f, 0f);
            return ElementLoader.FindElementByHash(SimHashes.Dirt).substance.SpawnResource(
                position, 200f, temperature, byte.MaxValue, 0, true, true, false)
                .GetComponent<Pickupable>();
        }

        internal IEnumerable<int> StageRoom()
        {
            Check();
            Stage = "room-clearance";
            if (bin != null || floor.Any(c => !Vacant(c) || !Vacant(Grid.CellAbove(c)) || !Vacant(Grid.CellAbove(Grid.CellAbove(c)))))
                throw new InvalidOperationException("Workshop platform is obstructed.");
            Stage = "room-access";
            foreach (int x in new[] { -7, 9 })
            {
                var cells = Enumerable.Range(0, 8).Select(y => At(x, y)).ToArray();
                if (!Grid.Solid[Grid.CellBelow(cells[0])] || !cells.All(Vacant) || !Vacant(Grid.CellAbove(cells.Last()))) continue;
                ladder = cells;
                break;
            }
            if (ladder.Length == 0) throw new InvalidOperationException("No clear ladder from the original floor.");
            Stage = "room-floor";
            foreach (int c in floor) Build(TileConfig.ID, c);
            foreach (int c in ladder) Build(LadderConfig.ID, c);
            for (int i = 0; i < 30; i++)
            {
                yield return i;
                Check();
                if (Supported()) break;
            }
            if (!Supported()) throw new InvalidOperationException("Workshop platform did not spawn.");

            Stage = "room-bin";
            bin = Build(StorageLockerConfig.ID, Cell).GetComponent<BuildingComplete>();
            Stage = "room-wheat";
            foreach (int c in wheat)
            {
                const Grid.SceneLayer layer = Grid.SceneLayer.BuildingFront;
                var plant = GameUtil.KInstantiate(Assets.GetPrefab(ColdWheatConfig.ID), Grid.CellToPosCBC(c, layer), layer);
                plant.GetComponent<PrimaryElement>().Temperature = Cold;
                plant.SetActive(true);
                plants.Add(plant);
            }
            Stage = "room-dirt";
            cold = Pile(Cell - 2, Cold);
            hot = Pile(Cell + 2, Hot, offsetX: 0.23f);
            Stage = "room-spawn";
            for (int i = 0; i < 30; i++)
            {
                yield return i;
                Check();
                if (Components.BuildingCompletes.Items.Contains(bin) && Components.Pickupables.Items.Contains(cold) &&
                    Components.Pickupables.Items.Contains(hot) && plants.All(p => p.GetComponent<KPrefabID>().InstanceID >= 0)) break;
                if (i == 29) throw new InvalidOperationException("Workshop occupants did not spawn.");
            }
            Stage = "room-settings";
            foreach (var plant in plants) plant.GetComponent<Growing>().OverrideMaturityLevel(0.8f);
            if (!DiscoveredResources.Instance.IsDiscovered(Dirt)) DiscoveredResources.Instance.Discover(Dirt);
            bin.GetComponent<TreeFilterable>().UpdateFilters(new HashSet<Tag>());
            bin.GetComponent<StorageLocker>().UserMaxCapacity = 1000f;
            bin.GetComponent<Prioritizable>().SetMasterPriority(new PrioritySetting(PriorityScreen.PriorityClass.basic, 9));
            Facts(false);
        }

        // SimCellOccupier queues terrain changes. Observe actual completed tiles while the simulation stays paused.
        private static bool Complete(int cell, string prefab)
        {
            var obj = Grid.Objects[cell, (int)Assets.GetBuildingDef(prefab).TileLayer];
            return obj != null && obj.activeInHierarchy && obj.GetComponent<BuildingComplete>()?.Def.PrefabID == prefab &&
                Grid.PosToCell(obj) == cell && Grid.WorldIdx[cell] == 0;
        }

        private bool Supported() => floor.All(c => Grid.Foundation[c] && Complete(c, TileConfig.ID)) &&
            ladder.All(c => Complete(c, LadderConfig.ID)) && Grid.Solid[Grid.CellBelow(ladder[0])];

        internal void EnableDirt()
        {
            Facts(false);
            Stage = "room-enable";
            bin.GetComponent<TreeFilterable>().AddTagToFilter(Dirt);
            Facts(true);
        }

        private static JObject Source(Pickupable pile, int expected, float temperature)
        {
            var element = pile.GetComponent<PrimaryElement>();
            int id = pile.KPrefabID.InstanceID;
            if (id < 0 || pile.storage != null || !pile.gameObject.activeInHierarchy ||
                !StorageBinFixture.InWorld(pile.gameObject, 0, out int cell) || cell != expected ||
                element.ElementID != SimHashes.Dirt || element.Mass != 200f || Mathf.Abs(element.Temperature - temperature) > 0.01f)
                throw new InvalidOperationException("Workshop Dirt source changed.");
            return new JObject { ["id"] = id, ["cell"] = cell, ["massKg"] = element.Mass,
                ["temperatureK"] = element.Temperature, ["element"] = element.ElementID.ToString() };
        }

        internal JObject Facts(bool dirtEnabled)
        {
            Check();
            Stage = "room-support";
            if (!Supported() || plants.Where((p, i) => p == null || !p.activeInHierarchy ||
                Grid.PosToCell(p) != wheat[i] || !p.GetComponent<Growing>().IsWildPlanted()).Any())
                throw new InvalidOperationException("Workshop platform or wild Sleet Wheat changed.");
            Stage = "room-target";
            var priority = bin.GetComponent<Prioritizable>().GetMasterPriority();
            var tags = bin.GetComponent<TreeFilterable>().AcceptedTags;
            float capacity = bin.GetComponent<StorageLocker>().UserMaxCapacity, stored = bin.GetComponent<Storage>().MassStored();
            int id = bin.GetComponent<KPrefabID>().InstanceID;
            if (id < 0 || !bin.gameObject.activeInHierarchy || bin.Def.PrefabID != StorageLockerConfig.ID ||
                !StorageBinFixture.InWorld(bin.gameObject, 0, out int cell) || cell != Cell || stored != 0f || capacity != 1000f ||
                priority.priority_class != PriorityScreen.PriorityClass.basic || priority.priority_value != 9 ||
                tags.Count != (dirtEnabled ? 1 : 0) || tags.Contains(Dirt) != dirtEnabled)
                throw new InvalidOperationException("Workshop bin changed.");
            Stage = "room-sources";
            if (cold.KPrefabID.InstanceID == hot.KPrefabID.InstanceID) throw new InvalidOperationException("Workshop sources merged.");
            if (!dirtEnabled && (cold.ReservedAmount != 0f || cold.UnreservedFetchAmount != 200f ||
                hot.ReservedAmount != 0f || hot.UnreservedFetchAmount != 200f))
                throw new InvalidOperationException("Workshop Dirt sources must be fully available before enabling delivery.");
            return new JObject
            {
                ["world"] = Grid.WorldIdx[cell], ["anchorCell"] = Anchor, ["cell"] = cell, ["binId"] = id,
                ["prefab"] = bin.Def.PrefabID, ["priority"] = priority.priority_value, ["capacityKg"] = capacity,
                ["storedKg"] = stored, ["dirtEnabled"] = tags.Contains(Dirt), ["filterCount"] = tags.Count,
                ["floorCells"] = new JArray(floor), ["ladderCells"] = new JArray(ladder), ["wheatCells"] = new JArray(wheat),
                ["cold"] = Source(cold, Cell - 2, Cold), ["hot"] = Source(hot, Cell + 2, Hot)
            };
        }
    }
}
