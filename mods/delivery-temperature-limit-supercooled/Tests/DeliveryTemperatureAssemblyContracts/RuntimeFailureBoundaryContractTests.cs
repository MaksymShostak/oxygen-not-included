using System.Collections;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;
public sealed class RuntimeFailureBoundaryContractTests
{
    [Test]
    [Arguments("Initialize")]
    [Arguments("Record")]
    [Arguments("MirrorToPlayerLog")]
    public async Task HandledDiagnosticsUseOnlyNonfatalPlayerLogCalls(string methodName)
    {
        string path = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment()
            .ResolvePipelineBuildOrInconclusive().AssemblyPath;
        var loggerCalls = DeliveryTemperatureAssemblyMetadataReader.ReadMethodBodies(
                path, "DeliveryTemperatureLimit.DeliveryTemperatureSupportReporter", methodName)
            .Single().Instructions.Select(instruction => instruction.ResolvedOperand)
            .Where(name => name?.StartsWith("Debug.", StringComparison.Ordinal) == true ||
                name?.StartsWith("UnityEngine.Debug.", StringComparison.Ordinal) == true)
            .ToArray();

        await Assert.That(loggerCalls.All(name => name is "Debug.Log" or "Debug.LogWarning" or
            "UnityEngine.Debug.Log" or "UnityEngine.Debug.LogWarning")).IsTrue()
            .Because($"ONI opens its crash screen for Unity errors. {methodName} calls {string.Join(", ", loggerCalls)}.");
        await Assert.That(loggerCalls.Any(name => name is "Debug.LogWarning" or "UnityEngine.Debug.LogWarning")).IsTrue();
    }

