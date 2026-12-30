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
    /// <summary>Observe ONI decisions, Duplicant assignments, stack lineage and actual supply to a designated storage destination.</summary>
    internal sealed partial class StorageDeliveryTrial : IDisposable
    {
        private static StorageDeliveryTrial? active;
        private readonly Harmony harmony;
        private readonly Func<bool> ownsFixture;
        private readonly Storage storage;
        private readonly Storage? alternateStorage;
        private readonly bool sweepDeliversToOriginal;
        private readonly TreeFilterable? filter;
        private readonly Component? limits;
        private readonly Type limitType;
        private readonly BinCopyFixture? copyFixture;
        private readonly StorageTileFixture? tileFixture;
        private readonly ConstructionFixture? construction;
        private readonly SaveReloadFixture? persistence;
        private BinSweepTrace? sweeps;
        private readonly Tag ceramic;
        private readonly int world, binId, cell, low, high, coldId, hotId, seconds;
        private readonly Dictionary<int, int> lineage = new Dictionary<int, int>();
        private readonly Dictionary<int, MeasuredStack> measuredStacks = new Dictionary<int, MeasuredStack>();
        private readonly HashSet<int> stagedPositiveRoots = new HashSet<int>();
        private readonly Dictionary<Storage, (int Included, int Excluded, int Donor)> reloadSources = new Dictionary<Storage, (int, int, int)>();
        private readonly HashSet<int> reloadRefusals = new HashSet<int>();
        private int filterEventSequence;
        private MethodInfo? reloadGate, reloadReach, reloadCandidate, reloadSweep;
        private readonly Dictionary<int, int> parentStack = new Dictionary<int, int>();
        private readonly HashSet<int> mixedStacks = new HashSet<int>();
        private readonly Dictionary<FetchChore, Job> jobs = new Dictionary<FetchChore, Job>();
        private ObservePickupAssignment? observeAssignment;
        private readonly HashSet<string> seenDecisions = new HashSet<string>();
        private readonly List<MethodBase> hooks = new List<MethodBase>();
        private JArray transfers = new JArray(), decisions = new JArray(), fallbackTransfers = new JArray();
        private readonly JArray reloadSweepObservations = new JArray();
        private readonly JArray stagedFetchActors = new JArray(), stagedAbsorbs = new JArray(), stagedTakes = new JArray();
        private static readonly MethodInfo CompleteMethod = AccessTools.DeclaredMethod(typeof(FetchAreaChore.StatesInstance.Delivery), "Complete");
        private static readonly MethodInfo TakeMethod = AccessTools.DeclaredMethod(typeof(Pickupable), "Take", new[] { typeof(float) });
        private static readonly MethodInfo StoreMethod = AccessTools.DeclaredMethod(typeof(Storage), "Store",
            new[] { typeof(GameObject), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
        private DeliveryScope? delivering;
        private string phase = "bounded";
        private int setupFetchCalls, setupStoreCalls;
        private double start;
        private bool coldDelivered, hotDelivered, hotRefused, forbidden, storing;
        private bool afterUiClear;
        private double? firstLoss;
        private bool lost
        {
            get => firstLoss.HasValue;
            set { if (value && !firstLoss.HasValue) firstLoss = Now; }
        }
        internal bool Detached { get; private set; }

        private sealed class Job
        {
            internal readonly int Worker, Chore, Generation, PickedItem, AssignmentWorld;
            internal readonly GameObject? Actor;
            internal readonly double Started;
            internal readonly string Phase;
            internal Job(int worker, int chore, double started, string stage, int generation, int pickedItem, GameObject? actor, int assignmentWorld)
            { Worker = worker; Chore = chore; Started = started; Phase = stage; Generation = generation; PickedItem = pickedItem; Actor = actor; AssignmentWorld = assignmentWorld; }
        }

        private StorageDeliveryTrial(string attempt, JObject plan, Storage target, TreeFilterable? ordinaryFilter,
            Component? component, Type type, BinCopyFixture? copyFixture, StorageTileFixture? tileFixture, Func<bool> owns,
            ConstructionFixture? construction = null, SaveReloadFixture? persistence = null)
        {
            harmony = new Harmony("MaksymShostak.OniPlayerTests.bin." + attempt);
            storage = target; filter = ordinaryFilter; limits = component; limitType = type; ownsFixture = owns; this.copyFixture = copyFixture;
            this.tileFixture = tileFixture;
            this.construction = construction;
            this.persistence = persistence;
            if (persistence != null) alternateStorage = persistence.TileStorage;
            if (tileFixture != null) phase = "setup";
            if (copyFixture != null)
            {
                alternateStorage = copyFixture.Source.GetComponent<Storage>() ??
                    throw new InvalidOperationException("The original bin has no native storage to observe.");
                sweepDeliversToOriginal = (int?)plan["fallbackSourceId"] >= 0;
            }
            ceramic = ElementLoader.FindElementByHash(SimHashes.Ceramic).tag;
            world = Read(plan, "world"); binId = target.GetComponent<KPrefabID>().InstanceID; cell = Grid.PosToCell(target.gameObject);
            low = construction == null ? Read(plan, "lowK") : 223; high = construction == null ? Read(plan, "highK") : 318; seconds = Read(plan, "phaseSeconds");
            coldId = Read(plan, "coldId"); hotId = Read(plan, "hotId");
        }

        private static int Read(JObject plan, string key) =>
            (int?)plan[key] ?? throw new InvalidOperationException("Missing bin trial role or bound.");
        private static double Now => GameClock.Instance.GetTimeAsDouble();
        private static int Id(Pickupable item) => item.KPrefabID.InstanceID;
        private int Root(Pickupable item)
        {
            if (construction != null || Workshop) return KnownStack(item)?.Roots is { Length: 1 } roots ? roots[0] : -1;
            if (!lineage.TryGetValue(Id(item), out var root)) return -1;
            if (persistence?.StageRefusalPiles == true && stagedPositiveRoots.Contains(root) && KnownStack(item) == null) return -1;
            return root;
        }
        private bool MeasuresStackProvenance => construction != null || Workshop || persistence?.StageRefusalPiles == true;
        private SimHashes TrialElement => Workshop ? SimHashes.Dirt : SimHashes.Ceramic;
        private static bool Live => active != null && active.ownsFixture();
        private int Bound(string name) => (int)limitType.GetProperty(name)!.GetValue(limits);
        private bool Tracks(Storage destination) => destination != null &&
            (destination == storage || (phase == "bounded" && destination == alternateStorage));

        internal static void MarkReloadSources(Storage target, Pickupable included, Pickupable excluded, Pickupable? donor = null)
        {
            var trial = active;
            if (trial?.persistence?.VerifyReloadedFilter != true || !Live || !trial.Tracks(target) ||
                trial.reloadSources.ContainsKey(target))
                throw new InvalidOperationException("The private restored target is no longer available for source attribution.");
            int allowed = Id(included), refused = Id(excluded), donorId = donor == null ? -1 : Id(donor);
            if (allowed < 0 || refused < 0 || allowed == refused || trial.lineage.ContainsKey(allowed) || trial.lineage.ContainsKey(refused) ||
                (donor != null && (!trial.persistence.StageRefusalPiles || donorId < 0 || donorId == allowed || donorId == refused ||
                    trial.lineage.ContainsKey(donorId))))
                throw new InvalidOperationException("The restored filter controls require distinct, unambiguous pile identities.");
            trial.lineage.Add(allowed, allowed);
            trial.lineage.Add(refused, refused);
            if (donorId >= 0) trial.lineage.Add(donorId, donorId);
            trial.reloadSources.Add(target, (allowed, refused, donorId));
            if (trial.persistence.StageRefusalPiles)
            {
                int targetId = target.GetComponent<KPrefabID>().InstanceID;
                trial.stagedPositiveRoots.Add(allowed);
                trial.RememberStack(included, new[] { allowed }, targetId);
                if (donor != null)
                {
                    trial.stagedPositiveRoots.Add(donorId);
                    trial.RememberStack(donor, new[] { donorId }, targetId);
                }
            }
        }

        internal static void StartConstruction(string attempt, JObject plan, Assembly product, ConstructionFixture fixture, Func<bool> owns, out StorageDeliveryTrial? installed)
        {
            installed = null;
            if (active != null || !owns()) throw new InvalidOperationException("The private construction fixture is not selected.");
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var trial = new StorageDeliveryTrial(attempt, plan, fixture.Storage, null, null, type, null, null, owns, fixture);
            installed = trial;
            active = trial;
            try
            {
                foreach (string role in new[] { "cold", "middle", "hot" })
                {
                    int id = Read(plan, role + "Id");
                    var source = FixtureCeramicPile.Find(id, Read(plan, role + "Cell"), trial.world);
                    trial.RememberStack(source, new[] { id }, trial.binId);
                }
                trial.phase = "setup";
                trial.Install();
                trial.Add(typeof(Constructable), "OnFetchListComplete", Type.EmptyTypes, null, nameof(AfterConstructionFetch));
                fixture.Facts["initialSiteKg"] = fixture.Storage.GetMassAvailable(SimHashes.Ceramic);
                trial.start = Now;
                trial.phase = fixture.Enabled ? "bounded" : "relaxed";
            }
            catch { trial.Dispose(); throw; }
        }

        private static void AfterConstructionFetch(Constructable __instance, bool __runOriginal)
        {
            var t = active;
            if (t == null || !__runOriginal || t.construction == null) return;
            try { t.construction.OnFetchComplete(__instance); } catch (Exception) { t.lost = true; }
        }

        internal static void StartAfterReload(string attempt, Assembly product, SaveReloadFixture fixture, int seconds, Func<bool> owns,
            out StorageDeliveryTrial? installed)
        {
            installed = null;
            if (active != null || !owns() || fixture.BinStorage == null || fixture.TileStorage == null)
                throw new InvalidOperationException("The restored storage targets or private colony are unavailable.");
            var role = new JObject { ["world"] = (int)Grid.WorldIdx[Grid.PosToCell(fixture.BinStorage.gameObject)], ["coldId"] = -1,
                ["hotId"] = -2, ["lowK"] = 250, ["highK"] = 295, ["phaseSeconds"] = seconds };
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            fixture.Facts["workerWorldEvidenceVersion"] = 1;
            var t = new StorageDeliveryTrial(attempt, role, fixture.BinStorage, null, null, type, null, null, owns, persistence: fixture);
            installed = active = t;
            try { t.phase = "setup"; t.Install(); t.start = Now; t.phase = "bounded"; }
            catch { t.Dispose(); throw; }
        }

        internal static void StartAfterUiClear(string attempt, JObject plan, Assembly product, BuildingComplete bin, Func<bool> owns,
            out StorageDeliveryTrial? installed)
        {
            installed = null;
            int world = Read(plan, "world"), id = Read(plan, "binId");
            if (active != null || !owns() || bin.Def.PrefabID != StorageLockerConfig.ID || bin.GetComponent<KPrefabID>().InstanceID != id ||
                !StorageBinFixture.InWorld(bin.gameObject, world, out int cell) || cell != Read(plan, "cell"))
                throw new InvalidOperationException("The selected UI fixture is no longer available.");
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var limit = bin.gameObject.GetComponent(type); var store = bin.GetComponent<Storage>(); var filter = bin.GetComponent<TreeFilterable>();
            if (limit == null || store == null || filter == null || store.RemainingCapacity() <= 0 ||
                (int)type.GetProperty("HighLimit")!.GetValue(limit) != 0) throw new InvalidOperationException("The UI did not leave an available bin with its upper bound cleared.");
            var hot = FixtureCeramicPile.Find(Read(plan, "hotId"), Read(plan, "hotCell"), world);
            if (hot.GetComponent<PrimaryElement>().Temperature < Read(plan, "highK")) throw new InvalidOperationException("The hot UI control no longer exceeds the edited bound.");
            var t = new StorageDeliveryTrial(attempt, plan, store, filter, limit, type, null, null, owns);
            bool accepted = filter.ContainsTag(t.ceramic);
            if (!accepted && (bool?)plan["enableCeramic"] != true) throw new InvalidOperationException("The cleared bin excludes Ceramic.");
            t.afterUiClear = true; installed = active = t;
            try
            {
                t.lineage.Add(t.hotId, t.hotId);
                t.phase = "setup"; t.Install(); t.start = Now; t.phase = "relaxed";
                if (!accepted)
                {
                    var expected = new HashSet<Tag>(filter.AcceptedTags) { t.ceramic };
                    filter.AddTagToFilter(t.ceramic);
                    if (!expected.SetEquals(filter.AcceptedTags)) throw new InvalidOperationException("The bin material filter changed beyond Ceramic.");
                }
            }
            catch { t.Dispose(); throw; }
        }

        internal static void Start(string attempt, JObject plan, Assembly product, BinCopyFixture? copy, StorageTileFixture? tile,
            StorageDeliverySetup setup, Func<bool> owns, out StorageDeliveryTrial? installed)
        {
            installed = null;
            if (active != null || !owns()) throw new InvalidOperationException("The working fixture is no longer exclusively selected.");
            int world = Read(plan, "world"), cell = Read(plan, "cell"), binId = Read(plan, "binId");
            int coldId = Read(plan, "coldId"), hotId = Read(plan, "hotId"), low = Read(plan, "lowK"), high = Read(plan, "highK");
            if (world != ClusterManager.Instance.activeWorldId || coldId == hotId || low < 0 || high <= low || high > 10000 ||
                Read(plan, "phaseSeconds") <= 0) throw new InvalidOperationException("The selected roles or bounds are invalid.");
            if (((bool?)plan["isStorageTile"] == true) != (tile != null) || (tile != null && copy != null))
                throw new InvalidOperationException("The storage target differs from the authorized scenario.");
            var bin = tile?.Building ?? Components.BuildingCompletes.Items.SingleOrDefault(b => b != null && b.Def != null &&
                b.Def.PrefabID == StorageLockerConfig.ID && StorageBinFixture.InWorld(b.gameObject, world, out int pos) && pos == cell &&
                b.GetComponent<KPrefabID>().InstanceID == binId);
            if (bin == null || !StorageBinFixture.InWorld(bin.gameObject, world, out int actualCell) || actualCell != cell)
                throw new InvalidOperationException("The selected storage building is unavailable.");
            var store = bin.GetComponent<Storage>();
            var filter = bin.GetComponent<TreeFilterable>();
            var locker = bin.GetComponent<StorageLocker>();
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            var limit = bin.gameObject.GetComponent(type);
            var tileState = tile == null ? null : bin.gameObject.GetSMI<StorageTile.Instance>();
            if (store == null || filter == null || limit == null || store.RemainingCapacity() <= 0 ||
                (tile == null ? locker == null || locker.UserMaxCapacity <= store.MassStored() :
                    tileState == null || tileState.IsPendingChange || tileState.UserMaxCapacity <= tileState.AmountStored))
                throw new InvalidOperationException("The selected storage building is full or lacks its effective controls.");
            if (!Components.LiveMinionIdentities.Items.Any(d => d != null && StorageBinFixture.InWorld(d.gameObject, world, out _)))
                throw new InvalidOperationException("No living Duplicant in the selected world.");
            Pickupable FindSource(int id, int sourceCell) => FixtureCeramicPile.Find(id, sourceCell, world);
            var cold = FindSource(coldId, Read(plan, "coldCell"));
            var hot = FindSource(hotId, Read(plan, "hotCell"));
            int coldK = (int)cold.GetComponent<PrimaryElement>().Temperature, hotK = (int)hot.GetComponent<PrimaryElement>().Temperature;
            if (coldK < low || coldK >= high || hotK < high) throw new InvalidOperationException("Source temperatures no longer straddle the selected range.");
            if (((bool?)plan["addFallback"] == true) != (copy != null) || (copy != null && copy.Source != bin))
                throw new InvalidOperationException("The fixture effect is outside this trial.");
            Pickupable? intermediate = null;
            int intermediateId = (int?)plan["fallbackSourceId"] ?? -1;
            if (intermediateId >= 0)
            {
                if (copy == null || intermediateId == coldId || intermediateId == hotId)
                    throw new InvalidOperationException("The third sweep source requires two bins and three distinct piles.");
                intermediate = FindSource(intermediateId, Read(plan, "fallbackSourceCell"));
                int kelvin = (int)intermediate.GetComponent<PrimaryElement>().Temperature;
                if (kelvin < high || kelvin >= hotK) throw new InvalidOperationException("The third ceramic pile no longer separates the two bin ranges.");
            }
            var receiver = copy?.Receiver ?? bin;
            var receiverStore = receiver.GetComponent<Storage>(); var receiverFilter = receiver.GetComponent<TreeFilterable>();
            var receiverLimit = receiver.gameObject.GetComponent(type);
            if (receiverStore == null || receiverFilter == null || receiverLimit == null) throw new InvalidOperationException("Receiver is incomplete.");
            var trial = new StorageDeliveryTrial(attempt, plan, receiverStore, receiverFilter, receiverLimit, type, copy, tile, owns);
            trial.observeAssignment = setup.ObserveAssignment;
            void OnConfigured()
            {
                if (tile != null) { trial.start = Now; trial.phase = "bounded"; }
                if (copy != null && !receiverFilter.ContainsTag(trial.ceramic))
                {
                    var expectedTags = new HashSet<Tag>(receiverFilter.AcceptedTags) { trial.ceramic };
                    receiverFilter.AddTagToFilter(trial.ceramic);
                    if (!expectedTags.SetEquals(receiverFilter.AcceptedTags))
                        throw new InvalidOperationException("The new bin's material filter changed outside the approved tag.");
                }
            }
            void AddCeramic()
            {
                var expected = new HashSet<Tag>(filter.AcceptedTags) { trial.ceramic };
                filter.AddTagToFilter(trial.ceramic);
                if (!expected.SetEquals(filter.AcceptedTags)) throw new InvalidOperationException("Ordinary filter changes exceeded the ceramic tag.");
            }
            var applySettings = setup.Prepare(plan, copy != null, tile != null, filter.ContainsTag(trial.ceramic), limit,
                OnConfigured, AddCeramic);
            trial.lineage.Add(coldId, coldId); trial.lineage.Add(hotId, hotId);
            if (intermediate != null) trial.lineage.Add(intermediateId, intermediateId);
            active = trial;
            installed = trial;
            try
            {
                trial.Install();
                if (copy != null)
                {
                    trial.sweeps = intermediate == null ? new BinSweepTrace(store, receiverStore, trial.Root, coldId, product)
                        : new BinSweepTrace(receiverStore, store, trial.Root, intermediateId, product);
                    trial.sweeps.Install(trial.harmony, trial.hooks);
                }
                if (tile != null && plan["coldControl"] is JObject adjustment)
                {
                    if (!owns() || trial.Bound("LowLimit") != 1 || trial.Bound("HighLimit") != 1)
                        throw new InvalidOperationException("The private tile no longer holds deliveries during pile preparation.");
                    tile.ReduceColdControl(adjustment, cold, world);
                }
                if (tile == null) trial.start = Now;
                applySettings?.Invoke();
                if (copy != null)
                {
                    copy.CopyBounded(type, coldK, hotK, intermediate != null);
                    if (!receiverFilter.ContainsTag(trial.ceramic))
                        throw new InvalidOperationException("Native copy did not enable ceramic in the new receiver.");
                }
                cold.GetComponent<Clearable>().MarkForClear(false, false);
                hot.GetComponent<Clearable>().MarkForClear(false, false);
                if (intermediate != null) intermediate.GetComponent<Clearable>().MarkForClear(false, false);
            }
            catch { trial.Dispose(); throw; }
        }

        private void Install()
        {
            if (persistence == null || persistence.VerifyReloadedFilter) InstallEligibility();
            Add(typeof(FetchChore), "FetchAreaBegin", new[] { typeof(Chore.Precondition.Context), typeof(float) }, null, nameof(AfterBegin));
            Add(typeof(FetchAreaChore.StatesInstance.Delivery), "Complete", new[] { typeof(List<Pickupable>) },
                nameof(BeforeDelivery), null, nameof(EndDelivery));
            Add(typeof(Pickupable), "Take", new[] { typeof(float) }, nameof(BeforeTake), nameof(AfterTake));
            Add(typeof(Pickupable), "Absorb", new[] { typeof(Pickupable) }, nameof(BeforeAbsorb),
                MeasuresStackProvenance ? nameof(AfterAbsorb) : null);
            if (MeasuresStackProvenance)
            {
                Add(typeof(Pickupable), "OnSpawn", Type.EmptyTypes, nameof(InvalidateMeasuredPickup), null);
                Add(typeof(Pickupable), "OnCleanUp", Type.EmptyTypes, nameof(InvalidateMeasuredPickup), null);
            }
            Add(typeof(Storage), "TryTransferPartialChunkByMerge", new[] { typeof(Storage), typeof(GameObject), typeof(PrimaryElement),
                typeof(float), typeof(bool), typeof(bool) }, nameof(BeforePartialMerge), nameof(AfterPartialMerge));
            Add(typeof(Storage), "Store", new[] { typeof(GameObject), typeof(bool), typeof(bool), typeof(bool), typeof(bool) },
                nameof(BeforeStore), nameof(AfterStore));
        }

        private void Add(Type owner, string name, Type[] args, string? before, string? after, string? finalizer = null)
        {
            var target = AccessTools.DeclaredMethod(owner, name, args) ?? throw new MissingMethodException(owner.FullName, name);
            HarmonyMethod? Hook(string? method) => method == null ? null : new HarmonyMethod(typeof(StorageDeliveryTrial), method);
            hooks.Add(target);
            harmony.Patch(target, prefix: Hook(before), postfix: Hook(after), finalizer: Hook(finalizer));
        }

        private sealed class Eligibility
        {
            internal readonly int Root, Cell, Bin, World;
            internal readonly Pickupable Pickup;
            internal readonly Storage Destination;
            internal bool Before, After, SawBefore, SawAfter;
            internal float Kelvin;
            internal SimHashes Element;
            internal Eligibility(int root, Pickupable pickup, Storage destination)
            {
                Root = root; Pickup = pickup; Destination = destination; Cell = Grid.PosToCell(destination.gameObject); World = Grid.WorldIdx[Cell];
                Bin = destination.GetComponent<KPrefabID>().InstanceID;
            }
        }

        private void InstallEligibility()
        {
            var target = AccessTools.DeclaredMethod(typeof(FetchManager), "IsFetchablePickup",
                new[] { typeof(Pickupable), typeof(FetchChore), typeof(Storage) });
            var patches = limitType.Assembly.GetType("DeliveryTemperatureLimit.KleiDirectDeliveryEligibilityPatches", true);
            var product = AccessTools.DeclaredMethod(patches, "IsFetchablePickupPostfix");
            var registration = Harmony.GetPatchInfo(target)?.Postfixes.SingleOrDefault(p => p.PatchMethod == product)
                ?? throw new InvalidOperationException("The shipped temperature postfix is not present on the native fetch decision.");
            var before = AccessTools.DeclaredMethod(typeof(StorageDeliveryTrial), nameof(BeforeProduct));
            var after = AccessTools.DeclaredMethod(typeof(StorageDeliveryTrial), nameof(AfterProduct));
            var final = AccessTools.DeclaredMethod(typeof(StorageDeliveryTrial), nameof(FinalDecision));
            hooks.Add(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(StorageDeliveryTrial), nameof(BeginDecision)),
                postfix: new HarmonyMethod(before) { before = new[] { registration.owner }, priority = registration.priority });
            harmony.Patch(target, postfix: new HarmonyMethod(after) { after = new[] { registration.owner }, priority = registration.priority },
                finalizer: new HarmonyMethod(final) { priority = Priority.Last });
            var info = Harmony.GetPatchInfo(target);
            var order = PatchProcessor.GetSortedPatchMethods(target, info.Postfixes.ToArray());
            int index = order.IndexOf(product);
            // Both QA observers are void postfixes, just like the product. Exclude an interposed patch
            // before assigning a true-to-false transition to this product, and read the final game result as well.
            if (index < 1 || index + 1 >= order.Count || order[index - 1] != before || order[index + 1] != after ||
                PatchProcessor.GetSortedPatchMethods(target, info.Finalizers.ToArray()).Last() != final)
                throw new InvalidOperationException("The active Harmony ordering cannot isolate the product's native eligibility decision.");
            if (persistence?.VerifyReloadedFilter != true) return;

            reloadGate = AccessTools.DeclaredMethod(patches, "IsPickupAllowedForFetchChore", new[] { typeof(FetchChore), typeof(Pickupable) });
            reloadReach = AccessTools.DeclaredMethod(patches, "CanReachAndPickupTemperatureIsAllowed",
                new[] { typeof(ChoreConsumer), typeof(IApproachable), typeof(FetchChore) });
            MethodInfo? Resolve(string name) => AccessTools.DeclaredMethod(patches, name, Type.EmptyTypes)?.Invoke(null, null) as MethodInfo;
            reloadCandidate = Resolve("ResolveFetchAreaChoreCandidateDelegateTarget");
            reloadSweep = Resolve("ResolveClearableManagerEvaluateFetchRangeTarget");
            if (reloadGate == null || reloadReach == null || reloadCandidate == null || reloadSweep == null ||
                Harmony.GetPatchInfo(reloadGate)?.Owners.Any() == true ||
                Harmony.GetPatchInfo(reloadCandidate)?.Transpilers.Any(p => p.PatchMethod.DeclaringType == patches &&
                    p.PatchMethod.Name == "FetchAreaCandidateDelegateTranspiler") != true ||
                Harmony.GetPatchInfo(reloadSweep)?.Transpilers.Any(p => p.PatchMethod.DeclaringType == patches &&
                    p.PatchMethod.Name == "ClearableManagerEvaluateFetchRangeTranspiler") != true)
                throw new InvalidOperationException("The restored-filter observer cannot identify the shipped native candidate routes.");
            hooks.Add(reloadGate);
            harmony.Patch(reloadGate, postfix: new HarmonyMethod(typeof(StorageDeliveryTrial), nameof(ObserveReloadGate)));
        }

        private static void ObserveReloadGate(FetchChore fetchChore, Pickupable pickupable, bool __result, bool __runOriginal)
        {
            var t = active;
            if (t?.reloadGate == null || !__runOriginal || fetchChore?.destination == null || pickupable == null ||
                pickupable.KPrefabID == null || !Live || !t.reloadSources.TryGetValue(fetchChore.destination, out var selected) ||
                t.Root(pickupable) != selected.Excluded) return;
            try
            {
                var e = new Eligibility(selected.Excluded, pickupable, fetchChore.destination);
                var element = pickupable.PrimaryElement;
                if (element == null) return;
                e.Kelvin = element.Temperature; e.Element = element.ElementID;
                if (NativePatchCallers.HasDirectCallers(t.reloadGate, t.reloadReach!, t.reloadCandidate!))
                {
                    // This helper follows native CanReach. The original continuation still rejects marked-for-move
                    // items and checks stored pickups again, so only a live loose pickup can qualify here.
                    bool loose = ReferenceEquals(pickupable.storage, null);
                    bool markedForMove = pickupable.KPrefabID.HasTag(GameTags.MarkedForMove);
                    if (!pickupable.gameObject.activeInHierarchy || !loose || markedForMove) return;
                    e.Before = true; e.After = __result;
                    t.RecordRestoredDecision(e, __result, true, "fetch-area-reach", loose, markedForMove);
                }
                else if (t.reloadSweepObservations.Count < 8 && NativePatchCallers.DirectCaller(t.reloadGate) == t.reloadSweep)
                {
                    // The sweep join is earlier than the native preconditions, so this is diagnostics only.
                    t.reloadSweepObservations.Add(new JObject { ["binId"] = e.Bin, ["source"] = e.Root, ["kelvin"] = e.Kelvin,
                        ["allowedByProduct"] = __result, ["time"] = Now });
                }
            }
            catch (Exception) { t.lost = true; }
        }

        private static void BeginDecision(Pickupable pickup, Storage destination, out Eligibility? __state)
        {
            __state = null;
            var t = active;
            if (t == null || destination == null || pickup == null || pickup.KPrefabID == null ||
                (t.persistence?.VerifyReloadedFilter != true && destination != t.storage)) return;
            try
            {
                int root = t.Root(pickup);
                if (root < 0 || !Live) return;
                if (t.persistence?.VerifyReloadedFilter == true)
                {
                    if (!t.reloadSources.TryGetValue(destination, out var selected) || root != selected.Excluded) return;
                }
                if (t.phase == "setup") { t.setupFetchCalls++; return; }
                __state = new Eligibility(root, pickup, destination);
            }
            catch (Exception) { t.lost = true; }
        }

        private static void BeforeProduct(Eligibility? __state, bool __result)
        {
            if (__state == null || active == null) return;
            try
            {
                var element = __state.Pickup.GetComponent<PrimaryElement>();
                if (element == null || (active.persistence?.VerifyReloadedFilter != true && element.ElementID != active.TrialElement)) return;
                __state.Kelvin = element.Temperature; __state.Element = element.ElementID; __state.Before = __result; __state.SawBefore = true;
            }
            catch (Exception) { active.lost = true; }
        }

        private static void AfterProduct(Eligibility? __state, bool __result)
        {
            if (__state == null) return;
            __state.After = __result; __state.SawAfter = true;
        }

        private static void FinalDecision(Eligibility? __state, bool __result, bool __runOriginal, Exception? __exception)
        {
            var t = active;
            if (t == null || __state == null) return;
            try
            {
                if (__exception != null || !__state.SawBefore || !__state.SawAfter) { t.lost = true; return; }
                var e = __state;
                if (t.Workshop)
                {
                    t.WorkshopDecision(e, __result, __runOriginal);
                    return;
                }
                if (t.persistence?.VerifyReloadedFilter == true)
                {
                    t.RecordRestoredDecision(e, __result, __runOriginal, "fetch-manager");
                    return;
                }
                string key = e.Root + "/" + e.Before + "/" + e.After + "/" + __result + "/" + __runOriginal + "/" + (e.Kelvin >= t.high);
                if (t.seenDecisions.Contains(key)) return;
                var material = t.TileMaterial();
                var site = t.construction?.ObserveSite();
                bool settled = t.SettledMaterial(material) && (t.construction == null || t.construction.IsEffective(site!));
                // A decision made during a switch is diagnostic only. Preserve the first equivalent
                // evaluation after Ceramic settles, even if the raw native/product booleans are identical.
                if (t.seenDecisions.Add(settled ? key : key + "/unsettled"))
                    t.decisions.Add(new JObject { ["source"] = e.Root, ["kelvin"] = e.Kelvin, ["binId"] = e.Bin, ["world"] = e.World,
                        ["cell"] = e.Cell, ["beforeProduct"] = e.Before, ["afterProduct"] = e.After, ["allowed"] = __result,
                        ["tileMaterial"] = material, ["constructionSite"] = site, ["originalRan"] = __runOriginal, ["time"] = Now });
                if (settled && e.Root == t.hotId && __runOriginal && e.Before && !e.After && !__result && (int)e.Kelvin >= t.high)
                    t.hotRefused = true;
            }
            catch (Exception) { t.lost = true; }
        }

        private void RecordRestoredDecision(Eligibility e, bool result, bool originalRan, string route,
            bool? loosePickup = null, bool? markedForMove = null)
        {
            var state = persistence!.ObserveFilter(e.Destination, e.Pickup.KPrefabID.PrefabTag);
            if ((bool?)state["settled"] != true || (bool?)state["grounded"] != true || !((float?)state["freeKg"] > 0) ||
                (int?)state["highK"] <= 0 || ((int)e.Kelvin >= (int)state["lowK"]! && (int)e.Kelvin < (int)state["highK"]!) ||
                !originalRan || !e.Before) return;
            if (!seenDecisions.Add(e.Bin + "/" + e.Root + "/" + e.After + "/" + result)) return;
            bool parcelGuarded = persistence.StageRefusalPiles && e.Pickup.prevent_absorb_until_stored;
            if (!e.After && !result && (!persistence.StageRefusalPiles || parcelGuarded)) reloadRefusals.Add(e.Bin);
            var decision = new JObject { ["source"] = e.Root, ["element"] = e.Element.ToString(), ["kelvin"] = e.Kelvin,
                ["binId"] = e.Bin, ["world"] = e.World, ["cell"] = e.Cell, ["beforeProduct"] = e.Before, ["afterProduct"] = e.After,
                ["allowed"] = result, ["originalRan"] = originalRan, ["filterState"] = state, ["time"] = Now, ["eligibilityRoute"] = route };
            if (loosePickup.HasValue) decision["loosePickup"] = loosePickup.Value;
            if (markedForMove.HasValue) decision["markedForMove"] = markedForMove.Value;
            if (persistence.StageRefusalPiles)
            {
                decision["filterEventSequence"] = ++filterEventSequence;
                decision["parcelGuarded"] = parcelGuarded;
                AddPickupClimate(decision, e.Pickup);
                if (parcelGuarded) persistence.StopStagedThermalHold?.Invoke(e.Pickup, !e.After && !result ? "refusal-observed" : "decision-observed");
            }
            decisions.Add(decision);
        }

        private static void AfterBegin(FetchChore __instance, Chore.Precondition.Context context, bool __runOriginal)
        {
            var t = active;
            if (t == null || !__runOriginal || !t.Tracks(__instance.destination) || !Live) return;
            try
            {
                var worker = context.consumerState?.gameObject;
                if (t.persistence?.StageRefusalPiles == true && worker != null && t.stagedFetchActors.Count < 24)
                    t.stagedFetchActors.Add(new JObject { ["binId"] = __instance.destination.GetComponent<KPrefabID>().InstanceID,
                        ["chore"] = __instance.id, ["time"] = Now,
                        ["actorKind"] = worker.GetComponent<MinionIdentity>() != null ? "duplicant" :
                            worker.GetComponent<SolidTransferArm>() != null ? "solid-transfer-arm" : "other",
                        ["actor"] = worker.GetComponent<KPrefabID>()?.InstanceID });
                int targetWorld = t.persistence == null ? t.world : Grid.WorldIdx[Grid.PosToCell(__instance.destination.gameObject)];
                if (worker == null || worker.GetComponent<MinionIdentity>() == null) return;
                int workerCell = Grid.PosToCell(worker);
                if (!Grid.IsValidCell(workerCell) || (t.persistence == null && Grid.WorldIdx[workerCell] != targetWorld)) return;
                if (t.jobs.Count >= 128) { t.lost = true; return; }
                int id = worker.GetComponent<KPrefabID>().InstanceID;
                // Multiple callbacks can share one game-clock timestamp. Snapshot the refusal now.
                t.observeAssignment?.Invoke(__instance, context, worker, id, Now, t.hotRefused);
                var selected = t.phase == "bounded" && t.sweeps != null ? t.sweeps.BeginJob(__instance, context, id) : (0, -1);
                t.jobs[__instance] = new Job(id, __instance.id, Now, t.phase, selected.Item1, selected.Item2, t.persistence == null && !t.Workshop ? null : worker, Grid.WorldIdx[workerCell]);
            }
            catch (Exception) { t.lost = true; }
        }

        private sealed class DeliveryScope
        {
            internal readonly FetchChore Chore;
            internal readonly Job? Worker;
            internal readonly Pickupable[] Inputs;
            internal Pickupable? Taken;
            internal DeliveryScope(FetchChore chore, Job? worker, List<Pickupable> inputs)
            { Chore = chore; Worker = worker; Inputs = inputs.ToArray(); }
        }

        private static void BeforeDelivery(FetchAreaChore.StatesInstance.Delivery __instance, List<Pickupable> deliverables,
            out DeliveryScope? __state)
        {
            var t = active; __state = t?.delivering;
            if (t == null) return;
            t.delivering = null;
            if (t.Tracks(__instance.destination) && __instance.chore != null)
            {
                t.jobs.TryGetValue(__instance.chore, out var worker);
                t.delivering = new DeliveryScope(__instance.chore, worker, deliverables);
            }
        }

        private static void EndDelivery(DeliveryScope? __state, Exception? __exception, bool __runOriginal)
        {
            var t = active;
            if (t == null) return;
            if (t.delivering != null)
            {
                if (__exception != null || !__runOriginal) t.lost = true;
                // Delivery.Complete clears the struct's chore before returning.
                t.jobs.Remove(t.delivering.Chore);
            }
            t.delivering = __state;
        }

        private sealed class MeasuredStack
        {
            internal readonly Pickupable Pickup;
            internal readonly int Id;
            internal readonly int Target;
            internal readonly SimHashes Element;
            internal readonly float Mass;
            internal readonly int[] Roots;
            internal readonly int AbsorbSequence;

            internal MeasuredStack(Pickupable pickup, int id, int target, SimHashes element, float mass, int[] roots, int absorbSequence)
            { Pickup = pickup; Id = id; Target = target; Element = element; Mass = mass; Roots = roots; AbsorbSequence = absorbSequence; }
        }

        private readonly struct TakeObservation
        {
            internal readonly int Root;
            internal readonly MeasuredStack? Stack;
            internal readonly JObject? Climate;
            internal TakeObservation(int root, MeasuredStack? stack, JObject? climate = null)
            { Root = root; Stack = stack; Climate = climate; }
        }

        private static bool CloseMass(float first, float second) =>
            !float.IsNaN(first) && !float.IsInfinity(first) && !float.IsNaN(second) && !float.IsInfinity(second) &&
            Math.Abs(first - second) <= Math.Max(0.001f, Math.Abs(second) * 0.0001f);

        private MeasuredStack? KnownStack(Pickupable item)
        {
            if (item == null || item.KPrefabID == null || !measuredStacks.TryGetValue(Id(item), out var known)) return null;
            var element = item.PrimaryElement;
            if (ReferenceEquals(known.Pickup, item) && element != null && element.ElementID == known.Element &&
                element.Mass > 0 && CloseMass(element.Mass, known.Mass)) return known;
            measuredStacks.Remove(Id(item));
            return null;
        }

        private void RememberStack(Pickupable item, int[] roots, int target, int absorbSequence = 0)
        {
            if (item == null || item.KPrefabID == null) return;
            int id = Id(item);
            var element = item.PrimaryElement;
            float mass = element == null ? 0 : element.Mass;
            if (id < 0 || element == null || ((construction != null || Workshop) && element.ElementID != TrialElement) || !(mass > 0) || float.IsInfinity(mass) ||
                roots.Length < 1 || roots.Length > 3 || (!measuredStacks.ContainsKey(id) && measuredStacks.Count >= 512))
            {
                measuredStacks.Remove(id);
                return;
            }
            measuredStacks[id] = new MeasuredStack(item, id, target, element.ElementID, mass, roots, absorbSequence);
        }

        private static void AddPickupClimate(JObject row, Pickupable pickup)
        {
            int cell = pickup.GetCell();
            row["pickupCell"] = cell;
            if (!Grid.IsValidCell(cell)) return;
            row["pickupAmbientK"] = Grid.Temperature[cell];
            row["pickupLiquid"] = Grid.Element[cell].IsLiquid;
            int floor = Grid.CellBelow(cell);
            if (Grid.IsValidCell(floor)) row["pickupFloorK"] = Grid.Temperature[floor];
        }

        private static void InvalidateMeasuredPickup(Pickupable __instance)
        {
            var t = active;
            if (t?.MeasuresStackProvenance != true) return;
            try
            {
                if (__instance.KPrefabID != null) t.measuredStacks.Remove(Id(__instance));
            }
            catch (Exception) { t.lost = true; }
        }

        private static void BeforeTake(Pickupable __instance, out TakeObservation __state)
        {
            var t = active;
            if (t != null && (t.construction != null || t.Workshop))
            {
                __state = default;
                try
                {
                    var stack = t.KnownStack(__instance);
                    if (t.Workshop && stack != null && stack.Roots.Length == 1)
                        __state = new TakeObservation(stack.Roots[0], stack, new JObject {
                            ["source"] = stack.Roots[0], ["item"] = stack.Id, ["time"] = Now,
                            ["kelvin"] = __instance.PrimaryElement.Temperature, ["inputKg"] = stack.Mass, ["pickupCell"] = __instance.GetCell() });
                    else __state = new TakeObservation(-1, stack);
                }
                catch (Exception) { t.lost = true; }
                return;
            }
            int root = t != null && __instance.KPrefabID != null ? t.Root(__instance) : -1;
            if (t?.persistence != null && !t.persistence.VerifyReloadedFilter) root = t.delivering != null && __instance.KPrefabID != null &&
                t.delivering.Inputs.Any(p => ReferenceEquals(p, __instance)) ? Id(__instance) : -1;
            JObject? climate = null;
            var known = t?.KnownStack(__instance);
            if ((root >= 0 || known != null) && t?.persistence?.StageRefusalPiles == true && t.stagedTakes.Count < 24)
            {
                climate = new JObject { ["source"] = root, ["item"] = Id(__instance), ["time"] = Now,
                    ["kelvin"] = __instance.PrimaryElement?.Temperature, ["inputKg"] = __instance.PrimaryElement?.Mass,
                    ["lineageAbsorbSequence"] = known?.AbsorbSequence };
                AddPickupClimate(climate, __instance);
            }
            __state = new TakeObservation(root, known, climate);
        }

        private static void AfterTake(Pickupable __instance, Pickupable? __result, TakeObservation __state, bool __runOriginal)
        {
            var t = active;
            if (t == null || !__runOriginal || __result == null) return;
            try
            {
                t.persistence?.ReleaseStagedParcelAtNativeUse?.Invoke(__instance, "native-take");
                if (!t.Workshop && __state.Climate != null && t.stagedTakes.Count < 24)
                {
                    __state.Climate["takenItem"] = __result.KPrefabID?.InstanceID;
                    __state.Climate["takenKg"] = __result.PrimaryElement?.Mass;
                    __state.Climate["remainingKg"] = ReferenceEquals(__instance, __result) ? 0f : __instance.PrimaryElement?.Mass;
                    __state.Climate["originalRan"] = true;
                    __state.Climate["takeSequence"] = ++t.filterEventSequence;
                    t.stagedTakes.Add(__state.Climate);
                }
                if (t.delivering != null && t.delivering.Inputs.Any(p => ReferenceEquals(p, __instance)) &&
                    NativePatchCallers.DirectCaller(TakeMethod) == CompleteMethod) t.delivering.Taken = __result;
                if (t.MeasuresStackProvenance) t.ReconcileMeasuredTake(__instance, __result, __state.Stack);
                if (t.Workshop)
                {
                    t.WorkshopTake(__result, __state);
                    return;
                }
                if (t.construction != null) return;
                if (__state.Root < 0) return;
                if (__result.KPrefabID == null || Id(__result) < 0 || t.lineage.Count >= 512) { t.lost = true; return; }
                t.lineage[Id(__result)] = __state.Root;
                if (Id(__result) != Id(__instance)) t.parentStack[Id(__result)] = Id(__instance);
            }
            catch (Exception) { t.lost = true; }
        }

        private void ReconcileMeasuredTake(Pickupable input, Pickupable result, MeasuredStack? stack)
        {
            InvalidateMeasuredPickup(input);
            InvalidateMeasuredPickup(result);
            if (stack == null || input == null || !ReferenceEquals(input, stack.Pickup) ||
                input.KPrefabID == null || Id(input) != stack.Id) return;
            var original = input.PrimaryElement;
            var taken = result.PrimaryElement;
            bool whole = ReferenceEquals(input, result);
            if (taken == null || taken.ElementID != stack.Element || original == null || original.ElementID != stack.Element ||
                taken.Mass <= 0 || (!whole && original.Mass <= 0) ||
                !CloseMass(whole ? taken.Mass : original.Mass + taken.Mass, stack.Mass)) return;
            RememberStack(result, stack.Roots, stack.Target, stack.AbsorbSequence);
            if (!whole) RememberStack(input, stack.Roots, stack.Target, stack.AbsorbSequence);
        }

        private static void BeforeAbsorb(Pickupable __instance, Pickupable pickupable,
            out (MeasuredStack? Receiver, MeasuredStack? Donor, JObject? Staged) __state)
        {
            __state = default;
            var t = active;
            if (t == null || (t.persistence != null && !t.persistence.VerifyReloadedFilter) || __instance.KPrefabID == null || pickupable == null || pickupable.KPrefabID == null) return;
            int a = t.Root(__instance), b = t.Root(pickupable);
            if (t.MeasuresStackProvenance)
            {
                try
                {
                    __state = (t.KnownStack(__instance), t.KnownStack(pickupable), null);
                    // Re-establish provenance only after a measured native merge of two known stacks.
                    InvalidateMeasuredPickup(__instance);
                    InvalidateMeasuredPickup(pickupable);
                    t.persistence?.StopStagedThermalHold?.Invoke(__instance, "native-absorb");
                    t.persistence?.StopStagedThermalHold?.Invoke(pickupable, "native-absorb");
                }
                catch (Exception) { t.lost = true; }
                if (t.construction != null || t.Workshop) return;
            }
            // A merge with other material makes the surviving stack unsuitable as proof of one marked source.
            if ((a >= 0 || b >= 0 || __state.Receiver != null || __state.Donor != null) &&
                t.persistence?.StageRefusalPiles == true && t.stagedAbsorbs.Count < 16)
            {
                var row = new JObject { ["receiver"] = Id(__instance), ["receiverSource"] = a,
                    ["donor"] = Id(pickupable), ["donorSource"] = b, ["receiverKg"] = __instance.PrimaryElement?.Mass,
                    ["donorKg"] = pickupable.PrimaryElement?.Mass, ["receiverGuarded"] = __instance.prevent_absorb_until_stored,
                    ["donorGuarded"] = pickupable.prevent_absorb_until_stored, ["time"] = Now,
                    ["absorbSequence"] = ++t.filterEventSequence };
                if (__state.Receiver != null) row["receiverPossibleSources"] = new JArray(__state.Receiver.Roots);
                if (__state.Donor != null) row["donorPossibleSources"] = new JArray(__state.Donor.Roots);
                t.stagedAbsorbs.Add(row);
                __state.Staged = row;
            }
            if ((a >= 0 || b >= 0) && Id(__instance) != Id(pickupable))
            { t.mixedStacks.Add(Id(__instance)); t.mixedStacks.Add(Id(pickupable)); }
            if (a != b)
            { t.lineage.Remove(Id(__instance)); t.lineage.Remove(Id(pickupable)); }
        }

        private static void AfterAbsorb(Pickupable __instance, Pickupable pickupable,
            (MeasuredStack? Receiver, MeasuredStack? Donor, JObject? Staged) __state, bool __runOriginal)
        {
            var t = active;
            if (__state.Staged != null)
            {
                try
                {
                    __state.Staged["originalRan"] = __runOriginal;
                    __state.Staged["donorAbsorbed"] = __runOriginal && (pickupable == null || pickupable.wasAbsorbed);
                    __state.Staged["receiverAfterKg"] = __instance == null ? null : __instance.PrimaryElement?.Mass;
                }
                catch (Exception) { if (t != null) t.lost = true; }
            }
            var receiver = __state.Receiver;
            var donor = __state.Donor;
            if (!__runOriginal || t?.MeasuresStackProvenance != true || receiver == null || donor == null ||
                receiver.Target != donor.Target || receiver.Element != donor.Element) return;
            try
            {
                if (__instance == null || __instance.KPrefabID == null || Id(__instance) != receiver.Id ||
                    !ReferenceEquals(__instance, receiver.Pickup) || !ReferenceEquals(pickupable, donor.Pickup) || receiver.Id == donor.Id ||
                    (pickupable != null && !pickupable.wasAbsorbed)) return;
                var element = __instance.PrimaryElement;
                if (element == null || !CloseMass(element.Mass, receiver.Mass + donor.Mass)) return;
                if (element.ElementID != receiver.Element) return;
                int[] roots = receiver.Roots.Concat(donor.Roots).Distinct().OrderBy(id => id).ToArray();
                int sequence = (int?)__state.Staged?["absorbSequence"] ?? 0;
                if (t.persistence?.StageRefusalPiles == true && roots.Length > 1 && sequence == 0) return;
                t.RememberStack(__instance, roots, receiver.Target, sequence);
            }
            catch (Exception) { t.lost = true; }
        }

        private sealed class Deposit
        {
            internal int Item, Source;
            internal float Kelvin, Mass, Before;
            internal Job? Assignment;
            internal bool NativeTakeStore;
            internal bool SelectedLineage;
            internal JObject? TileMaterial;
            internal JObject? ConstructionSite;
            internal JObject? FilterState;
            internal string? NativeStoreCaller;
            internal int? EffectiveHighK;
            internal int? PersistedLowK;
            internal SimHashes Element;
            internal int[]? PossibleSources;
            internal int AbsorbSequence;
        }

        private bool DescendedFrom(int item, int source)
        {
            if (source < 0) return false;
            for (int i = 0; i <= parentStack.Count && !mixedStacks.Contains(item); i++)
            {
                if (item == source) return true;
                if (!parentStack.TryGetValue(item, out int parent)) break;
                item = parent;
            }
            return false;
        }

        private static void BeforePartialMerge(Storage dest_storage, GameObject source_go, PrimaryElement source_pe, out List<int>? __state)
        {
            __state = null;
            var t = active;
            if (t == null || dest_storage == null || source_go == null || source_pe == null) return;
            if (t.persistence != null && !t.persistence.VerifyReloadedFilter) { if (t.Tracks(dest_storage)) __state = new List<int>(); return; }
            if (t.persistence == null && source_pe.ElementID != t.TrialElement) return;
            try
            {
                var pickup = source_go.GetComponent<Pickupable>();
                if (pickup != null) t.persistence?.ReleaseStagedParcelAtNativeUse?.Invoke(pickup, "native-partial-merge");
                var ids = new List<int>();
                if (pickup != null && (t.Root(pickup) >= 0 || t.KnownStack(pickup) != null)) ids.Add(Id(pickup));
                foreach (var item in dest_storage.items)
                {
                    var stored = item == null ? null : item.GetComponent<Pickupable>();
                    if (stored != null && (t.Root(stored) >= 0 || t.KnownStack(stored) != null)) ids.Add(Id(stored));
                }
                if (ids.Count != 0 || t.Tracks(dest_storage)) __state = ids;
            }
            catch (Exception) { t.lost = true; }
        }

        private static void AfterPartialMerge(bool __result, bool __runOriginal, List<int>? __state)
        {
            var t = active;
            if (t == null || !__runOriginal || !__result || __state == null) return;
            // This native path exchanges mass and heat directly, without passing through Take, Absorb or Store.
            foreach (int id in __state) { t.lineage.Remove(id); t.mixedStacks.Add(id); t.measuredStacks.Remove(id); }
            t.lost = true;
        }

        private static void BeforeStore(Storage __instance, GameObject go, bool is_deserializing, out Deposit? __state)
        {
            __state = null;
            var t = active;
            if (t == null || go == null || is_deserializing ||
                (!t.Tracks(__instance) && t.persistence?.ReleaseStagedParcelAtNativeUse == null) || !Live) return;
            try
            {
                var e = go.GetComponent<PrimaryElement>(); var pickup = go.GetComponent<Pickupable>();
                if (pickup != null) t.persistence?.ReleaseStagedParcelAtNativeUse?.Invoke(pickup, "native-store");
                if (!t.Tracks(__instance)) return;
                if (e == null || (t.persistence == null && e.ElementID != t.TrialElement) || pickup == null)
                {
                    if (t.Workshop) t.lost = true;
                    return;
                }
                if (t.phase == "setup") { t.setupStoreCalls++; return; }
                if (t.storing) { t.lost = true; return; }
                t.storing = true;
                bool deliveryCandidate = t.delivering != null && t.delivering.Chore.destination == __instance && ReferenceEquals(t.delivering.Taken, pickup);
                var storeCaller = deliveryCandidate || t.persistence?.StageRefusalPiles == true ? NativePatchCallers.DirectCaller(StoreMethod) : null;
                bool paired = deliveryCandidate && storeCaller == CompleteMethod;
                var assignment = paired ? t.delivering?.Worker : null;
                if ((t.persistence != null || t.Workshop) && assignment != null &&
                    (assignment.Actor == null || assignment.Actor.GetComponent<KPrefabID>()?.InstanceID != assignment.Worker ||
                    !StorageBinFixture.InWorld(assignment.Actor, Grid.WorldIdx[Grid.PosToCell(__instance.gameObject)], out _))) assignment = null;
                var persisted = t.persistence?.Bounds(__instance);
                var known = t.KnownStack(pickup);
                __state = new Deposit { Item = Id(pickup), Source = t.Root(pickup), Mass = e.Mass, Kelvin = e.Temperature,
                    Element = e.ElementID, Before = __instance.GetMassAvailable(e.ElementID), NativeTakeStore = paired, Assignment = assignment, TileMaterial = t.TileMaterial(),
                    ConstructionSite = t.construction?.ObserveSite(),
                    PossibleSources = known != null && known.Target == __instance.GetComponent<KPrefabID>().InstanceID ? known.Roots : null,
                    AbsorbSequence = known?.AbsorbSequence ?? 0,
                    FilterState = t.persistence?.VerifyReloadedFilter == true ? t.persistence.ObserveFilter(__instance, pickup.KPrefabID.PrefabTag) : null,
                    NativeStoreCaller = t.persistence?.StageRefusalPiles == true && storeCaller != null ?
                        storeCaller.DeclaringType?.Name + "." + storeCaller.Name : null,
                    EffectiveHighK = persisted?.High ?? (t.afterUiClear ? t.Bound("HighLimit") : (int?)null), PersistedLowK = persisted?.Low,
                    SelectedLineage = assignment != null && t.DescendedFrom(Id(pickup), assignment.PickedItem) };
                if (paired) t.delivering!.Taken = null;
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
                float after = __instance.GetMassAvailable(__state.Element);
                if (!__runOriginal || after <= __state.Before) { t.lost = true; return; }
                var job = __state.Assignment;
                var rows = __instance == t.storage ? t.transfers : t.fallbackTransfers;
                if (rows.Count >= 48) { t.lost = true; return; }
                int actualCell = Grid.PosToCell(__instance.gameObject);
                if (t.Workshop)
                {
                    t.WorkshopDeposit(__state, after, actualCell);
                    return;
                }
                rows.Add(new JObject { ["phase"] = t.phase, ["assignmentPhase"] = job?.Phase,
                    ["binId"] = __instance.GetComponent<KPrefabID>().InstanceID,
                    ["world"] = (int)Grid.WorldIdx[actualCell], ["cell"] = actualCell, ["nativeTakeStore"] = __state.NativeTakeStore,
                    ["source"] = __state.Source, ["item"] = __state.Item, ["kelvin"] = __state.Kelvin, ["kg"] = __state.Mass, ["tileMaterial"] = __state.TileMaterial,
                    ["constructionSite"] = __state.ConstructionSite,
                    ["effectiveHighK"] = __state.EffectiveHighK,
                    ["persistedLowK"] = __state.PersistedLowK, ["element"] = __state.Element.ToString(),
                    ["generation"] = job?.Generation ?? 0, ["pickedItem"] = job?.PickedItem ?? -1, ["selectedLineage"] = __state.SelectedLineage,
                    ["beforeKg"] = __state.Before, ["afterKg"] = after, ["choreStart"] = job?.Started ?? -1,
                    ["worker"] = job?.Worker ?? -1, ["chore"] = job?.Chore ?? -1, ["time"] = Now });
                if (__state.PossibleSources is { } sources && sources.Length > 1)
                {
                    ((JObject)rows[rows.Count - 1]!)["possibleSources"] = new JArray(sources);
                    if (__state.AbsorbSequence > 0) ((JObject)rows[rows.Count - 1]!)["lineageAbsorbSequence"] = __state.AbsorbSequence;
                }
                if (t.persistence != null)
                {
                    var recorded = (JObject)rows[rows.Count - 1]!;
                    recorded["assignmentWorld"] = job?.AssignmentWorld ?? -1;
                    recorded["workerWorldAtDeposit"] = job == null ? -1 : (int)Grid.WorldIdx[Grid.PosToCell(job.Actor)];
                    if (t.persistence.VerifyReloadedFilter) recorded["filterState"] = __state.FilterState;
                    if (t.persistence.StageRefusalPiles) recorded["filterEventSequence"] = ++t.filterEventSequence;
                    if (t.persistence.StageRefusalPiles) recorded["nativeStoreCaller"] = __state.NativeStoreCaller;
                    if (job != null && job.Phase == t.phase && __state.NativeTakeStore)
                    {
                        if (__instance == t.storage) t.coldDelivered = true; else t.hotDelivered = true;
                        if ((int)__state.Kelvin < __state.PersistedLowK || (int)__state.Kelvin >= __state.EffectiveHighK) t.forbidden = true;
                    }
                    return;
                }
                if (__instance != t.storage) return;
                if (t.phase == "bounded" && ((int)__state.Kelvin < t.low || (int)__state.Kelvin >= t.high)) t.forbidden = true;
                if (job != null && job.Phase == t.phase && t.SettledMaterial(__state.TileMaterial))
                {
                    if (__state.Source == t.coldId) t.coldDelivered = true;
                    if (__state.Source == t.hotId) t.hotDelivered = true;
                }
            }
            catch (Exception) { t.lost = true; }
        }

        private JObject? TileMaterial()
        {
            if (tileFixture == null) return null;
            var material = StorageTileFixture.Material(tileFixture.Building, ceramic);
            material["lowK"] = Bound("LowLimit"); material["highK"] = Bound("HighLimit");
            return material;
        }

        private bool SettledMaterial(JObject? material) => material == null ||
            (phase != "setup" && (int?)material["lowK"] == low && (int?)material["highK"] == (phase == "bounded" ? high : 0) &&
                (string?)material["targetTag"] == "Ceramic" && (bool?)material["pending"] == false && (bool?)material["acceptsCeramic"] == true &&
                material["acceptedTags"] is JArray tags && tags.Count == 1 && (string?)tags[0] == "Ceramic");

        internal bool CanReport => lost || (phase == "bounded" && sweeps?.Lost == true) || forbidden || Now - start >= seconds ||
            (persistence != null ? coldDelivered && hotDelivered : construction != null ? !construction.Enabled && hotDelivered && construction.FetchComplete :
                phase == "bounded" ? coldDelivered && hotRefused && (sweeps == null || sweeps.MatchesDeposit(sweepDeliversToOriginal ? fallbackTransfers : transfers)) : hotDelivered);

        internal bool CanReportAfterBoarding(RocketSupplyFixture boarding) => lost || forbidden || Now - start >= seconds ||
            (coldDelivered && hotDelivered && boarding.HasSelectedDeposits(transfers.Concat(fallbackTransfers)) &&
                (persistence?.VerifyReloadedFilter != true ||
                    (reloadSources.Count == 2 && reloadRefusals.Count == 2 && reloadSources.All(r =>
                        (r.Key == storage ? transfers : fallbackTransfers).Any(t => MatchesReloadedPositive(t, r.Value) &&
                            (bool?)t["nativeTakeStore"] == true && (bool?)t["filterState"]?["settled"] == true &&
                            (float?)t["filterState"]?["freeKg"] > 0)))));

        private bool MatchesReloadedPositive(JToken transfer, (int Included, int Excluded, int Donor) rounds)
        {
            int? root = (int?)transfer["source"];
            if (root == rounds.Included) return true;
            if (rounds.Donor < 0) return false;
            bool mixed = (int?)transfer["lineageAbsorbSequence"] > 0 && transfer["possibleSources"] is JArray sources &&
                sources.Select(s => (int)s).OrderBy(id => id).SequenceEqual(new[] { rounds.Included, rounds.Donor }.OrderBy(id => id));
            return (root == rounds.Donor || mixed) && decisions.Any(d =>
                (int?)d["binId"] == (int?)transfer["binId"] && (bool?)d["allowed"] == false && (bool?)d["afterProduct"] == false &&
                (bool?)d["parcelGuarded"] == true && (int?)d["filterEventSequence"] < (int?)transfer["filterEventSequence"]);
        }

        internal JObject Report()
        {
            if (persistence != null)
            {
                if (!ownsFixture()) throw new InvalidOperationException("The reloaded private colony changed.");
                double end = Math.Min(Now, start + seconds);
                var report = new JObject { ["startTime"] = start, ["endTime"] = end, ["lost"] = (firstLoss.HasValue && firstLoss.Value <= end) || storing,
                    ["transfers"] = new JArray(transfers.Concat(fallbackTransfers).Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone())) };
                if (persistence.VerifyReloadedFilter)
                {
                    report["filterDecisions"] = new JArray(decisions.Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone()));
                    report["sweepGateObservations"] = new JArray(reloadSweepObservations.Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone()));
                }
                if (persistence.StageRefusalPiles)
                {
                    report["stagedFetchActors"] = new JArray(stagedFetchActors.Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone()));
                    report["stagedAbsorbs"] = new JArray(stagedAbsorbs.Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone()));
                    report["stagedTakes"] = new JArray(stagedTakes.Where(x => (double)x["time"]! <= end).Select(x => x.DeepClone()));
                }
                return report;
            }
            if (construction != null)
            {
                if (!ownsFixture()) throw new InvalidOperationException("The construction colony changed during the trial.");
                construction.ObserveSite();
                double end = Math.Min(Now, start + seconds);
                JArray InWindow(JArray rows) => new JArray(rows.Where(row => (double)row["time"]! <= end).Select(row => row.DeepClone()));
                bool ready = construction.Facts["site"] != null;
                return new JObject { ["ready"] = ready, ["reason"] = ready ? null : "The native site did not register.",
                    ["setup"] = construction.Facts.DeepClone(), ["startTime"] = start, ["endTime"] = end,
                    ["lost"] = (firstLoss.HasValue && firstLoss.Value <= end) || storing, ["decisions"] = InWindow(decisions), ["transfers"] = InWindow(transfers) };
            }
            if (!ownsFixture() || !StorageBinFixture.InWorld(storage.gameObject, world, out int pos) || pos != cell)
                throw new InvalidOperationException("The selected bin is no longer in the authorized scene.");
            double reported = Now, deadline = start + seconds;
            JArray Segment(JArray events, bool late) => new JArray(events.Where(e => ((double)e["time"]! > deadline) == late).Select(e => e.DeepClone()));
            return new JObject { ["ready"] = true, ["phase"] = phase, ["world"] = (int)Grid.WorldIdx[pos],
                ["binId"] = storage.GetComponent<KPrefabID>().InstanceID, ["cell"] = pos,
                ["lowK"] = Bound("LowLimit"), ["highK"] = Bound("HighLimit"), ["acceptsCeramic"] = filter!.ContainsTag(ceramic),
                ["lost"] = (firstLoss.HasValue && firstLoss.Value <= deadline) || (storing && reported <= deadline) ||
                    (phase == "bounded" && sweeps?.LostBy(deadline) == true),
                ["startTime"] = start, ["endTime"] = Math.Min(reported, deadline), ["reportedAt"] = reported,
                ["copySettings"] = copyFixture?.Facts.DeepClone(), ["sweeps"] = phase == "bounded" && sweeps != null ? Segment(sweeps.Choices, false) : new JArray(),
                ["tileSetup"] = tileFixture?.Setup.DeepClone(), ["tileState"] = tileFixture == null ? null : StorageTileFixture.Observe(tileFixture.Building, limitType, ceramic),
                ["setupFetchCalls"] = setupFetchCalls, ["setupStoreCalls"] = setupStoreCalls,
                ["sweepExamples"] = sweeps?.Examples.DeepClone(), ["pairedRanges"] = sweeps?.Paired ?? 0, ["offeredContexts"] = sweeps?.Contexts ?? 0,
                ["chosenContexts"] = sweeps?.Selections ?? 0, ["assignments"] = sweeps?.Assignments ?? 0,
                ["sweepRanges"] = sweeps?.Ranges ?? 0, ["firstBinRejections"] = sweeps?.RejectedFirst ?? 0,
                ["receiverAcceptances"] = sweeps?.AcceptedReceiver ?? 0,
                ["decisions"] = Segment(decisions, false), ["transfers"] = Segment(transfers, false), ["outstandingJobs"] = jobs.Count,
                ["fallbackEvidenceVersion"] = copyFixture != null && phase == "bounded" ? 1 : (int?)null,
                ["fallbackTransfers"] = Segment(fallbackTransfers, false),
                ["afterDeadline"] = new JObject { ["transfers"] = Segment(transfers, true), ["decisions"] = Segment(decisions, true),
                    ["fallbackTransfers"] = Segment(fallbackTransfers, true),
                    ["lost"] = firstLoss.HasValue && firstLoss.Value > deadline } };
        }

        internal void Relax()
        {
            if (!ownsFixture() || phase != "bounded") throw new InvalidOperationException("The bounded bin is no longer selected.");
            phase = tileFixture == null ? "relaxed" : "setup"; start = Now;
            firstLoss = null;
            hotDelivered = coldDelivered = hotRefused = forbidden = false;
            transfers = new JArray(); decisions = new JArray(); fallbackTransfers = new JArray(); seenDecisions.Clear();
            if (copyFixture == null) limitType.GetMethod("Disable", Type.EmptyTypes)!.Invoke(limits, null);
            else { sweeps!.Stop(); copyFixture.CopyDisabled(limitType); }
            if (tileFixture != null)
            {
                if (Bound("LowLimit") != low || Bound("HighLimit") != 0) throw new InvalidOperationException("The tile did not clear its upper limit.");
                start = Now; phase = "relaxed";
            }
        }

        public void Dispose()
        {
            if (Detached || (active != null && active != this)) return;
            if (active == this) active = null;
            sweeps?.Stop();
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
