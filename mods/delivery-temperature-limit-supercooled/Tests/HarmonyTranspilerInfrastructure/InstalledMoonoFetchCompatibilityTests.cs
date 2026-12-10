using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.HarmonyTranspilerInfrastructure;

public sealed class InstalledMoonoFetchCompatibilityTests
{
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const string MoonoOwner = "OniMoono.Host.GameTweaks.fetch-by-cell";
    private const string StatsOwner = "OniMoono.Host.GameTweaks.fetch-stats";
    private const string MoonoType = "OniMoono.GameTweaks.FetchByCell";

    private static InstalledModAssemblyContext InstalledGame =>
        InstalledModAssemblyContext.HarmonyMetadata.Value;

    public enum GuardChange
    {
        None,
        AlternateStateWriter,
        OffThenOn,
        AddressOfState,
        UnreadableMethod,
        ActiveWhileOff,
        SkipWhenInactive,
        NarrowLocal,
        ExceptionRegionWhenInactive,
        PublicState,
        PublicActive,
        ThreadLocalState,
        ThreadLocalActive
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
    [Arguments(GuardChange.AlternateStateWriter)]
    [Arguments(GuardChange.OffThenOn)]
    [Arguments(GuardChange.AddressOfState)]
    [Arguments(GuardChange.UnreadableMethod)]
    [Arguments(GuardChange.ActiveWhileOff)]
    [Arguments(GuardChange.SkipWhenInactive)]
    [Arguments(GuardChange.NarrowLocal)]
    [Arguments(GuardChange.ExceptionRegionWhenInactive)]
    [Arguments(GuardChange.PublicState)]
    [Arguments(GuardChange.PublicActive)]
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
        var context = Construct("LoadedModInspectionContext", ProductArray("LoadedModCandidate"),
            ProductArray("ActiveHarmonyPrefixDescriptor"));
        var definitions = ProductType("DeliveryTemperatureRuntimePatchInstaller")
            .GetMethod("CreateRuntimeCapabilityDefinitions", HiddenStatic)!.Invoke(null, [context]);
        var selection = ProductType("RuntimePatchCapabilitySelector").GetMethod("Select", HiddenStatic)!
            .Invoke(null, [definitions, ProductArray("PreparedRuntimeAuthorityContribution"),
                ProductArray("ExternalModIntegrationOutcome")]);
        var planType = ProductType("DeliveryTemperatureRuntimePatchPlan");
        var plan = planType.GetMethod("Create", HiddenStatic)!.Invoke(null, [false, selection]);
        var verify = planType.GetMethod("VerifySelectedAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var rejected = await Assert.That(() => verify.Invoke(plan, [prefixes, Type.Missing, Type.Missing]))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.GetType().Name).IsEqualTo("HarmonyPatchContractViolationException");
        await Assert.That(rejected.InnerException.Message).Contains(MoonoOwner);
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments("OtherPickupPost", MoonoOwner)]
    [Arguments("StatsItemPost", StatsOwner)]
    public async Task RejectsUnknownOrChangedMoonoPickupCallback(string method, string owner)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureExtra" + method);
        object proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);

        VerifyLive(proof, MakeRegistry(target, fixture));
        object extra = MakePatch(fixture, method, owner, "Postfix");

