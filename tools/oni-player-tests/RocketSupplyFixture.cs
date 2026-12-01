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
            if (fixture.VerifyReloadedFilter) fixture.SupplyCraft = craft;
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
            var loose = Components.Pickupables.Items.Where(p => p != null && p.storage == null && p.KPrefabID != null &&
                p.GetComponent<Clearable>() != null && p.PrimaryElement != null && p.PrimaryElement.Element.IsSolid &&
                !float.IsNaN(p.PrimaryElement.Temperature) && !float.IsInfinity(p.PrimaryElement.Temperature) &&
                p.KPrefabID.PrefabTag == p.PrimaryElement.Element.tag)
                .ToArray();
            var candidates = loose.Where(p => !automaticTags.Contains(p.KPrefabID.PrefabTag) && p.UnreservedFetchAmount > 0 &&
                StorageBinFixture.InWorld(p.gameObject, world, out _))
                .OrderByDescending(p => filter.ContainsTag(p.KPrefabID.PrefabTag))
                .ThenBy(p => (p.transform.position - target.transform.position).sqrMagnitude).ThenBy(p => p.KPrefabID.InstanceID);
            bool InRange(Pickupable p) => (int)p.PrimaryElement.Temperature >= low && (int)p.PrimaryElement.Temperature < high;
            var allowed = candidates.Where(InRange);
            Pickupable? source, excluded = null;
            if (fixture.VerifyReloadedFilter)
            {
                // Leave headroom for the negative control after the in-range source is consumed.
                var locker = target.GetComponent<StorageLocker>();
                float free = Math.Min(target.RemainingCapacity(), isTile && tileState != null
                    ? tileState.MaxCapacity - tileState.AmountStored : (locker?.UserMaxCapacity ?? 0) - target.MassStored());
                int outside = (int)Facts["outsideWorld"]!;
                // A worker can already carry stock from the exterior when assigned the interior fetch.
                // Count competing loose stacks in both linked worlds before preferring a material.
                var stock = loose.Where(p => StorageBinFixture.InWorld(p.gameObject, world, out _) ||
                    (isTile && StorageBinFixture.InWorld(p.gameObject, outside, out _))).ToLookup(p => p.KPrefabID.PrefabTag);
                var groups = candidates.GroupBy(p => p.KPrefabID.PrefabTag).OrderBy(g => stock[g.Key].Count())
                    .ThenBy(g => stock[g.Key].Sum(p => p.PrimaryElement.Mass)).ThenBy(g => g.Key.Name, StringComparer.Ordinal);
                source = null;
                foreach (var group in groups)
                {
                    excluded = group.FirstOrDefault(p => !InRange(p));
                    if (excluded != null && (source = group.FirstOrDefault(p => InRange(p) && p.PrimaryElement.Mass < free)) != null)
                        break;
                    excluded = null;
                    if (!fixture.PrepareRefusalPiles) continue;
                    source = group.FirstOrDefault(p => InRange(p) && p.ReservedAmount == 0 && p.UnreservedFetchAmount == p.PrimaryElement.Mass &&
                        p.PrimaryElement.Mass >= 10 && p.PrimaryElement.Mass - 5 < free && high + 8 < p.PrimaryElement.Element.highTemp - 1);
                    if (source != null)
                    {
                        var receipt = new JObject();
                        choice["preparation"] = receipt;
                        excluded = PrepareExcludedSplit(source, world, high + 8, receipt);
                        break;
                    }
                }
                if (source == null || excluded == null)
                {
                    choice["issue"] = "No eligible loose same-element pair and remaining storage headroom in this world.";
                    return;
                }
                choice["excluded"] = Source(excluded);
                choice["pairKind"] = choice["preparation"] == null ? "natural" : "prepared";
                choice["otherLooseStacks"] = stock[source.KPrefabID.PrefabTag].Count(p => p != source && p != excluded);
                choice["otherLooseKg"] = stock[source.KPrefabID.PrefabTag].Where(p => p != source && p != excluded).Sum(p => p.PrimaryElement.Mass);
                if (!CanPrepare()) throw new InvalidOperationException("The private filter pair no longer owns the grounded fixture.");
                StorageDeliveryTrial.MarkReloadSources(target, source, excluded);
            }
            else source = allowed.FirstOrDefault();
            if (source == null) { choice["issue"] = "No in-range loose raw material in this world."; return; }
            Tag tag = source.KPrefabID.PrefabTag;
            choice.Merge(Source(source));
            if (!CanPrepare()) throw new InvalidOperationException("The material selection no longer owns a grounded private rocket.");
            if (isTile)
            {
                if (tileState == null) throw new InvalidOperationException("The restored tile lacks its normal material control.");
                if (tileState.UserMaxCapacity < tileState.MaxCapacity) tileState.UserMaxCapacity = tileState.MaxCapacity;
            }
            if (fixture.VerifyReloadedFilter)
            {
                // The tile's maximum was only a selection bound. Measure the actual player setting before offering either pile.
                if (!CanPrepare()) throw new InvalidOperationException("The private grounded target changed before checking its capacity.");
                float? free = fixture.EffectiveFreeKg(target);
                choice["freeKg"] = free;
                if (!free.HasValue || free.Value <= source.PrimaryElement.Mass)
                {
                    choice["issue"] = "The restored target has insufficient effective capacity for the opposed material controls.";
                    return;
                }
                if (!isTile)
                {
                    if (target.GetOnlyFetchMarkedItems()) target.SetOnlyFetchMarkedItems(false);
                    if (target.GetOnlyFetchMarkedItems()) throw new InvalidOperationException("The private bin could not enable ordinary collection.");
                    choice["sweepOnly"] = false;
                }
                // Sweep eligibility branches before vanilla preconditions. Drive the ordinary fetch route with only the target's filter.
                if (!CanPrepare()) throw new InvalidOperationException("The private filter pair no longer owns the grounded fixture.");
                source.GetComponent<Clearable>().CancelClearing();
                if (!CanPrepare()) throw new InvalidOperationException("The private filter pair no longer owns the grounded fixture.");
                excluded!.GetComponent<Clearable>().CancelClearing();
                choice["offeredAt"] = GameClock.Instance.GetTimeAsDouble();
            }
            if (isTile)
            {
                if (tileState!.TargetTag != tag) tileState.SetTargetItem(tag);
            }
            else if (!filter.ContainsTag(tag)) filter.AddTagToFilter(tag);
            if (!fixture.VerifyReloadedFilter && CanPrepare()) source.GetComponent<Clearable>().MarkForClear(false, false);

            JObject Source(Pickupable item) => new JObject { ["source"] = item.KPrefabID.InstanceID, ["cell"] = Grid.PosToCell(item.gameObject),
                ["world"] = world, ["element"] = item.PrimaryElement.ElementID.ToString(), ["kelvin"] = item.PrimaryElement.Temperature,
                ["availableKg"] = item.UnreservedFetchAmount };
        }

        private Pickupable PrepareExcludedSplit(Pickupable source, int world, float wantedK, JObject receipt)
        {
            const float kg = 5;
            var element = source.PrimaryElement;
            int id = source.KPrefabID.InstanceID, cell = Grid.PosToCell(source.gameObject);
            float before = element.Mass, originalK = element.Temperature;
            receipt["source"] = id; receipt["cell"] = cell; receipt["world"] = world;
            receipt["time"] = GameClock.Instance.GetTimeAsDouble(); receipt["beforeKg"] = before;
            receipt["beforeK"] = originalK; receipt["reservedBefore"] = source.ReservedAmount;
            receipt["status"] = "not-applied";
            if (!CanPrepare() || source.storage != null || id < 0 || !StorageBinFixture.InWorld(source.gameObject, world, out _) ||
                float.IsNaN(before) || float.IsInfinity(before) || before < 2 * kg || source.ReservedAmount != 0 || source.UnreservedFetchAmount != before ||
                float.IsNaN(originalK) || float.IsInfinity(originalK) || wantedK >= element.Element.highTemp - 1)
                throw new InvalidOperationException("The designated private material is no longer an unreserved solid suitable for splitting.");
            receipt["status"] = "attempted";
            var split = source.Take(kg);
            if (!CanPrepare() || split == null || split == source || split.storage != null || split.KPrefabID == null ||
                split.KPrefabID.InstanceID < 0 || split.KPrefabID.InstanceID == id || split.PrimaryElement.ElementID != element.ElementID ||
                split.PrimaryElement.Mass != kg || split.PrimaryElement.Temperature != originalK || split.ReservedAmount != 0 ||
                !StorageBinFixture.InWorld(split.gameObject, world, out int splitCell) || splitCell != cell)
                throw new InvalidOperationException("The native split did not produce the designated private refusal pile.");
            var heated = split.PrimaryElement;
            receipt["split"] = split.KPrefabID.InstanceID; receipt["splitBeforeK"] = heated.Temperature;
            heated.Temperature = wantedK;
            receipt["afterKg"] = element.Mass; receipt["afterK"] = element.Temperature; receipt["reservedAfter"] = source.ReservedAmount;
            receipt["splitKg"] = heated.Mass; receipt["splitAfterK"] = heated.Temperature; receipt["splitReserved"] = split.ReservedAmount;
            if (!CanPrepare() || Math.Abs(before - element.Mass - heated.Mass) > 0.01f || element.Temperature != originalK ||
                heated.Temperature != wantedK || source.ReservedAmount != 0 || split.ReservedAmount != 0 ||
                source.UnreservedFetchAmount != element.Mass || split.UnreservedFetchAmount != kg)
                throw new InvalidOperationException("The private split's measured mass, reservation or temperature did not reconcile.");
            receipt["status"] = "applied";
            return split;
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
