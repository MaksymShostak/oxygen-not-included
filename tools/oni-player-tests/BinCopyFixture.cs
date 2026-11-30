#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>One newly placed standard bin and its independently observed native settings copies in a QA colony.</summary>
    internal sealed class BinCopyFixture
    {
        internal readonly BuildingComplete Source, Receiver;
        private readonly int low, high;
        private int rejectLow, rejectHigh;
        internal readonly JObject Facts;

        private BinCopyFixture(BuildingComplete source, BuildingComplete receiver, int world, int low, int high)
        {
            Source = source; Receiver = receiver; this.low = low; this.high = high;
            Facts = new JObject { ["definition"] = receiver.Def.PrefabID, ["world"] = world,
                ["sourceId"] = source.GetComponent<KPrefabID>().InstanceID, ["sourceCell"] = Grid.PosToCell(source.gameObject),
                ["receiverCell"] = Grid.PosToCell(receiver.gameObject), ["boundedCopy"] = false, ["disabledCopy"] = false };
        }

        internal static BinCopyFixture Place(JObject plan)
        {
            int world = (int)plan["world"]!, cell = (int)plan["cell"]!, id = (int)plan["binId"]!, cold = (int)plan["coldCell"]!;
            if (ClusterManager.Instance.activeWorldId != world) throw new InvalidOperationException("The selected world is unavailable.");
            var source = Components.BuildingCompletes.Items.SingleOrDefault(b => b != null && b.Def?.PrefabID == StorageLockerConfig.ID &&
                StorageBinFixture.InWorld(b.gameObject, world, out int position) && position == cell && b.GetComponent<KPrefabID>().InstanceID == id)
                ?? throw new InvalidOperationException("The original standard bin is missing.");
            var def = source.Def;
            int location = FindFreeSite(def, cell, cold, world);
            if (location < 0) throw new InvalidOperationException("No safe supported site for a second standard bin near the fixture.");
            // The retail sandbox building spawner uses this native creation path. This is fixture setup only.
            var built = def.Build(location, Orientation.Neutral, null!, def.DefaultElements(), 298.15f, false, -1f);
            var receiver = built == null ? null : built.GetComponent<BuildingComplete>();
            if (receiver == null || receiver == source || receiver.Def?.PrefabID != StorageLockerConfig.ID ||
                !StorageBinFixture.InWorld(built!, world, out int actual) || actual != location)
                throw new InvalidOperationException("The native placement did not return the designated new standard bin.");
            return new BinCopyFixture(source, receiver, world, (int)plan["lowK"]!, (int)plan["highK"]!);
        }

        private static int FindFreeSite(BuildingDef def, int original, int cold, int world)
        {
            Grid.CellToXY(original, out int x, out int y);
            Grid.CellToXY(cold, out int sourceX, out int sourceY);
            int outward = x >= sourceX ? 1 : -1;
            int originalDistance = Math.Abs(x - sourceX) + Math.Abs(y - sourceY);
            var occupiedByWorker = new HashSet<int>(Components.LiveMinionIdentities.Items.Where(d => d != null)
                .Select(d => Grid.PosToCell(d.gameObject)));
            foreach (int dy in new[] { 0, 1, -1 })
            foreach (int sign in new[] { outward, -outward })
            for (int distance = 1; distance <= 12; distance++)
            {
                int nx = x + sign * distance, ny = y + dy;
                if (nx < 0 || nx >= Grid.WidthInCells || ny < 0 || ny >= Grid.HeightInCells ||
                    Math.Abs(nx - sourceX) + Math.Abs(ny - sourceY) <= originalDistance) continue;
                int site = Grid.XYToCell(nx, ny);
                var cells = def.PlacementOffsets.Select(offset => Grid.OffsetCell(site, offset)).ToArray();
                if (cells.Length == 0 || cells.Any(c => !Grid.IsValidCell(c) || Grid.WorldIdx[c] != world || Grid.Solid[c] ||
                    Grid.Objects[c, (int)def.ObjectLayer] != null)) continue;
                if (cells.Any(occupiedByWorker.Contains)) continue;
                var preview = def.BuildingPreview;
                if (preview != null && def.IsValidPlaceLocation(preview, Grid.CellToPosCBC(site, Grid.SceneLayer.Building),
                    Orientation.Neutral, false, out _) &&
                    def.IsValidBuildLocation(preview, site, Orientation.Neutral, false, out _)) return site;
            }
            return -1;
        }

        internal bool IsSpawned(Type component) => Receiver != null &&
            Components.BuildingCompletes.Items.Contains(Receiver) && Receiver.GetComponent<KPrefabID>().InstanceID >= 0 &&
            Receiver.gameObject.GetComponent(component) != null;

        internal void CopyBounded(Type type, int coldK, int hotK, bool sweepIntermediate)
        {
            var source = Source.gameObject.GetComponent(type); var receiver = Receiver.gameObject.GetComponent(type);
            rejectLow = sweepIntermediate ? high : coldK + 1; rejectHigh = hotK;
            if (rejectLow >= rejectHigh) throw new InvalidOperationException("There is no separate temperature interval for the first destination.");
            Facts["receiverId"] = Receiver.GetComponent<KPrefabID>().InstanceID;
            Facts["receiverBeforeHigh"] = Value(type, receiver, "HighLimit");
            Facts["sourceCopyLow"] = Value(type, source, "LowLimit"); Facts["sourceCopyHigh"] = Value(type, source, "HighLimit");
            Facts["boundedCopy"] = Copy("bounded");
            Facts["copiedLow"] = Value(type, receiver, "LowLimit"); Facts["copiedHigh"] = Value(type, receiver, "HighLimit");
            SetSource(type, source, rejectLow, rejectHigh);
            Facts["sourceAfterLow"] = Value(type, source, "LowLimit"); Facts["sourceAfterHigh"] = Value(type, source, "HighLimit");
            Facts["independentLow"] = Value(type, receiver, "LowLimit"); Facts["independentHigh"] = Value(type, receiver, "HighLimit");
            if ((int)Facts["receiverBeforeHigh"]! == high || !(bool)Facts["boundedCopy"]! ||
                Value(type, receiver, "LowLimit") != low || Value(type, receiver, "HighLimit") != high ||
                Value(type, source, "LowLimit") != rejectLow || Value(type, source, "HighLimit") != rejectHigh)
                throw new InvalidOperationException("Native bounded copy or independent receiver settings were not established.");
        }

        internal void CopyDisabled(Type type)
        {
            var source = Source.gameObject.GetComponent(type); var receiver = Receiver.gameObject.GetComponent(type);
            SetSource(type, source, low, 0);
            Facts["clearSourceLow"] = Value(type, source, "LowLimit");
            Facts["clearSourceHigh"] = Value(type, source, "HighLimit");
            Facts["disabledCopy"] = Copy("disabled");
            Facts["clearedLow"] = Value(type, receiver, "LowLimit"); Facts["clearedHigh"] = Value(type, receiver, "HighLimit");
            SetSource(type, source, rejectLow, rejectHigh);
            Facts["sourceAfterClearLow"] = Value(type, source, "LowLimit"); Facts["sourceAfterClearHigh"] = Value(type, source, "HighLimit");
            Facts["independentClearedLow"] = Value(type, receiver, "LowLimit");
            Facts["independentClearedHigh"] = Value(type, receiver, "HighLimit");
        }

        private bool Copy(string stage)
        {
            var sourceFilter = Source.GetComponent<TreeFilterable>(); var receiverFilter = Receiver.GetComponent<TreeFilterable>();
            var expected = new HashSet<Tag>(receiverFilter.AcceptedTags) { ElementLoader.FindElementByHash(SimHashes.Ceramic).tag };
            if (!expected.SetEquals(sourceFilter.AcceptedTags))
                throw new InvalidOperationException("Copy Settings would change ordinary materials beyond the authorized Ceramic tag.");
            JArray Tags(TreeFilterable target) => JArray.FromObject(target.AcceptedTags.Select(t => t.Name).OrderBy(t => t, StringComparer.Ordinal).ToArray());
            var filters = new JObject { ["sourceBefore"] = Tags(sourceFilter), ["receiverBefore"] = Tags(receiverFilter) };
            var result = CopyBuildingSettings.ApplyCopy(Receiver.GetComponent<KPrefabID>(), Source.gameObject,
                Source.GetComponent<KPrefabID>(), Source.GetComponent<CopyBuildingSettings>());
            if (!expected.SetEquals(sourceFilter.AcceptedTags) || !expected.SetEquals(receiverFilter.AcceptedTags))
                throw new InvalidOperationException("The ordinary material filters differ from the authorized copy.");
            Facts["ordinaryFiltersVerified"] = true;
            filters["sourceAfter"] = Tags(sourceFilter); filters["receiverAfter"] = Tags(receiverFilter);
            Facts[stage + "Filters"] = filters;
            return result;
        }

        private static int Value(Type type, Component value, string property) => (int)type.GetProperty(property)!.GetValue(value);

        private static void SetSource(Type type, Component value, int minimum, int maximum)
        {
            type.GetMethod("SetLowLimit", new[] { typeof(int) })!.Invoke(value, new object[] { minimum });
            type.GetMethod("SetHighLimit", new[] { typeof(int) })!.Invoke(value, new object[] { maximum });
        }
    }
}