        var rejected = await Assert.That(() => VerifyLive(proof, MakeRegistry(target, fixture, [extra])))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.Message).Contains("unverified pickup callback " + method);
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    [Arguments("Transpiler")]
    [Arguments("Inner")]
    public async Task RejectsWorkerRewritesFromOtherMods(string kind)
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureWorker" + kind);
        var proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);
        object? patchKind = kind == "Inner" ? null : Enum.Parse(ProductType("HarmonyPatchContractKind"), kind);
        var patch = Construct("HarmonyRegistration", GetForeignPatchMethod(), "test.foreign", patchKind!, 0);

        var rejected = await Assert.That(() => VerifyLive(proof, MakeRegistry(target, fixture, workerExtras: [patch])))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.Message).Contains("unverified Harmony patch can bypass the pickup worker dispatch");
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task RejectsTimingCallbackWithUnprovedIntegerDivisor()
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureStatsDivisor");
        var proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);
        var stats = MakePatch(fixture, "StatsMainPre", StatsOwner, "Prefix");

        var rejected = await Assert.That(() => VerifyLive(proof, MakeRegistry(target, fixture, managerExtras: [stats])))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.Message).Contains("unverified pickup callback StatsMainPre");
    }

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task RejectsTimingCallbackThatFormatsAnOutOfRangeArgument()
    {
        var target = ResolveGroupTarget();
        var fixture = EmitHost(target, "MoonoFixtureStatsFormat");
        var proof = Inspect(Describe(target, fixture))!;
        SetOff(fixture);
        var stats = MakePatch(fixture, "StatsMainPost", StatsOwner, "Postfix");
        var invalidFormat = await Assert.That(() => fixture.GetMethod("StatsMainPost", HiddenStatic)!.Invoke(null, null))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(invalidFormat!.InnerException is FormatException).IsTrue();

        var rejected = await Assert.That(() => VerifyLive(proof, MakeRegistry(target, fixture, managerExtras: [stats])))
            .ThrowsExactly<TargetInvocationException>();
        await Assert.That(rejected!.InnerException!.Message).Contains("unverified pickup callback StatsMainPost");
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
            var rejectedStats = await Assert.That(() => VerifyLive(proof!, statsOnly, prefixPresent: false))
                .ThrowsExactly<TargetInvocationException>();
            await Assert.That(rejectedStats!.InnerException!.Message).Contains("callback module is ambiguous");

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
        object[]? workerExtras = null, bool includeCallbacks = true)
    {
        var managerTarget = (MethodInfo)ProductType("KleiPickupTemperatureGroupingPatches")
            .GetMethod("ResolvePickupDispatcherTarget", HiddenStatic)!.Invoke(null, null)!;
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
        if (workerExtras != null)
        {
            var worker = (MethodInfo)ProductType("KleiPickupTemperatureGroupingPatches")
                .GetMethod("ResolvePickupWorkerRunTarget", HiddenStatic)!.Invoke(null, null)!;
            table[worker] = ProductArray("HarmonyRegistration", workerExtras);
        }
        var pickupWrapperVerifierType = ProductType("HarmonyRegistrySnapshot")
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
            .GetParameters()[3].ParameterType;
        var fixtureWrapperVerifier = Delegate.CreateDelegate(pickupWrapperVerifierType,
            typeof(InstalledMoonoFetchCompatibilityTests).GetMethod(nameof(AcceptFixtureWrapper), HiddenStatic)!);
        return Construct("HarmonyRegistrySnapshot",
            ProductArray("ActiveHarmonyPrefixDescriptor", includeCallbacks ? [Describe(groupTarget, fixture)] : []),
            table, null!, fixtureWrapperVerifier, null!);
    }

    private static bool AcceptFixtureWrapper(MethodBase target, object bindings, MethodInfo? offsetTranspiler) => true;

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
        if (change == GuardChange.OffThenOn)
        {
            il.Emit(OpCodes.Ldc_I4_2);
            il.Emit(OpCodes.Stsfld, state);
        }
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stsfld, state);
        il.Emit(OpCodes.Ret);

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
            (typeof(int), "worker"), (typeof(bool), "__runOriginal")).GetILGenerator();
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

        Define(host, "OtherPickupPost", typeof(void)).GetILGenerator().Emit(OpCodes.Ret);
        il = Define(host, "StatsItemPost", typeof(void)).GetILGenerator();
        il.Emit(OpCodes.Call, typeof(GC).GetMethod(nameof(GC.Collect), Type.EmptyTypes)!);
        il.Emit(OpCodes.Ret);

        var mainTicks = host.DefineField("mainTicks", typeof(long), FieldAttributes.Static | FieldAttributes.Private);
        var calls = host.DefineField("calls", typeof(long), FieldAttributes.Static | FieldAttributes.Private);
        il = Define(host, "StatsMainPre", typeof(void)).GetILGenerator();
        il.Emit(OpCodes.Ldsfld, mainTicks);
        il.Emit(OpCodes.Ldsfld, calls);
        il.Emit(OpCodes.Div);
        il.Emit(OpCodes.Stsfld, mainTicks);
        il.Emit(OpCodes.Ret);

        il = Define(host, "StatsMainPost", typeof(void)).GetILGenerator();
        il.Emit(OpCodes.Ldstr, "FETCHSTATS f{0}: {1:F2} calls a frame; main wall {2:F3} ms a frame ({4:F3} a call); ");
        il.Emit(OpCodes.Ldc_I4_4);
        il.Emit(OpCodes.Newarr, typeof(object));
        for (int index = 0; index < 4; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Box, typeof(int));
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.Format), [typeof(string), typeof(object[])])!);
        il.Emit(OpCodes.Pop);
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
