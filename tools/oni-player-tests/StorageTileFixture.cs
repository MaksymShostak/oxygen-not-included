#nullable enable
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Inspect the actual tile's single-material selection and a non-replacing site in the current fixture.</summary>
    internal static class StorageTileFixture
    {
        internal static JObject Observe(BuildingComplete building, Type limitType, Tag ceramic)
        {
            var tile = building.gameObject.GetSMI<StorageTile.Instance>();
            var filter = building.GetComponent<TreeFilterable>();
            var storage = building.GetComponent<Storage>();
            int cell = Grid.PosToCell(building.gameObject);
            return new JObject { ["definition"] = building.Def.PrefabID, ["id"] = building.GetComponent<KPrefabID>().InstanceID,
                ["cell"] = cell, ["world"] = (int)Grid.WorldIdx[cell], ["hasLimit"] = building.gameObject.GetComponent(limitType) != null,
                ["targetTag"] = tile == null ? null : tile.TargetTag.Name, ["pending"] = tile == null || tile.IsPendingChange,
                ["acceptsCeramic"] = filter != null && filter.ContainsTag(ceramic),
                ["storedKg"] = storage == null ? -1 : storage.MassStored(), ["freeKg"] = tile == null || storage == null ? 0 :
                    Mathf.Max(0, Mathf.Min(storage.RemainingCapacity(), tile.UserMaxCapacity - tile.AmountStored)) };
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
