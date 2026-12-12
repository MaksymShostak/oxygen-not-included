using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.RetailPlayer;
using MaksymShostak.OniModPipeline.Serialization;
using System.Security.Cryptography;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

internal sealed class CandidateFixture : IAsyncDisposable
{
    private readonly PreparationFixture preparation;

    private CandidateFixture(PreparationFixture preparation, CandidateLayout? layout = null)
    {
        this.preparation = preparation;
        Layout = layout ?? preparation.Layout;
        Root = Layout.CandidateDirectory;
        Verifier = ReleaseCandidateVerifier.CreateDefault();
    }

    internal string Root { get; }

    internal CandidateLayout Layout { get; }

    internal ReleaseCandidateVerifier Verifier { get; }

    internal string? InstalledDirectory { get; private set; }

    internal static async Task<CandidateFixture> CreateAwaitingAsync()
    {
        var preparation = new PreparationFixture();
        var prepared = await preparation.Preparer.PrepareAsync(
            preparation.Request,
            CancellationToken.None);
        await Assert.That(prepared.IsSuccess).IsTrue().Because(Render(prepared.Diagnostics));
        return new CandidateFixture(preparation);
    }

    internal static async Task<CandidateFixture> CreateReadyAsync()
    {
        var fixture = await CreateAwaitingAsync();
        await fixture.InstallAsync();
        var recorded = await fixture.RecordAcceptanceAsync(
            failedCheckId: null);
        await Assert.That(recorded.IsSuccess).IsTrue().Because(Render(recorded.Diagnostics));
        return fixture;
    }

    internal static Task<CandidateFixture> CreateMixedAsync() => CreateRetailAsync(includeUploader: true);

    internal static Task<CandidateFixture> CreateRetailOnlyAsync() => CreateRetailAsync(includeUploader: false);

    private static async Task<CandidateFixture> CreateRetailAsync(bool includeUploader)
    {
        var fixture = new PreparationFixture(initializeWorktree: root => RetailAcceptanceEvidenceTests.WriteReleaseInputs(root));
        try
        {
            var request = await RetailRequestAsync(fixture, includeUploader);
            var prepared = await fixture.Preparer.PrepareAsync(request, CancellationToken.None);
            await Assert.That(prepared.IsSuccess).IsTrue().Because(Render(prepared.Diagnostics));
            return new CandidateFixture(fixture, prepared.Value!.Layout);
        }
        catch
        {
            fixture.Dispose();
            throw;
        }
    }

    internal static async Task<ReleasePreparationRequest> RetailRequestAsync(PreparationFixture fixture, bool includeUploader)
    {
        var checks = AcceptanceEvidencePolicy.RetailCheckIds.Select(id =>
            new AcceptanceCheckProfile(id, id, true, "setup", "action", "expected", AcceptanceEvidenceSource.RetailPlayer)).ToList();
        if (includeUploader)
            checks.Add(new(AcceptanceEvidencePolicy.UploaderCheckId, "Uploader", true, "setup", "action", "expected"));
        var profile = fixture.Profile with
        {
            PackageFiles = fixture.Profile.PackageFiles.Select(mapping => mapping.Source == fixture.Profile.Build!.PrimaryOutput
                ? mapping with { Destination = "DeliveryTemperatureLimit.dll" } : mapping).ToArray(),
            LocalInstall = new("DeliveryTemperatureLimit"),
            AcceptanceChecks = checks,
            RetailFixtureManifestSha256 = RetailAcceptanceEvidenceTests.TestFixtureManifestSha256
        };
        var metadata = fixture.Metadata with { StaticId = SmokeWorkspace.ProductId, MinimumSupportedBuild = 764961 };
        await File.WriteAllTextAsync(Path.Combine(fixture.ModRoot, "mod.yaml"),
            $"title: {metadata.Title}\ndescription: {metadata.Description}\nstaticID: {metadata.StaticId}\n");
        await File.WriteAllTextAsync(Path.Combine(fixture.ModRoot, "mod_info.yaml"),
            $"version: {metadata.Version}\nminimumSupportedBuild: {metadata.MinimumSupportedBuild}\nsupportedContent: {metadata.SupportedContent}\nAPIVersion: {metadata.ApiVersion}\n");
        var selected = await RetailReleaseInputs.SelectAsync(profile, metadata, fixture.WorktreeRoot, CancellationToken.None);
        await Assert.That(selected.IsSuccess).IsTrue().Because(Render(selected.Diagnostics));
        await Assert.That(selected.Value).IsNotNull();
        return fixture.Request with { Profile = profile, Metadata = metadata, RetailInputs = selected.Value };
    }

