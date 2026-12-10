using System.Collections;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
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

        var present = ProductType("RuntimeFailureReporting").GetMethod("PresentPendingWarning", hidden)!;
        Func<string?, string, bool> fail = (_, _) => throw new InvalidOperationException("Menu dialog failed.");
        await Assert.That(() => present.Invoke(null, [null, fail])).ThrowsExactly<TargetInvocationException>();

        var colony = RuntimeHelpers.GetUninitializedObject(present.GetParameters()[0].ParameterType);
        var warnings = new List<(string? Title, string Message)>();
        Func<string?, string, bool> getWarning = (title, message) =>
        {
            warnings.Add((title, message));
            return true;
        };
        present.Invoke(null, [colony, getWarning]);
        present.Invoke(null, [null, getWarning]);
        var warning = warnings.Single();
        await Assert.That(warning.Title).IsEqualTo("Delivery temperature limits are off");
        await Assert.That(warning.Message).Contains("Make a copy of your colony save");
    }

    [Test]
    public async Task GameLoadRefusalWarnsOnlyTheRejectedColonyAndDoesNotDisableFutureLoads()
    {
        using var game = new InstalledModAssemblyContext();
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var reporting = game.Candidate.GetType("DeliveryTemperatureLimit.RuntimeFailureReporting", true)!;
        var queue = reporting.GetMethod("QueueGameLoadWarning", hidden)!;
        var present = reporting.GetMethod("PresentPendingWarning", hidden)!;
        Type gameType = queue.GetParameters()[0].ParameterType;
        var rejected = RuntimeHelpers.GetUninitializedObject(gameType);
        var other = RuntimeHelpers.GetUninitializedObject(gameType);
        var warnings = new List<string?>();
        Func<string?, string, bool> collect = (title, _) =>
        {
            warnings.Add(title);
            return true;
        };

        queue.Invoke(null, [rejected]);
        present.Invoke(null, [null, collect]);
        present.Invoke(null, [other, collect]);
        await Assert.That(warnings).IsEmpty();
        int declined = 0;
        Func<string?, string, bool> drop = (_, _) =>
        {
            declined++;
            return false;
        };
        present.Invoke(null, [rejected, drop]);
        await Assert.That(declined).IsEqualTo(1);
        present.Invoke(null, [rejected, collect]);
        present.Invoke(null, [rejected, collect]);
        await Assert.That(warnings.Single()).IsEqualTo("Delivery temperature limits are off");

        var host = game.Candidate.GetType("DeliveryTemperatureLimit.DeliveryTemperatureGameSessionHost", true)!;
        var state = host.GetField("RuntimeFailure", hidden)!.GetValue(null)!;
        await Assert.That((bool)state.GetType().GetProperty("HasFailed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(state)!).IsFalse();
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

        var update = DeliveryTemperatureAssemblyMetadataReader.ReadMethodBodies(
                path, "DeliveryTemperatureLimit.RuntimeFailureNotification", "Update")
            .Single().Instructions;
        await Assert.That(update.Any(instruction => instruction.Operation == "newobj")).IsFalse();
        await Assert.That(update.Any(instruction => instruction.ResolvedOperand ==
            "DeliveryTemperatureLimit.RuntimeFailureNotification.PresentWarning")).IsTrue();

        var presentation = Calls("RuntimeFailureNotification", "PresentWarning");
        int menu = Array.FindIndex(presentation, name => name is "MainMenu.Instance" or "MainMenu.get_Instance");
        int present = Array.IndexOf(presentation, "DeliveryTemperatureLimit.RuntimeFailureReporting.PresentPendingWarning");
        await Assert.That(menu >= 0 && menu < present).IsTrue();

        var showWarning = Calls("RuntimeFailureNotification", "ShowMenuWarning");
        int dismissButton = Array.IndexOf(showWarning, "STRINGS.DELIVERY_TEMPERATURE_LIMIT.BUTTON_BACK_TO_MAIN_MENU");
        int dialog = Array.IndexOf(showWarning, "KMod.Manager.Dialog");
        await Assert.That(dismissButton >= 0 && dismissButton < dialog).IsTrue();

        var notify = Calls("RuntimeFailureNotification", "Notify");
        int add = Array.IndexOf(notify, "Notifier.Add");
        int accepted = Array.IndexOf(notify, "Notification.get_Notifier");
        await Assert.That(add >= 0 && add < accepted).IsTrue();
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
