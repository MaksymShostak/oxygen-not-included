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
        private const float SettleSeconds = 5;
        private const int MaximumHoldSamples = 720;
        private readonly SaveReloadFixture fixture;
        private readonly Func<bool> owns;
        private readonly Storage bin, tile;
        private Clustercraft? craft;
        private MinionIdentity? worker;
        private readonly List<StagedPair> staged = new List<StagedPair>(2);
        private readonly List<AbsorbGuard> absorbGuards = new List<AbsorbGuard>(4);
        private readonly List<ThermalHold> thermalHolds = new List<ThermalHold>(2);
        private readonly JArray guardDispositions = new JArray();
        private int guardsApplied, guardsReleased, guardsGone;
        private double tileRetryUntil, nextTileRetry;
        private int tileStagingTries;
        private int inside;
        internal readonly JObject Facts = new JObject();
        internal bool StagingGuardsReleased => absorbGuards.Count == 0;

        private sealed class ThermalHold
        {
            internal readonly AbsorbGuard Guard;
            internal readonly int Cell;
            internal readonly SimHashes Element;
            internal readonly float Kelvins;
            internal readonly double StartedAt;
            internal readonly JObject Facts;
            internal int Count;
            internal double LastTick;

            internal ThermalHold(AbsorbGuard guard, int cell, SimHashes element, float kelvins, double time)
            {
                Guard = guard; Cell = cell; Element = element; Kelvins = kelvins; StartedAt = time;
                Facts = new JObject { ["startedAt"] = time, ["appliedK"] = kelvins, ["count"] = 0 };
            }
        }

        private sealed class AbsorbGuard
        {
            internal readonly Pickupable Parcel;
            internal readonly KPrefabID Prefab;
            internal readonly Game Game;
            internal readonly long Generation;
            internal readonly int Id, World;
            internal readonly JObject Disposition;

            internal AbsorbGuard(Pickupable parcel, Game game, long generation, int world, int target, string role)
            {
                Parcel = parcel; Prefab = parcel.KPrefabID; Game = game; Generation = generation;
                Id = Prefab.InstanceID; World = world;
                Disposition = new JObject { ["source"] = Id, ["world"] = world, ["targetId"] = target, ["role"] = role, ["status"] = "guarded" };
            }
        }

        private sealed class StagedPair
        {
            internal readonly Storage Target;
            internal readonly Pickupable Included, Excluded, Donor;
            internal readonly MinionIdentity Witness;
            internal readonly bool IsTile;
            internal readonly JObject Choice, Receipt;
            internal readonly float WallDeadline;

            internal StagedPair(Storage target, Pickupable included, Pickupable excluded, Pickupable donor,
                MinionIdentity witness, bool isTile, JObject choice, JObject receipt)
            {
                Target = target; Included = included; Excluded = excluded; Donor = donor;
                Witness = witness; IsTile = isTile; Choice = choice; Receipt = receipt;
                WallDeadline = Time.realtimeSinceStartup + SettleSeconds;
            }
        }

        internal RocketSupplyFixture(SaveReloadFixture fixture, Func<bool> owns)
        {
            this.fixture = fixture; this.owns = owns;
            bin = fixture.BinStorage ?? throw new InvalidOperationException("The restored bin is unavailable.");
            tile = fixture.TileStorage ?? throw new InvalidOperationException("The restored tile is unavailable.");
            if (fixture.StageRefusalPiles)
            {
                fixture.ReleaseStagedParcelAtNativeUse = ReleaseParcel;
                fixture.StopStagedThermalHold = StopThermalHold;
            }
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
            var servingArms = !isTile || fixture.StageRefusalPiles ? ServingArms(target, world) : Array.Empty<SolidTransferArm>();
            if (!isTile)
            {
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
            if (fixture.StageRefusalPiles)
            {
                StageMaterial(target, isTile, choice, candidates, servingArms, low, high);
                return;
            }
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
            }
            else source = allowed.FirstOrDefault();
            if (source == null) { choice["issue"] = "No in-range loose raw material in this world."; return; }
            OfferMaterial(target, isTile, choice, source, excluded);
        }

        private void OfferMaterial(Storage target, bool isTile, JObject choice, Pickupable source, Pickupable? excluded, Pickupable? donor = null)
        {
            var filter = target.GetComponent<TreeFilterable>();
            var tileState = isTile ? target.gameObject.GetSMI<StorageTile.Instance>() : null;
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
                if (fixture.StageRefusalPiles)
                {
                    if (!Guarded(source) || !Guarded(excluded))
                        throw new InvalidOperationException("The staged parcels no longer own their pre-fetch absorb guards.");
                }
                StorageDeliveryTrial.MarkReloadSources(target, source, excluded, donor);
                if (fixture.StageRefusalPiles)
                {
                    choice["preparation"]!["donorRegistered"] = donor != null;
                    choice["preparation"]!["guardsHeldAtOffer"] = true;
                }
                choice["offeredAt"] = GameClock.Instance.GetTimeAsDouble();
            }
            if (isTile)
            {
                if (tileState!.TargetTag != tag) tileState.SetTargetItem(tag);
            }
            else if (!filter.ContainsTag(tag)) filter.AddTagToFilter(tag);
            if (!fixture.VerifyReloadedFilter && CanPrepare()) source.GetComponent<Clearable>().MarkForClear(false, false);

        }

        private static JObject Source(Pickupable item)
        {
            int cell = Grid.PosToCell(item.gameObject);
            return new JObject { ["source"] = item.KPrefabID.InstanceID, ["cell"] = cell, ["world"] = (int)Grid.WorldIdx[cell],
                ["element"] = item.PrimaryElement.ElementID.ToString(), ["kelvin"] = item.PrimaryElement.Temperature,
                ["availableKg"] = item.UnreservedFetchAmount };
        }

        private static SolidTransferArm[] ServingArms(Storage target, int world)
        {
            int cell = Grid.PosToCell(target.gameObject);
            return Components.BuildingCompletes.Items.Where(b => b != null && StorageBinFixture.InWorld(b.gameObject, world, out _))
                .Select(b => b.GetComponent<SolidTransferArm>()).Where(a => a != null && a.IsCellReachable(cell)).ToArray();
        }

        private void StageMaterial(Storage target, bool isTile, JObject choice, IEnumerable<Pickupable> candidates,
            SolidTransferArm[] servingArms, int low, int high)
        {
            if (!CanPrepare() || low < 0 || high <= low) throw new InvalidOperationException("The owned restored target has no usable range.");
            int world = (int)choice["world"]!, exterior = (int)Facts["outsideWorld"]!, targetCell = Grid.PosToCell(target.gameObject);
            var tileState = isTile ? target.gameObject.GetSMI<StorageTile.Instance>() : null;
            float free = Math.Min(target.RemainingCapacity(), tileState != null
                ? tileState.MaxCapacity - tileState.AmountStored : fixture.EffectiveFreeKg(target) ?? 0);
            float includedK = low + (high - low) / 2;
            int Margin(Pickupable p) => (int)Math.Min(isTile ? 48 : 120, Math.Floor(p.PrimaryElement.Element.highTemp) - 6 - high);
            float ThermalResponse(Pickupable p)
            {
                var element = p.PrimaryElement.Element;
                return element.specificHeatCapacity > 0 && Finite(element.specificHeatCapacity) && Finite(element.thermalConductivity)
                    ? element.thermalConductivity / element.specificHeatCapacity : float.PositiveInfinity;
            }
            bool InRange(Pickupable p) => (int)p.PrimaryElement.Temperature >= low && (int)p.PrimaryElement.Temperature < high;
            var local = Components.LiveMinionIdentities.Items.Where(m => m != null && (!isTile || m == worker) &&
                StorageBinFixture.InWorld(m.gameObject, world, out _) && m.GetComponent<Navigator>() != null)
                .OrderBy(m => m.GetComponent<KPrefabID>().InstanceID).ToArray();
            var pickupables = Components.Pickupables.Items.Where(p => p != null && p.KPrefabID != null &&
                p.PrimaryElement != null && p.PrimaryElement.Mass > 0).ToArray();
            var eligibleMass = pickupables.Where(p => InRange(p) &&
                (StorageBinFixture.InWorld(p.storage == null ? p.gameObject : p.storage.gameObject, world, out _) ||
                    (isTile && StorageBinFixture.InWorld(p.storage == null ? p.gameObject : p.storage.gameObject, exterior, out _))))
                .GroupBy(p => p.KPrefabID.PrefabTag).ToDictionary(g => g.Key, g => g.Sum(p => p.PrimaryElement.Mass));
            float Competition(Pickupable p) => Math.Max(0, eligibleMass.TryGetValue(p.KPrefabID.PrefabTag, out float amount)
                ? amount - (InRange(p) ? 10 : 0) : 0);
            var filter = target.GetComponent<TreeFilterable>();
            var donor = candidates.Where(p => (isTile ? p.PrimaryElement.ElementID == SimHashes.Glass : Finite(ThermalResponse(p))) && p.ReservedAmount == 0 &&
                p.UnreservedFetchAmount == p.PrimaryElement.Mass && p.PrimaryElement.Mass > 10 &&
                includedK > p.PrimaryElement.Element.lowTemp + 1 && Margin(p) >= 24 &&
                filter != null && !filter.ContainsTag(p.KPrefabID.PrefabTag) && (isTile ? free > 5 : Competition(p) + 5 < free))
                .OrderBy(p => isTile ? 0f : ThermalResponse(p)).ThenBy(Competition).ThenBy(p => InRange(p))
                .ThenBy(p => p.KPrefabID.InstanceID).FirstOrDefault();
            if (donor == null)
            {
                choice["issue"] = isTile ? "No local unreserved Glass donor leaves headroom after competing stock." :
                    "No local unreserved donor leaves headroom after competing stock.";
                return;
            }
            int donorCell = Grid.PosToCell(donor.gameObject), margin = Margin(donor);
            var occupied = new HashSet<int>(pickupables.Where(p => p.storage == null).Select(p => Grid.PosToCell(p.gameObject)));
            foreach (var minion in Components.LiveMinionIdentities.Items)
                if (minion != null) occupied.Add(Grid.PosToCell(minion.gameObject));
            Grid.CellToXY(targetCell, out int x, out int y);
            int radiusX = isTile ? 12 : 18, radiusY = isTile ? 10 : 8;
            int supported = 0, occupiedCells = 0, armCells = 0;
            var cells = new List<int>();
            for (int dy = -radiusY; dy <= radiusY; dy++)
            for (int dx = -radiusX; dx <= radiusX; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= Grid.WidthInCells || ny >= Grid.HeightInCells) continue;
                int pos = Grid.XYToCell(nx, ny);
                if (pos == targetCell || pos == donorCell || !Supported(pos, world) || Grid.Element[pos].IsLiquid) continue;
                supported++;
                if (occupied.Contains(pos)) { occupiedCells++; continue; }
                if (servingArms.Any(arm => arm.IsCellReachable(pos))) { armCells++; continue; }
                // Native reach determines whether non-solid furniture leaves the floor usable.
                cells.Add(pos);
            }
            var eligible = cells.OrderBy(pos => Distance(targetCell, pos)).ThenBy(pos => pos).Take(96).ToArray();
            var reachable = local.Select(person => (person, cells: eligible.Where(person.GetComponent<Navigator>().CanReach).ToArray())).ToArray();
            choice["stagingGeometry"] = new JObject { ["radiusX"] = radiusX, ["radiusY"] = radiusY, ["supportedCells"] = supported,
                ["occupiedCells"] = occupiedCells, ["armReachableCells"] = armCells, ["servingArms"] = servingArms.Length,
                ["freeCells"] = cells.Count, ["consideredCells"] = eligible.Length, ["localWorkers"] = local.Length,
                ["reachableWorkers"] = reachable.Count(w => w.cells.Length >= 2),
                ["maximumReachableCells"] = reachable.Length == 0 ? 0 : reachable.Max(w => w.cells.Length) };
            var pair = (from witness in reachable
                        let person = witness.person
                        from first in witness.cells
                        from second in witness.cells
                        where InFetchArea(first, second)
                        let warmth = isTile ? 0f : Math.Min(high, Math.Min(Grid.Temperature[second], Grid.Temperature[Grid.CellBelow(second)]))
                        orderby warmth descending, Distance(Grid.PosToCell(person.gameObject), first), Distance(targetCell, first) + Distance(targetCell, second),
                            first, second, person.GetComponent<KPrefabID>().InstanceID
                        select (person, first, second)).FirstOrDefault();
            if (pair.person == null)
            {
                choice["issue"] = supported == 0 ? "No same-world supported floor cell was found in the staging neighborhood." :
                    eligible.Length < 2 ? "Fewer than two supported staging cells are free of occupants and serving transfer arms." :
                    reachable.All(w => w.cells.Length < 2) ? "No eligible local Duplicant can reach two supported staging cells." :
                    "No reachable pair is both separated and within the directed native fetch neighborhood.";
                return;
            }
            var receipt = new JObject { ["status"] = "attempted", ["source"] = donor.KPrefabID.InstanceID, ["cell"] = donorCell,
                ["world"] = world, ["donorWorld"] = (int)Grid.WorldIdx[donorCell], ["gridWidth"] = Grid.WidthInCells, ["time"] = GameClock.Instance.GetTimeAsDouble(),
                ["beforeKg"] = donor.PrimaryElement.Mass, ["beforeK"] = donor.PrimaryElement.Temperature,
                ["reservedBefore"] = donor.ReservedAmount, ["includedCell"] = pair.first, ["excludedCell"] = pair.second,
                ["localWorker"] = pair.person.GetComponent<KPrefabID>().InstanceID, ["targetId"] = (int)choice["id"]!,
                ["competingEligibleKg"] = Competition(donor),
                ["donorElement"] = donor.PrimaryElement.ElementID.ToString(),
                ["elementLowTransitionK"] = donor.PrimaryElement.Element.lowTemp, ["elementHighTransitionK"] = donor.PrimaryElement.Element.highTemp,
                ["exclusionMarginK"] = margin, ["thermalResponse"] = ThermalResponse(donor) };
            choice["preparation"] = receipt;
            choice["pairKind"] = "staged";
            Pickupable? included = null, excluded = null;
            try
            {
                included = PlaceParcel(donor, pair.first, world, includedK, receipt, "included");
                excluded = PlaceParcel(donor, pair.second, world, high + margin, receipt, "excluded");
                if (included == excluded || included.KPrefabID.InstanceID == excluded.KPrefabID.InstanceID)
                    throw new InvalidOperationException("The two staged parcels do not have distinct native identities.");
                receipt["donorAfterSplitK"] = donor.PrimaryElement.Temperature;
                if ((float)receipt["donorAfterSplitK"]! != (float)receipt["beforeK"]!)
                    throw new InvalidOperationException("The donor temperature changed during the immediate native split operations.");
                staged.Add(new StagedPair(target, included, excluded, donor, pair.person, isTile, choice, receipt));
            }
            catch
            {
                ReleaseParcel(included);
                ReleaseParcel(excluded);
                throw;
            }
        }

        private Pickupable PlaceParcel(Pickupable donor, int cell, int world, float kelvin, JObject receipt, string role)
        {
            if (!CanPrepare() || !Supported(cell, world) || donor.storage != null || donor.ReservedAmount != 0 ||
                donor.UnreservedFetchAmount != donor.PrimaryElement.Mass || donor.PrimaryElement.Mass <= 5)
                throw new InvalidOperationException("The authorized donor stock or staging cell changed.");
            float pileK = donor.PrimaryElement.Temperature;
            var parcel = donor.Take(5);
            if (!CanPrepare() || parcel == null || parcel == donor || parcel.storage != null || parcel.KPrefabID == null ||
                parcel.KPrefabID.InstanceID < 0 || parcel.PrimaryElement.ElementID != donor.PrimaryElement.ElementID ||
                parcel.PrimaryElement.Mass != 5 || parcel.PrimaryElement.Temperature != pileK || parcel.ReservedAmount != 0)
                throw new InvalidOperationException("Native splitting did not return a distinct unreserved 5 kg parcel.");
            receipt[role] = parcel.KPrefabID.InstanceID;
            receipt[role + "BeforeK"] = parcel.PrimaryElement.Temperature;
            // Protect only the newly created parcel during native cell-change, then remove the guard before normal fetching.
            try
            {
                GuardParcel(parcel, world, (int)receipt["targetId"]!, role);
                parcel.PrimaryElement.Temperature = kelvin;
                receipt[role + "AppliedK"] = parcel.PrimaryElement.Temperature;
                if ((float)receipt[role + "AppliedK"]! != kelvin)
                    throw new InvalidOperationException("The staged parcel did not take its prescribed temperature.");
                parcel.transform.SetPosition(Grid.CellToPosCBC(cell, Grid.SceneLayer.Ore));
            }
            catch { ReleaseParcel(parcel); throw; }
            return parcel;
        }

        private bool Guarded(Pickupable parcel) =>
            parcel.prevent_absorb_until_stored && absorbGuards.Any(g => ReferenceEquals(parcel, g.Parcel));

        private void GuardParcel(Pickupable parcel, int world, int target, string role)
        {
            var game = Game.Instance;
            long generation = (long?)fixture.Facts["reloaded"]?["generation"] ?? -1;
            if (!CanPrepare() || !fixture.IsExactReloadedScene(game, generation) || absorbGuards.Count >= 4 ||
                parcel.prevent_absorb_until_stored || !StorageBinFixture.InWorld(parcel.gameObject, world, out _))
                throw new InvalidOperationException("Cannot own a temporary absorb guard for this private parcel.");
            var guard = new AbsorbGuard(parcel, game, generation, world, target, role);
            absorbGuards.Add(guard);
            guardDispositions.Add(guard.Disposition);
            guardsApplied++;
            parcel.prevent_absorb_until_stored = true;
        }

        private void ReleaseParcel(Pickupable? parcel, string reason = "cleanup")
        {
            if (parcel != null) StopThermalHold(parcel, reason == "cleanup" ? "fixture-ended" : reason);
            var guard = absorbGuards.FirstOrDefault(g => ReferenceEquals(g.Parcel, parcel));
            if (guard != null) ReleaseParcel(guard, reason);
        }

        private void ReleaseParcel(AbsorbGuard guard, string reason)
        {
            var parcel = guard.Parcel;
            if (parcel == null)
            {
                guardsGone++;
                guard.Disposition["status"] = "gone";
                guard.Disposition["reason"] = reason;
                absorbGuards.Remove(guard);
                return;
            }
            try
            {
                if (!fixture.IsExactReloadedScene(guard.Game, guard.Generation) || !ReferenceEquals(parcel.KPrefabID, guard.Prefab) ||
                    parcel.KPrefabID.InstanceID != guard.Id || !StorageBinFixture.InWorld(parcel.gameObject, guard.World, out _)) return;
                if (parcel.prevent_absorb_until_stored) parcel.prevent_absorb_until_stored = false;
                guardsReleased++;
                guard.Disposition["status"] = "released";
                guard.Disposition["reason"] = reason;
                absorbGuards.Remove(guard);
            }
            catch (Exception) { /* An unresolved guard stays visible and prevents a clean acknowledgement. */ }
        }

        internal void ReleaseStagingGuards()
        {
            if (!fixture.StageRefusalPiles) return;
            foreach (var hold in thermalHolds.ToArray()) StopThermalHold(hold.Guard.Parcel, "fixture-ended");
            foreach (var guard in absorbGuards.ToArray()) ReleaseParcel(guard, "cleanup");
            Facts["stagingGuardCleanup"] = new JObject { ["applied"] = guardsApplied, ["released"] = guardsReleased,
                ["gone"] = guardsGone, ["remaining"] = absorbGuards.Count, ["items"] = guardDispositions.DeepClone() };
            fixture.ReleaseStagedParcelAtNativeUse = null;
            fixture.StopStagedThermalHold = null;
        }

        private void StopThermalHold(Pickupable? parcel, string reason)
        {
            var hold = thermalHolds.FirstOrDefault(h => ReferenceEquals(h.Guard.Parcel, parcel));
            if (hold == null) return;
            hold.Facts["stoppedAt"] = GameClock.Instance == null ? Math.Max(hold.StartedAt, hold.LastTick) : GameClock.Instance.GetTimeAsDouble();
            hold.Facts["stopReason"] = reason;
            thermalHolds.Remove(hold);
        }

        private void StartThermalHold(StagedPair pair, int cell)
        {
            if (!fixture.HoldRefusalTemperature) return;
            var guard = absorbGuards.SingleOrDefault(g => ReferenceEquals(g.Parcel, pair.Excluded));
            if (guard == null || thermalHolds.Count >= 2)
                throw new InvalidOperationException("The private excluded parcel cannot be held at its controlled temperature.");
            var hold = new ThermalHold(guard, cell, pair.Excluded.PrimaryElement.ElementID,
                (float)pair.Receipt["excludedAppliedK"]!, GameClock.Instance.GetTimeAsDouble());
            pair.Receipt["excludedThermalHold"] = hold.Facts;
            thermalHolds.Add(hold);
            UpdateThermalHold(hold, hold.StartedAt);
        }

        private void UpdateThermalHold(ThermalHold hold, double now)
        {
            var parcel = hold.Guard.Parcel;
            if (!CanPrepare() || parcel == null || !fixture.IsExactReloadedScene(hold.Guard.Game, hold.Guard.Generation) ||
                !ReferenceEquals(parcel.KPrefabID, hold.Guard.Prefab) || parcel.KPrefabID.InstanceID != hold.Guard.Id ||
                !Guarded(parcel) || parcel.storage != null || parcel.ReservedAmount != 0 || parcel.UnreservedFetchAmount != 5 ||
                parcel.PrimaryElement == null || parcel.PrimaryElement.Mass != 5 || parcel.PrimaryElement.ElementID != hold.Element ||
                !StorageBinFixture.InWorld(parcel.gameObject, hold.Guard.World, out int actual) ||
                actual != hold.Cell || parcel.GetCell() != hold.Cell || !Supported(hold.Cell, hold.Guard.World) || Grid.Element[hold.Cell].IsLiquid ||
                parcel.KPrefabID.HasTag(GameTags.MarkedForMove) || parcel.KPrefabID.HasTag(GameTags.Garbage))
            {
                StopThermalHold(parcel, "custody-lost");
                return;
            }
            if (hold.Count >= MaximumHoldSamples || now - hold.StartedAt >= fixture.ThermalHoldSeconds)
            {
                StopThermalHold(parcel, "hold-budget");
                return;
            }
            if (hold.Count > 0 && now <= hold.LastTick) return;
            // Only the exact private, unreserved, stationary excluded parcel is conditioned. No eligibility hook writes it.
            parcel.PrimaryElement.Temperature = hold.Kelvins;
            float actualK = parcel.PrimaryElement.Temperature;
            if (actualK != hold.Kelvins)
            {
                StopThermalHold(parcel, "custody-lost");
                return;
            }
            if (hold.Count == 0)
            {
                hold.Facts["firstTick"] = now;
                hold.Facts["firstFrame"] = Time.frameCount;
                hold.Facts["firstReadbackK"] = actualK;
            }
            hold.LastTick = now;
            hold.Facts["lastTick"] = now;
            hold.Facts["lastFrame"] = Time.frameCount;
            hold.Facts["lastReadbackK"] = actualK;
            hold.Facts["count"] = ++hold.Count;
        }

        private void ObserveStaged()
        {
            foreach (var pair in staged.ToArray())
            {
                var receipt = pair.Receipt;
                double now = GameClock.Instance.GetTimeAsDouble();
                if (!CanPrepare()) return;
                double started = (double)receipt["time"]!;
                bool expired = now - started >= SettleSeconds || Time.realtimeSinceStartup >= pair.WallDeadline;
                int world = (int)receipt["world"]!, includedCell = (int)receipt["includedCell"]!, excludedCell = (int)receipt["excludedCell"]!;
                if (pair.Included == null || pair.Excluded == null || pair.Donor == null || pair.Witness == null)
                {
                    ReleaseParcel(pair.Included);
                    ReleaseParcel(pair.Excluded);
                    pair.Choice["issue"] = "A staged parcel, donor or local witness disappeared before native cell registration.";
                    staged.Remove(pair);
                    continue;
                }
                if (expired || now <= started || pair.Included.GetCell() != includedCell || pair.Excluded.GetCell() != excludedCell)
                {
                    if (!expired) continue;
                    receipt["includedNativeCell"] = pair.Included.GetCell();
                    receipt["excludedNativeCell"] = pair.Excluded.GetCell();
                    pair.Choice["issue"] = now <= started ? "No native simulation tick advanced before the staging deadline." :
                        "The staged pickups did not both register in their assigned native cells before the staging deadline.";
                    ReleaseParcel(pair.Included);
                    ReleaseParcel(pair.Excluded);
                    staged.Remove(pair);
                    continue;
                }
                receipt["includedNativeCell"] = pair.Included.GetCell(); receipt["excludedNativeCell"] = pair.Excluded.GetCell();
                int donorAfterCell = Grid.PosToCell(pair.Donor.gameObject);
                receipt["donorAfterCell"] = donorAfterCell;
                receipt["donorAfterWorld"] = Grid.IsValidCell(donorAfterCell) ? (int)Grid.WorldIdx[donorAfterCell] : -1;
                receipt["donorLoose"] = pair.Donor.storage == null;
                receipt["donorUnreservedKg"] = pair.Donor.UnreservedFetchAmount;
                receipt["afterKg"] = pair.Donor.PrimaryElement.Mass; receipt["afterK"] = pair.Donor.PrimaryElement.Temperature;
                receipt["reservedAfter"] = pair.Donor.ReservedAmount; receipt["settledAt"] = now;
                var nav = pair.Witness.GetComponent<Navigator>();
                bool local = StorageBinFixture.InWorld(pair.Witness.gameObject, world, out _);
                var arms = ServingArms(pair.Target, world);
                var occupied = new HashSet<int>(Components.Pickupables.Items.Where(p => p != null && p.storage == null &&
                    p != pair.Included && p != pair.Excluded).Select(p => Grid.PosToCell(p.gameObject)));
                foreach (var minion in Components.LiveMinionIdentities.Items)
                    if (minion != null) occupied.Add(Grid.PosToCell(minion.gameObject));
                bool Measure(Pickupable parcel, int cell, string role)
                {
                    var element = parcel.PrimaryElement;
                    receipt[role + "Kg"] = element.Mass; receipt[role + "AfterK"] = element.Temperature;
                    receipt[role + "Reserved"] = parcel.ReservedAmount;
                    receipt[role + "Marked"] = parcel.KPrefabID.HasTag(GameTags.Garbage) || parcel.KPrefabID.HasTag(GameTags.MarkedForMove);
                    receipt[role + "Supported"] = Supported(cell, world);
                    receipt[role + "Reachable"] = local && nav != null && nav.CanReach(cell);
                    receipt[role + "ArmFree"] = !arms.Any(arm => arm.IsCellReachable(cell));
                    receipt[role + "OccupancyFree"] = !occupied.Contains(cell);
                    receipt[role + "Guarded"] = parcel.prevent_absorb_until_stored;
                    receipt[role + "AmbientK"] = Grid.Temperature[cell];
                    receipt[role + "FloorK"] = Grid.Temperature[Grid.CellBelow(cell)];
                    receipt[role + "Liquid"] = Grid.Element[cell].IsLiquid;
                    float measuredK = element.Temperature;
                    int low = (int)pair.Choice["lowK"]!, high = (int)pair.Choice["highK"]!;
                    bool rightTemperature = Finite(measuredK) && (role == "included" ? (int)measuredK >= low && (int)measuredK < high : (int)measuredK >= high);
                    return parcel.KPrefabID.InstanceID == (int)receipt[role]! && parcel.storage == null && Grid.PosToCell(parcel.gameObject) == cell &&
                        element.Mass == 5 && rightTemperature &&
                        element.ElementID == pair.Donor.PrimaryElement.ElementID && parcel.ReservedAmount == 0 && parcel.UnreservedFetchAmount == 5 &&
                        (bool?)receipt[role + "Marked"] == false && (bool?)receipt[role + "Supported"] == true && (bool?)receipt[role + "Reachable"] == true &&
                        (bool?)receipt[role + "ArmFree"] == true && (bool?)receipt[role + "OccupancyFree"] == true &&
                        (bool?)receipt[role + "Guarded"] == true && (bool?)receipt[role + "Liquid"] == false;
                }
                // Native Split inherits any clearing status. Cancel marks on the two new objects, never on the donor.
                pair.Included.GetComponent<Clearable>().CancelClearing();
                if (!CanPrepare()) return;
                pair.Excluded.GetComponent<Clearable>().CancelClearing();
                bool included = Measure(pair.Included, includedCell, "included"), excluded = Measure(pair.Excluded, excludedCell, "excluded");
                if (!CanPrepare()) return;
                staged.Remove(pair);
                if (!included || !excluded || !Guarded(pair.Included) || !Guarded(pair.Excluded) ||
                    pair.Donor.KPrefabID.InstanceID != (int)receipt["source"]! ||
                    (int)receipt["donorAfterCell"]! != (int)receipt["cell"]! ||
                    (int)receipt["donorAfterWorld"]! != world || (bool?)receipt["donorLoose"] != true ||
                    Math.Abs((float)receipt["beforeKg"]! - (float)receipt["afterKg"]! - 10) > 0.01f ||
                    !Finite((float)receipt["afterK"]!) || pair.Donor.ReservedAmount != 0)
                {
                    ReleaseParcel(pair.Included);
                    ReleaseParcel(pair.Excluded);
                    pair.Choice["issue"] = "Native settlement did not preserve the staged parcel identities, positions, temperatures and donor balance.";
                    continue;
                }
                receipt["status"] = "applied";
                pair.Choice["excluded"] = Source(pair.Excluded);
                int donorK = (int)pair.Donor.PrimaryElement.Temperature, originalK = (int)(float)receipt["beforeK"]!;
                int minimum = (int)pair.Choice["lowK"]!, maximum = (int)pair.Choice["highK"]!;
                Pickupable? alternate = donorK >= minimum && donorK < maximum && originalK >= minimum && originalK < maximum &&
                    pair.Donor.UnreservedFetchAmount == pair.Donor.PrimaryElement.Mass ? pair.Donor : null;
                try
                {
                    StartThermalHold(pair, excludedCell);
                    OfferMaterial(pair.Target, pair.IsTile, pair.Choice, pair.Included, pair.Excluded, alternate);
                    if (pair.Choice["offeredAt"] == null) StopThermalHold(pair.Excluded, "fixture-ended");
                }
                catch { StopThermalHold(pair.Excluded, "fixture-ended"); throw; }
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool Supported(int cell, int world)
        {
            int floor = Grid.CellBelow(cell);
            return Grid.IsValidCell(cell) && Grid.WorldIdx[cell] == world && !Grid.Solid[cell] &&
                Grid.IsValidCell(floor) && Grid.WorldIdx[floor] == world && Grid.Solid[floor];
        }

        private static bool InFetchArea(int root, int cell)
        {
            Grid.CellToXY(root, out int x, out int y);
            Grid.CellToXY(cell, out int cx, out int cy);
            return cx - x >= -3 && cx - x <= 5 && cy - y >= -3 && cy - y <= 5 &&
                Math.Max(Math.Abs(cx - x), Math.Abs(cy - y)) >= 2;
        }

        private static int Distance(int first, int second)
        {
            Grid.CellToXY(first, out int x, out int y);
            Grid.CellToXY(second, out int sx, out int sy);
            return Math.Abs(x - sx) + Math.Abs(y - sy);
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
            if (!CanPrepare())
            {
                foreach (var hold in thermalHolds.ToArray()) StopThermalHold(hold.Guard.Parcel, "custody-lost");
                return;
            }
            foreach (var hold in thermalHolds.ToArray()) UpdateThermalHold(hold, GameClock.Instance.GetTimeAsDouble());
            try { ObserveStaged(); }
            catch (InvalidOperationException ex) { Facts["issue"] = ex.Message; }
            bool insideNow = StorageBinFixture.InWorld(worker.gameObject, inside, out int cell);
            if (Facts["enteredAt"] == null && insideNow)
            {
                Facts["enteredAt"] = GameClock.Instance.GetTimeAsDouble();
                Facts["enteredCell"] = cell;
                UnityEngine.Debug.Log("[ONI Player Tests] observed assigned Duplicant inside the grounded rocket");
                // The native selector can create a fetch immediately. Offer it only after the assigned worker has entered.
                if (fixture.StageRefusalPiles)
                {
                    nextTileRetry = (double)Facts["enteredAt"]!;
                    tileRetryUntil = nextTileRetry + 10;
                }
                else
                {
                    try { SelectMaterial(tile, true); }
                    catch (InvalidOperationException ex) { Facts["issue"] = ex.Message; }
                }
            }
            double now = GameClock.Instance.GetTimeAsDouble();
            if (fixture.StageRefusalPiles && insideNow && tileRetryUntil > 0 && now >= nextTileRetry &&
                now <= tileRetryUntil && tileStagingTries < 11 && Facts["tileSource"]?["preparation"] == null)
            {
                nextTileRetry = now + 1;
                Facts["tileStagingTries"] = ++tileStagingTries;
                // Every attempted mutation creates its receipt before the first Take, disabling retries immediately.
                try { SelectMaterial(tile, true); }
                catch (InvalidOperationException ex) { Facts["issue"] = ex.Message; }
            }
        }
    }
}
