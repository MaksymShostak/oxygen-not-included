using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;

internal static class MoonoRegistryProbe
{
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string MoonoOwner = "OniMoono.Host.GameTweaks.fetch-by-cell";
    private const string OffsetOwner = "OniMoono.Host.GameTweaks.fast-offset-tables";
    private const string JobOwner = "OniMoono.Host.GameTweaks.fast-jobs";
    private const string ProductOwner = "MaksymShostak.DeliveryTemperatureLimit";
    private static int proofTranspilerFactoryCalls;
    private static Type dependencyTracker;

    private static void Main(string[] args)
    {
        // Stock ONI Harmony uses this serializer for its own in-process patch metadata.
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
        string managedDirectory = args[0];
        string releaseEngineDirectory = args.Length == 4 ? args[3] : null;
        AppContext.SetData("MonoMod.DMDType", releaseEngineDirectory == null ? "cecil" : "dynamicmethod");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (releaseEngineDirectory != null)
            {
                string releasePath = Path.Combine(releaseEngineDirectory, name.Name + ".dll");
                if (File.Exists(releasePath))
                    return context.LoadFromAssemblyPath(releasePath);
            }
            string path = Path.Combine(managedDirectory, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        if (releaseEngineDirectory != null)
        {
            Type unityObject = Type.GetType("UnityEngine.Object, UnityEngine.CoreModule", throwOnError: true);
            Require(unityObject.Assembly.GetName().Name == "OniMoono.UnityEngine",
                "The release UnityEngine.Object forwarder did not bind to Moono's engine.");
            Assembly host = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(releaseEngineDirectory, "OniMoono.dll"));
            dependencyTracker = host.GetType("OniMoono.Host.PatchDependents", throwOnError: true);
            dependencyTracker.GetMethod("Install").Invoke(null, null);
            host.GetType("OniMoono.Host.PatchFrames", throwOnError: true).GetMethod("Install").Invoke(null, null);
        }
        Run(AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]),
            AssemblyLoadContext.Default.LoadFromAssemblyPath(args[2]));
        if (releaseEngineDirectory != null)
            Console.WriteLine("ONI fixture release runtime " + Environment.Version);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Assembly product, Assembly moono)
    {
        Type tweak = moono.GetType("OniMoono.GameTweaks.FetchByCell", throwOnError: true);
        Type grouping = ProductType(product, "KleiPickupTemperatureGroupingPatches");
        var target = (MethodInfo)InvokeStatic(grouping, "ResolveFetchablesByPrefabIdUpdatePickupsTarget");
        Type worker = target.DeclaringType.Assembly.GetType("WorkerBase", throwOnError: true);
        MethodInfo outer = target.DeclaringType.DeclaringType.GetMethod("UpdatePickups",
            new[] { target.GetParameters()[0].ParameterType, worker });
        MethodInfo groupPrefix = tweak.GetMethod("GroupPre", HiddenStatic);
        MethodInfo groupPostfix = tweak.GetMethod("GroupPost", HiddenStatic);
        MethodInfo managerPrefix = tweak.GetMethod("ManagerPre", HiddenStatic);
        MethodInfo managerPostfix = tweak.GetMethod("ManagerPost", HiddenStatic);

        Type offsets = moono.GetType("OniMoono.GameTweaks.FastOffsetTables", throwOnError: true);
        MethodInfo offsetTranspiler = offsets.GetMethod("UpdatePickupsTranspiler", HiddenStatic);
        var offsetHarmony = new Harmony(OffsetOwner);
        offsetHarmony.Patch(outer, transpiler: new HarmonyMethod(offsetTranspiler));

        var instanceRunner = (MethodInfo)InvokeStatic(grouping, "ResolvePickupInstanceJobRunnerTarget");
        var staticRunner = (MethodInfo)InvokeStatic(grouping, "ResolvePickupJobRunnerTarget");
        Type fastJobs = moono.GetType("OniMoono.GameTweaks.FastJobs", throwOnError: true);
        MethodInfo scheduler = fastJobs.GetMethod("Run", HiddenStatic);
        var jobHarmony = new Harmony(JobOwner);
        jobHarmony.Patch(instanceRunner, prefix: new HarmonyMethod(scheduler));
        var moonoHarmony = new Harmony(MoonoOwner);
        moonoHarmony.Patch(target, new HarmonyMethod(groupPrefix) { priority = Priority.Last },
            new HarmonyMethod(groupPostfix));
        moonoHarmony.Patch(outer, new HarmonyMethod(managerPrefix), new HarmonyMethod(managerPostfix));

        Type installer = ProductType(product, "DeliveryTemperatureRuntimePatchInstaller");
        Type bindingType = ProductType(product, "HarmonyPatchContractBinding");
        var bindings = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(bindingType));
        InvokeStatic(installer, "PrepareKleiPickupTemperatureGroupingPatches", bindings);
        Require(bindings.Count == 5, "Expected five actual Klei bindings.");

        object CaptureRegistry() => InvokeStatic(installer, "CaptureHarmonyRegistry", true, false);
        Type compatibility = ProductType(product, "MoonoFetchByCellCompatibility");
        object PrepareFromCurrentRegistry()
        {
            object registry = CaptureRegistry();
            object prefixes = registry.GetType().GetProperty("ActivePrefixes", HiddenInstance).GetValue(registry);
            return InvokeStatic(compatibility, "Prepare", bindings, prefixes);
        }

        var foreign = new Harmony("oni.fixture.moono-unapproved");
        MethodInfo proofTranspilerFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(ProofTranspilerFactory), HiddenStatic);
        foreign.Patch(managerPrefix, transpiler: new HarmonyMethod(proofTranspilerFactory));
        int factoryCallsAfterPatch = proofTranspilerFactoryCalls;
        Require(factoryCallsAfterPatch > 0, "Harmony did not invoke the test factory during patching.");
        _ = PrepareFromCurrentRegistry();
        Require(proofTranspilerFactoryCalls == factoryCallsAfterPatch,
            "Reading Moono's original callback invoked a foreign transpiler factory.");
        foreign.Unpatch(managerPrefix, proofTranspilerFactory);

        object yielding = PrepareFromCurrentRegistry();
        Require(yielding != null, "Structural proof refused the released Moono methods.");
        Type stageType = ProductType(product, "RuntimeAuthorityVerificationStage");
        object before = Enum.Parse(stageType, "BeforeInstallation");
        object after = Enum.Parse(stageType, "AfterInstallation");
        MethodInfo verify = yielding.GetType().GetMethod("Verify", HiddenInstance);
        Assembly harmonyAssembly = typeof(Harmony).Assembly;
        object mutationMonitor = typeof(PatchProcessor).GetField("locker", HiddenStatic).GetValue(null);
        object stateMonitor = harmonyAssembly.GetType("HarmonyLib.HarmonySharedState", true)
            .GetField("state", HiddenStatic).GetValue(null);
        object detourMonitor = harmonyAssembly.GetType("HarmonyLib.PatchTools", true)
            .GetField("detours", HiddenStatic).GetValue(null);

        void Check(object stage, bool prefixPresent)
        {
            lock (mutationMonitor)
            lock (stateMonitor)
            lock (detourMonitor)
                verify.Invoke(yielding, new object[] { stage, prefixPresent, CaptureRegistry() });
        }

        void RequireRefusal(object stage, bool prefixPresent, params string[] reasons)
        {
            try
            {
                Check(stage, prefixPresent);
            }
            catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
                "HarmonyPatchContractViolationException" &&
                reasons.All(reason => exception.InnerException.Message.Contains(reason, StringComparison.Ordinal)))
            {
                return;
            }
            throw new InvalidOperationException("Expected a pickup authority refusal for " + string.Join(", ", reasons) + ".");
        }

        var state = tweak.GetField("state", HiddenStatic);
        Require(state.GetValue(null).ToString() == "Unchecked", "Fresh Moono state was already decided.");
        RequireRefusal(before, true, "have yet to yield");
        // Exercise the Off admission boundary without invoking the ONI player or its startup scheduler.
        state.SetValue(null, Enum.Parse(state.FieldType, "Off"));
        Check(before, true);
        FieldInfo active = tweak.GetField("active", HiddenStatic);
        active.SetValue(null, true);
        RequireRefusal(before, true, "have yet to yield");
        active.SetValue(null, false);
        RequireRefusal(after, true, "could not verify its installed binding");

        var ownHarmony = new Harmony(ProductOwner);
        object verified = InvokeStatic(ProductType(product, "HarmonyPatchContractBindingVerifier"), "VerifyAll", bindings);
        InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verified,
            (System.Action)(() => Check(after, true)));
        Require(Harmony.GetPatchInfo(target).Prefixes.Any(prefix => prefix.owner == MoonoOwner && prefix.PatchMethod == groupPrefix),
            "Moono prefix did not remain registered.");

        MethodInfo skipDispatcher = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcher), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "skipping Harmony prefix");
        foreign.Unpatch(outer, skipDispatcher);
        Check(after, true);

        MethodInfo skipFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcherFactory), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(skipFactory));
        RequireRefusal(after, true, "skipping Harmony prefix or factory");
        foreign.Unpatch(outer, skipFactory);
        Check(after, true);

        foreign.Patch(instanceRunner, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "replace the instance pickup job runner");
        foreign.Unpatch(instanceRunner, skipDispatcher);
        Check(after, true);

        MethodInfo replaceInput = typeof(MoonoRegistryProbe).GetMethod(nameof(ReplaceJobInput), HiddenStatic);
        foreign.Patch(staticRunner, prefix: new HarmonyMethod(replaceInput));
        RequireRefusal(after, true, "replace a pickup dispatch argument");
        foreign.Unpatch(staticRunner, replaceInput);
        MethodInfo aliasedInput = typeof(MoonoRegistryProbe).GetMethod(nameof(ReplaceAliasedJobInput), HiddenStatic);
        foreign.Patch(staticRunner, prefix: new HarmonyMethod(aliasedInput));
        RequireRefusal(after, true, "replace a pickup dispatch argument");
        foreign.Unpatch(staticRunner, aliasedInput);
        MethodInfo observeInput = typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveJobInput), HiddenStatic);
        foreign.Patch(staticRunner, prefix: new HarmonyMethod(observeInput));
        Check(after, true);
        foreign.Unpatch(staticRunner, observeInput);

        var stateObserver = typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveJobState), HiddenStatic);
        var statePostfix = typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveJobStatePostfix), HiddenStatic);
        foreign.Patch(staticRunner, prefix: new HarmonyMethod(stateObserver), postfix: new HarmonyMethod(statePostfix));
        Check(after, true);
        foreign.Unpatch(staticRunner, stateObserver);
        foreign.Unpatch(staticRunner, statePostfix);
        var readOnlyAlias = typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveAliasedJobInput), HiddenStatic);
        foreign.Patch(staticRunner, prefix: new HarmonyMethod(readOnlyAlias));
        Check(after, true);
        foreign.Unpatch(staticRunner, readOnlyAlias);

        var replaceNavigator = typeof(MoonoRegistryProbe).GetMethod(nameof(ReplaceNavigator), HiddenStatic);
        foreign.Patch(target, prefix: new HarmonyMethod(replaceNavigator));
        RequireRefusal(after, true, "replace a pickup dispatch argument");
        foreign.Unpatch(target, replaceNavigator);

        var (collectionDispatch, collectionCount, collectionAdd) =
            ((MethodInfo, MethodInfo, MethodInfo))InvokeStatic(grouping, "ResolvePickupCollectionTargets");
        foreign.Patch(collectionDispatch, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "pickup collection dispatch");
        foreign.Unpatch(collectionDispatch, skipDispatcher);
        foreign.Patch(collectionCount, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "pickup collection dispatch");
        foreign.Unpatch(collectionCount, skipDispatcher);
        foreign.Patch(collectionAdd, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "pickup collection dispatch");
        foreign.Unpatch(collectionAdd, skipDispatcher);

        var nextWork = (MethodInfo)InvokeStatic(grouping, "ResolvePickupNextWorkItemTarget");
        // Moono can compile an unpatched caller without publishing a patch record.
        typeof(Harmony).Assembly.GetType("HarmonyLib.PatchFunctions", true)
            .GetMethod("UpdateWrapper", HiddenStatic | BindingFlags.Public)
            .Invoke(null, new object[] { nextWork, new PatchInfo() });
        Require(Harmony.GetPatchInfo(nextWork) == null, "The copied job runner unexpectedly has registry metadata.");
        Check(after, true);
        var replaceNextResult = typeof(MoonoRegistryProbe).GetMethod(nameof(ReplaceNextResult), HiddenStatic);
        foreign.Patch(nextWork, postfix: new HarmonyMethod(replaceNextResult));
        RequireRefusal(after, true, "replace the pickup decision result");
        foreign.Unpatch(nextWork, replaceNextResult);
        Check(after, true);

        // The metadata can say that the proof method is unpatched even while a
        // previously published replacement still intercepts its execution.
        MethodInfo staleProofWrapper = foreign.Patch(groupPrefix, prefix: new HarmonyMethod(skipDispatcher));
        Type shared = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState", throwOnError: true);
        shared.GetMethod("UpdatePatchInfo", HiddenStatic | BindingFlags.Public)
            .Invoke(null, new object[] { groupPrefix, staleProofWrapper, new PatchInfo() });
        RequireRefusal(after, true, "Harmony changed Moono proof method", "GroupPre");
        foreign.Unpatch(groupPrefix, skipDispatcher);
        Check(after, true);

        var groupingPrefix = (MethodInfo)bindingType.GetProperty("PatchMethod", HiddenInstance).GetValue(bindings[0]);
        Require(groupingPrefix.Name == "UpdatePickupsPrefix", "The product group prefix binding moved.");
        foreign.Patch(groupingPrefix, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "could not verify its installed binding", groupingPrefix.Name);
        foreign.Unpatch(groupingPrefix, skipDispatcher);
        Check(after, true);

        var equalityHelper = (MethodInfo)InvokeStatic(grouping, "ResolveHaveSameTemperatureEligibilityClassTarget");
        foreign.Patch(equalityHelper, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "Harmony changed Supercooled pickup helper", equalityHelper.Name);
        foreign.Unpatch(equalityHelper, skipDispatcher);
        Check(after, true);

        var sharedKeyResolver = (MethodInfo)InvokeStatic(grouping, "ResolveTemperatureEligibilityClassKeyTarget");
        foreign.Patch(sharedKeyResolver, prefix: new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "Harmony changed Supercooled pickup helper", sharedKeyResolver.Name);
        foreign.Unpatch(sharedKeyResolver, skipDispatcher);
        Check(after, true);

        var comparer = (MethodInfo)InvokeStatic(grouping, "ResolvePickupComparerIncludingPriorityCompareTarget");
        var replaceResult = typeof(MoonoRegistryProbe).GetMethod(nameof(ReplaceComparison), HiddenStatic);
        foreign.Patch(comparer, postfix: new HarmonyMethod(replaceResult));
        RequireRefusal(after, true, "replace the pickup decision result");
        foreign.Unpatch(comparer, replaceResult);
        foreign.Patch(comparer, finalizer: new HarmonyMethod(replaceResult));
        RequireRefusal(after, true, "replace the pickup decision result");
        foreign.Unpatch(comparer, replaceResult);
        Check(after, true);

        FieldInfo compareInst = comparer.DeclaringType.GetField("CompareInst", BindingFlags.Public | BindingFlags.Static);
        object stockComparison = compareInst.GetValue(null);
        var changedSort = new DynamicMethod("FixtureComparison", typeof(int), comparer.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
        changedSort.GetILGenerator().Emit(OpCodes.Ldc_I4_0);
        changedSort.GetILGenerator().Emit(OpCodes.Ret);
        compareInst.SetValue(null, changedSort.CreateDelegate(compareInst.FieldType));
        RequireRefusal(after, true, "live pickup sort delegate has changed");
        compareInst.SetValue(null, stockComparison);
        Check(after, true);

        var pickupWorker = (MethodInfo)InvokeStatic(grouping, "ResolvePickupWorkerRunTarget");
        MethodInfo skipWorker = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipWorkerInstructions), HiddenStatic);
        foreign.Patch(pickupWorker, transpiler: new HarmonyMethod(skipWorker));
        RequireRefusal(after, true, "unverified Harmony patch", "pickup worker dispatch");
        foreign.Unpatch(pickupWorker, skipWorker);
        Check(after, true);

        MethodInfo observe = typeof(MoonoRegistryProbe).GetMethod(nameof(Observe), HiddenStatic);
        foreign.Patch(pickupWorker, postfix: new HarmonyMethod(observe));
        Check(after, true);
        foreign.Unpatch(pickupWorker, observe);

        var groupingTranspiler = (MethodInfo)bindingType.GetProperty("PatchMethod", HiddenInstance).GetValue(bindings[1]);
        Require(groupingTranspiler.Name == "UpdatePickupsTranspiler", "The product group transpiler binding moved.");
        foreign.Patch(groupingTranspiler, prefix: new HarmonyMethod(observe));
        RequireRefusal(after, true, "could not verify its installed binding", groupingTranspiler.Name);
        foreign.Unpatch(groupingTranspiler, observe);
        Check(after, true);

        MethodInfo offsetHelper = offsets.GetMethod("FixOffsets", HiddenStatic);
        foreign.Patch(offsetHelper, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method", "FixOffsets");
        foreign.Unpatch(offsetHelper, observe);
        Check(after, true);
        offsetHarmony.Unpatch(outer, offsetTranspiler);
        Check(after, true);
        offsetHarmony.Patch(outer, transpiler: new HarmonyMethod(offsetTranspiler));

        void RebuildDispatcher()
        {
            moonoHarmony.Unpatch(outer, managerPostfix);
            moonoHarmony.Patch(outer, postfix: new HarmonyMethod(managerPostfix));
        }

        MethodInfo bypassPickupJob = typeof(MoonoRegistryProbe).GetMethod(nameof(BypassPickupJob), HiddenStatic);
        foreign.Patch(offsetTranspiler, postfix: new HarmonyMethod(bypassPickupJob));
        RebuildDispatcher();
        foreign.Unpatch(offsetTranspiler, bypassPickupJob);
        Require(Harmony.GetPatchInfo(offsetTranspiler)?.Postfixes.Any() != true,
            "The offset transpiler still has the fixture postfix.");
        var dependencyRecord = (IDictionary)dependencyTracker?.GetField("calleesOf", HiddenStatic)?.GetValue(null);
        object observedCalls = dependencyRecord?[outer];
        RequireRefusal(after, true, "active pickup wrapper", "FetchManager.UpdatePickups");
        Require(dependencyTracker == null || (observedCalls != null && ReferenceEquals(observedCalls, dependencyRecord[outer])),
            "Reading an emitted preview changed Moono's live dependency record.");
        RebuildDispatcher();
        Check(after, true);

        foreign.Patch(managerPrefix, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method");
        foreign.Unpatch(managerPrefix, observe);
        Check(after, true);

        MethodInfo added = tweak.GetMethod("Added", HiddenStatic);
        foreign.Patch(added, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method", "Added");
        foreign.Unpatch(added, observe);
        Check(after, true);

        moonoHarmony.Unpatch(target, groupPrefix);
        Check(after, false);
        foreign.Patch(managerPostfix, new HarmonyMethod(observe));
        RequireRefusal(after, false, "Harmony changed Moono proof method");
        foreign.Unpatch(managerPostfix, observe);
        Check(after, false);

        moonoHarmony.Unpatch(target, groupPostfix);
        moonoHarmony.Unpatch(outer, managerPrefix);
        moonoHarmony.Unpatch(outer, managerPostfix);
        Check(after, false);
        foreign.Patch(outer, new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, false, "skipping Harmony prefix");
        foreign.Unpatch(outer, skipDispatcher);

        object last = bindings[bindings.Count - 1];
        var lastTarget = (MethodBase)bindingType.GetProperty("TargetMethod", HiddenInstance).GetValue(last);
        var lastPatch = (MethodInfo)bindingType.GetProperty("PatchMethod", HiddenInstance).GetValue(last);
        ownHarmony.Unpatch(lastTarget, lastPatch);
        RequireRefusal(after, false, "could not verify its installed binding",
            lastTarget.DeclaringType.FullName + "." + lastTarget.Name, lastPatch.Name);

        var duplicate = new AssemblyLoadContext("duplicate-supercooled", isCollectible: true).LoadFromAssemblyPath(product.Location);
        Require(duplicate.ManifestModule.ModuleVersionId == product.ManifestModule.ModuleVersionId && duplicate != product,
            "Could not load a duplicate product module for the preflight control.");
        var lastOnly = Array.CreateInstance(bindingType, 1);
        lastOnly.SetValue(last, 0);
        object verifyLastOnly = InvokeStatic(ProductType(product, "HarmonyPatchContractBindingVerifier"), "VerifyAll", lastOnly);
        try
        {
            InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verifyLastOnly, null);
            throw new InvalidOperationException("The duplicate product module was accepted before mutation.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("ambiguous before registration"))
        {
            Require(Harmony.GetPatchInfo(lastTarget)?.Transpilers.Any(patch => patch.owner == ProductOwner) != true,
                "The duplicate product module added a binding before refusal.");
        }
    }

    private static bool SkipDispatcher() => false;

    private static MethodInfo SkipDispatcherFactory(MethodBase original) =>
        typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcher), HiddenStatic);

    private static MethodInfo ProofTranspilerFactory(MethodBase original)
    {
        proofTranspilerFactoryCalls++;
        return typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveInstructions), HiddenStatic);
    }

    private static IEnumerable<CodeInstruction> ObserveInstructions(IEnumerable<CodeInstruction> instructions) => instructions;

    private static IEnumerable<CodeInstruction> SkipWorkerInstructions(IEnumerable<CodeInstruction> instructions) =>
        new[] { new CodeInstruction(OpCodes.Ret) };

    private static void BypassPickupJob(ref IEnumerable<CodeInstruction> __result)
    {
        var code = __result.ToList();
        var pickupJob = code.Single(instruction => instruction.opcode == OpCodes.Call &&
            instruction.operand is MethodInfo method && method.DeclaringType?.Name == "GlobalJobManager" &&
            method.Name == "Run");
        pickupJob.opcode = OpCodes.Pop;
        pickupJob.operand = null;
        __result = code;
    }

    private static void Observe() { }

    private static void ReplaceJobInput(ref IWorkItemCollection __0) => __0 = null;

    private static void ReplaceAliasedJobInput([HarmonyArgument("__args")] object[] arguments) => arguments[0] = null;

    private static void ObserveAliasedJobInput([HarmonyArgument(0)] IWorkItemCollection work) { }

    private static void ObserveJobState(out int __state) => __state = 0;

    private static void ObserveJobStatePostfix(int __state) { }

    private static void ReplaceNextResult(ref bool __result) => __result = false;

    private static void ReplaceComparison(ref int __result) => __result = 0;

    private static void ObserveJobInput(IWorkItemCollection __0) { }

    private static void ReplaceNavigator(ref Navigator __0) => __0 = null;

    private static Type ProductType(Assembly product, string name) =>
        product.GetType("DeliveryTemperatureLimit." + name, throwOnError: true);

    private static object InvokeStatic(Type type, string method, params object[] arguments) =>
        type.GetMethod(method, HiddenStatic).Invoke(null, arguments);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
