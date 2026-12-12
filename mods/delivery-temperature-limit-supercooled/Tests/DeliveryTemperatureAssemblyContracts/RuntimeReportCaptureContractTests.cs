using System.Reflection;
using System.Runtime.CompilerServices;
using DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

namespace DeliveryTemperatureLimit.Tests.DeliveryTemperatureAssemblyContracts;

public sealed class RuntimeReportCaptureContractTests
{
    [Test]
    public async Task InstalledStatusAndReporter_ReadTheCurrentPublicationIndependently()
    {
        using var game = new InstalledModAssemblyContext();
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        Type Product(string name) => game.Candidate.GetType("DeliveryTemperatureLimit." + name, true)!;
        var installer = Product("DeliveryTemperatureRuntimePatchInstaller");
        var state = installer.GetField("runtimeInstallerState", hidden)!;
        var plan = installer.GetField("installedPatchPlan", hidden)!;
        var notice = Product("DeliveryTemperatureOptionsDialog").GetMethod("ShouldShowResourceWarningNotice", hidden)!;
        bool ShowNotice() => (bool)notice.Invoke(null, null)!;
        var capture = installer.GetMethod("CaptureRuntimeFacts", hidden)!;
        var reporter = Product("DeliveryTemperatureSupportReporter");
        var initialize = reporter.GetMethod("Initialize", hidden)!;
        var inputs = reporter.GetMethod("CaptureReportInputs", hidden)!;
        var snapshotLock = reporter.GetField("SnapshotSynchronization", hidden)!.GetValue(null)!;
        int reads = 0;
        bool failCapture = true;
        object ReadPublication()
        {
            reads++;
            if (Monitor.IsEntered(snapshotLock))
                throw new InvalidOperationException("Reporter held its lock across runtime capture.");
            if (failCapture)
                throw new InvalidOperationException("Runtime facts unavailable.");
            object facts = capture.Invoke(null, null)!;
            state.SetValue(null, Enum.Parse(state.FieldType, "Failed"));
            plan.SetValue(null, null);
            return facts;
        }

        var provider = typeof(RuntimeReportCaptureContractTests).GetMethod(nameof(Bind), hidden)!
            .MakeGenericMethod(capture.ReturnType).Invoke(null, [(Func<object>)ReadPublication]);
        var mod = RuntimeHelpers.GetUninitializedObject(initialize.GetParameters()[0].ParameterType);
        initialize.Invoke(null, [mod, game.Candidate, provider]);
        await Assert.That(ShowNotice()).IsFalse();
        await Assert.That(reads).IsEqualTo(0);

        // A default group has no ID and cannot be formatted into a report. Even a
        // direct projection bypassing the throwing reporter would break Options.
        var constructor = plan.FieldType.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var invalidGroups = Array.CreateInstance(Product("RuntimePatchGroupId"), 1);
        state.SetValue(null, Enum.Parse(state.FieldType, "Installed"));
        foreach (string? diagnostic in new string?[] { null, "status unavailable" })
        {
            plan.SetValue(null, constructor.Invoke([null, invalidGroups, null, null, null, diagnostic]));
            await Assert.That(ShowNotice()).IsEqualTo(diagnostic != null);
            await Assert.That(reads).IsEqualTo(0);
        }

        failCapture = false;
        var groups = Array.CreateInstance(Product("RuntimePatchGroupId"), 2);
        var groupConstructor = groups.GetType().GetElementType()!
            .GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        groups.SetValue(groupConstructor.Invoke(["second"]), 0);
        groups.SetValue(groupConstructor.Invoke(["first"]), 1);
        var outcomes = Array.CreateInstance(Product("ExternalModIntegrationOutcome"), 0);
        plan.SetValue(null, constructor.Invoke([null, groups, null, null, outcomes, "status unavailable"]));
        object ReadReport() => ((ITuple)inputs.Invoke(null, null)!)[2]!;
        object? Field(object report, string name) => report.GetType().GetProperty(name)!.GetValue(report);
        var installed = ReadReport();
        await Assert.That(reads).IsEqualTo(1);
        await Assert.That((string?)Field(installed, "InstallationState")).IsEqualTo("Installed");
        await Assert.That((string?)Field(installed, "StatusCompatibilityDiagnostic")).IsEqualTo("status unavailable");
        await Assert.That(((IEnumerable<string>)Field(installed, "SelectedPatchGroups")!).ToArray())
            .IsEquivalentTo(new[] { "second", "first" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(ShowNotice()).IsFalse();
        var failed = ReadReport();
        await Assert.That(reads).IsEqualTo(2);
        await Assert.That((string?)Field(failed, "State")).IsEqualTo("unavailable");
        await Assert.That((string?)Field(failed, "InstallationState")).IsEqualTo("Failed");

        Product("RuntimeFailureReporting").GetMethod("DisableGameplay", hidden)!
            .Invoke(null, ["startup", new InvalidOperationException("installation failed")]);
        failCapture = true;
        var request = reporter.GetMethod("CreateReport", hidden)!;
        var standard = Enum.Parse(Product("SupportReportKind"), "Standard");
        await Assert.That(request.Invoke(null, [standard, false])).IsNull();
        await Assert.That(reads).IsEqualTo(3);
        var failure = Product("DeliveryTemperatureGameSessionHost").GetField("RuntimeFailure", hidden)!.GetValue(null)!;
        await Assert.That((bool)failure.GetType().GetProperty("HasFailed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(failure)!).IsTrue();
        await Assert.That(state.GetValue(null)!.ToString()).IsEqualTo("Failed");
    }

    private static Func<T> Bind<T>(Func<object> capture) => () => (T)capture();
}
