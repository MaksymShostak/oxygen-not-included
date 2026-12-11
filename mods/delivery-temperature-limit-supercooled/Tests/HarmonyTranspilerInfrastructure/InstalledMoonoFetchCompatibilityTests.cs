using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.HarmonyTranspilerInfrastructure;

public sealed class InstalledMoonoFetchCompatibilityTests
{
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string MoonoOwner = "OniMoono.Host.GameTweaks.fetch-by-cell";
    private const string ProductOwner = "MaksymShostak.DeliveryTemperatureLimit";
    private const string StatsOwner = "OniMoono.Host.GameTweaks.fetch-stats";
    private const string MoonoType = "OniMoono.GameTweaks.FetchByCell";

    private static InstalledModAssemblyContext InstalledGame =>
        InstalledModAssemblyContext.HarmonyMetadata.Value;

    public enum GuardChange
    {
        None,
        AlternateStateWriter,
        OffThenOn,
        TerminalLogWithNops,
        AddressOfOnTailScratchLocal,
        AddressOfDecisionLocal,
        OffThenOnAfterLog,
        JumpIntoTerminalDecision,
        AddressOfState,
        UnreadableMethod,
        ActiveWhileOff,
        SkipWhenInactive,
        NarrowLocal,
        ExceptionRegionWhenInactive,
        PublicState,
        PublicActive,
        ThreadLocalState,
        ThreadLocalActive,
        WidenedWorkerParameter
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task ProvesInactiveBehaviorAcrossDistinctModulesWithoutRunningCheck()
    {
        var target = ResolveGroupTarget();
        var first = EmitHost(target, "MoonoFixtureOne");
        var second = EmitHost(target, "MoonoFixtureTwo");

        await Assert.That(first.Module.ModuleVersionId).IsNotEqualTo(second.Module.ModuleVersionId);
        foreach (Type fixture in new[] { first, second })
        {
            var state = fixture.GetField("state", HiddenStatic)!;
            await Assert.That(Inspect(Describe(target, fixture))).IsNotNull();
            await Assert.That(state.GetValue(null)!.ToString()).IsEqualTo("Unchecked");
        }
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments(GuardChange.TerminalLogWithNops)]
    [Arguments(GuardChange.AddressOfOnTailScratchLocal)]
    public async Task ProvesTerminalLoggingWithNopsWithoutRunningCheck(GuardChange change)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixture" + change, change);

        await Assert.That(Inspect(Describe(target, fixture))).IsNotNull();
        await Assert.That(fixture.GetField("state", HiddenStatic)!.GetValue(null)!.ToString()).IsEqualTo("Unchecked");
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments(GuardChange.AlternateStateWriter)]
    [Arguments(GuardChange.OffThenOn)]
    [Arguments(GuardChange.AddressOfDecisionLocal)]
    [Arguments(GuardChange.OffThenOnAfterLog)]
    [Arguments(GuardChange.JumpIntoTerminalDecision)]
    [Arguments(GuardChange.AddressOfState)]
    [Arguments(GuardChange.UnreadableMethod)]
    [Arguments(GuardChange.ActiveWhileOff)]
    [Arguments(GuardChange.SkipWhenInactive)]
    [Arguments(GuardChange.NarrowLocal)]
    [Arguments(GuardChange.ExceptionRegionWhenInactive)]
    [Arguments(GuardChange.PublicState)]
    [Arguments(GuardChange.PublicActive)]
    [Arguments(GuardChange.WidenedWorkerParameter)]
    public async Task RejectsUnsafeInactiveBehaviorOrLayout(GuardChange change)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureUnsafe" + change, change);

