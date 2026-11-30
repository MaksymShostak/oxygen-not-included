#nullable enable
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Inspect the actual tile's single-material selection and a non-replacing site in the current fixture.</summary>
    internal sealed class StorageTileFixture
    {
        internal readonly BuildingComplete Building;
        internal readonly JObject Setup;
        private bool selected;

        private StorageTileFixture(BuildingComplete building, bool created)
        {
            Building = building;
            Setup = new JObject { ["created"] = created, ["siteVerified"] = created };
        }

        internal static StorageTileFixture Locate(JObject plan)
        {
            int world = (int)plan["world"]!, cell = (int)plan["cell"]!, id = (int)plan["binId"]!;
            if (ClusterManager.Instance.activeWorldId != world || !Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != world)
                throw new InvalidOperationException("The designated tile cell is outside the active fixture world.");
            var tiles = Components.BuildingCompletes.Items.Where(b => b != null && b.Def?.PrefabID == StorageTileConfig.ID &&
                StorageBinFixture.InWorld(b.gameObject, world, out _));
            bool create = (bool?)plan["placeTile"] == true;
            if (!create)
            {
                var existing = tiles.SingleOrDefault(b => Grid.PosToCell(b.gameObject) == cell && b.GetComponent<KPrefabID>().InstanceID == id)
                    ?? throw new InvalidOperationException("The measured Storage Tile is missing.");
                return new StorageTileFixture(existing, false);
            }
            var def = Assets.GetBuildingDef(StorageTileConfig.ID);
            if (id != -1 || (bool?)plan["enableCeramic"] != true || tiles.Any() || def == null || !CanPlace(def, cell, world))
                throw new InvalidOperationException("The authorized empty tile site no longer passes the native placement checks.");
            var tile = def.Build(cell, Orientation.Neutral, null!, def.DefaultElements(), 298.15f, false, -1f)?.GetComponent<BuildingComplete>();
            if (tile == null || tile.Def?.PrefabID != StorageTileConfig.ID || Grid.PosToCell(tile.gameObject) != cell)
                throw new InvalidOperationException("ONI did not create the requested Storage Tile.");
            return new StorageTileFixture(tile, true);
        }

        internal bool Prepare(JObject plan, Type limitType, Tag ceramic)
        {
            var tile = Building.gameObject.GetSMI<StorageTile.Instance>();
            var limit = Building.gameObject.GetComponent(limitType);
            var filter = Building.GetComponent<TreeFilterable>();
            int id = Building.GetComponent<KPrefabID>().InstanceID;
            if (id < 0 || tile == null || limit == null || filter == null || !Components.BuildingCompletes.Items.Contains(Building)) return false;
            bool effective = tile.TargetTag == ceramic && filter.AcceptedTags.Count == 1 && filter.ContainsTag(ceramic) && !tile.IsPendingChange;
            if (!selected)
            {
                bool needsRequest = tile.TargetTag != ceramic;
                if (!effective && ((bool?)plan["enableCeramic"] != true || Building.GetComponent<Storage>().MassStored() > 0))
                    throw new InvalidOperationException("The tile cannot switch material within the authorized fixture settings.");
                // Equal nonzero bounds are the product's empty enabled interval. This prevents native fetch
                // assignments during the material switch, before the trial's worker observers are installed.
                limitType.GetMethod("SetLowLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { 1 });
                limitType.GetMethod("SetHighLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { 1 });
                int setupLow = (int)limitType.GetProperty("LowLimit")!.GetValue(limit);
                int setupHigh = (int)limitType.GetProperty("HighLimit")!.GetValue(limit);
                if (setupLow != 1 || setupHigh != 1) throw new InvalidOperationException("The tile did not hold deliveries during material selection.");
                Setup["setupLowK"] = setupLow; Setup["setupHighK"] = setupHigh;
                Setup["id"] = id; Setup["initialEffective"] = effective; Setup["selectionRequested"] = needsRequest;
                Setup["initiallyPendingCeramic"] = !needsRequest && tile.IsPendingChange;
                selected = true;
                // This is the same native action invoked by SingleItemSelectionSideScreen.ItemRowClicked.
                // The tile's normal game state machine and Duplicants carry out any pending switch.
                if (needsRequest) tile.SetTargetItem(ceramic);
            }
            if (tile.TargetTag != ceramic || filter.AcceptedTags.Count != 1 || !filter.ContainsTag(ceramic) || tile.IsPendingChange) return false;
            Setup["settledTime"] = GameClock.Instance.GetTimeAsDouble();
            return true;
        }

        /// <summary>Reduce the verified loose source once while the tile's empty interval still holds all delivery jobs.</summary>
        internal void ReduceColdControl(JObject adjustment, Pickupable source, int world)
        {
            var element = source.GetComponent<PrimaryElement>();
            var tile = Building.gameObject.GetSMI<StorageTile.Instance>();
            var storage = Building.GetComponent<Storage>();
            float requested = (float)adjustment["afterKg"]!, before = element.Mass;
            float free = Mathf.Min(storage.RemainingCapacity(), tile.UserMaxCapacity - tile.AmountStored);
            if (Setup["coldControl"] != null || source.storage != null || element.ElementID != SimHashes.Ceramic ||
                !StorageBinFixture.InWorld(source.gameObject, world, out int cell) || before != (float)adjustment["beforeKg"]! ||
                !(requested > 0 && requested < before && requested < free))
                throw new InvalidOperationException("The cold pile or tile capacity differs from the measured preparation.");
            int id = source.KPrefabID.InstanceID;
            float kelvin = element.Temperature;
            float reservedBefore = source.ReservedAmount, availableBefore = source.UnreservedFetchAmount;
            var receipt = new JObject { ["status"] = "not-applied", ["source"] = id, ["world"] = world, ["cell"] = cell,
                ["beforeKg"] = before, ["requestedKg"] = requested, ["afterKg"] = before, ["kelvin"] = kelvin, ["tileFreeKg"] = free,
                ["reservedBefore"] = reservedBefore, ["unreservedBeforeKg"] = availableBefore, ["time"] = GameClock.Instance.GetTimeAsDouble() };
            Setup["coldControl"] = receipt;
            if (reservedBefore != 0 || availableBefore != before)
                throw new InvalidOperationException($"Cold pile {id} has a native reservation or unavailable mass ({reservedBefore:R} reserved, {availableBefore:R} kg available of {before:R} kg).");
            // Fixture preparation only. ONI still creates every measured pickup and delivery.
            receipt["status"] = "attempted";
            receipt["afterKg"] = JValue.CreateNull();
            try { element.Mass = requested; }
            finally
            {
                if (element != null) receipt["afterKg"] = element.Mass;
                if (source != null)
                {
                    receipt["reservedAfter"] = source.ReservedAmount;
                    receipt["unreservedAfterKg"] = source.UnreservedFetchAmount;
                }
            }
            if (element == null || source == null || element.Mass != requested || element.Temperature != kelvin ||
                source.ReservedAmount != 0 || source.UnreservedFetchAmount != requested ||
                source.storage != null || source.KPrefabID.InstanceID != id ||
                !StorageBinFixture.InWorld(source.gameObject, world, out int afterCell) || afterCell != cell)
                throw new InvalidOperationException("The cold pile changed identity, temperature or position during preparation.");
            receipt["status"] = "applied";
        }

        internal static JObject Observe(BuildingComplete building, Type limitType, Tag ceramic)
        {
            var tile = building.gameObject.GetSMI<StorageTile.Instance>();
            var storage = building.GetComponent<Storage>();
            int cell = Grid.PosToCell(building.gameObject);
            var facts = Material(building, ceramic);
            facts["definition"] = building.Def.PrefabID; facts["id"] = building.GetComponent<KPrefabID>().InstanceID;
            facts["cell"] = cell; facts["world"] = (int)Grid.WorldIdx[cell]; facts["hasLimit"] = building.gameObject.GetComponent(limitType) != null;
            facts["storedKg"] = storage == null ? -1 : storage.MassStored();
            facts["freeKg"] = tile == null || storage == null ? 0 : Mathf.Max(0, Mathf.Min(storage.RemainingCapacity(), tile.UserMaxCapacity - tile.AmountStored));
            return facts;
        }

        internal static JObject Material(BuildingComplete building, Tag ceramic)
        {
            var tile = building.gameObject.GetSMI<StorageTile.Instance>();
            var filter = building.GetComponent<TreeFilterable>();
            var accepted = filter?.AcceptedTags;
            return new JObject { ["targetTag"] = tile == null ? null : tile.TargetTag.Name,
                ["pending"] = tile == null || accepted == null || accepted.Count != 1 || tile.IsPendingChange,
                ["acceptsCeramic"] = filter != null && filter.ContainsTag(ceramic),
                ["acceptedTags"] = accepted == null ? new JArray() : JArray.FromObject(accepted.Take(2).Select(tag => tag.Name).ToArray()) };
        }

        internal static int FindPlacementCell(int world, int near)
        {
            var def = Assets.GetBuildingDef(StorageTileConfig.ID);
            if (def == null || !Grid.IsValidCell(near)) return -1;
            Grid.CellToXY(near, out int x, out int y);
            // Prefer a nearby, floor-level tile a Duplicant can approach. ONI still decides reachability.
            foreach (int dy in new[] { 0, 1, -1 })
            for (int distance = 1; distance <= 8; distance++)
            foreach (int direction in new[] { 1, -1 })
            {
                int nx = x + direction * distance, ny = y + dy;
                if (nx < 0 || nx >= Grid.WidthInCells || ny < 1 || ny >= Grid.HeightInCells - 2) continue;
                int cell = Grid.XYToCell(nx, ny);
                if (Grid.Solid[Grid.CellBelow(cell)] && !Grid.Solid[Grid.CellAbove(cell)] && CanPlace(def, cell, world)) return cell;
            }
            return -1;
        }

        internal static bool CanPlace(BuildingDef def, int cell, int world)
        {
            if (def.PrefabID != StorageTileConfig.ID || def.WidthInCells != 1 || def.HeightInCells != 1 ||
                !Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != world || Grid.Solid[cell] || def.BuildingPreview == null) return false;
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
                if (Grid.Objects[cell, layer] != null) return false;
            if (Components.LiveMinionIdentities.Items.Any(worker => worker != null && Grid.PosToCell(worker.gameObject) == cell)) return false;
            return def.IsValidPlaceLocation(def.BuildingPreview, Grid.CellToPosCBC(cell, Grid.SceneLayer.Building),
                Orientation.Neutral, false, out _) && def.IsValidBuildLocation(def.BuildingPreview, cell, Orientation.Neutral, false, out _);
        }
    }
}
