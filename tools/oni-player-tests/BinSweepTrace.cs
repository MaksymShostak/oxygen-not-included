#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    /// <summary>Follow one real sweep's ordered destinations through the native successful context list.</summary>
    internal sealed class BinSweepTrace
    {
        private static BinSweepTrace? active;
        private readonly Storage first, second;
        private readonly Func<Pickupable, int> root;
        private readonly int source;
        private readonly MethodInfo evaluate, gate;
        private readonly HashSet<string> seen = new HashSet<string>();
        internal readonly JArray Choices = new JArray();
        private double? lossTime;
        internal bool Lost { get => lossTime.HasValue; private set { if (value && !lossTime.HasValue) lossTime = GameClock.Instance.GetTimeAsDouble(); } }
        internal bool LostBy(double deadline) => lossTime.HasValue && lossTime.Value <= deadline;
        internal int Ranges, RejectedFirst, AcceptedReceiver;
        private Range? current;

        private sealed class Range
        {
            internal readonly int Worker, Item, PreviousCount;
            internal int Order, RejectionOrder = -1, AcceptanceOrder = -1;
            internal float Kelvin;
            internal FetchChore? ReceiverChore;
            internal Range(int worker, int item, int previous) { Worker = worker; Item = item; PreviousCount = previous; }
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

        internal void Install(Harmony harmony, List<MethodBase> registered)
        {
            if (active != null) throw new InvalidOperationException("A sweep observer is already active.");
            active = this;
            registered.Add(gate);
            harmony.Patch(gate, postfix: new HarmonyMethod(typeof(BinSweepTrace), nameof(AfterCandidate)) { priority = Priority.Last });
            registered.Add(evaluate);
            harmony.Patch(evaluate, prefix: new HarmonyMethod(typeof(BinSweepTrace), nameof(BeforeRange)),
                finalizer: new HarmonyMethod(typeof(BinSweepTrace), nameof(AfterRange)) { priority = Priority.Last });
        }

        internal void Stop() { if (active == this) active = null; }

        private static void BeforeRange(ChoreConsumerState consumer_state, KPrefabID clearablePrefabId,
            List<Chore.Precondition.Context> succeeded, out Range? __state)
        {
            var trace = active; __state = trace?.current;
            if (trace == null) return;
            trace.current = null;
            try
            {
                var pickup = clearablePrefabId == null ? null : clearablePrefabId.GetComponent<Pickupable>();
                var worker = consumer_state?.gameObject;
                if (pickup == null || trace.root(pickup) != trace.source || worker == null || worker.GetComponent<MinionIdentity>() == null) return;
                trace.current = new Range(worker.GetComponent<KPrefabID>().InstanceID, pickup.KPrefabID.InstanceID, succeeded.Count);
                trace.Ranges++;
            }
            catch (Exception) { trace.Lost = true; }
        }

        private static void AfterCandidate(FetchChore fetchChore, Pickupable pickupable, bool __result, bool __runOriginal)
        {
            var t = active; var r = t?.current;
            if (t == null || r == null || !__runOriginal || fetchChore == null || pickupable == null) return;
            try
            {
                if (pickupable.KPrefabID.InstanceID != r.Item || t.root(pickupable) != t.source ||
                    NativePatchCallers.DirectCaller(t.gate) != t.evaluate) return;
                int index = r.Order++;
                if (fetchChore.destination == t.first && !__result && r.RejectionOrder < 0)
                { r.RejectionOrder = index; r.Kelvin = pickupable.GetComponent<PrimaryElement>().Temperature; t.RejectedFirst++; }
                if (fetchChore.destination == t.second && __result)
                {
                    t.AcceptedReceiver++;
                    if (r.RejectionOrder >= 0) { r.AcceptanceOrder = index; r.ReceiverChore = fetchChore; }
                }
            }
            catch (Exception) { t.Lost = true; }
        }

        private static void AfterRange(List<Chore.Precondition.Context> succeeded, bool __result,
            bool __runOriginal, Exception? __exception, Range? __state)
        {
            var t = active;
            if (t == null) return;
            var r = t.current;
            t.current = __state;
            if (r == null) return;
            try
            {
                if (__exception != null) { t.Lost = true; return; }
                if (!__result || !__runOriginal || r.ReceiverChore == null || r.AcceptanceOrder <= r.RejectionOrder) return;
                for (int i = r.PreviousCount; i < succeeded.Count; i++)
                {
                    var context = succeeded[i];
                    if (context.chore != r.ReceiverChore || !(context.data is Pickupable pickup) ||
                        pickup.KPrefabID.InstanceID != r.Item || context.consumerState?.prefabid?.InstanceID != r.Worker) continue;
                    string key = r.Worker + "/" + r.ReceiverChore.id;
                    if (!t.seen.Add(key)) continue;
                    if (t.Choices.Count >= 32) { t.Lost = true; return; }
                    t.Choices.Add(new JObject { ["source"] = t.source, ["worker"] = r.Worker, ["chore"] = r.ReceiverChore.id,
                        ["fromBin"] = t.first.GetComponent<KPrefabID>().InstanceID, ["toBin"] = t.second.GetComponent<KPrefabID>().InstanceID,
                        ["fromOrder"] = r.RejectionOrder, ["toOrder"] = r.AcceptanceOrder, ["sameRange"] = true,
                        ["contextAdded"] = true, ["kelvin"] = r.Kelvin, ["time"] = GameClock.Instance.GetTimeAsDouble() });
                }
            }
            catch (Exception) { t.Lost = true; }
        }

        internal bool MatchesDeposit(JArray transfers) => Choices.Any(s => transfers.Any(d =>
            (int?)d["source"] == source && (bool?)d["nativeTakeStore"] == true && (int?)d["worker"] == (int?)s["worker"] &&
            (int?)d["chore"] == (int?)s["chore"] && (double?)s["time"] <= (double?)d["choreStart"]));
    }
}