        await Assert.That(Inspect(Describe(target, fixture))).IsNull();
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments(GuardChange.ThreadLocalState)]
    [Arguments(GuardChange.ThreadLocalActive)]
    public async Task RejectsThreadLocalGuards(GuardChange change)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixture" + change, change);
        string fieldName = change == GuardChange.ThreadLocalState ? "state" : "active";

        await Assert.That(fixture.GetField(fieldName, HiddenStatic)!.IsDefined(typeof(ThreadStaticAttribute), false)).IsTrue();
        await Assert.That(Inspect(Describe(target, fixture))).IsNull();
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task OrdinaryKleiAuthorityRejectsTheBooleanPrefixWithoutLiveEvidence()
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureOrdinaryAuthority");
        var registration = Describe(target, fixture);
        Array prefixes = ProductArray("ActiveHarmonyPrefixDescriptor", registration);
        object plan = CreatePlan(ProductArray("ActiveHarmonyPrefixDescriptor"));
        var verify = plan.GetType().GetMethod("VerifySelectedAuthority", HiddenInstance)!;

        var rejected = await Assert.That(() => verify.Invoke(plan, [prefixes, Type.Missing, Type.Missing]))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
        await Assert.That(rejected.InnerException.Message).Contains(MoonoOwner);
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments(false, true, "FetchablesByPrefabId.UpdatePickups")]
    [Arguments(true, false, "PickupComparerIncludingPriority.Compare")]
    [Arguments(true, true, "UpdatePickupsPrefix")]
    [Arguments(true, true, "UpdatePickupsTranspiler")]
    [Arguments(true, true, "UpdatePickupsPostfix")]
    [Arguments(true, true, "UpdatePickupsFinalizer")]
    [Arguments(true, true, "PickupComparerTranspiler")]
    public async Task CleanMoonoRemovalStillRequiresPublishedPickupWrappersAndCallbacks(
        bool innerPublished, bool comparerPublished, string unresolvedTarget)
    {
        var target = ResolveGroupTarget();
        var moono = EmitHost(target, "MoonoFixtureCleanRemoval" + innerPublished);
        SetOff(moono);
        object proof = Inspect(Describe(target, moono))!;
        VerifyLive(proof, MakeRegistry(target, moono));

        Type bindingType = ProductType("HarmonyPatchContractBinding");
        var prepared = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(bindingType))!;
        ProductType("DeliveryTemperatureRuntimePatchInstaller")
            .GetMethod("PrepareKleiPickupTemperatureGroupingPatches", HiddenStatic)!.Invoke(null, [prepared]);
        var bindingTarget = bindingType.GetProperty("TargetMethod", HiddenInstance)!;
        var bindingMethod = bindingType.GetProperty("PatchMethod", HiddenInstance)!;
        var bindingKind = bindingType.GetProperty("PatchKind", HiddenInstance)!;

        // Other tests can load the candidate DLL in their own contexts. Give this
        // metadata-only fixture callbacks with a module identity unique to this test.
        const string callbackAssembly = "SupercooledPickupPublicationFixture";
        var fixtureCallbacks = AssemblyBuilder.DefineDynamicAssembly(new(callbackAssembly), AssemblyBuilderAccess.Run)
            .DefineDynamicModule(callbackAssembly)
            .DefineType("PickupPublicationCallbacks", TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var preparedBindings = prepared.Cast<object>().Select(binding => (
            Target: (MethodBase)bindingTarget.GetValue(binding)!,
            Name: ((MethodInfo)bindingMethod.GetValue(binding)!).Name,
            Kind: bindingKind.GetValue(binding)!)).ToArray();
        foreach (var binding in preparedBindings)
            Define(fixtureCallbacks, binding.Name, typeof(void)).GetILGenerator().Emit(OpCodes.Ret);
        Type callbacks = fixtureCallbacks.CreateType()!;
        object[] bindings = preparedBindings.Select(binding => Construct("HarmonyPatchContractBinding",
            binding.Target, callbacks.GetMethod(binding.Name, HiddenStatic)!, binding.Kind)).ToArray();

        object[] inner = bindings.Where(binding => Equals(bindingTarget.GetValue(binding), target))
            .Select(Registration).ToArray();
        var comparer = bindings.Single(binding => !Equals(bindingTarget.GetValue(binding), target));
        var comparerTarget = (MethodBase)bindingTarget.GetValue(comparer)!;
        await Assert.That(inner.Length).IsEqualTo(4);
        Array selected = ProductArray("HarmonyPatchContractBinding", bindings);
        object ObservePublications(bool innerVerified, bool comparerVerified, MethodBase? unconfirmedCallback = null) =>
            MakeRegistry(target, moono, groupExtras: inner, includeCallbacks: false,
                innerPickupPublicationVerified: innerVerified, pickupComparerPublicationVerified: comparerVerified,
                comparer: (comparerTarget, Registration(comparer)), unconfirmedProofMethod: unconfirmedCallback);
        object Registration(object binding) => Construct("HarmonyRegistration", bindingMethod.GetValue(binding)!,
            ProductOwner, bindingKind.GetValue(binding)!, 0);

        VerifyLive(proof, ObservePublications(innerVerified: true, comparerVerified: true),
            prefixPresent: false, bindings: selected);

        MethodInfo? unconfirmedCallback = innerPublished && comparerPublished
            ? callbacks.GetMethod(unresolvedTarget, HiddenStatic) : null;
        var rejected = await Assert.That(() => VerifyLive(proof,
                ObservePublications(innerPublished, comparerPublished, unconfirmedCallback), prefixPresent: false, bindings: selected))
            .ThrowsExactly<TargetInvocationException>();
        var reason = rejected!.InnerException!;
        await Assert.That(reason.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
        await Assert.That(reason.Message).Contains(unresolvedTarget);
        await Assert.That(reason.Message).Contains("Harmony publication");
        await AssertScopedGameWarning(reason);
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments("UpdatePickups", "FetchManager.UpdatePickups")]
    [Arguments("GroupPre", "FetchByCell.GroupPre")]
    [Arguments("Added", "FetchByCell.Added")]
    public async Task UnpublishedDetourInTheYieldingProofRefusesOnlyTheAffectedColony(string methodName, string expectedTarget)
    {
        MethodInfo group = ResolveGroupTarget();
        Type moono = EmitHost(group, "MoonoFixtureUnpublishedDecision" + methodName);
        SetOff(moono);
        object proof = Inspect(Describe(group, moono))!;
        var (binding, registration) = ObserveInstalledBinding(group, moono);
        Array selected = ProductArray("HarmonyPatchContractBinding", binding);
        bool onDispatcher = methodName == "UpdatePickups";
        MethodBase unpublished = onDispatcher ? ResolveDispatcher(group) : moono.GetMethod(methodName, HiddenStatic)!;
        VerifyLive(proof, MakeRegistry(group, moono, groupExtras: [registration], includeCallbacks: !onDispatcher),
            prefixPresent: !onDispatcher, bindings: selected);

        object observed = MakeRegistry(group, moono, groupExtras: [registration], includeCallbacks: !onDispatcher,
            unconfirmedProofMethod: unpublished);
        var refused = await Assert.That(() => VerifyLive(proof, observed, prefixPresent: !onDispatcher, bindings: selected))
            .ThrowsExactly<TargetInvocationException>();
        Exception reason = refused!.InnerException!;
        await Assert.That(reason.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
        await Assert.That(reason.Message).Contains(expectedTarget);
        await Assert.That(reason.Message).Contains("live detour state");
        await AssertScopedGameWarning(reason);
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments("inner", false)]
    [Arguments("outer", false)]
    [Arguments("outer", true)]
    [Arguments("elsewhere", true)]
    public async Task UnresolvedPostfixMetadataRefusesTheLoadAndWarnsItsColony(string location, bool generic)
    {
        var target = ResolveGroupTarget();
        var moono = EmitHost(target, "MoonoFixtureUnresolvedPostfix" + location + generic);
        SetOff(moono);
        object proof = Inspect(Describe(target, moono))!;
        VerifyLive(proof, MakeRegistry(target, moono));
        var (binding, registration) = ObserveInstalledBinding(target, moono);

        // This is only an observed registration. Resolving the effective callback
        // would require executing the foreign factory. A generic factory's
        // recorded signature can be its open definition rather than MethodBase.
        string factoryName = generic ? nameof(UnresolvedGenericPostfix) : nameof(UnresolvedPostfix);
        var factory = typeof(InstalledMoonoFetchCompatibilityTests).GetMethod(factoryName, HiddenStatic)!;
        var kind = Enum.Parse(ProductType("HarmonyPatchContractKind"), "Postfix");
        var observed = Construct("HarmonyRegistration", factory, "test.unresolved", kind, 0);
        object registry = MakeRegistry(target, moono,
            groupExtras: location == "inner" ? [registration, observed] : [registration],
            managerExtras: location == "outer" ? [observed] : null,
            extraTarget: location == "elsewhere" ? (factory, observed) : null);

        var refused = await Assert.That(() => VerifyLive(proof, registry,
                bindings: ProductArray("HarmonyPatchContractBinding", binding)))
            .ThrowsExactly<TargetInvocationException>();
        var reason = refused!.InnerException!;
        await Assert.That(reason.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
        await Assert.That(reason.Message).Contains(location == "elsewhere" ? "could include a Moono decision callback" : "postfix factory");
        await AssertScopedGameWarning(reason);
        if (location == "elsewhere")
            VerifyLive(proof, MakeRegistry(target, moono, includeCallbacks: false, extraTarget: (factory, observed)),
                prefixPresent: false);
    }

    private static async Task AssertScopedGameWarning(Exception reason)
    {
        var reportRefusal = ProductType("DeliveryTemperatureRuntimePatchInstaller").GetMethod("ReportGameLoadRefusal", HiddenStatic)!;
        Type gameType = reportRefusal.GetParameters()[0].ParameterType;
        var rejectedGame = RuntimeHelpers.GetUninitializedObject(gameType);
        var laterGame = RuntimeHelpers.GetUninitializedObject(gameType);
        reportRefusal.Invoke(null, [rejectedGame, reason]);

        var present = ProductType("RuntimeFailureReporting").GetMethod("PresentPendingWarning", HiddenStatic)!;
        var warnings = new List<(string? Title, string Body)>();
        Func<string?, string, bool> collect = (title, body) =>
        {
            warnings.Add((title, body));
            return true;
        };
        present.Invoke(null, [laterGame, collect]);
        await Assert.That(warnings).IsEmpty();
        present.Invoke(null, [rejectedGame, collect]);
        present.Invoke(null, [rejectedGame, collect]);
        var warning = warnings.Single();
        await Assert.That(warning.Title).IsEqualTo("Delivery temperature limits are off");
        await Assert.That(warning.Body).Contains("Make a copy of your colony save");
    }

    private static MethodInfo UnresolvedPostfix(MethodBase original) =>
        throw new InvalidOperationException("The fixture factory must not run during metadata inspection.");

    private static MethodInfo UnresolvedGenericPostfix<T>(T original) =>
        throw new InvalidOperationException("The fixture factory must not run during metadata inspection.");

    private static object CreatePlan(Array prefixes)
    {
        var context = Construct("LoadedModInspectionContext", ProductArray("LoadedModCandidate"),
            prefixes);
        var definitions = ProductType("DeliveryTemperatureRuntimePatchInstaller")
            .GetMethod("CreateRuntimeCapabilityDefinitions", HiddenStatic)!.Invoke(null, [context]);
        var selection = ProductType("RuntimePatchCapabilitySelector").GetMethod("Select", HiddenStatic)!
            .Invoke(null, [definitions, ProductArray("PreparedRuntimeAuthorityContribution"),
                ProductArray("ExternalModIntegrationOutcome")]);
        return ProductType("DeliveryTemperatureRuntimePatchPlan").GetMethod("Create", HiddenStatic)!
            .Invoke(null, [false, selection])!;
    }

    private static (object Binding, object Registration) ObserveInstalledBinding(MethodBase target, Type fixture)
    {
        // The released-host probe supplies all five actual bindings in its isolated process.
        var callback = fixture.GetMethod("FixtureProductPostfix", HiddenStatic)!;
        var kind = Enum.Parse(ProductType("HarmonyPatchContractKind"), "Postfix");
        return (Construct("HarmonyPatchContractBinding", target, callback, kind),
            Construct("HarmonyRegistration", callback, ProductOwner, kind, 0));
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments(MoonoOwner)]
    [Arguments("test.foreign")]
    public async Task RejectsDuplicateMoonoDecisionCallback(string owner)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureExtra");
        object proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);

        VerifyLive(proof, MakeRegistry(target, fixture));
        object extra = MakePatch(fixture, "GroupPost", owner, "Postfix");
        var rejected = await Assert.That(() => VerifyLive(proof, MakeRegistry(target, fixture, [extra])))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task RejectsAmbiguousModuleForAnInstalledBinding()
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureBinding");
        var proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);
        var callback = GetForeignPatchMethod();
        var kind = Enum.Parse(ProductType("HarmonyPatchContractKind"), "Postfix");
        var binding = Construct("HarmonyPatchContractBinding", target, callback, kind);
        var patch = Construct("HarmonyRegistration", callback, "MaksymShostak.DeliveryTemperatureLimit", kind, 0);
        object registry = MakeRegistry(target, fixture, groupExtras: [patch]);
        Array bindings = ProductArray("HarmonyPatchContractBinding", binding);
        VerifyLive(proof, registry, bindings: bindings);

        var secondContext = new AssemblyLoadContext("SupercooledBindingDuplicateModule", isCollectible: true);
        try
        {
            var duplicate = secondContext.LoadFromAssemblyPath(callback.Module.Assembly.Location);
            await Assert.That(duplicate.ManifestModule.ModuleVersionId).IsEqualTo(callback.Module.ModuleVersionId);
            var rejected = await Assert.That(() => VerifyLive(proof, registry, bindings: bindings))
                .ThrowsExactly<TargetInvocationException>();
            await Assert.That(rejected!.InnerException!.Message).Contains("Supercooled's callback module is ambiguous");
        }
        finally
        {
            secondContext.Unload();
        }
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task ShippedMoonoManagedReleaseHasTheRecognizedInactiveBehavior()
    {
        string? path = Environment.GetEnvironmentVariable("MOONO_FETCH_COMPATIBILITY_ASSEMBLY_PATH");
        if (string.IsNullOrWhiteSpace(path))
            Skip.Test("Set MOONO_FETCH_COMPATIBILITY_ASSEMBLY_PATH to supply the separately retained Moono game-tweaks DLL.");

        var target = ResolveGroupTarget();
        var assembly = InstalledGame.LoadFromAssemblyPath(Path.GetFullPath(path!));
        var fixture = assembly.GetType(MoonoType, throwOnError: true)!;

        object registration = Describe(target, fixture);
        object? proof = Inspect(registration);
        await Assert.That(proof).IsNotNull();

        // Both official releases can add fetch-stats independently of fetch-by-cell.
        SetOff(fixture);
        object registry = MakeRegistry(target, fixture, [
            MakePatch(fixture, "StatsItemPre", StatsOwner, "Prefix"),
            MakePatch(fixture, "StatsItemPost", StatsOwner, "Postfix"),
        ], [
            MakePatch(fixture, "StatsMainPre", StatsOwner, "Prefix"),
            MakePatch(fixture, "StatsMainPost", StatsOwner, "Postfix"),
        ]);
        VerifyLive(proof!, registry);

        var secondContext = new AssemblyLoadContext("MoonoDuplicateModule", isCollectible: true);
        try
        {
            Assembly duplicate = secondContext.LoadFromAssemblyPath(Path.GetFullPath(path!));
            await Assert.That(duplicate.ManifestModule.ModuleVersionId).IsEqualTo(fixture.Module.ModuleVersionId);
            await Assert.That(Inspect(registration)).IsNull();
            var rejected = await Assert.That(() => VerifyLive(proof!, registry))
                .ThrowsExactly<TargetInvocationException>();
            await Assert.That(rejected!.InnerException!.Message).Contains("callback module is ambiguous");

            object statsOnly = MakeRegistry(target, fixture, managerExtras: [
                MakePatch(fixture, "StatsMainPre", StatsOwner, "Prefix"),
            ], includeCallbacks: false);
            VerifyLive(proof!, statsOnly, prefixPresent: false);

            VerifyLive(proof!, MakeRegistry(target, fixture, includeCallbacks: false), prefixPresent: false);
        }
        finally
        {
            secondContext.Unload();
        }
    }

    private static Type ProductType(string name) =>
        InstalledGame.Candidate.GetType("DeliveryTemperatureLimit." + name, throwOnError: true)!;

    private static MethodInfo ResolveGroupTarget() =>
        (MethodInfo)ProductType("KleiPickupTemperatureGroupingPatches")
            .GetMethod("ResolveFetchablesByPrefabIdUpdatePickupsTarget", HiddenStatic)!.Invoke(null, null)!;

    private static object Construct(string name, params object[] arguments) =>
        Activator.CreateInstance(ProductType(name), BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, arguments, culture: null)!;

    private static Array ProductArray(string name, params object[] items)
    {
        var array = Array.CreateInstance(ProductType(name), items.Length);
        items.CopyTo(array, 0);
        return array;
    }

    private static object Describe(MethodInfo target, Type type) =>
        Construct("ActiveHarmonyPrefixDescriptor", target, type.GetMethod("GroupPre", HiddenStatic)!,
            MoonoOwner, 0, false);

    private static object? Inspect(object registration) =>
        ProductType("MoonoFetchByCellCompatibility").GetMethod("TryInspect", HiddenStatic)!
            .Invoke(null, [registration]);

    private static void SetOff(Type fixture)
    {
        FieldInfo state = fixture.GetField("state", HiddenStatic)!;
        state.SetValue(null, Enum.Parse(state.FieldType, "Off"));
    }

    private static MethodInfo GetForeignPatchMethod() =>
        typeof(InstalledMoonoFetchCompatibilityTests).GetMethod(nameof(ForeignPatch), HiddenStatic)!;

    private static void ForeignPatch()
    {
    }

    private static object MakePatch(Type fixture, string method, string owner, string kind)
    {
        var patchKind = Enum.Parse(ProductType("HarmonyPatchContractKind"), kind);
        return Construct("HarmonyRegistration", fixture.GetMethod(method, HiddenStatic)!, owner, patchKind, 0);
    }

    private static object MakeRegistry(
        MethodInfo groupTarget, Type fixture, object[]? groupExtras = null, object[]? managerExtras = null,
        bool includeCallbacks = true, bool innerPickupPublicationVerified = true,
        bool pickupComparerPublicationVerified = true, (MethodBase Target, object Registration)? comparer = null,
        MethodBase? unconfirmedProofMethod = null, (MethodBase Target, object Registration)? extraTarget = null)
    {
        MethodInfo managerTarget = ResolveDispatcher(groupTarget);
        Type patchList = typeof(IReadOnlyList<>).MakeGenericType(ProductType("HarmonyRegistration"));
        var table = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(
            typeof(MethodBase), patchList))!;
        object[] groupCallbacks = includeCallbacks ? [
            MakePatch(fixture, "GroupPre", MoonoOwner, "Prefix"),
            MakePatch(fixture, "GroupPost", MoonoOwner, "Postfix"),
        ] : [];
        object[] managerCallbacks = includeCallbacks ? [
            MakePatch(fixture, "ManagerPre", MoonoOwner, "Prefix"),
            MakePatch(fixture, "ManagerPost", MoonoOwner, "Postfix"),
        ] : [];
        table[groupTarget] = ProductArray("HarmonyRegistration", [..groupCallbacks, ..(groupExtras ?? [])]);
        table[managerTarget] = ProductArray("HarmonyRegistration", [..managerCallbacks, ..(managerExtras ?? [])]);
        if (comparer is { } observedComparer)
            table[observedComparer.Target] = ProductArray("HarmonyRegistration", observedComparer.Registration);
        if (extraTarget is { } other)
            table[other.Target] = ProductArray("HarmonyRegistration", other.Registration);
        var confirmed = new HashSet<MethodBase> { managerTarget };
        ConfirmProofMethods(fixture);
        Type registrationType = ProductType("HarmonyRegistration");
        var owner = registrationType.GetProperty("Owner", HiddenInstance)!;
        var patchMethod = registrationType.GetProperty("Method", HiddenInstance)!;
        foreach (Array patches in table.Values)
            foreach (object patch in patches)
                if (Equals(owner.GetValue(patch), ProductOwner))
                    confirmed.Add((MethodBase)patchMethod.GetValue(patch)!);
        if (unconfirmedProofMethod != null)
            confirmed.Remove(unconfirmedProofMethod);
        return Construct("HarmonyRegistrySnapshot",
            ProductArray("ActiveHarmonyPrefixDescriptor", includeCallbacks ? [Describe(groupTarget, fixture)] : []),
            table, innerPickupPublicationVerified, pickupComparerPublicationVerified, confirmed, false);

        void ConfirmProofMethods(Type type)
        {
            const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            confirmed.UnionWith(type.GetMethods(declared));
            confirmed.UnionWith(type.GetConstructors(declared));
            foreach (Type child in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                ConfirmProofMethods(child);
        }
    }

    private static MethodInfo ResolveDispatcher(MethodInfo groupTarget)
    {
        Type fetchManager = groupTarget.DeclaringType!.DeclaringType!;
        Type navigator = groupTarget.GetParameters()[0].ParameterType;
        Type worker = fetchManager.Assembly.GetType("WorkerBase", throwOnError: true)!;
        return fetchManager.GetMethod("UpdatePickups", [navigator, worker])!;
    }

    private static void VerifyLive(object proof, object registry, bool prefixPresent = true, Array? bindings = null)
    {
        var stage = Enum.Parse(ProductType("RuntimeAuthorityVerificationStage"),
            bindings == null ? "BeforeInstallation" : "AfterInstallation");
        proof.GetType().GetMethod("VerifyLive", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proof, [stage, prefixPresent, registry, bindings ?? ProductArray("HarmonyPatchContractBinding")]);
    }

    private static Type EmitHost(MethodInfo target, string assemblyName, GuardChange change = GuardChange.None)
    {
        var group = target.DeclaringType!;
        var manager = group.DeclaringType!;
        var navigator = target.GetParameters()[0].ParameterType;
        var module = AssemblyBuilder.DefineDynamicAssembly(new(assemblyName), AssemblyBuilderAccess.Run)
            .DefineDynamicModule(assemblyName);
        var host = module.DefineType(MoonoType, TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed);
        Define(host, "FixtureProductPostfix", typeof(void)).GetILGenerator().Emit(OpCodes.Ret);
        Define(host, "Added", typeof(void)).GetILGenerator().Emit(OpCodes.Ret);
        var stateType = host.DefineNestedType("State", TypeAttributes.NestedPrivate | TypeAttributes.Sealed, typeof(Enum));
        stateType.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
        string[] stateNames = ["Unchecked", "On", "Off"];
        for (int index = 0; index < stateNames.Length; index++)
        {
            stateType.DefineField(stateNames[index], stateType,
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal).SetConstant(index);
        }

        var state = host.DefineField("state", stateType, FieldAttributes.Static |
            (change == GuardChange.PublicState ? FieldAttributes.Public : FieldAttributes.Private));
        var active = host.DefineField("active", typeof(bool), FieldAttributes.Static |
            (change == GuardChange.PublicActive ? FieldAttributes.Public : FieldAttributes.Private));
        if (change is GuardChange.ThreadLocalState or GuardChange.ThreadLocalActive)
        {
            var threadLocalField = change == GuardChange.ThreadLocalState ? state : active;
            threadLocalField.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(ThreadStaticAttribute).GetConstructor(Type.EmptyTypes)!, []));
        }

        var check = Define(host, "Check", typeof(void));
        var il = check.GetILGenerator();
        if (change is GuardChange.TerminalLogWithNops or GuardChange.AddressOfOnTailScratchLocal or
            GuardChange.AddressOfDecisionLocal or GuardChange.OffThenOnAfterLog or GuardChange.JumpIntoTerminalDecision)
            EmitTerminalLog(il, state, change);
        else
        {
            if (change == GuardChange.OffThenOn)
            {
                il.Emit(OpCodes.Ldc_I4_2);
                il.Emit(OpCodes.Stsfld, state);
            }
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stsfld, state);
            il.Emit(OpCodes.Ret);
        }

        il = Define(host, "ManagerPre", typeof(void), (manager, "__instance"), (navigator, "navigator")).GetILGenerator();
        var decided = il.DefineLabel();
        var done = il.DefineLabel();
        il.Emit(change == GuardChange.ActiveWhileOff ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stsfld, active);
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Brtrue_S, decided);
        il.Emit(OpCodes.Call, check);
        il.MarkLabel(decided);
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Bne_Un_S, done);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stsfld, active);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ret);

        il = Define(host, "ManagerPost", typeof(void), (manager, "__instance")).GetILGenerator();
        done = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, active);
        il.Emit(OpCodes.Brfalse_S, done);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stsfld, active);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ret);

        il = Define(host, "GroupPre", typeof(bool), (group, "__instance"), (navigator, "worker_navigator"),
            (change == GuardChange.WidenedWorkerParameter ? typeof(long) : typeof(int), "worker"),
            (typeof(bool), "__runOriginal")).GetILGenerator();
        var runOriginal = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, active);
        il.Emit(OpCodes.Brfalse_S, runOriginal);
        il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Brfalse_S, runOriginal);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(runOriginal);
        if (change == GuardChange.SkipWhenInactive)
        {
            var originalAlreadySkipped = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Brfalse_S, originalAlreadySkipped);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(originalAlreadySkipped);
        }
        if (change == GuardChange.NarrowLocal)
        {
            LocalBuilder narrow = il.DeclareLocal(typeof(byte));
            var nonzero = il.DefineLabel();
            il.Emit(OpCodes.Ldc_I4, 256);
            il.Emit(OpCodes.Stloc_S, narrow);
            il.Emit(OpCodes.Ldloc_S, narrow);
            il.Emit(OpCodes.Brtrue_S, nonzero);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(nonzero);
        }
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        il = Define(host, "GroupPost", typeof(void), (group, "__instance"), (navigator, "worker_navigator")).GetILGenerator();
        done = il.DefineLabel();
        il.Emit(OpCodes.Ldsfld, active);
        il.Emit(change == GuardChange.ExceptionRegionWhenInactive ? OpCodes.Brtrue_S : OpCodes.Brfalse_S, done);
        il.BeginExceptionBlock();
        il.Emit(OpCodes.Nop);
        il.BeginFinallyBlock();
        il.Emit(OpCodes.Nop);
        il.EndExceptionBlock();
        il.MarkLabel(done);
        il.Emit(OpCodes.Ret);

        if (change is GuardChange.AlternateStateWriter or GuardChange.AddressOfState)
        {
            il = Define(host, "OtherStateAccess", typeof(void)).GetILGenerator();
            if (change == GuardChange.AlternateStateWriter)
            {
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Stsfld, state);
            }
            else
            {
                il.Emit(OpCodes.Ldsflda, state);
                il.Emit(OpCodes.Pop);
            }
            il.Emit(OpCodes.Ret);
        }
        if (change == GuardChange.UnreadableMethod)
        {
            host.DefinePInvokeMethod("Unreadable", "MoonoFixtureUnused",
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
                CallingConventions.Standard, typeof(void), Type.EmptyTypes,
                System.Runtime.InteropServices.CallingConvention.Cdecl,
                System.Runtime.InteropServices.CharSet.None);
        }

        stateType.CreateType();
        return host.CreateType()!;
    }

    private static void EmitTerminalLog(ILGenerator il, FieldInfo state, GuardChange change)
    {
        var log = InstalledGame.LoadFromAssemblyName(new AssemblyName("Assembly-CSharp-firstpass"))
            .GetType("Debug", throwOnError: true)!.GetMethod("Log", [typeof(object)])!;
        var reason = il.DeclareLocal(typeof(string));
        var chooseOn = il.DefineLabel();
        var decide = il.DefineLabel();
        var publish = il.DefineLabel();
        var onBranch = il.DefineLabel();

        if (change == GuardChange.JumpIntoTerminalDecision)
        {
            // Bypass the reason test, so Off no longer implies the logging branch.
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stloc, reason);
            il.Emit(OpCodes.Br_S, decide);
        }

        il.Emit(OpCodes.Ldstr, "foreign patch");
        il.Emit(OpCodes.Stloc, reason);
        if (change == GuardChange.AddressOfDecisionLocal)
        {
            il.Emit(OpCodes.Ldloca, reason);
            il.Emit(OpCodes.Pop);
        }
        il.Emit(OpCodes.Ldloc, reason);
        il.Emit(OpCodes.Brfalse_S, chooseOn);
        il.MarkLabel(decide);
        il.Emit(OpCodes.Nop);
        il.Emit(OpCodes.Ldc_I4_2);
        il.Emit(OpCodes.Br_S, publish);
        il.MarkLabel(chooseOn);
        il.Emit(OpCodes.Nop);
        il.Emit(OpCodes.Ldc_I4_1);
        il.MarkLabel(publish);
        il.Emit(OpCodes.Nop);
        il.Emit(OpCodes.Stsfld, state);
        il.Emit(OpCodes.Ldloc, reason);
        il.Emit(OpCodes.Brfalse_S, onBranch);
        il.Emit(OpCodes.Ldstr, "fetch-by-cell: off (");
        il.Emit(OpCodes.Ldloc, reason);
        il.Emit(OpCodes.Ldstr, "); the game's pass stays");
        il.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!);
        il.Emit(OpCodes.Call, log);
        il.Emit(OpCodes.Nop);
        if (change == GuardChange.OffThenOnAfterLog)
        {
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stsfld, state);
        }
        il.Emit(OpCodes.Ret);
        il.MarkLabel(onBranch);
        il.Emit(OpCodes.Nop);
        if (change == GuardChange.AddressOfOnTailScratchLocal)
        {
            var scratch = il.DeclareLocal(typeof(int));
            il.Emit(OpCodes.Ldloca_S, scratch);
            il.Emit(OpCodes.Initobj, typeof(int));
        }
        il.Emit(OpCodes.Ret);
    }

    private static MethodBuilder Define(TypeBuilder host, string name, Type returnType,
        params (Type Type, string Name)[] parameters)
    {
        var method = host.DefineMethod(name, MethodAttributes.Private | MethodAttributes.Static,
            returnType, parameters.Select(parameter => parameter.Type).ToArray());
        for (int index = 0; index < parameters.Length; index++)
        {
            method.DefineParameter(index + 1, ParameterAttributes.None, parameters[index].Name);
        }
        return method;
    }
}
