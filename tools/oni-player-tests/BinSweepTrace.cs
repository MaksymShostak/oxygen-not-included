#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    /// <summary>Trace the native sweep offer through selection, assignment and the concrete pickup used for delivery.</summary>
    internal sealed class BinSweepTrace
    {
        private static BinSweepTrace? active;
        private readonly Storage first, second;
        private readonly Func<Pickupable, int> root;
        private readonly int source;
        private readonly MethodInfo evaluate, gate;
        private static readonly MethodInfo SetChore = AccessTools.DeclaredMethod(typeof(ChoreDriver), "SetChore");
        private static readonly MethodInfo PrepareChore = AccessTools.DeclaredMethod(typeof(FetchChore), "PrepareChore");
        private readonly Dictionary<int, Offer> chosen = new Dictionary<int, Offer>(), assigned = new Dictionary<int, Offer>();
        internal readonly JArray Choices = new JArray(), Examples = new JArray();
        private double? lossTime;
        internal bool Lost { get => lossTime.HasValue; private set { if (value && !lossTime.HasValue) lossTime = GameClock.Instance.GetTimeAsDouble(); } }
        internal bool LostBy(double deadline) => lossTime.HasValue && lossTime.Value <= deadline;
        internal int Ranges, RejectedFirst, AcceptedReceiver, Paired, Contexts, Selections, Assignments;
        private int generation;
        private Range? current;
        private Search? search;
        private Offer? assigning;

        private sealed class Search
        {
            internal readonly int Worker, Generation;
            internal readonly List<Offer> Offers = new List<Offer>();
            internal Offer? Selected;
            internal Search(int worker, int sequence) { Worker = worker; Generation = sequence; }
        }

        private sealed class Range
        {
            internal readonly int Worker, PreviousCount;
            internal readonly Pickupable Pickup;
            internal int Order, Rejection = -1, Acceptance = -1, firstSeen = -1;
            internal float Kelvin;
            internal FetchChore? Receiver;
            internal Range(int worker, Pickupable pickup, int previous)
            { Worker = worker; Pickup = pickup; PreviousCount = previous; }
        }

        private sealed class Offer
        {
            internal readonly Chore.Precondition.Context Context;
            internal readonly List<Chore.Precondition.Context> Pool;
            internal readonly JObject Facts;
            internal readonly Pickupable Pickup;
            internal Offer(Chore.Precondition.Context context, List<Chore.Precondition.Context> pool, JObject facts, Pickupable item)
            { Context = context; Pool = pool; Facts = facts; Pickup = item; }
            internal FetchAreaChore? Wrapper;
        }

        internal BinSweepTrace(Storage first, Storage second, Func<Pickupable, int> root, int source, Assembly product)
        {
            this.first = first; this.second = second; this.root = root; this.source = source;
            evaluate = typeof(Game).Assembly.GetType("ClearableManager", true)
                .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Single(m => m.Name == "EvaluateFetchRange" && m.ReturnType == typeof(bool) && m.GetParameters().Length == 10 &&
                    m.GetParameters()[3].ParameterType == typeof(ChoreConsumerState) && m.GetParameters()[5].ParameterType == typeof(KPrefabID) &&
                    m.GetParameters()[9].ParameterType == typeof(List<Chore.Precondition.Context>));
            gate = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.KleiDirectDeliveryEligibilityPatches", true),
                "IsPickupAllowedForFetchChore", new[] { typeof(FetchChore), typeof(Pickupable) });
        }

        internal void Install(Harmony h, List<MethodBase> registered)
        {
            if (active != null) throw new InvalidOperationException("A sweep observer is already active.");
            active = this;
            void Add(MethodInfo target, string? prefix, string? postfix, string? finalizer)
            {
                registered.Add(target);
                HarmonyMethod? Hook(string? name) => name == null ? null : new HarmonyMethod(typeof(BinSweepTrace), name) { priority = Priority.Last };
                h.Patch(target, prefix: Hook(prefix), postfix: Hook(postfix), finalizer: Hook(finalizer));
            }
            Add(gate, null, nameof(AfterCandidate), null);
            Add(evaluate, nameof(BeforeRange), null, nameof(AfterRange));
            Add(AccessTools.DeclaredMethod(typeof(ChoreConsumer), "FindNextChore"), nameof(BeforeSearch), null, nameof(AfterSearch));
            Add(AccessTools.DeclaredMethod(typeof(ChoreConsumer), "ChooseChore"), null, nameof(AfterChoice), null);
            Add(SetChore, nameof(BeforeAssignment), null, nameof(EndAssignment));
            Add(PrepareChore, null, nameof(AfterPrepareChore), null);
        }

        internal void Stop() { if (active == this) active = null; }

        private static void BeforeSearch(ChoreConsumer __instance, out Search? __state)
        {
            var t = active; __state = t?.search;
            if (t == null) return;
            t.search = null;
            try
            {
                if (__instance.GetComponent<MinionIdentity>() == null) return;
                int id = __instance.GetComponent<KPrefabID>().InstanceID;
                t.chosen.Remove(id);
                t.assigned.Remove(id);
                t.search = new Search(id, ++t.generation);
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterSearch(Chore.Precondition.Context __0, bool __result, bool __runOriginal, Exception? __exception, Search? __state)
        {
            var t = active;
            if (t == null) return;
            var search = t.search; t.search = __state;
            try
            {
                if (search?.Selected != null && __exception == null && __runOriginal && __result && search.Selected.Context.Equals(__0))
                    t.chosen[search.Worker] = search.Selected;
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void BeforeRange(ChoreConsumerState consumer_state, KPrefabID clearablePrefabId,
            List<Chore.Precondition.Context> succeeded, out Range? __state)
        {
            var t = active; __state = t?.current;
            if (t == null) return;
            t.current = null;
            try
            {
                var pickup = clearablePrefabId == null ? null : clearablePrefabId.GetComponent<Pickupable>();
                var worker = consumer_state?.gameObject;
                if (pickup == null || t.root(pickup) != t.source || worker == null || worker.GetComponent<MinionIdentity>() == null) return;
                t.current = new Range(worker.GetComponent<KPrefabID>().InstanceID, pickup, succeeded.Count);
                t.Ranges++;
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterCandidate(FetchChore fetchChore, Pickupable pickupable, bool __result, bool __runOriginal)
        {
            var t = active; var r = t?.current;
            if (t == null || r == null || !__runOriginal || fetchChore == null || pickupable == null) return;
            try
            {
                if (!ReferenceEquals(pickupable, r.Pickup) || t.root(pickupable) != t.source ||
                    NativePatchCallers.DirectCaller(t.gate) != t.evaluate) return;
                int index = r.Order++;
                int dest = fetchChore.destination == t.first ? 1 : fetchChore.destination == t.second ? 2 : 0;
                if (r.firstSeen < 0 && dest != 0) r.firstSeen = dest;
                if (dest == 1 && !__result && r.Rejection < 0)
                { r.Rejection = index; r.Kelvin = pickupable.GetComponent<PrimaryElement>().Temperature; t.RejectedFirst++; }
                if (dest == 2 && __result)
                {
                    t.AcceptedReceiver++;
                    if (r.Rejection >= 0) { r.Acceptance = index; r.Receiver = fetchChore; }
                }
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterRange(List<Chore.Precondition.Context> succeeded, bool __result,
            bool __runOriginal, Exception? __exception, Range? __state)
        {
            var t = active;
            if (t == null) return;
            var r = t.current; t.current = __state;
            if (r == null) return;
            try
            {
                if (__exception != null) { t.Lost = true; return; }
                if (t.Examples.Count < 12) t.Examples.Add(new JObject { ["worker"] = r.Worker, ["item"] = r.Pickup.KPrefabID.InstanceID,
                    ["firstSeen"] = r.firstSeen, ["observed"] = r.Order, ["rejection"] = r.Rejection, ["acceptance"] = r.Acceptance,
                    ["succeeded"] = __result, ["added"] = succeeded.Count - r.PreviousCount });
                if (!__result || !__runOriginal || r.Receiver == null || r.Acceptance <= r.Rejection) return;
                t.Paired++;
                var search = t.search;
                if (search == null || search.Worker != r.Worker) return;
                for (int i = r.PreviousCount; i < succeeded.Count; i++)
                {
                    var context = succeeded[i];
                    if (context.chore != r.Receiver || !ReferenceEquals(context.data, r.Pickup) ||
                        context.consumerState?.prefabid?.InstanceID != r.Worker) continue;
                    if (search.Offers.Count >= 32) { t.Lost = true; return; }
                    var facts = new JObject { ["source"] = t.source, ["worker"] = r.Worker, ["chore"] = r.Receiver.id,
                        ["fromBin"] = t.first.GetComponent<KPrefabID>().InstanceID, ["toBin"] = t.second.GetComponent<KPrefabID>().InstanceID,
                        ["fromOrder"] = r.Rejection, ["toOrder"] = r.Acceptance, ["sameRange"] = true, ["contextAdded"] = true,
                        ["kelvin"] = r.Kelvin, ["time"] = GameClock.Instance.GetTimeAsDouble(), ["generation"] = search.Generation,
                        ["pickedItem"] = r.Pickup.KPrefabID.InstanceID };
                    search.Offers.Add(new Offer(context, succeeded, facts, r.Pickup));
                    t.Contexts++;
                }
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterChoice(Chore.Precondition.Context __0, List<Chore.Precondition.Context> __1, bool __runOriginal, bool __result)
        {
            var t = active; var search = t?.search;
            if (t == null || search == null || !__runOriginal || !__result) return;
            try
            {
                var selected = search.Offers.Where(o => ReferenceEquals(o.Pool, __1) && o.Context.Equals(__0) && ReferenceEquals(o.Pickup, __0.data)).ToArray();
                int matches = __1.Count(item => item.Equals(__0) && ReferenceEquals(item.data, __0.data) &&
                    ReferenceEquals(item.chore, __0.chore) && ReferenceEquals(item.consumerState, __0.consumerState));
                search.Selected = selected.Length == 1 && matches == 1 ? selected[0] : null;
                if (search.Selected != null) search.Selected.Facts["poolMatches"] = matches;
                if (search.Selected != null) t.Selections++;
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void BeforeAssignment(ChoreDriver __instance, Chore.Precondition.Context context, out Offer? __state)
        {
            var t = active;
            __state = t?.assigning;
            if (t == null) return;
            t.assigning = null;
            try
            {
                int id = __instance.GetComponent<KPrefabID>().InstanceID;
                t.assigned.Remove(id);
                if (!t.chosen.TryGetValue(id, out var offer)) return;
                t.chosen.Remove(id);
                if (offer.Context.Equals(context) && ReferenceEquals(offer.Pickup, context.data))
                    t.assigning = offer;
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterPrepareChore(FetchChore __instance, Chore.Precondition.Context __0, bool __runOriginal)
        {
            var t = active; var offer = t?.assigning;
            if (t == null || offer == null || !__runOriginal) return;
            try
            {
                // The real driver's accepted path calls PrepareChore by ref. Its native implementation
                // wraps the selected fetch in a FetchAreaChore; a merely attempted SetChore cannot qualify.
                if (NativePatchCallers.DirectCaller(PrepareChore) != SetChore || !ReferenceEquals(__instance, offer.Context.chore) ||
                    !(__0.chore is FetchAreaChore wrapper) || !ReferenceEquals(__0.data, offer.Pickup) ||
                    !ReferenceEquals(__0.consumerState, offer.Context.consumerState)) return;
                int id = (int)offer.Facts["worker"]!;
                t.assigned[id] = offer; t.Assignments++;
                offer.Facts["nativePrepare"] = true;
                offer.Wrapper = wrapper;
                offer.Facts["wrapperId"] = wrapper.id;
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void EndAssignment(Offer? __state, Exception? __exception, bool __runOriginal)
        {
            var t = active;
            if (t == null) return;
            var offer = t.assigning; t.assigning = __state;
            if (offer != null && (!__runOriginal || __exception != null))
            { t.assigned.Remove((int)offer.Facts["worker"]!); t.Lost = true; }
        }

        internal (int Generation, int Item) BeginJob(FetchChore chore, Chore.Precondition.Context context, int worker)
        {
            if (!assigned.TryGetValue(worker, out var offer) || offer.Context.chore != chore ||
                !ReferenceEquals(context.data, offer.Pickup) || !ReferenceEquals(context.consumerState, offer.Context.consumerState) ||
                offer.Wrapper == null || !ReferenceEquals(context.consumerState.gameObject.GetComponent<ChoreDriver>()?.GetCurrentChore(), offer.Wrapper)) return (0, -1);
            assigned.Remove(worker);
            if (Choices.Count >= 32) { Lost = true; return (0, -1); }
            offer.Facts["selectedAndAssigned"] = true;
            Choices.Add(offer.Facts);
            return ((int)offer.Facts["generation"]!, (int)offer.Facts["pickedItem"]!);
        }

        internal bool MatchesDeposit(JArray transfers) => Choices.Any(s => transfers.Any(d =>
            (int?)d["source"] == source && (bool?)d["nativeTakeStore"] == true && (bool?)d["selectedLineage"] == true &&
            (int?)d["generation"] == (int?)s["generation"] && (int?)d["pickedItem"] == (int?)s["pickedItem"] &&
            (int?)d["worker"] == (int?)s["worker"] && (int?)d["chore"] == (int?)s["chore"] &&
            (double?)s["time"] <= (double?)d["choreStart"]));
    }
}
