#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Observe natural ONI decisions, Duplicant assignments, stack lineage and actual bin storage changes.</summary>
    internal sealed class StorageBinTrial : IDisposable
    {
        private static StorageBinTrial? active;
        private readonly Harmony harmony;
        private readonly Func<bool> ownsFixture;
        private readonly Storage storage;
        private readonly TreeFilterable filter;
        private readonly Component limits;
        private readonly Type limitType;
        private readonly Tag ceramic;
        private readonly int world, binId, cell, low, high, coldId, hotId, seconds;
        private readonly Dictionary<int, int> lineage = new Dictionary<int, int>();
        private readonly Dictionary<FetchChore, Job> jobs = new Dictionary<FetchChore, Job>();
        private readonly HashSet<string> seenDecisions = new HashSet<string>();
        private readonly List<MethodBase> hooks = new List<MethodBase>();
        private JArray transfers = new JArray(), decisions = new JArray();
        private Job? delivering;
        private string phase = "bounded";
        private double start;
        private bool lost, coldDelivered, hotDelivered, hotRefused, forbidden, storing;
        internal bool Detached { get; private set; }

        private sealed class Job
        {
            internal readonly int Worker, Chore;
            internal readonly double Started;
            internal readonly string Phase;
            internal Job(int worker, int chore, double started, string stage)
            { Worker = worker; Chore = chore; Started = started; Phase = stage; }
        }

        private StorageBinTrial(string attempt, JObject plan, Storage target, TreeFilterable ordinaryFilter,
            Component component, Type type, Func<bool> owns)
        {
            harmony = new Harmony("MaksymShostak.OniPlayerTests.bin." + attempt);
            storage = target; filter = ordinaryFilter; limits = component; limitType = type; ownsFixture = owns;
            ceramic = ElementLoader.FindElementByHash(SimHashes.Ceramic).tag;
            world = Read(plan, "world"); binId = Read(plan, "binId"); cell = Read(plan, "cell");
            low = Read(plan, "lowK"); high = Read(plan, "highK"); seconds = Read(plan, "phaseSeconds");
            coldId = Read(plan, "coldId"); hotId = Read(plan, "hotId");
        }

        private static int Read(JObject plan, string key) =>
            (int?)plan[key] ?? throw new InvalidOperationException("Missing bin trial role or bound.");
        private static double Now => GameClock.Instance.GetTimeAsDouble();
        private static int Id(Pickupable item) => item.KPrefabID.InstanceID;
        private int Root(Pickupable item) => lineage.TryGetValue(Id(item), out var root) ? root : -1;
        private static bool Live => active != null && active.ownsFixture();
        private int Bound(string name) => (int)limitType.GetProperty(name)!.GetValue(limits);

        internal static StorageBinTrial Start(string attempt, JObject plan, Assembly product, string productOwner, Func<bool> owns)
        {
            if (active != null || !owns()) throw new InvalidOperationException("The working fixture is no longer exclusively selected.");
            int world = Read(plan, "world"), cell = Read(plan, "cell"), binId = Read(plan, "binId");
            int coldId = Read(plan, "coldId"), hotId = Read(plan, "hotId"), low = Read(plan, "lowK"), high = Read(plan, "highK");
            if (world != ClusterManager.Instance.activeWorldId || coldId == hotId || low < 0 || high <= low || high > 10000 ||
                Read(plan, "phaseSeconds") <= 0) throw new InvalidOperationException("The selected roles or bounds are invalid.");
            var bin = Components.BuildingCompletes.Items.SingleOrDefault(b => b != null && b.Def != null &&
                b.Def.PrefabID == StorageLockerConfig.ID && StorageBinFixture.InWorld(b.gameObject, world, out int pos) && pos == cell &&
                b.GetComponent<KPrefabID>().InstanceID == binId);
            if (bin == null) throw new InvalidOperationException("The selected standard Storage Bin is unavailable.");
            var store = bin.GetComponent<Storage>();
            var filter = bin.GetComponent<TreeFilterable>();
            var locker = bin.GetComponent<StorageLocker>();
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var limit = bin.gameObject.GetComponent(type);
            if (store == null || filter == null || locker == null || limit == null || store.RemainingCapacity() <= 0 ||
                locker.UserMaxCapacity <= store.MassStored()) throw new InvalidOperationException("The selected bin is full or lacks its controls.");
            if (!Components.LiveMinionIdentities.Items.Any(d => d != null && StorageBinFixture.InWorld(d.gameObject, world, out _)))
                throw new InvalidOperationException("No living Duplicant in the selected world.");
            Pickupable FindSource(int id, int expectedCell)
            {
                var source = Components.Pickupables.Items.SingleOrDefault(p => p != null && p.KPrefabID != null && Id(p) == id);
                if (source == null || source.storage != null || !StorageBinFixture.InWorld(source.gameObject, world, out int pos) ||
                    pos != expectedCell || source.GetComponent<PrimaryElement>()?.ElementID != SimHashes.Ceramic ||
                    source.GetComponent<PrimaryElement>().Mass <= 0 || source.GetComponent<Clearable>() == null)
                    throw new InvalidOperationException("A designated loose ceramic source changed.");
                return source;
            }
            var cold = FindSource(coldId, Read(plan, "coldCell"));
            var hot = FindSource(hotId, Read(plan, "hotCell"));
            int coldK = (int)cold.GetComponent<PrimaryElement>().Temperature, hotK = (int)hot.GetComponent<PrimaryElement>().Temperature;
            if (coldK < low || coldK >= high || hotK < high) throw new InvalidOperationException("Source temperatures no longer straddle the selected range.");
            var trial = new StorageBinTrial(attempt, plan, store, filter, limit, type, owns);
            bool wasAccepted = filter.ContainsTag(trial.ceramic);
            if (!wasAccepted && (bool?)plan["enableCeramic"] != true) throw new InvalidOperationException("The bin excludes ceramic.");
            trial.lineage.Add(coldId, coldId); trial.lineage.Add(hotId, hotId);
            active = trial;
            try
            {
                trial.Install(productOwner);
                trial.start = Now;
                type.GetMethod("SetLowLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { low });
                type.GetMethod("SetHighLimit", new[] { typeof(int) })!.Invoke(limit, new object[] { high });
                if (trial.Bound("LowLimit") != low || trial.Bound("HighLimit") != high)
                    throw new InvalidOperationException("The building did not apply the bounded range.");
                if (!wasAccepted)
                {
                    var expected = new HashSet<Tag>(filter.AcceptedTags) { trial.ceramic };
                    filter.AddTagToFilter(trial.ceramic);
                    if (!expected.SetEquals(filter.AcceptedTags)) throw new InvalidOperationException("Ordinary filter changes exceeded the ceramic tag.");
                }
                cold.GetComponent<Clearable>().MarkForClear(false, false);
                hot.GetComponent<Clearable>().MarkForClear(false, false);
                return trial;
            }
            catch { trial.Dispose(); throw; }
        }

        private void Install(string productOwner)
        {
            Add(typeof(FetchManager), "IsFetchablePickup", new[] { typeof(Pickupable), typeof(FetchChore), typeof(Storage) },
                null, nameof(AfterDecision), null, productOwner);
            Add(typeof(FetchChore), "FetchAreaBegin", new[] { typeof(Chore.Precondition.Context), typeof(float) }, null, nameof(AfterBegin));
            Add(typeof(FetchAreaChore.StatesInstance.Delivery), "Complete", new[] { typeof(List<Pickupable>) },
                nameof(BeforeDelivery), null, nameof(EndDelivery));
            Add(typeof(Pickupable), "Take", new[] { typeof(float) }, nameof(BeforeTake), nameof(AfterTake));
            Add(typeof(Pickupable), "Absorb", new[] { typeof(Pickupable) }, nameof(BeforeAbsorb), null);
            Add(typeof(Storage), "Store", new[] { typeof(GameObject), typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                nameof(BeforeStore), nameof(AfterStore));
        }

        private void Add(Type owner, string name, Type[] args, string? before, string? after, string? finalizer = null, string? afterOwner = null)
        {
            var target = AccessTools.DeclaredMethod(owner, name, args) ?? throw new MissingMethodException(owner.FullName, name);
            HarmonyMethod? Hook(string? method) => method == null ? null : new HarmonyMethod(typeof(StorageBinTrial), method);
            var post = Hook(after);
            if (post != null && afterOwner != null) { post.priority = Priority.Last; post.after = new[] { afterOwner }; }
            hooks.Add(target);
            harmony.Patch(target, prefix: Hook(before), postfix: post, finalizer: Hook(finalizer));
        }

        private static void AfterDecision(Pickupable pickup, FetchChore chore, Storage destination, bool __result)
        {
            var t = active;
            if (t == null || destination != t.storage || pickup == null) return;
            try
            {
                int source = t.Root(pickup);
                if (source < 0 || !Live) return;
                var element = pickup.GetComponent<PrimaryElement>();
                if (element == null || element.ElementID != SimHashes.Ceramic) return;
                float k = element.Temperature;
                string key = source + "/" + __result + "/" + (k >= t.high);
                if (t.seenDecisions.Add(key))
                    t.decisions.Add(new JObject { ["source"] = source, ["kelvin"] = k, ["allowed"] = __result, ["time"] = Now });
                if (source == t.hotId && !__result && (int)k >= t.high) t.hotRefused = true;
            }
            catch (Exception) { t.lost = true; }
        }

        private static void AfterBegin(FetchChore __instance, Chore.Precondition.Context context, bool __runOriginal)
        {
            var t = active;
            if (t == null || !__runOriginal || __instance.destination != t.storage || !Live) return;
            try
            {
                var worker = context.consumerState?.gameObject;
                if (worker == null || worker.GetComponent<MinionIdentity>() == null ||
                    !StorageBinFixture.InWorld(worker, t.world, out _)) return;
                if (t.jobs.Count >= 128) { t.lost = true; return; }
                t.jobs[__instance] = new Job(worker.GetComponent<KPrefabID>().InstanceID, __instance.id, Now, t.phase);
            }
            catch (Exception) { t.lost = true; }
        }

        private static void BeforeDelivery(FetchAreaChore.StatesInstance.Delivery __instance, out Job? __state)
        {
            var t = active; __state = t?.delivering;
            if (t == null) return;
            t.delivering = null;
            if (__instance.destination == t.storage && t.jobs.TryGetValue(__instance.chore, out var job))
                t.delivering = job;
        }

        private static void EndDelivery(FetchAreaChore.StatesInstance.Delivery __instance, Job? __state, Exception? __exception, bool __runOriginal)
        {
            var t = active;
            if (t == null) return;
            if (__instance.destination == t.storage && (__exception != null || !__runOriginal)) t.lost = true;
            if (__instance.chore != null) t.jobs.Remove(__instance.chore);
            t.delivering = __state;
        }

        private static void BeforeTake(Pickupable __instance, out int __state)
        {
            var t = active;
            __state = t != null && __instance.KPrefabID != null ? t.Root(__instance) : -1;
        }

        private static void AfterTake(Pickupable? __result, int __state, bool __runOriginal)
        {
            var t = active;
            if (t == null || __state < 0 || !__runOriginal || __result == null) return;
            try
            {
                if (__result.KPrefabID == null || Id(__result) < 0 || t.lineage.Count >= 512) { t.lost = true; return; }
                t.lineage[Id(__result)] = __state;
            }
            catch (Exception) { t.lost = true; }
        }

        private static void BeforeAbsorb(Pickupable __instance, Pickupable pickupable)
        {
            var t = active;
            if (t == null || __instance.KPrefabID == null || pickupable == null || pickupable.KPrefabID == null) return;
            // A merge with other material makes the surviving stack unsuitable as proof of one marked source.
            if (t.Root(__instance) != t.Root(pickupable))
            { t.lineage.Remove(Id(__instance)); t.lineage.Remove(Id(pickupable)); }
        }

        private sealed class Deposit
        {
            internal int Item, Source;
            internal float Kelvin, Mass, Before;
            internal Job? Assignment;
        }

        private static void BeforeStore(Storage __instance, GameObject go, bool is_deserializing, out Deposit? __state)
        {
            __state = null;
            var t = active;
            if (t == null || __instance != t.storage || go == null || is_deserializing || !Live) return;
            try
            {
                var e = go.GetComponent<PrimaryElement>(); var pickup = go.GetComponent<Pickupable>();
                if (e == null || e.ElementID != SimHashes.Ceramic || pickup == null) return;
                if (t.storing) { t.lost = true; return; }
                t.storing = true;
                __state = new Deposit { Item = Id(pickup), Source = t.Root(pickup), Mass = e.Mass, Kelvin = e.Temperature,
                    Before = __instance.GetMassAvailable(SimHashes.Ceramic), Assignment = t.delivering };
            }
            catch (Exception) { t.lost = true; }
        }

        private static void AfterStore(Storage __instance, Deposit? __state, bool __runOriginal)
        {
            var t = active;
            if (t == null || __state == null) return;
            try
            {
                t.storing = false;
                float after = __instance.GetMassAvailable(SimHashes.Ceramic);
                if (!__runOriginal || after <= __state.Before) { t.lost = true; return; }
                var job = __state.Assignment;
                if (t.transfers.Count >= 48) { t.lost = true; return; }
                t.transfers.Add(new JObject { ["phase"] = job?.Phase ?? t.phase, ["binId"] = t.binId, ["world"] = t.world,
                    ["source"] = __state.Source, ["item"] = __state.Item, ["kelvin"] = __state.Kelvin, ["kg"] = __state.Mass,
                    ["beforeKg"] = __state.Before, ["afterKg"] = after, ["choreStart"] = job?.Started ?? -1,
                    ["worker"] = job?.Worker ?? -1, ["chore"] = job?.Chore ?? -1, ["time"] = Now });
                if (t.phase == "bounded" && ((int)__state.Kelvin < t.low || (int)__state.Kelvin >= t.high)) t.forbidden = true;
                if (job != null && job.Phase == t.phase)
                {
                    if (__state.Source == t.coldId) t.coldDelivered = true;
                    if (__state.Source == t.hotId) t.hotDelivered = true;
                }
            }
            catch (Exception) { t.lost = true; }
        }

        internal bool CanReport => lost || forbidden || Now - start >= seconds ||
            (phase == "bounded" ? coldDelivered && hotRefused : hotDelivered);

        internal JObject Report()
        {
            if (!ownsFixture() || !StorageBinFixture.InWorld(storage.gameObject, world, out int pos) || pos != cell)
                throw new InvalidOperationException("The selected bin is no longer in the authorized scene.");
            return new JObject { ["ready"] = true, ["phase"] = phase, ["world"] = world, ["binId"] = binId, ["cell"] = cell,
                ["lowK"] = Bound("LowLimit"), ["highK"] = Bound("HighLimit"), ["acceptsCeramic"] = filter.ContainsTag(ceramic),
                ["lost"] = lost || storing, ["startTime"] = start, ["endTime"] = Now, ["decisions"] = decisions.DeepClone(),
                ["transfers"] = transfers.DeepClone(), ["outstandingJobs"] = jobs.Count };
        }

        internal void Relax()
        {
            if (!ownsFixture() || phase != "bounded") throw new InvalidOperationException("The bounded bin is no longer selected.");
            phase = "relaxed"; start = Now;
            hotDelivered = coldDelivered = hotRefused = forbidden = false;
            transfers = new JArray(); decisions = new JArray(); seenDecisions.Clear();
            limitType.GetMethod("Disable", Type.EmptyTypes)!.Invoke(limits, null);
        }

        public void Dispose()
        {
            if (active != this) return;
            active = null;
            Detached = true;
            foreach (var method in hooks)
            {
                try
                {
                    if (Harmony.GetPatchInfo(method)?.Owners.Contains(harmony.Id) == true)
                        harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id);
                    if (Harmony.GetPatchInfo(method)?.Owners.Contains(harmony.Id) == true) Detached = false;
                }
                catch (Exception ex)
                {
                    Detached = false;
                    UnityEngine.Debug.LogWarning("[ONI Player Tests] bin observer cleanup: " + ex.GetType().Name);
                }
            }
        }
    }
}
