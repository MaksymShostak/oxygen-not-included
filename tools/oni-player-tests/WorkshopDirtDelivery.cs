#nullable enable
using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    internal sealed partial class StorageDeliveryTrial
    {
        // Keep the original reference even after ONI destroys the delivered pickup.
        private Pickupable? workshopHot;
        private bool Workshop => !ReferenceEquals(workshopHot, null);
        private int workshopHotCell;
        private double? workshopClearTime;
        private float workshopStored;
        private Job? workshopColdJob;

        internal static StorageDeliveryTrial StartWorkshopDirt(string attempt, Assembly product, JObject room, Func<bool> owns)
        {
            if (active != null || !owns() || Read(room, "world") != 0 || (bool?)room["dirtEnabled"] != true)
                throw new InvalidOperationException("The private Workshop room is unavailable.");
            int target = Read(room, "binId"), pos = Read(room, "cell");
            var bin = Components.BuildingCompletes.Items.Single(b => b != null && b.Def?.PrefabID == StorageLockerConfig.ID &&
                StorageBinFixture.InWorld(b.gameObject, 0, out int c) && c == pos && b.GetComponent<KPrefabID>().InstanceID == target);
            Pickupable Source(string role)
            {
                var facts = (JObject)room[role]!;
                int id = Read(facts, "id"), expected = Read(facts, "cell");
                var pile = Components.Pickupables.Items.Single(p => p != null && p.KPrefabID != null && Id(p) == id);
                var e = pile.PrimaryElement;
                if (id < 0 || pile.storage != null || !pile.gameObject.activeInHierarchy ||
                    !StorageBinFixture.InWorld(pile.gameObject, 0, out int c) || c != expected ||
                    e.ElementID != SimHashes.Dirt || e.Mass != 200f || e.Temperature != (float?)facts["temperatureK"] ||
                    !(role == "cold" ? e.Temperature >= 223 && e.Temperature < 278 : e.Temperature > 278))
                    throw new InvalidOperationException("The Workshop Dirt source changed.");
                return pile;
            }
            var cold = Source("cold");
            var hot = Source("hot");
            if (Id(cold) == Id(hot)) throw new InvalidOperationException("The Dirt sources coincide.");
            var plan = new JObject { ["world"] = 0, ["coldId"] = Id(cold), ["hotId"] = Id(hot),
                ["lowK"] = 223, ["highK"] = 278, ["phaseSeconds"] = 0 };
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var t = new StorageDeliveryTrial(attempt, plan, bin.GetComponent<Storage>(), bin.GetComponent<TreeFilterable>(),
                bin.gameObject.GetComponent(type), type, null, null, owns) { workshopHot = hot, workshopHotCell = Grid.PosToCell(hot.gameObject) };
            t.RememberStack(cold, new[] { t.coldId }, target);
            t.RememberStack(hot, new[] { t.hotId }, target);
            active = t;
            try
            {
                t.CheckWorkshop(false);
                t.Install();
                t.start = Now;
                return t;
            }
            catch { t.Dispose(); throw; }
        }

        private void CheckWorkshop(bool cleared)
        {
            if (!Workshop || active != this || !ownsFixture() || lost || storing || ClusterManager.Instance.activeWorldId != world ||
                storage == null || !storage.gameObject.activeInHierarchy || storage.GetComponent<KPrefabID>().InstanceID != binId ||
                !StorageBinFixture.InWorld(storage.gameObject, world, out int c) || c != cell ||
                storage.GetComponent<StorageLocker>().UserMaxCapacity != 1000f || !(storage.RemainingCapacity() > 0) ||
                !CloseMass(storage.MassStored(), workshopStored) || !CloseMass(storage.GetMassAvailable(SimHashes.Dirt), workshopStored) ||
                filter == null || filter.AcceptedTags.Count != 1 || !filter.AcceptedTags.Contains(ElementLoader.FindElementByHash(SimHashes.Dirt).tag) ||
                limits == null || Bound("LowLimit") != low || Bound("HighLimit") != (cleared ? 0 : high))
                throw new InvalidOperationException("The private Dirt delivery or its controls changed.");
            var priority = storage.GetComponent<Prioritizable>().GetMasterPriority();
            if (priority.priority_class != PriorityScreen.PriorityClass.basic || priority.priority_value != 9)
                throw new InvalidOperationException("The Workshop bin priority changed.");
        }

        private JObject WorkshopHot()
        {
            var p = workshopHot;
            if (p == null || p.storage != null || !p.gameObject.activeInHierarchy || Root(p) != hotId || Id(p) != hotId ||
                !StorageBinFixture.InWorld(p.gameObject, world, out int c) || c != workshopHotCell ||
                p.PrimaryElement.ElementID != SimHashes.Dirt || p.PrimaryElement.Mass != 200f || !(p.PrimaryElement.Temperature > high))
                throw new InvalidOperationException("The original hot pile did not remain loose above the bound.");
            return new JObject { ["id"] = Id(p), ["cell"] = c, ["massKg"] = p.PrimaryElement.Mass,
                ["temperatureK"] = p.PrimaryElement.Temperature, ["element"] = p.PrimaryElement.ElementID.ToString() };
        }

        // Only the earned pause needs a free pile. Clear may immediately trigger a legitimate reservation.
        internal JObject WorkshopAvailableHot()
        {
            if (!WorkshopReady(false)) throw new InvalidOperationException("The bounded delivery is incomplete.");
            var facts = WorkshopHot();
            var worker = workshopColdJob?.Actor;
            if (worker == null || !worker.activeInHierarchy || !StorageBinFixture.InWorld(worker, world, out _) ||
                worker.GetComponent<KPrefabID>().InstanceID != workshopColdJob!.Worker)
                throw new InvalidOperationException("The last cold delivery worker is unavailable.");
            var nav = worker.GetComponent<Navigator>();
            bool pileReachable = nav != null && nav.CanReach(workshopHotCell);
            bool binReachable = nav != null && nav.CanReach(cell);
            float reserved = workshopHot!.ReservedAmount, available = workshopHot.UnreservedFetchAmount;
            float free = Math.Min(storage.RemainingCapacity(), storage.GetComponent<StorageLocker>().UserMaxCapacity - storage.MassStored());
            if (!pileReachable || !binReachable || reserved != 0f || available != 200f || !(free >= available))
                throw new InvalidOperationException("The hot Dirt is unavailable for delivery to the bounded bin.");
            facts["worker"] = workshopColdJob!.Worker;
            facts["pileReachable"] = pileReachable;
            facts["binReachable"] = binReachable;
            facts["reservedKg"] = reserved;
            facts["unreservedKg"] = available;
            facts["freeKg"] = free;
            return facts;
        }

        private void WorkshopDecision(Eligibility e, bool result, bool original)
        {
            if (phase != "bounded" || e.Root != hotId || !original || !e.Before) return;
            // The UI can invalidate fetch candidates synchronously before the paused Clear hold is released.
            if (hotRefused && Bound("HighLimit") == 0) return;
            if (e.After || result) { forbidden = true; return; }
            if (hotRefused || !(e.Kelvin > high) || !ReferenceEquals(e.Pickup, workshopHot)) return;
            CheckWorkshop(false);
            var pile = WorkshopHot();
            decisions.Add(new JObject { ["source"] = e.Root, ["item"] = Id(e.Pickup), ["pickupCell"] = pile["cell"],
                ["kg"] = pile["massKg"], ["kelvin"] = e.Kelvin, ["binId"] = e.Bin, ["world"] = e.World,
                ["cell"] = e.Cell, ["beforeProduct"] = e.Before, ["afterProduct"] = e.After, ["allowed"] = result,
                ["originalRan"] = original, ["time"] = Now });
            hotRefused = true;
        }

        private void WorkshopTake(Pickupable result, TakeObservation input)
        {
            var row = input.Climate;
            if (row == null) return;
            bool delivery = ReferenceEquals(delivering?.Taken, result);
            var job = delivery ? delivering?.Worker : null;
            if (stagedTakes.Count >= 48 || Root(result) != input.Root) { lost = true; return; }
            row["takenItem"] = Id(result);
            row["takenKg"] = result.PrimaryElement.Mass;
            var pickup = input.Stack!.Pickup;
            row["remainingKg"] = ReferenceEquals(pickup, result) ? 0f : pickup.PrimaryElement.Mass;
            row["originalRan"] = true;
            row["delivery"] = delivery;
            row["worker"] = job?.Worker ?? -1;
            row["chore"] = job?.Chore ?? -1;
            stagedTakes.Add(row);
        }

        private void WorkshopDeposit(Deposit d, float after, int pos)
        {
            var job = d.Assignment;
            bool bounded = phase == "bounded";
            if (!d.NativeTakeStore || job == null || job.Phase != phase || job.Worker < 0 || job.Actor == null ||
                !StorageBinFixture.InWorld(job.Actor, world, out int workerCell) || pos != cell ||
                d.Source != (bounded ? coldId : hotId) || d.PossibleSources?.Length != 1 ||
                !(bounded ? d.Kelvin >= low && d.Kelvin < high : d.Kelvin > high) ||
                !CloseMass(d.Before, workshopStored) || !CloseMass(after - d.Before, d.Mass) || after > (bounded ? 200f : 400f))
            { lost = true; return; }
            workshopStored = after;
            if (bounded) workshopColdJob = job;
            CheckWorkshop(!bounded);
            transfers.Add(new JObject { ["phase"] = phase, ["assignmentPhase"] = job.Phase, ["binId"] = binId,
                ["world"] = Grid.WorldIdx[pos], ["cell"] = pos, ["nativeTakeStore"] = d.NativeTakeStore,
                ["source"] = d.Source, ["item"] = d.Item, ["kelvin"] = d.Kelvin, ["kg"] = d.Mass,
                ["element"] = d.Element.ToString(), ["beforeKg"] = d.Before, ["afterKg"] = after,
                ["choreStart"] = job.Started, ["worker"] = job.Worker, ["chore"] = job.Chore, ["time"] = Now,
                ["assignmentWorld"] = job.AssignmentWorld, ["workerWorldAtDeposit"] = Grid.WorldIdx[workerCell] });
        }

        internal bool WorkshopReady(bool cleared)
        {
            CheckWorkshop(cleared);
            if (forbidden || cleared != workshopClearTime.HasValue)
                throw new InvalidOperationException("The Dirt decision or Clear sequence changed.");
            return hotRefused && CloseMass(workshopStored, cleared ? 400f : 200f);
        }

        internal void WorkshopCleared()
        {
            CheckWorkshop(true);
            if (phase != "bounded" || forbidden || !hotRefused || !CloseMass(workshopStored, 200f))
                throw new InvalidOperationException("The bounded delivery is incomplete.");
            WorkshopHot();
            workshopClearTime = Now;
            phase = "relaxed";
        }

        internal JObject WorkshopFacts(bool cleared)
        {
            if (!WorkshopReady(cleared)) throw new InvalidOperationException("The Dirt deliveries are incomplete.");
            float capacity = storage.GetComponent<StorageLocker>().UserMaxCapacity, stored = storage.MassStored();
            return new JObject { ["world"] = world, ["cell"] = cell, ["binId"] = binId,
                ["priority"] = storage.GetComponent<Prioritizable>().GetMasterPriority().priority_value,
                ["capacityKg"] = capacity, ["storedKg"] = stored, ["freeKg"] = capacity - stored,
                ["filterCount"] = filter!.AcceptedTags.Count, ["dirtEnabled"] = filter.AcceptedTags.Contains(ElementLoader.FindElementByHash(SimHashes.Dirt).tag),
                ["lowK"] = Bound("LowLimit"), ["highK"] = Bound("HighLimit"), ["startTime"] = start,
                ["clearTime"] = workshopClearTime, ["endTime"] = Now, ["hot"] = cleared ? null : WorkshopAvailableHot(),
                ["decisions"] = decisions.DeepClone(), ["takes"] = stagedTakes.DeepClone(), ["transfers"] = transfers.DeepClone() };
        }
    }
}