    [Test]
    [Arguments("OnLoad", "DTL-PATCH-TOPOLOGY-INDEPENDENT-FAILED")]
    [Arguments("OnAllModsLoaded", "DTL-PATCH-TOPOLOGY-DEPENDENT-FAILED")]
    public async Task FailedModStartupDisablesEnforcementAndOffersOnePlayerWarning(string callbackName, string stageCode)
    {
        using var game = new InstalledModAssemblyContext();
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        Type ProductType(string name) => game.Candidate.GetType("DeliveryTemperatureLimit." + name, true)!;
        var modType = ProductType("DeliveryTemperatureLimitMod");
        var mod = Activator.CreateInstance(modType)!;
        var callback = modType.GetMethod(callbackName)!;
        // A missing Harmony owner forces an initialization failure through the actual loader callback.
        object?[] arguments = [null];
        if (callbackName == "OnAllModsLoaded")
        {
            var modEntry = callback.GetParameters()[1].ParameterType.GetGenericArguments().Single();
            arguments = [null, Array.CreateInstance(modEntry, 0)];
        }
        callback.Invoke(mod, arguments);

        var state = ProductType("DeliveryTemperatureGameSessionHost").GetField("RuntimeFailure", hidden)!.GetValue(null)!;
        await Assert.That((bool)state.GetType().GetProperty("HasFailed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(state)!).IsTrue();
        var buffer = ProductType("DeliveryTemperatureSupportReporter").GetField("DiagnosticBuffer", hidden)!.GetValue(null)!;
        var entries = (IEnumerable)buffer.GetType().GetMethod("CaptureSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(buffer, null)!;
        var errors = entries.Cast<object>().Where(entry => (string?)entry.GetType().GetProperty("Severity")!
            .GetValue(entry) == "error").Select(entry => (string)entry.GetType().GetProperty("Code")!.GetValue(entry)!).ToArray();
        await Assert.That(errors).Contains(stageCode);
        await Assert.That(errors).Contains("DTL-GAMEPLAY-DISABLED");

        var takeWarning = ProductType("RuntimeFailureReporting").GetMethod("TakePendingWarning", hidden);
        Assert.NotNull(takeWarning);
        var warning = ((string? Title, string Message)?)takeWarning.Invoke(null, null);
        await Assert.That(warning?.Title).IsEqualTo("Delivery temperature limits are off");
        await Assert.That(warning?.Message).Contains("Make a copy of your colony save");
        await Assert.That(takeWarning.Invoke(null, null)).IsNull();
    }

    [Test]
    public async Task StartupWarningIsAttachedBeforeGameplaySetupAndCanUseTheMainMenu()
    {
        string path = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment()
            .ResolvePipelineBuildOrInconclusive().AssemblyPath;
        string?[] Calls(string type, string method) => DeliveryTemperatureAssemblyMetadataReader
            .ReadMethodBodies(path, "DeliveryTemperatureLimit." + type, method).Single().Instructions
            .Select(instruction => instruction.ResolvedOperand).ToArray();

        var startup = Calls("DeliveryTemperatureLimitMod", "OnLoad");
        int attach = Array.IndexOf(startup, "DeliveryTemperatureLimit.RuntimeFailureNotification.EnsureInstalled");
        await Assert.That(attach >= 0 && attach < Array.IndexOf(startup, "KMod.UserMod2.OnLoad")).IsTrue();

        var update = Calls("RuntimeFailureNotification", "Update");
        int menu = Array.FindIndex(update, name => name is "MainMenu.Instance" or "MainMenu.get_Instance");
        int claim = Array.IndexOf(update, "DeliveryTemperatureLimit.RuntimeFailureReporting.TakePendingWarning");
        int dismissButton = Array.IndexOf(update, "STRINGS.DELIVERY_TEMPERATURE_LIMIT.BUTTON_BACK_TO_MAIN_MENU");
        int dialog = Array.IndexOf(update, "KMod.Manager.Dialog");
        await Assert.That(menu >= 0 && menu < claim && claim < dismissButton && dismissButton < dialog).IsTrue();
    }

    [Test]
    [Arguments("TemperatureLimitSideScreen", "SetTarget")]
    [Arguments("TemperatureLimitSideScreen", "OnPrefabInit")]
    [Arguments("TemperatureLimitWidget", "OnPrefabInit")]
    [Arguments("TemperatureLimitInputScreen", "OnSpawn")]
    [Arguments("DeliveryTemperatureLimitMod", "OnLoad")]
    [Arguments("DeliveryTemperatureLimitMod", "OnAllModsLoaded")]
    [Arguments("DeliveryTemperatureGameLoadAuthorityPatches", "GameOnPrefabInitPrefix")]
    [Arguments("TemperatureLimit", "OnSpawn")]
    [Arguments("TemperatureLimit", "OnCleanUp")]
    [Arguments("DeliveryTemperatureGameSessionShutdownPatches", "GameDestroyInstancesFinalizer")]
    [Arguments("WorldParentTopologyPatches", "RegisterWorldContainerPostfix")]
    [Arguments("ConstructionMaterialTemperatureLimit", "BuildingDefinitionInstantiationPostfix")]
    [Arguments("TemperatureLimitSideScreenRegistrationPatches", "DetailsScreenPrefabInitializationPostfix")]
    [Arguments("TemperatureLimitedDeliveryTargetPrefabConfigurator", "ConfigureTemperatureLimitedDeliveryTargetPrefabsPostfix")]
    [Arguments("KleiWorldInventoryTemperaturePatches", "RecordFilteredPickupTemperatureAmount")]
    [Arguments("KleiWorldInventoryTemperaturePatches", "WorldInventoryUpdateFinalizer")]
    [Arguments("KleiAuthoritativeFetchTemperatureEligibilityPatches", "UpdateStorageFetchableBitsPrefix")]
    [Arguments("KleiAuthoritativeFetchTemperatureEligibilityPatches", "UpdateStorageFetchableBitsFinalizer")]
    [Arguments("KleiDirectDeliveryEligibilityPatches", "IsPickupAllowedForDestination")]
    [Arguments("FastTrackDirectDeliveryEligibilityPatches", "IsPickupAllowedForFetchChore")]
    [Arguments("FastTrackWorldInventoryTemperaturePatches", "RecordFilteredPickupTemperatureAmount")]
    [Arguments("FastTrackWorldInventoryTemperaturePatches", "BackgroundWorldInventoryRunUpdateFinalizer")]
    [Arguments("FastTrackPickupTemperaturePatches", "BeforeUpdatePickupsFinalizer")]
    public async Task GameEntryPoint_ContainsModFailure(string typeName, string methodName)
    {
        string path = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment()
            .ResolvePipelineBuildOrInconclusive().AssemblyPath;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(t =>
            metadata.GetString(t.Namespace) == "DeliveryTemperatureLimit" &&
            metadata.GetString(t.Name) == typeName);
        var method = type.GetMethods().Select(metadata.GetMethodDefinition).Single(m =>
            metadata.GetString(m.Name) == methodName);
        await Assert.That(pe.GetMethodBody(method.RelativeVirtualAddress).ExceptionRegions.Any(region =>
            region.Kind == ExceptionRegionKind.Catch)).IsTrue().Because($"{typeName}.{methodName} must contain its own failures at the game boundary.");
        var instructions = DeliveryTemperatureAssemblyMetadataReader.ReadMethodBodies(
            path, "DeliveryTemperatureLimit." + typeName, methodName).Single().Instructions;
        await Assert.That(instructions.Any(instruction => instruction.ResolvedOperand is
            "DeliveryTemperatureLimit.RuntimeFailureReporting.DisableGameplay" or "DeliveryTemperatureLimit.RuntimeFailureReporting.DisableUserInterface" or
            "DeliveryTemperatureLimit.DeliveryTemperatureGameSessionHost.TryDisableRuntime")).IsTrue().Because("Catching alone is insufficient: a failed feature must stop and report its loss of functionality.");
    }
}
