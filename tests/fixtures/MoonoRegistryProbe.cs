using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using OniMoono.Host;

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
    private static int bypassedPickupTranspilerCalls;
    private static MethodInfo offTargetFactoryResult;
    private static int offTargetFactoryCalls;

    private static void Main(string[] args)
    {
        // Stock ONI Harmony uses this serializer for its own in-process patch metadata.
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
        string managedDirectory = args[0];
        string releaseEngineDirectory = args.Length >= 4 ? args[3] : null;
        bool verifyCompatibleInstallation = args.Length == 5 && args[4] == "verify-compatible-installation";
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
        PickupPublicationReceiptsV2.Install();
        if (releaseEngineDirectory != null)
        {
            Type unityObject = Type.GetType("UnityEngine.Object, UnityEngine.CoreModule", throwOnError: true);
            Require(unityObject.Assembly.GetName().Name == "OniMoono.UnityEngine",
                "The release UnityEngine.Object forwarder did not bind to Moono's engine.");
            if (!verifyCompatibleInstallation)
            {
                Assembly host = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(releaseEngineDirectory, "OniMoono.dll"));
                PickupPublicationReceiptsV2.ObserveReleasedCopies(host);
                foreach (string hook in new[]
                {
                    "GenericMemberScopes", "TranspiledCalls", "TranspiledTryEntries",
                    "MonoInstanceFieldInjection", "PatchFrames", "PatchDependents"
                })
                    host.GetType("OniMoono.Host." + hook, throwOnError: true).GetMethod("Install").Invoke(null, null);
            }
        }
        Assembly product = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]);
        Assembly moono = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[2]);
        Assembly gameAssembly = Assembly.Load("Assembly-CSharp");
        RequireLoadedFrom(product, args[1]);
        RequireLoadedFrom(moono, args[2]);
        RequireLoadedFrom(gameAssembly, Path.Combine(managedDirectory, "Assembly-CSharp.dll"));
        Run(product, moono, gameAssembly, Path.Combine(managedDirectory, "0Harmony.dll"),
            releaseEngineDirectory != null, verifyCompatibleInstallation);
        if (verifyCompatibleInstallation)
            Console.WriteLine("ONI fixture compatible host installed a verified plan");
        else if (releaseEngineDirectory != null)
            Console.WriteLine("ONI fixture release runtime " + Environment.Version);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(
        Assembly product, Assembly moono, Assembly gameAssembly, string harmonyPath, bool useReleaseEngine,
        bool verifyCompatibleInstallation)
    {
        RequireLoadedFrom(typeof(Harmony).Assembly, harmonyPath);
        Type tweak = moono.GetType("OniMoono.GameTweaks.FetchByCell", throwOnError: true);
        Type game = gameAssembly.GetType("FetchManager", throwOnError: true);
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
        Patch[] dispatcherTranspilers = Harmony.GetPatchInfo(outer).Transpilers.ToArray();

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

        object comparerPublication = null;
        object yielding = null;
        Type publisherType = ProductType(product, "MoonoPickupPublicationReceipts");
        var hostArguments = new object[] { moono, false };
        object releasedPublisher = InvokeStatic(publisherType, "Find", hostArguments);
        if (verifyCompatibleInstallation)
        {
            Require((bool)hostArguments[1] && releasedPublisher != null,
                "The production binder did not discover the compatible publisher.");
            VerifyCompatibleHostInstallation(product, gameAssembly, installer, tweak);
            return;
        }
        Require((bool)hostArguments[1] == useReleaseEngine && releasedPublisher == null,
            "Expected no publisher and the pinned Moono host only in the release-runtime probe.");
        object fixturePublisher = InvokeStatic(publisherType, "ReadFrom", typeof(MoonoRegistryProbe).Assembly);
        Require(fixturePublisher != null, "The probe did not resolve its early publisher.");
        object receipts = fixturePublisher;
        var comparerTarget = (MethodBase)bindingTarget.GetValue(bindings[bindings.Count - 1]);
        object CaptureRegistry() => InvokeStatic(installer, "CaptureHarmonyRegistry", true, false, true,
            comparerPublication, yielding, receipts);
        Type compatibility = ProductType(product, "MoonoFetchByCellCompatibility");
        object PrepareFromCurrentRegistry()
        {
            object registry = CaptureRegistry();
            object prefixes = registry.GetType().GetProperty("ActivePrefixes", HiddenInstance).GetValue(registry);
            return InvokeStatic(compatibility, "Prepare", bindings, prefixes);
        }

        var foreign = new Harmony("oni.fixture.moono-unapproved");
        MethodInfo observe = typeof(MoonoRegistryProbe).GetMethod(nameof(Observe), HiddenStatic);
        const BindingFlags harmonyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type shared = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState", throwOnError: true);
        MethodInfo readMetadata = shared.GetMethod("GetPatchInfo", harmonyStatic);
        MethodInfo publish = shared.GetMethod("UpdatePatchInfo", harmonyStatic);
        MethodInfo updateWrapper = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchFunctions", throwOnError: true)
            .GetMethod("UpdateWrapper", harmonyStatic);
        MethodInfo Emit(MethodBase original, PatchInfo info) =>
            (MethodInfo)updateWrapper.Invoke(null, new object[] { original, info });
        void Publish(MethodBase original, MethodInfo wrapper, PatchInfo info) =>
            publish.Invoke(null, new object[] { original, wrapper, info });
        MethodInfo proofTranspilerFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(ProofTranspilerFactory), HiddenStatic);
        foreign.Patch(managerPrefix, transpiler: new HarmonyMethod(proofTranspilerFactory));
        int factoryCallsAfterPatch = proofTranspilerFactoryCalls;
        Require(factoryCallsAfterPatch > 0, "Harmony did not invoke the test factory during patching.");
        _ = PrepareFromCurrentRegistry();
        Require(proofTranspilerFactoryCalls == factoryCallsAfterPatch,
            "Reading Moono's original callback invoked a foreign transpiler factory.");
        foreign.Unpatch(managerPrefix, proofTranspilerFactory);

        foreign.Patch(target, transpiler: new HarmonyMethod(proofTranspilerFactory));
        int factoryCallsBeforePreflight = proofTranspilerFactoryCalls;
        try
        {
            var preflightBindings = (IList)Activator.CreateInstance(bindings.GetType());
            InvokeStatic(installer, "PrepareKleiPickupTemperatureGroupingPatches", preflightBindings);
            throw new InvalidOperationException("The Klei preflight accepted a watched transpiler factory.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("transpiler factory", StringComparison.Ordinal))
        {
            Require(proofTranspilerFactoryCalls == factoryCallsBeforePreflight, "The Klei preflight invoked the foreign factory.");
        }
        finally
        {
            foreign.Unpatch(target, proofTranspilerFactory);
        }

        yielding = PrepareFromCurrentRegistry();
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
        receipts = releasedPublisher;
        RequireRefusal(before, true, "executing inner pickup method", "no confirmed Harmony publication");
        receipts = fixturePublisher;
        Check(before, true);
        object retainedPlan = useReleaseEngine ? CreateRetainedPlan(product, installer, CaptureRegistry(), before) : null;
        FieldInfo active = tweak.GetField("active", HiddenStatic);
        active.SetValue(null, true);
        RequireRefusal(before, true, "have yet to yield");
        active.SetValue(null, false);
        RequireRefusal(after, true, "could not verify its installed binding");

        var ownHarmony = new Harmony(ProductOwner);
        object verified = InvokeStatic(ProductType(product, "HarmonyPatchContractBindingVerifier"), "VerifyAll", bindings);
        var (hiddenMetadata, hiddenWrapper) = LeaveOutOfOrderPublication(target, groupPrefix, registerPatch: false);
        object registryBoundary = InvokeStatic(installer, "ResolveRegistryBoundary");
        try
        {
            InvokeStatic(installer, "RequireAttestedMoonoPickupBeforeInstallation", registryBoundary, receipts);
            throw new InvalidOperationException("Stale metadata hid the running GroupPre from the ordinary Klei guard.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("before installing the selected plan", StringComparison.Ordinal))
        {
            Require((bool)InvokeInstance(registryBoundary, "HasPublishedWrapper", target, hiddenWrapper),
                "The Klei guard disturbed the ambiguous detour.");
        }
        Publish(target, hiddenWrapper, hiddenMetadata);
        Check(before, true);

        var (preexistingMetadata, preexistingWrapper) = LeaveOutOfOrderPublication(target, observe);
        RequireRefusal(before, true, "executing inner pickup method", "no confirmed Harmony publication");
        try
        {
            InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verified, null, receipts, true);
            throw new InvalidOperationException("The installation batch accepted stale pre-existing pickup metadata.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("before rebuilding", StringComparison.Ordinal))
        {
            foreach (MethodBase original in bindings.Cast<object>().Select(binding => (MethodBase)bindingTarget.GetValue(binding)).Distinct())
                Require(Harmony.GetPatchInfo(original)?.Owners.Contains(ProductOwner) != true,
                    "The batch mutated a pickup target before verifying all pre-existing receipts.");
        }
        Publish(target, preexistingWrapper, preexistingMetadata);
        foreign.Unpatch(target, observe);
        Check(before, true);

        MethodInfo foreignTranspiler = typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveInstructions), HiddenStatic);
        foreign.Patch(target, transpiler: new HarmonyMethod(foreignTranspiler));
        try
        {
            InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verified, null, receipts, true);
            throw new InvalidOperationException("The installation batch invoked a surviving unverified transpiler.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("unverified transpiler", StringComparison.Ordinal))
        {
            Require(!Harmony.GetPatchInfo(target).Owners.Contains(ProductOwner),
                "The protected pickup target changed before its surviving callback was verified.");
        }
        finally
        {
            foreign.Unpatch(target, foreignTranspiler);
        }

        // Simulate the Harmony detour table retaining an unpublished closed key.
        // This assertion reads the key set only and does not detour a generic body.
        MethodInfo openProof = typeof(MoonoRegistryProbe).GetMethod(nameof(GenericProofMethod), HiddenStatic);
        MethodInfo closedProof = openProof.MakeGenericMethod(typeof(int));
        var detours = (IDictionary)ReadProperty(registryBoundary, "Detours");
        lock (PickupPublicationReceiptsV2.RegistryState)
        lock (detours)
        {
            Require((bool)InvokeInstance(registryBoundary, "HasPublisherReceiptForProofMethod", openProof, receipts),
                "An untouched generic proof method was refused.");
            detours.Add(closedProof, detours[target]);
            try
            {
                Require(!(bool)InvokeInstance(registryBoundary, "HasPublisherReceiptForProofMethod", openProof, receipts),
                    "An unpublished closed detour was hidden by its unpatched generic definition.");
            }
            finally
            {
                detours.Remove(closedProof);
            }
        }

        MethodInfo reentrantComparer = null;
        PickupPublicationReceiptsV2.AfterEmptyWrapperRebuilt = original =>
        {
            if (!Equals(original, comparerTarget) || reentrantComparer != null)
                return;
            var registered = (PatchInfo)readMetadata.Invoke(null, new object[] { original });
            reentrantComparer = Emit(original, registered);
            Publish(original, reentrantComparer, registered);
        };
        try
        {
            InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verified,
                (System.Action<object>)(_ => throw new InvalidOperationException("Initiate fixture rollback.")), receipts, true);
            throw new InvalidOperationException("The fixture batch did not enter rollback.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("exact removal could not be confirmed", StringComparison.Ordinal))
        {
            Require(reentrantComparer != null && Harmony.GetPatchInfo(comparerTarget).Owners.Count == 0 &&
                (bool)InvokeInstance(registryBoundary, "HasPublishedWrapper", comparerTarget, reentrantComparer),
                "The rollback control did not leave the executing comparer paired with the wrong metadata.");
        }
        finally
        {
            PickupPublicationReceiptsV2.AfterEmptyWrapperRebuilt = null;
        }
        var cleanComparer = new PatchInfo();
        Publish(comparerTarget, Emit(comparerTarget, cleanComparer), cleanComparer);
        Check(before, true);

        InvokeStatic(installer, "ApplyPreparedPatchesWithExactRollback", ownHarmony, verified,
            (System.Action<object>)(publications =>
            {
                comparerPublication = ((IDictionary)publications)[comparerTarget];
                Require(comparerPublication != null, "The batch did not establish the comparer's exact publication.");
                Check(after, true);
            }), receipts, true);
        Require(Harmony.GetPatchInfo(target).Prefixes.Any(prefix => prefix.owner == MoonoOwner && prefix.PatchMethod == groupPrefix),
            "Moono prefix did not remain registered.");
        Type colonyType = game.Assembly.GetType("Game", throwOnError: true);
        const int offId = 370;
        object offColony = useReleaseEngine ? RuntimeHelpers.GetUninitializedObject(colonyType) : null;
        if (useReleaseEngine)
        {
            Require(StartGame(offColony, () => offId), "The game-load gate refused a clean Off session.");
            VerifyTemperatureEligibility(product, CaptureSession(product, offId));

            object missingPublisherColony = RuntimeHelpers.GetUninitializedObject(colonyType);
            receipts = releasedPublisher;
            Require(!StartGame(missingPublisherColony, () => throw new InvalidOperationException("A rejected colony must not start a session.")),
                "The game-load gate authorized the pinned host without a publisher.");
            CaptureSession(product, offId);
            VerifyScopedWarning(product, offColony, missingPublisherColony);
            receipts = fixturePublisher;
        }

        foreign.Patch(target, transpiler: new HarmonyMethod(foreignTranspiler));
        try
        {
            RequireRefusal(after, true, "foreign transpiler", "verified pickup grouping");
        }
        finally
        {
            foreign.Unpatch(target, foreignTranspiler);
        }
        Check(after, true);

        if (useReleaseEngine)
        {
            foreign.Patch(outer, transpiler: new HarmonyMethod(foreignTranspiler));
            try
            {
                object rejectedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
                Require(!StartGame(rejectedColony, () => throw new InvalidOperationException("A rejected colony must not start a session.")),
                    "The colony gate accepted an unverified dispatcher transpiler.");
                CaptureSession(product, offId);
                VerifyScopedWarning(product, offColony, rejectedColony);
            }
            finally
            {
                foreign.Unpatch(outer, foreignTranspiler);
            }
        }

        MethodInfo offTarget = typeof(MoonoRegistryProbe).GetMethod(nameof(OffTarget), HiddenStatic);
        MethodInfo offTargetFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(OffTargetPostfixFactory), HiddenStatic);
        offTargetFactoryResult = observe;
        foreign.Patch(offTarget, postfix: new HarmonyMethod(offTargetFactory));
        Check(after, true);
        foreign.Unpatch(offTarget, offTargetFactory);

        offTargetFactoryResult = tweak.GetMethod("Check", HiddenStatic);
        var (factoryMetadata, factoryWrapper) = LeaveOutOfOrderPublication(offTarget, offTargetFactory, postfix: true);
        int callsAfterEmission = offTargetFactoryCalls;
        RequireRefusal(after, true, "OffTarget", "outside its expected role");
        Require(offTargetFactoryCalls == callsAfterEmission, "The placement gate invoked the factory again.");
        if (useReleaseEngine)
        {
            object rejectedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
            Require(!StartGame(rejectedColony, () => throw new InvalidOperationException("A rejected colony must not start a session.")),
                "The game-load gate admitted an off-target Moono callback hidden by stale metadata.");
            CaptureSession(product, offId);
            VerifyScopedWarning(product, offColony, rejectedColony);
        }
        Publish(offTarget, factoryWrapper, factoryMetadata);
        foreign.Unpatch(offTarget, offTargetFactory);
        Check(after, true);

        MethodInfo skipDispatcher = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcher), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(skipDispatcher));
        RequireRefusal(after, true, "skipping Harmony prefix");
        foreign.Unpatch(outer, skipDispatcher);

        MethodInfo skipFactory = typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcherFactory), HiddenStatic);
        foreign.Patch(outer, new HarmonyMethod(skipFactory));
        RequireRefusal(after, true, "skipping Harmony prefix");
        foreign.Unpatch(outer, skipFactory);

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

        RemoveCoreCallbacks();
        state.SetValue(null, Enum.Parse(state.FieldType, "Unchecked"));
        Require(Harmony.GetPatchInfo(outer).Prefixes.Any(patch => patch.owner == StatsOwner),
            "The released timing siblings were removed along with the grouping callbacks.");
        Check(after, false);
        const int admittedId = 371;
        const int recoveredId = 372;
        object absentPrefixPlan = useReleaseEngine ? CreateRetainedPlan(product, installer, CaptureRegistry(), before) : null;
        // The managed fixture only supplies a colony reference and ID. The gate
        // recaptures Harmony state, authorizes the colony and publishes its session.
        object admittedColony = useReleaseEngine ? RuntimeHelpers.GetUninitializedObject(colonyType) : null;
        if (useReleaseEngine)
        {
            Require((bool)InvokeStatic(installer, "AuthorizeAndStartGameSession", admittedColony, absentPrefixPlan,
                (Func<int>)(() => admittedId), comparerPublication, receipts, true, null, dispatcherTranspilers),
                "The ordinary game-load gate refused clean Moono removal.");
            VerifyTemperatureEligibility(product, CaptureSession(product, admittedId));

            MethodInfo installedTranspiler = (MethodInfo)bindingMethod.GetValue(bindings[1]);
            ownHarmony.Unpatch(target, installedTranspiler);
            try
            {
                object rejectedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
                Require(!(bool)InvokeStatic(installer, "AuthorizeAndStartGameSession", rejectedColony, absentPrefixPlan,
                    (Func<int>)(() => throw new InvalidOperationException("A rejected colony must not start a session.")),
                    comparerPublication, receipts, true, null, dispatcherTranspilers),
                    "The ordinary gate accepted a published wrapper missing temperature grouping.");
                CaptureSession(product, admittedId);
                VerifyScopedWarning(product, admittedColony, rejectedColony);
            }
            finally
            {
                ownHarmony.Patch(target, transpiler: new HarmonyMethod(installedTranspiler));
            }

            var registryState = PickupPublicationReceiptsV2.RegistryState;
            byte[] goodMetadata = registryState[target];
            registryState[target] = new byte[] { 0 };
            try
            {
                RequireGameLoadRefusal("unreadable Harmony metadata");
            }
            finally
            {
                registryState[target] = goodMetadata;
            }
        }

        var (secondMetadata, secondWrapper) = LeaveOutOfOrderPublication(target, observe);
        RequireRefusal(after, false, "executing inner pickup method", "no confirmed Harmony publication");
        RequireGameLoadRefusal("mismatched inner pickup publication");
        if (useReleaseEngine)
        {
            object rejectedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
            Require(!(bool)InvokeStatic(installer, "AuthorizeAndStartGameSession", rejectedColony, absentPrefixPlan,
                (Func<int>)(() => throw new InvalidOperationException("A rejected colony must not start a session.")),
                comparerPublication, receipts, true, null, dispatcherTranspilers), "The plan relying on absence trusted stale pickup registrations.");
            CaptureSession(product, admittedId);
            VerifyScopedWarning(product, admittedColony, rejectedColony);
        }
        Publish(target, secondWrapper, secondMetadata);
        Check(after, false);
        foreign.Unpatch(target, observe);
        Check(after, false);
        if (useReleaseEngine)
        {
            admittedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
            Require(StartGame(admittedColony, () => recoveredId), "The game-load gate refused the repaired pickup publication.");
            VerifyTemperatureEligibility(product, CaptureSession(product, recoveredId));
        }

        MethodInfo productCallback = (MethodInfo)bindingMethod.GetValue(bindings[0]);
        var unpublishedCallback = new PatchInfo();
        typeof(PatchInfo).GetMethod("AddPrefixes", HiddenInstance).Invoke(unpublishedCallback,
            new object[] { foreign.Id, new[] { new HarmonyMethod(observe) } });
        Emit(productCallback, unpublishedCallback);
        Require(Harmony.GetPatchInfo(productCallback) == null, "The callback detour must be absent from the legacy registry.");
        RequireRefusal(after, false, productCallback.Name, "callback has no confirmed Harmony publication");
        RequireGameLoadRefusal("unpublished Supercooled callback", recoveredId);
        MethodInfo cleanCopy = Emit(productCallback, new PatchInfo());
        Require(!(bool)InvokeInstance(registryBoundary, "HasPublisherReceipt", productCallback, receipts),
            "An empty replacement obtained a clean-copy receipt before its role was confirmed.");
        PickupPublicationReceiptsV2.RecordKnownCleanCopy(productCallback, cleanCopy);
        Require(Harmony.GetPatchInfo(productCallback) == null, "The clean copy must have a publisher receipt and no registry row.");
        Check(after, false);

        // A later game must still reach Klei's pickup path after Moono unregisters.
        var (dispatcherMetadata, dispatcherWrapper) = LeaveOutOfOrderPublication(outer, skipDispatcher);
        RequireRefusal(after, false, "FetchManager.UpdatePickups", "live detour state");
        try
        {
            InvokeStatic(installer, "RequireOrdinaryMoonoPickupRoute", registryBoundary, receipts);
            throw new InvalidOperationException("The ordinary Moono pickup route trusted stale dispatcher metadata.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType().Name ==
            "HarmonyPatchContractViolationException" && exception.InnerException.Message.Contains("FetchManager.UpdatePickups", StringComparison.Ordinal))
        {
            // The same route check runs during ordinary installation and game load.
        }
        RequireGameLoadRefusal("mismatched dispatcher publication", recoveredId);
        Publish(outer, dispatcherWrapper, dispatcherMetadata);
        try
        {
            RequireRefusal(after, false, "FetchManager.UpdatePickups", "skipping Harmony prefix");
            RequireGameLoadRefusal("skipping dispatcher", recoveredId);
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

        RemoveCoreCallbacks();
        Check(after, false);
        var pickupTranspiler = (MethodInfo)bindingMethod.GetValue(bindings[1]);
        MethodInfo bypass = typeof(MoonoRegistryProbe).GetMethod(nameof(BypassPickupTranspiler), HiddenStatic);
        foreign.Patch(pickupTranspiler, prefix: new HarmonyMethod(bypass));
        try
        {
            int priorBypasses = bypassedPickupTranspilerCalls;
            foreign.Patch(target, new HarmonyMethod(observe));
            Require(bypassedPickupTranspilerCalls > priorBypasses, "The altered transpiler must run while rebuilding the pickup wrapper.");
        }
        finally
        {
            foreign.Unpatch(pickupTranspiler, bypass);
        }
        Require(Harmony.GetPatchInfo(pickupTranspiler).Owners.Count == 0, "The transpiler's registry must be clear after restoration.");
        RequireRefusal(after, false, pickupTranspiler.Name, "publication history requires a fresh process");
        RequireGameLoadRefusal("wrapper emitted with an altered Supercooled transpiler", recoveredId);

        object last = bindings[bindings.Count - 1];
        var lastTarget = (MethodBase)bindingTarget.GetValue(last);
        var lastPatch = (MethodInfo)bindingMethod.GetValue(last);
        foreign.Patch(comparerTarget, postfix: new HarmonyMethod(observe));
        Require(Harmony.GetPatchInfo(comparerTarget).Transpilers.Any(patch => patch.PatchMethod == lastPatch),
            "The comparer publication control must retain the required binding in the registry.");
        RequireRefusal(after, false, "PickupComparerIncludingPriority.Compare", "no longer matches the installed Harmony publication");
        foreign.Unpatch(comparerTarget, observe);
        ownHarmony.Unpatch(lastTarget, lastPatch);
        RequireRefusal(after, false, "could not verify its installed binding",
            lastTarget.DeclaringType.FullName + "." + lastTarget.Name, lastPatch.Name);

        void RegisterCoreCallbacks()
        {
            moonoHarmony.Patch(target, new HarmonyMethod(groupPrefix) { priority = Priority.Last },
                new HarmonyMethod(groupPostfix));
            moonoHarmony.Patch(outer, new HarmonyMethod(managerPrefix), new HarmonyMethod(managerPostfix));
        }

        void RemoveCoreCallbacks()
        {
            foreach (MethodBase original in Harmony.GetAllPatchedMethods().Where(original =>
                Harmony.GetPatchInfo(original).Owners.Contains(MoonoOwner)).ToArray())
                moonoHarmony.Unpatch(original, HarmonyPatchType.All, MoonoOwner);
        }

        (PatchInfo Metadata, MethodInfo Wrapper) LeaveOutOfOrderPublication(
            MethodBase original, MethodInfo patch, bool registerPatch = true, bool postfix = false)
        {
            // Both class-unpatch replacements finish publishing, but the active wrapper owns the second metadata snapshot.
            if (registerPatch)
                foreign.Patch(original, prefix: postfix ? null : new HarmonyMethod(patch),
                    postfix: postfix ? new HarmonyMethod(patch) : null);
            var firstMetadata = (PatchInfo)readMetadata.Invoke(null, new object[] { original });
            var latestMetadata = (PatchInfo)readMetadata.Invoke(null, new object[] { original });
            typeof(PatchInfo).GetMethod("RemovePatch", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(MethodInfo) }, null).Invoke(firstMetadata, new object[] { patch });
            MethodInfo firstWrapper = Emit(original, firstMetadata);
            MethodInfo latestWrapper = Emit(original, latestMetadata);
            Publish(original, latestWrapper, latestMetadata);
            Publish(original, firstWrapper, firstMetadata);
            Patches observed = Harmony.GetPatchInfo(original);
            Require(!(postfix ? observed.Postfixes : observed.Prefixes).Any(registration => registration.PatchMethod == patch),
                "The legacy registry must contain the first wrapper's metadata.");
            object legacyBoundary = InvokeStatic(installer, "ResolveRegistryBoundary");
            Require((bool)InvokeInstance(legacyBoundary, "HasPublishedWrapper", original, latestWrapper),
                "The legacy publication check must recognize the executing second wrapper.");
            return (latestMetadata, latestWrapper);
        }

        bool StartGame(object colony, Func<int> getGameId) =>
            (bool)InvokeStatic(installer, "AuthorizeAndStartGameSession", colony, retainedPlan, getGameId, comparerPublication,
                receipts, false, null, dispatcherTranspilers);

        void RequireGameLoadRefusal(string condition, int expectedSession = admittedId)
        {
            if (!useReleaseEngine)
                return;
            object rejectedColony = RuntimeHelpers.GetUninitializedObject(colonyType);
            Require(!StartGame(rejectedColony, () => throw new InvalidOperationException("A rejected colony must not start a session.")),
                "The game-load gate accepted a " + condition + ".");
            CaptureSession(product, expectedSession);
            VerifyScopedWarning(product, admittedColony, rejectedColony);
        }
    }

    private static void VerifyCompatibleHostInstallation(Assembly product, Assembly gameAssembly, Type installer, Type tweak)
    {
        FieldInfo state = tweak.GetField("state", HiddenStatic);
        state.SetValue(null, Enum.Parse(state.FieldType, "Off"));
        tweak.GetField("active", HiddenStatic).SetValue(null, false);
        var harmony = new Harmony(ProductOwner);
        MethodInfo install = installer.GetMethod("InstallLoadedModTopologyDependentPatches", HiddenStatic);
        Array loadedMods = Array.CreateInstance(install.GetParameters()[1].ParameterType.GetGenericArguments().Single(), 0);
        InvokeStatic(installer, "InstallLoadedModTopologyDependentPatches", harmony, loadedMods);

        Require(installer.GetField("runtimeInstallerState", HiddenStatic).GetValue(null).ToString() == "Installed",
            "The compatible host did not publish an installed runtime plan.");
        object plan = installer.GetField("installedPatchPlan", HiddenStatic).GetValue(null);
        object receipts = installer.GetField("installedMoonoReceipts", HiddenStatic).GetValue(null);
        object comparerPublication = installer.GetField("installedMoonoComparerPublication", HiddenStatic).GetValue(null);
        object dispatcherTranspilers = installer.GetField("installedDispatcherTranspilers", HiddenStatic).GetValue(null);
        Require(plan != null && receipts != null && comparerPublication != null,
            "The installed plan did not retain the admitted Moono evidence.");

        const int gameId = 368;
        object colony = RuntimeHelpers.GetUninitializedObject(gameAssembly.GetType("Game", throwOnError: true));
        Require((bool)InvokeStatic(installer, "AuthorizeAndStartGameSession", colony, plan,
            (Func<int>)(() => gameId), comparerPublication, receipts, false, null, dispatcherTranspilers),
            "The production-installed compatible plan did not authorize a clean Off colony.");
        VerifyTemperatureEligibility(product, CaptureSession(product, gameId));
    }

    private static object CreateRetainedPlan(Assembly product, Type installer, object initialRegistry, object before)
    {
        object prefixes = ReadProperty(initialRegistry, "ActivePrefixes");
        Array Empty(string name) => Array.CreateInstance(ProductType(product, name), 0);
        var context = Activator.CreateInstance(ProductType(product, "LoadedModInspectionContext"), HiddenInstance,
            null, new object[] { Empty("LoadedModCandidate"), prefixes }, null);
        object definitions = InvokeStatic(installer, "CreateRuntimeCapabilityDefinitions", context);
        object selection = InvokeStatic(ProductType(product, "RuntimePatchCapabilitySelector"), "Select", definitions,
            Empty("PreparedRuntimeAuthorityContribution"), Empty("ExternalModIntegrationOutcome"));
        object plan = InvokeStatic(ProductType(product, "DeliveryTemperatureRuntimePatchPlan"), "Create", false, selection);
        InvokeInstance(plan, "VerifySelectedAuthority", prefixes, before, initialRegistry);
        return plan;
    }

    private static object CaptureSession(Assembly product, int expectedId)
    {
        var sessionArgs = new object[] { null };
        Require((bool)InvokeStatic(ProductType(product, "DeliveryTemperatureGameSessionHost"), "TryCaptureCurrent", sessionArgs),
            "The game-load gate did not publish a session.");
        object session = sessionArgs[0];
        Require((int)ReadProperty(session, "GameInstanceId") == expectedId, "The wrong colony session was published.");
        return session;
    }

    private static void VerifyTemperatureEligibility(Assembly product, object session)
    {
        object constraint = InvokeStatic(ProductType(product, "DeliveryTemperatureConstraint"), "FromSerializedLimits", 280, 300);
        object constraints = ReadProperty(session, "TemperatureConstraints");
        InvokeInstance(constraints, "Register", 7, constraint, false);
        object builder = Activator.CreateInstance(ProductType(product, "FetchTemperatureEligibilityBuilder"), nonPublic: true);
        InvokeInstance(builder, "Begin", ReadProperty(session, "Generation"), InvokeInstance(constraints, "CaptureSnapshot"),
            InvokeInstance(ReadProperty(session, "FetchRequestTopology"), "CaptureVersion"),
            InvokeInstance(ReadProperty(session, "WorldParentTopology"), "CaptureSnapshot"));
        var addFetch = builder.GetType().GetMethod("AddTemperatureConstrainedFetchRequest", HiddenInstance);
        Type tagType = addFetch.GetParameters()[1].ParameterType.GetGenericArguments().Single();
        object tag = Activator.CreateInstance(tagType, "Iron");
        var tags = Array.CreateInstance(tagType, 1);
        tags.SetValue(tag, 0);
        addFetch.Invoke(builder, new object[] { 1, tags, constraint });
        Require((bool)InvokeInstance(session, "TryPublishFetchTemperatureEligibility", InvokeInstance(builder, "Build")),
            "The authorized session did not publish eligibility.");
        var lookup = new object[] { 1, tag, null };
        Require((bool)InvokeInstance(ReadProperty(session, "CurrentFetchTemperatureEligibility"), "TryGetStorageEligibility", lookup),
            "The authorized session did not publish eligibility for the destination.");
        bool Allows(float kelvin) => (bool)InvokeInstance(lookup[2], "Allows",
            InvokeStatic(ProductType(product, "TemperatureDecisionBucket"), "FromTemperature", kelvin));
        Require(Allows(290) && !Allows(310), "The published session did not enforce the temperature limits.");
    }

    private static void VerifyScopedWarning(Assembly product, object admittedColony, object rejectedColony)
    {
        Type reporter = ProductType(product, "RuntimeFailureReporting");
        int warnings = 0;
        Func<string, string, bool> show = (title, body) =>
        {
            Require(title == "Delivery temperature limits are off" &&
                body.Contains("Make a copy of your colony save", StringComparison.Ordinal), "The game-load warning was unexpected.");
            warnings++;
            return true;
        };
        InvokeStatic(reporter, "PresentPendingWarning", admittedColony, show);
        Require(warnings == 0, "A different colony received the warning.");
        InvokeStatic(reporter, "PresentPendingWarning", rejectedColony, show);
        InvokeStatic(reporter, "PresentPendingWarning", rejectedColony, show);
        Require(warnings == 1, "The rejected colony did not receive exactly one warning.");
    }

    private static bool SkipDispatcher() => false;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OffTarget() { }

    private static MethodInfo OffTargetPostfixFactory(MethodBase original)
    {
        offTargetFactoryCalls++;
        return offTargetFactoryResult;
    }

    private static MethodInfo SkipDispatcherFactory(MethodBase original) =>
        typeof(MoonoRegistryProbe).GetMethod(nameof(SkipDispatcher), HiddenStatic);

    private static MethodInfo ProofTranspilerFactory(MethodBase original)
    {
        proofTranspilerFactoryCalls++;
        return typeof(MoonoRegistryProbe).GetMethod(nameof(ObserveInstructions), HiddenStatic);
    }

    private static IEnumerable<CodeInstruction> ObserveInstructions(IEnumerable<CodeInstruction> instructions) => instructions;

    private static bool BypassPickupTranspiler(IEnumerable<CodeInstruction> instructions, ref IEnumerable<CodeInstruction> __result)
    {
        bypassedPickupTranspilerCalls++;
        __result = instructions;
        return false;
    }

    private static void Observe() { }

    private static void GenericProofMethod<T>() { }

    private static Type ProductType(Assembly product, string name) =>
        product.GetType("DeliveryTemperatureLimit." + name, throwOnError: true);

    private static object InvokeStatic(Type type, string method, params object[] arguments) =>
        type.GetMethod(method, HiddenStatic).Invoke(null, arguments);

    private static object InvokeInstance(object instance, string method, params object[] arguments) =>
        instance.GetType().GetMethod(method, HiddenInstance).Invoke(instance, arguments);

    private static object ReadProperty(object instance, string property) =>
        instance.GetType().GetProperty(property, HiddenInstance).GetValue(instance);

    private static void RequireLoadedFrom(Assembly assembly, string expectedPath)
    {
        Require(assembly.Location.Length != 0 && string.Equals(Path.GetFullPath(assembly.Location),
            Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase),
            "The probe loaded " + assembly.GetName().Name + " from outside its pinned input path.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
