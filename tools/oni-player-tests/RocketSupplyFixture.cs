#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Prepare only existing material and one crew member after the restored private targets have been observed.</summary>
    internal sealed class RocketSupplyFixture
    {
        private readonly SaveReloadFixture fixture;
        private readonly Func<bool> owns;
        private readonly Storage bin, tile;
        private Clustercraft? craft;
        private MinionIdentity? worker;
        private int inside;
        internal readonly JObject Facts = new JObject();

        internal RocketSupplyFixture(SaveReloadFixture fixture, Func<bool> owns)
        {
            this.fixture = fixture; this.owns = owns;
            bin = fixture.BinStorage ?? throw new InvalidOperationException("The restored bin is unavailable.");
            tile = fixture.TileStorage ?? throw new InvalidOperationException("The restored tile is unavailable.");
        }

        private bool CanPrepare() => owns() && craft != null && craft.Status == Clustercraft.CraftStatus.Grounded &&
            !craft.ModuleInterface.IsLaunchRequested() && (bool?)Facts["groundedThroughout"] == true;

        internal void Prepare()
        {
            if (!owns()) throw new InvalidOperationException("The private boarding permit is no longer live.");
            inside = Grid.WorldIdx[Grid.PosToCell(tile.gameObject)];
            var world = ClusterManager.Instance.GetWorld(inside);
            craft = Components.Clustercrafts.Items.Single(c => c != null && world != null && world.IsModuleInterior &&
                ReferenceEquals(c.ModuleInterface?.GetInteriorWorld(), world));
            var capsule = craft.ModuleInterface.GetPassengerModule();
            var door = capsule.GetComponent<ClustercraftExteriorDoor>();
            if (craft.Status != Clustercraft.CraftStatus.Grounded || craft.ModuleInterface.IsLaunchRequested() || door == null || !door.HasTargetWorld() ||
                !ReferenceEquals(door.GetTargetWorld(), world) || door.GetInteriorDoor() == null)
                throw new InvalidOperationException("No grounded, connected passenger capsule is available.");
            var outer = door.GetComponent<NavTeleporter>();
            int outsideCell = outer.GetCell(), insideCell = door.TargetCell();
            int outside = Grid.WorldIdx[outsideCell];
            if (outside == inside || Grid.WorldIdx[insideCell] != inside)
                throw new InvalidOperationException("The boarding door does not link the expected different worlds.");
            Facts["craftId"] = craft.GetComponent<KPrefabID>().InstanceID;
            Facts["tileId"] = tile.GetComponent<KPrefabID>().InstanceID;
            Facts["outsideWorld"] = outside; Facts["insideWorld"] = inside;
            Facts["outsideCell"] = outsideCell; Facts["insideCell"] = insideCell;
            Facts["groundedThroughout"] = true;
            var group = capsule.GetComponent<AssignmentGroupController>();
            var otherGroups = Components.Clustercrafts.Items.Where(c => c != null && c != craft)
                .Select(c => c.ModuleInterface?.GetPassengerModule()?.GetComponent<AssignmentGroupController>()).Where(g => g != null).ToArray();
            worker = Components.LiveMinionIdentities.Items.Where(m => m != null && StorageBinFixture.InWorld(m.gameObject, outside, out _) &&
                m.assignableProxy.Get() != null && m.GetComponent<Navigator>()?.CanReach(outsideCell) == true &&
                !otherGroups.Any(g => g!.CheckMinionIsMember(m.assignableProxy.Get())))
                .OrderByDescending(m => group.CheckMinionIsMember(m.assignableProxy.Get()))
                .ThenBy(m => (m.transform.position - capsule.transform.position).sqrMagnitude).ThenBy(m => m.GetComponent<KPrefabID>().InstanceID).FirstOrDefault();
            if (worker == null) throw new InvalidOperationException("No available Duplicant can reach the exterior boarding door.");
            var proxy = worker.assignableProxy.Get();
            int members = group.GetMembers().Count;
            bool assigned = group.CheckMinionIsMember(proxy);
            Facts["worker"] = worker.GetComponent<KPrefabID>().InstanceID;
            Facts["initialMembers"] = members; Facts["alreadyAssigned"] = assigned;
            Facts["startedAt"] = GameClock.Instance.GetTimeAsDouble();
            if (!assigned)
            {
                // Changing the roster refreshes other passenger modules. An existing boarding or launch request could redirect their crew.
                var passengers = Components.Clustercrafts.Items.Where(c => c != null && c.Status == Clustercraft.CraftStatus.Grounded)
                    .Select(c => c.ModuleInterface?.GetPassengerModule()?.GetComponent<PassengerRocketModule>());
                if (passengers.Any(p => p != null && p.ShouldCrewGetIn()))
                    throw new InvalidOperationException("Another active crew order prevents a single-worker roster edit.");
                if (!CanPrepare()) throw new InvalidOperationException("The private grounded roster is no longer available.");
                group.SetMember(proxy, true);
            }
            Facts["assignedMembers"] = group.GetMembers().Count;
            if (!group.CheckMinionIsMember(proxy) || group.GetMembers().Count != members + (assigned ? 0 : 1))
                throw new InvalidOperationException("The native capsule roster did not confirm the single crew assignment.");
            // The capsule's group command can eject existing occupants. Address the native Move To order solely to this Duplicant.
            var move = worker.gameObject.GetSMI<MoveToLocationMonitor.Instance>();
            if (move == null || !worker.GetComponent<Navigator>().CanReach(insideCell)) throw new InvalidOperationException("The assigned Duplicant cannot walk to the interior door.");
            if (!CanPrepare()) throw new InvalidOperationException("The private boarding request expired.");
            move.MoveToLocation(insideCell); Facts["order"] = "move-one";
            SelectMaterial(bin, false);
        }

        private void SelectMaterial(Storage target, bool isTile)
        {
            int world = Grid.WorldIdx[Grid.PosToCell(target.gameObject)];
            var (low, high) = fixture.Bounds(target);
            var filter = target.GetComponent<TreeFilterable>();
            var tileState = isTile ? target.gameObject.GetSMI<StorageTile.Instance>() : null;
            var choice = new JObject { ["world"] = world, ["id"] = target.GetComponent<KPrefabID>().InstanceID,
                ["initialStoredKg"] = target.MassStored(), ["lowK"] = low, ["highK"] = high };
            Facts[isTile ? "tileSource" : "binSource"] = choice;
            // Only loose, unreserved raw solids already in the target world and already within its restored interval are eligible.
            var automaticTags = new HashSet<Tag>();
            if (!isTile)
            {
                int cell = Grid.PosToCell(target.gameObject);
                var servingArms = Components.BuildingCompletes.Items.Where(b => b != null && StorageBinFixture.InWorld(b.gameObject, world, out _))
                    .Select(b => b.GetComponent<SolidTransferArm>()).Where(a => a != null && a.IsCellReachable(cell)).ToArray();
                if (servingArms.Length > 0)
                    foreach (var item in Components.Pickupables.Items)
                    {
                        if (item == null || item.KPrefabID == null) continue;
                        var location = item.storage == null ? item.gameObject : item.storage.gameObject;
                        if (StorageBinFixture.InWorld(location, world, out int sourceCell) && servingArms.Any(a => a.IsCellReachable(sourceCell)))
                            automaticTags.Add(item.KPrefabID.PrefabTag);
                    }
                choice["servingTransferArms"] = servingArms.Length;
                choice["automaticMaterialTags"] = automaticTags.Count;
            }
            var source = Components.Pickupables.Items.Where(p => p != null && p.storage == null && p.KPrefabID != null &&
                p.GetComponent<Clearable>() != null && p.PrimaryElement != null && p.PrimaryElement.Element.IsSolid &&
                p.KPrefabID.PrefabTag == p.PrimaryElement.Element.tag && !automaticTags.Contains(p.KPrefabID.PrefabTag) && p.UnreservedFetchAmount > 0 &&
                StorageBinFixture.InWorld(p.gameObject, world, out _) && (int)p.PrimaryElement.Temperature >= low && (int)p.PrimaryElement.Temperature < high)
                .OrderByDescending(p => filter.ContainsTag(p.KPrefabID.PrefabTag))
                .ThenBy(p => (p.transform.position - target.transform.position).sqrMagnitude).ThenBy(p => p.KPrefabID.InstanceID).FirstOrDefault();
            if (source == null) { choice["issue"] = "No in-range loose raw material in this world."; return; }
            Tag tag = source.KPrefabID.PrefabTag;
            choice["source"] = source.KPrefabID.InstanceID; choice["cell"] = Grid.PosToCell(source.gameObject);
            choice["element"] = source.PrimaryElement.ElementID.ToString(); choice["kelvin"] = source.PrimaryElement.Temperature;
            choice["availableKg"] = source.UnreservedFetchAmount;
            if (!CanPrepare()) throw new InvalidOperationException("The material selection no longer owns a grounded private rocket.");
            if (isTile)
            {
                if (tileState == null) throw new InvalidOperationException("The restored tile lacks its normal material control.");
                if (tileState.UserMaxCapacity < tileState.MaxCapacity) tileState.UserMaxCapacity = tileState.MaxCapacity;
                if (tileState.TargetTag != tag) tileState.SetTargetItem(tag);
            }
            else if (!filter.ContainsTag(tag)) filter.AddTagToFilter(tag);
            if (CanPrepare()) source.GetComponent<Clearable>().MarkForClear(false, false);
        }

        internal bool HasSelectedDeposits(IEnumerable<JToken> transfers)
        {
            if (Facts["enteredAt"] == null || Facts["tileSource"]?["element"] == null || Facts["binSource"]?["element"] == null) return false;
            bool At(JToken t, string source) => (int?)t["binId"] == (int?)Facts[source]!["id"] && (string?)t["element"] == (string?)Facts[source]!["element"];
            bool Traced(JToken t) => (int?)t["worker"] >= 0 && (int?)t["chore"] >= 0 && (bool?)t["nativeTakeStore"] == true &&
                (int?)t["workerWorldAtDeposit"] == (int?)t["world"];
            return transfers.Any(t => At(t, "binSource") && Traced(t)) && transfers.Any(t => At(t, "tileSource") && Traced(t) &&
                (double?)t["time"] >= (double?)Facts["enteredAt"]);
        }

        // Only the chosen worker, capsule and tile are sampled repeatedly. Fetch observers independently witness the actual deposits.
        internal void Observe()
        {
            if (craft == null || worker == null || Facts["order"] == null) return;
            if (craft.Status != Clustercraft.CraftStatus.Grounded || craft.ModuleInterface.IsLaunchRequested()) Facts["groundedThroughout"] = false;
            if (!CanPrepare()) return;
            if (Facts["enteredAt"] == null && StorageBinFixture.InWorld(worker.gameObject, inside, out int cell))
            {
                Facts["enteredAt"] = GameClock.Instance.GetTimeAsDouble();
                Facts["enteredCell"] = cell;
                UnityEngine.Debug.Log("[ONI Player Tests] observed assigned Duplicant inside the grounded rocket");
                // The native selector can create a fetch immediately. Offer it only after the assigned worker has entered.
                try { SelectMaterial(tile, true); }
                catch (InvalidOperationException ex) { Facts["issue"] = ex.Message; }
            }
        }
    }
}
