using System.Reflection;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.HarmonyTranspilerInfrastructure;

public sealed class InstalledMoonoFetchCompatibilityTests
{
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const string MoonoOwner = "OniMoono.Host.GameTweaks.fetch-by-cell";

    [Test, NotInParallel(InstalledModAssemblyContext.HarmonyMetadataTests)]
    public async Task RegisteredPileHookConflictsAtStartupAndWhenAddedAfterSelection()
    {
        string? path = Environment.GetEnvironmentVariable("MOONO_FETCH_COMPATIBILITY_ASSEMBLY_PATH");
        if (string.IsNullOrWhiteSpace(path))
            Skip.Test("Set MOONO_FETCH_COMPATIBILITY_ASSEMBLY_PATH to supply the pinned Moono game-tweaks DLL.");

        var game = InstalledModAssemblyContext.HarmonyMetadata.Value;
        Type ProductType(string name) => game.Candidate.GetType("DeliveryTemperatureLimit." + name, true)!;
        object Construct(string name, params object[] arguments) =>
            Activator.CreateInstance(ProductType(name), BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null, arguments, culture: null)!;
        Array ProductArray(string name, params object[] items)
        {
            var array = Array.CreateInstance(ProductType(name), items.Length);
            items.CopyTo(array, 0);
            return array;
        }

        var target = (MethodInfo)ProductType("KleiPickupTemperatureGroupingPatches")
            .GetMethod("ResolveFetchablesByPrefabIdUpdatePickupsTarget", HiddenStatic)!.Invoke(null, null)!;
        var assembly = game.LoadFromAssemblyPath(Path.GetFullPath(path!));
        var prefix = assembly.GetType("OniMoono.GameTweaks.FetchByCell", throwOnError: true)!
            .GetMethod("GroupPre", HiddenStatic)!;
        await Assert.That(prefix.ReturnType).IsEqualTo(typeof(bool));

        // The same registration must conflict on either side of capability selection.
        var registration = Construct("ActiveHarmonyPrefixDescriptor", target, prefix, MoonoOwner, 0, false);
        var conflict = ProductArray("ActiveHarmonyPrefixDescriptor", registration);
        var ordinary = ProductArray("ActiveHarmonyPrefixDescriptor");
        foreach (var startup in new[] { ordinary, conflict })
        {
            var context = Construct("LoadedModInspectionContext", ProductArray("LoadedModCandidate"), startup);
            var definitions = ProductType("DeliveryTemperatureRuntimePatchInstaller")
                .GetMethod("CreateRuntimeCapabilityDefinitions", HiddenStatic)!.Invoke(null, [context]);
            var selection = ProductType("RuntimePatchCapabilitySelector").GetMethod("Select", HiddenStatic)!
                .Invoke(null, [definitions, ProductArray("PreparedRuntimeAuthorityContribution"),
                    ProductArray("ExternalModIntegrationOutcome")]);
            var planType = ProductType("DeliveryTemperatureRuntimePatchPlan");
            var plan = planType.GetMethod("Create", HiddenStatic)!.Invoke(null, [false, selection])!;
            var verify = planType.GetMethod("VerifySelectedAuthority", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var failure = await Assert.That(() => verify.Invoke(plan, [conflict])).ThrowsExactly<TargetInvocationException>();
            await Assert.That(failure!.InnerException!.GetType()).IsEqualTo(ProductType("HarmonyPatchContractViolationException"));
            await Assert.That(failure.InnerException.Message).Contains("klei-pickup-temperature-grouping");
            await Assert.That(failure.InnerException.Message).Contains("FetchByCell.GroupPre");
            await Assert.That(failure.InnerException.Message).Contains(MoonoOwner);
            verify.Invoke(plan, [ordinary]);
        }
    }
}