    internal static async Task<CandidateFixture> CreateAcceptanceFailedAsync()
    {
        var fixture = await CreateAwaitingAsync();
        await fixture.InstallAsync();
        var plan = await fixture.ReadJsonAsync<AcceptanceTestPlan>(
            fixture.Layout.AcceptanceTestPlanPath);
        var recorded = await fixture.RecordAcceptanceAsync(plan.Checks[0].Id);
        await Assert.That(recorded.ExitCode).IsEqualTo(PipelineExitCode.ReleaseNotReady);
        await Assert.That(File.Exists(fixture.Layout.AcceptanceTestResultsPath)).IsTrue();
        return fixture;
    }

    internal async Task<OperationResult<ReleaseReadinessReport>> VerifyAsync() =>
        await Verifier.VerifyAsync(Root, CancellationToken.None);

    internal async Task<T> ReadJsonAsync<T>(string path) =>
        JsonSerializer.Deserialize<T>(
            await File.ReadAllBytesAsync(path),
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            })!;

    internal async Task WriteJsonAsync<T>(string path, T value) =>
        await new Utf8ArtifactWriter().WriteJsonAtomicallyAsync(
            path,
            value,
            CancellationToken.None);

    internal static string Sha256(byte[] value) =>
        Convert.ToHexStringLower(SHA256.HashData(value));

    internal static string Render(IReadOnlyList<Diagnostic> diagnostics) =>
        string.Join(
            Environment.NewLine,
            diagnostics.Select(diagnostic =>
                $"{diagnostic.Id}: {diagnostic.Summary} {diagnostic.Evidence}"));

    public ValueTask DisposeAsync()
    {
        preparation.Dispose();
        return ValueTask.CompletedTask;
    }

    internal async Task InstallAsync()
    {
        var installed = await ModInstaller.CreateDefault().InstallCandidateAsync(
            Root,
            InstallTarget.Dev,
            preparation.Environment,
            CancellationToken.None);
        await Assert.That(installed.IsSuccess).IsTrue().Because(Render(installed.Diagnostics));
        InstalledDirectory = installed.Value!.AbsoluteTargetPath;
    }

    private async Task<OperationResult<AcceptanceRecordingResult>> RecordAcceptanceAsync(
        string? failedCheckId)
    {
        var plan = await ReadJsonAsync<AcceptanceTestPlan>(
            Layout.AcceptanceTestPlanPath);
        var console = new FakeAcceptanceConsole(interactive: true);
        foreach (var check in plan.Checks)
        {
            console.Outcomes.Enqueue(
                string.Equals(check.Id, failedCheckId, StringComparison.Ordinal)
                    ? AcceptanceOutcome.Failed
                    : AcceptanceOutcome.Passed);
            console.Notes.Enqueue(
                string.Equals(check.Id, failedCheckId, StringComparison.Ordinal)
                    ? "Observed acceptance failure"
                    : null);
        }

        var recorder = new AcceptanceRecorder(
            new ContentHasher(),
            console,
            new FixedTimeProvider(AcceptanceRecorderFixture.RecordedAt));
        return await recorder.RecordAsync(
            Root,
            "Release Tester",
            CancellationToken.None);
    }
}
