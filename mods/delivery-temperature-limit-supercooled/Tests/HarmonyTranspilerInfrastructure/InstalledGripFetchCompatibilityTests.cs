using System.Reflection;
using System.Reflection.Emit;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.HarmonyTranspilerInfrastructure;

public sealed class InstalledGripFetchCompatibilityTests
{
    // Harmony's dynamically generated IL reader proxy retains its assembly for the process lifetime.
    private static readonly Lazy<InstalledModAssemblyContext> InstalledGame =
        new(() => new InstalledModAssemblyContext(isCollectible: false));

    // The production installer serializes Harmony preflight against the loaded game assemblies.
    [Test, NotInParallel(nameof(InstalledGripFetchCompatibilityTests))]
    [Arguments(false, true, false)]
    [Arguments(true, true, false)]
    [Arguments(false, false, false)]
    [Arguments(false, true, true)]
    public async Task FetchAuthorityAcceptsOnlyTheVerifiedVetoFromTheActiveMod(
        bool approvesPickupWhenSkipping, bool isGripActive, bool prefixPatchedAtStartup)
    {
        var game = InstalledGame.Value;
        const BindingFlags members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;
        const string gripId = "ItemDropPrevention";
        Type ProductType(string name) => game.Candidate.GetType("DeliveryTemperatureLimit." + name, true)!;
        object Construct(string name, params object[] args) =>
            Activator.CreateInstance(ProductType(name), members, null, args, null)!;
        Array ToProductArray(string name, params object[] items)
        {
            var array = Array.CreateInstance(ProductType(name), items.Length);
            items.CopyTo(array, 0);
            return array;
        }

        var target = (MethodInfo)ProductType("KleiDirectDeliveryEligibilityPatches")
            .GetMethod("ResolveFetchManagerIsFetchablePickupTarget", members)!.Invoke(null, null)!;
        var unityObject = game.LoadFromAssemblyName(new("UnityEngine.CoreModule"))
            .GetType("UnityEngine.Object", true)!;
        var prefix = EmitGripPrefix(target, unityObject, approvesPickupWhenSkipping);
        object Describe(MethodInfo method, bool isPatched = false) =>
            Construct("ActiveHarmonyPrefixDescriptor", target, method, gripId, 400, isPatched);
        var veto = Describe(prefix, prefixPatchedAtStartup);
        var mod = Construct("LoadedModCandidate", isGripActive, gripId, new[] { prefix.DeclaringType!.Assembly });
        var inspection = Construct("LoadedModInspectionContext",
            ToProductArray("LoadedModCandidate", mod), ToProductArray("ActiveHarmonyPrefixDescriptor", veto));
        var definitions = ProductType("DeliveryTemperatureRuntimePatchInstaller")
            .GetMethod("CreateRuntimeCapabilityDefinitions", members)!.Invoke(null, [inspection]);
        var selection = ProductType("RuntimePatchCapabilitySelector").GetMethod("Select", members)!
            .Invoke(null, [definitions, ToProductArray("PreparedRuntimeAuthorityContribution"),
                ToProductArray("ExternalModIntegrationOutcome")]);
        var planType = ProductType("DeliveryTemperatureRuntimePatchPlan");
        var plan = planType.GetMethod("Create", members)!.Invoke(null, [true, selection]);
        var verify = planType.GetMethod("VerifySelectedAuthority", members)!;
        void CheckAuthority(params object[] patches) =>
            verify.Invoke(plan, [ToProductArray("ActiveHarmonyPrefixDescriptor", patches)]);

        if (approvesPickupWhenSkipping || !isGripActive || prefixPatchedAtStartup)
        {
            var rejected = await Assert.That(() => CheckAuthority(veto)).ThrowsExactly<TargetInvocationException>();
            await Assert.That(rejected!.InnerException!.Message).Contains("klei-direct-delivery-eligibility");
            await Assert.That(rejected.InnerException.Message).Contains(gripId);
            return;
        }

        CheckAuthority(veto);
        CheckAuthority();

        var patchedVeto = Describe(prefix, isPatched: true);
        var patched = await Assert.That(() => CheckAuthority(patchedVeto)).ThrowsExactly<TargetInvocationException>();
        await Assert.That(patched!.InnerException!.Message).Contains(gripId);
        CheckAuthority(veto);

        var otherPrefix = Describe(typeof(object).GetMethod(nameof(ReferenceEquals))!);
        var changed = await Assert.That(() => CheckAuthority(veto, otherPrefix)).ThrowsExactly<TargetInvocationException>();
        await Assert.That(changed!.InnerException!.Message).Contains("System.Object.ReferenceEquals");
    }

    private static MethodInfo EmitGripPrefix(MethodInfo target, Type unityObject, bool approvesPickupWhenSkipping)
    {
        var pickup = target.GetParameters()[0].ParameterType;
        var prefab = pickup.GetField("KPrefabID")!;
        var hasTag = prefab.FieldType.GetMethods().Single(method => method.Name == "HasTag" &&
            method.GetParameters() is [var parameter] && parameter.ParameterType.Name == "Tag");
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new("ItemDropPrevention"), AssemblyBuilderAccess.RunAndCollect);
        var module = assembly.DefineDynamicModule("Test");
        var assets = module.DefineType("ItemDropPrevention.ModAssets");
        assets.DefineField("BlockedFromDoingStuff", hasTag.GetParameters()[0].ParameterType,
            FieldAttributes.Public | FieldAttributes.Static);
        var tag = assets.CreateType()!.GetField("BlockedFromDoingStuff")!;
        var container = module.DefineType("ItemDropPrevention.Patches.FetchManager_Patches");
        var declaringType = container.DefineNestedType("FetchManager_IsFetchablePickup_Patch", TypeAttributes.NestedPublic);
        var prefix = declaringType.DefineMethod("Prefix", MethodAttributes.Public | MethodAttributes.Static,
            typeof(bool), [pickup, typeof(bool).MakeByRefType()]);
        prefix.DefineParameter(1, ParameterAttributes.None, "pickup");
        prefix.DefineParameter(2, ParameterAttributes.None, "__result");
        var il = prefix.GetILGenerator();
        var allowOriginal = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Call, unityObject.GetMethod("op_Inequality", [unityObject, unityObject])!);
        il.Emit(OpCodes.Brfalse_S, allowOriginal);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, prefab);
        il.Emit(OpCodes.Ldsfld, tag);
        il.Emit(OpCodes.Callvirt, hasTag);
        il.Emit(OpCodes.Brfalse_S, allowOriginal);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(approvesPickupWhenSkipping ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stind_I1);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(allowOriginal);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        container.CreateType();
        return declaringType.CreateType()!.GetMethod("Prefix")!;
    }
}
