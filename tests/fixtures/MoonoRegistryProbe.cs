using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
    private const string StatsOwner = "OniMoono.Host.GameTweaks.fetch-stats";
    private const string ProductOwner = "MaksymShostak.DeliveryTemperatureLimit";
    private static int proofTranspilerFactoryCalls;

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
            foreach (string hook in new[]
            {
                "GenericMemberScopes", "TranspiledCalls", "TranspiledTryEntries",
                "MonoInstanceFieldInjection", "PatchFrames", "PatchDependents"
            })
                host.GetType("OniMoono.Host." + hook, throwOnError: true).GetMethod("Install").Invoke(null, null);
        }
        Run(AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]),
            AssemblyLoadContext.Default.LoadFromAssemblyPath(args[2]), releaseEngineDirectory != null);
        if (releaseEngineDirectory != null)
            Console.WriteLine("ONI fixture release runtime " + Environment.Version);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Assembly product, Assembly moono, bool useReleaseEngine)
    {
        Type tweak = moono.GetType("OniMoono.GameTweaks.FetchByCell", throwOnError: true);
        Type game = Assembly.Load("Assembly-CSharp").GetType("FetchManager", throwOnError: true);
        Type navigator = game.Assembly.GetType("Navigator", throwOnError: true);
        Type worker = game.Assembly.GetType("WorkerBase", throwOnError: true);
        MethodInfo target = game.GetNestedType("FetchablesByPrefabId", BindingFlags.Public)
            .GetMethod("UpdatePickups", new[] { navigator, typeof(int) });
        MethodInfo outer = game.GetMethod("UpdatePickups", new[] { navigator, worker });
        MethodInfo groupPrefix = tweak.GetMethod("GroupPre", HiddenStatic);
        MethodInfo groupPostfix = tweak.GetMethod("GroupPost", HiddenStatic);
        MethodInfo managerPrefix = tweak.GetMethod("ManagerPre", HiddenStatic);
        MethodInfo managerPostfix = tweak.GetMethod("ManagerPost", HiddenStatic);

        var moonoHarmony = new Harmony(MoonoOwner);
        Type fastJobs = moono.GetType("OniMoono.GameTweaks.FastJobs", throwOnError: true);
        Type offsets = moono.GetType("OniMoono.GameTweaks.FastOffsetTables", throwOnError: true);
        var jobsHarmony = new Harmony(JobOwner);
        var offsetsHarmony = new Harmony(OffsetOwner);
        if (useReleaseEngine)
        {
            fastJobs.GetMethod("Install").Invoke(null, new object[] { jobsHarmony });
            offsets.GetMethod("Install").Invoke(null, new object[] { offsetsHarmony });
            tweak.GetMethod("Install").Invoke(null, new object[] { moonoHarmony });
        }
        else
        {
            // Stock Unity's native ECalls cannot be JIT-compiled in this standalone
            // probe. Install the exact released registrations on the tested path.
            Type jobManager = Assembly.Load("Assembly-CSharp-firstpass").GetType("JobManager", throwOnError: true);
            jobsHarmony.Patch(jobManager.GetMethod("Run"), new HarmonyMethod(fastJobs.GetMethod("Run", HiddenStatic)));
            offsetsHarmony.Patch(outer, transpiler: new HarmonyMethod(offsets.GetMethod("UpdatePickupsTranspiler", HiddenStatic)));
            RegisterCoreCallbacks();
        }
        Require(Harmony.GetAllPatchedMethods().Any(method => Harmony.GetPatchInfo(method).Prefixes
            .Any(prefix => prefix.owner == JobOwner && prefix.PatchMethod.Name == "Run")),
            "The released FastJobs runner was not registered.");
        Require(Harmony.GetPatchInfo(outer).Transpilers
            .Any(patch => patch.owner == OffsetOwner && patch.PatchMethod.Name == "UpdatePickupsTranspiler"),
            "The released FastOffsetTables dispatcher transpiler was not registered.");

        var statsHarmony = new Harmony(StatsOwner);
        statsHarmony.Patch(target, new HarmonyMethod(tweak.GetMethod("StatsItemPre", HiddenStatic)),
            new HarmonyMethod(tweak.GetMethod("StatsItemPost", HiddenStatic)));
        statsHarmony.Patch(outer, new HarmonyMethod(tweak.GetMethod("StatsMainPre", HiddenStatic)),
            new HarmonyMethod(tweak.GetMethod("StatsMainPost", HiddenStatic)));

        Type installer = ProductType(product, "DeliveryTemperatureRuntimePatchInstaller");
        Type bindingType = ProductType(product, "HarmonyPatchContractBinding");
        var bindings = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(bindingType));
        InvokeStatic(installer, "PrepareKleiPickupTemperatureGroupingPatches", bindings);
        var bindingTarget = bindingType.GetProperty("TargetMethod", HiddenInstance);
        var bindingMethod = bindingType.GetProperty("PatchMethod", HiddenInstance);
        var bindingKind = bindingType.GetProperty("PatchKind", HiddenInstance);
        Require(bindings.Cast<object>().Select(binding =>
            ((MethodBase)bindingTarget.GetValue(binding)).Name + ":" +
            bindingKind.GetValue(binding) + ":" + ((MethodInfo)bindingMethod.GetValue(binding)).Name)
            .SequenceEqual(new[]
            {
                "UpdatePickups:Prefix:UpdatePickupsPrefix",
                "UpdatePickups:Transpiler:UpdatePickupsTranspiler",
                "UpdatePickups:Postfix:UpdatePickupsPostfix",
                "UpdatePickups:Finalizer:UpdatePickupsFinalizer",
                "Compare:Transpiler:PickupComparerTranspiler"
            }), "Expected the exact five Klei pickup bindings.");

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
        void Check(object stage, bool prefixPresent)
        {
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

        MethodInfo skipFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcherFactory), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(skipFactory));
        RequireRefusal(after, true, "skipping Harmony prefix");
        foreign.Unpatch(outer, skipFactory);

        MethodInfo observe = typeof(MoonoRegistryProbe).GetMethod(nameof(Observe), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(observe));
        foreign.Patch(target, new HarmonyMethod(observe));
        Check(after, true);
        foreign.Unpatch(outer, observe);
        foreign.Unpatch(target, observe);

        moonoHarmony.Unpatch(outer, managerPostfix);
        RequireRefusal(after, true, "incomplete or duplicated");
        moonoHarmony.Patch(outer, postfix: new HarmonyMethod(managerPostfix));

        moonoHarmony.Patch(outer, new HarmonyMethod(managerPrefix));
        RequireRefusal(after, true, "incomplete or duplicated");
        moonoHarmony.Unpatch(outer, managerPrefix);
        moonoHarmony.Patch(outer, new HarmonyMethod(managerPrefix));
        Check(after, true);

        foreign.Patch(managerPrefix, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method");
        foreign.Unpatch(managerPrefix, observe);
        Check(after, true);

        MethodInfo added = tweak.GetMethod("Added", HiddenStatic);
        foreign.Patch(added, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method", "Added");
        foreign.Unpatch(added, observe);

        moonoHarmony.Unpatch(target, groupPrefix);
        Check(after, false);
        foreign.Patch(managerPostfix, new HarmonyMethod(observe));
        RequireRefusal(after, false, "Harmony changed Moono proof method");
        foreign.Unpatch(managerPostfix, observe);

        foreach (MethodBase original in Harmony.GetAllPatchedMethods().Where(original =>
            Harmony.GetPatchInfo(original).Owners.Contains(MoonoOwner)).ToArray())
            moonoHarmony.Unpatch(original, HarmonyPatchType.All, MoonoOwner);
        state.SetValue(null, Enum.Parse(state.FieldType, "Unchecked"));
        Require(Harmony.GetPatchInfo(outer).Prefixes.Any(patch => patch.owner == StatsOwner),
            "The released timing siblings were removed along with the grouping callbacks.");
        Check(after, false);

        // A later game must still reach Klei's pickup path after Moono unregisters.
        foreign.Patch(outer, new HarmonyMethod(skipDispatcher));
        try
        {
            RequireRefusal(after, false, "FetchManager.UpdatePickups", "skipping Harmony prefix");
        }
        finally
        {
            foreign.Unpatch(outer, skipDispatcher);
        }
        Check(after, false);

        // A later boundary observes re-registered callbacks and a fresh decision.
        RegisterCoreCallbacks();
        RequireRefusal(after, true, "have yet to yield");
        state.SetValue(null, Enum.Parse(state.FieldType, "Off"));
        Check(after, true);
        MethodInfo checkDecision = tweak.GetMethod("Check", HiddenStatic);
        foreign.Patch(checkDecision, new HarmonyMethod(observe));
        RequireRefusal(after, true, "Harmony changed Moono proof method", "Check");
        foreign.Unpatch(checkDecision, observe);
        Check(after, true);
        Require(Harmony.GetPatchInfo(target).Postfixes
            .Any(patch => patch.owner == MoonoOwner && patch.PatchMethod == groupPostfix),
            "Re-registered Moono group postfix was not retained.");

        object last = bindings[bindings.Count - 1];
        var lastTarget = (MethodBase)bindingTarget.GetValue(last);
        var lastPatch = (MethodInfo)bindingMethod.GetValue(last);
        ownHarmony.Unpatch(lastTarget, lastPatch);
        RequireRefusal(after, true, "could not verify its installed binding",
            lastTarget.DeclaringType.FullName + "." + lastTarget.Name, lastPatch.Name);

        void RegisterCoreCallbacks()
        {
            moonoHarmony.Patch(target, new HarmonyMethod(groupPrefix) { priority = Priority.Last },
                new HarmonyMethod(groupPostfix));
            moonoHarmony.Patch(outer, new HarmonyMethod(managerPrefix), new HarmonyMethod(managerPostfix));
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

    private static void Observe() { }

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
