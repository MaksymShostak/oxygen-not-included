using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.Processes;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.SourceControl;

namespace MaksymShostak.OniModPipeline.ReleaseCandidates;

/// <summary>Source inputs selected from the exact pinned manifest before inspecting release provenance.</summary>
internal sealed class RetailReleaseInputs
{
    private const string FixtureDirectory = "tests/fixtures/retail-player";
    private const string Manifest = FixtureDirectory + "/manifest.json";
    internal const string CurrentRole = "proto-current";
    internal sealed record SaveInput(string Path, RetailFixtureManifest.Fixture Fixture);

    private RetailReleaseInputs(string worktreeRoot, string manifestPath, string hash, SaveInput[] saves)
    {
        WorktreeRoot = worktreeRoot;
        ManifestPath = manifestPath;
        ManifestSha256 = hash;
        Saves = Array.AsReadOnly(saves);
        Paths = Array.AsReadOnly<string>([manifestPath, .. saves.Select(save => save.Path)]);
    }

    internal string WorktreeRoot { get; }
    internal string ManifestPath { get; }
    internal string ManifestSha256 { get; }
    internal IReadOnlyList<SaveInput> Saves { get; }
    internal IReadOnlyList<string> Paths { get; }

    internal static bool IsRequired(ModProfile profile) =>
        profile.AcceptanceChecks.Any(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer);

    internal static async Task<OperationResult<RetailReleaseInputs>> SelectAsync(
        ModProfile profile, OniMetadata metadata, string worktreeRoot, CancellationToken token)
    {
        if (!IsRequired(profile)) return new(null, [], PipelineExitCode.Success);
        if (metadata.StaticId != SmokeWorkspace.ProductId || profile.Build is null ||
            profile.LocalInstall.DirectoryName != RetailAcceptanceCandidate.ProductDirectoryName ||
            !profile.PackageFiles.Any(file => file.Source == profile.Build.PrimaryOutput &&
                file.Destination == RetailAcceptanceCandidate.ProductAssemblyFileName))
            return Refuse<RetailReleaseInputs>("Retail-player acceptance requires a compiled Supercooled profile and its primary DLL mapping.");

        if (profile.RetailFixtureManifestSha256 is not { } expectedHash)
            return Refuse<RetailReleaseInputs>("A retail release requires a pinned fixture manifest.");
        var manifestPath = ContainedPathResolver.ResolveExistingFile(worktreeRoot, Manifest);
        if (!manifestPath.IsSuccess)
            return new(null, manifestPath.Diagnostics, manifestPath.ExitCode);

        try
        {
            var manifest = await RetailFixtureManifest.ReadAsync(manifestPath.Value!, expectedHash, token).ConfigureAwait(false);
            var names = manifest.ReadFileNames();
            if (names[CurrentRole] != "Proto-current.sav")
                return Refuse<RetailReleaseInputs>("The current Proto fixture must be named Proto-current.sav.");

            var saves = new List<SaveInput>(names.Count);
            foreach (var (role, name) in names.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                var location = ContainedPathResolver.ResolveExistingFile(worktreeRoot, $"{FixtureDirectory}/{name}");
                if (!location.IsSuccess) return new(null, location.Diagnostics, location.ExitCode);
                saves.Add(new(location.Value!, manifest.Fixtures[role]));
            }
            return new(new(worktreeRoot, manifestPath.Value!, expectedHash, saves.ToArray()), [], PipelineExitCode.Success);
        }
        catch (Exception exception) when (IsInputFailure(exception))
        {
            return Refuse<RetailReleaseInputs>($"Fixture manifest '{Manifest}': {exception.Message}");
        }
    }

    internal static bool IsInputFailure(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or DecoderFallbackException
            or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException;

    /// <summary>Reconcile bytes selected before Git inspection with the current source path.</summary>
    internal async Task<OperationResult<bool>> VerifyManifestFileAsync(CancellationToken token)
    {
        try
        {
            await RetailFixtureManifest.VerifyFileHashAsync(ManifestPath, ManifestSha256, token).ConfigureAwait(false);
            return new(true, [], PipelineExitCode.Success);
        }
        catch (Exception exception) when (IsInputFailure(exception))
        {
            return Refuse<bool>($"Fixture manifest '{Manifest}': {exception.Message}");
        }
    }

    internal static OperationResult<T> Refuse<T>(string reason) =>
        new(default,
            [DiagnosticCatalog.ReleaseNotReady(reason) with
            {
                Summary = "Retail release inputs cannot be verified.",
                NextAction = "Check the reviewed fixture manifest, fixture files and pinned game references before preparing a candidate."
            }],
            PipelineExitCode.ReleaseNotReady);
}

/// <summary>Checks the reviewed save identities against the selected game build before preparation has effects.</summary>
internal sealed class RetailReleasePreflight(IExternalProcessRunner processRunner)
{
    internal async Task<OperationResult<bool>> VerifyAsync(ModProfile profile, OniMetadata metadata,
        GitProvenance provenance, RetailReleaseInputs? inputs, string? pythonPath, CancellationToken token)
    {
        if (!RetailReleaseInputs.IsRequired(profile)) return new(true, [], PipelineExitCode.Success);
        if (inputs is null || inputs.ManifestSha256 != profile.RetailFixtureManifestSha256 ||
            Path.GetRelativePath(provenance.WorktreeRoot, inputs.WorktreeRoot) != "." ||
            inputs.Paths.Any(path => !provenance.ContributingPaths.Contains(
                Path.GetRelativePath(provenance.WorktreeRoot, path).Replace(Path.DirectorySeparatorChar, '/'), StringComparer.Ordinal)))
            return RetailReleaseInputs.Refuse<bool>("The pinned retail inputs are absent from this release's source inspection.");

        var currentManifest = await inputs.VerifyManifestFileAsync(token).ConfigureAwait(false);
        if (!currentManifest.IsSuccess) return currentManifest;

        var selectedBuild = await GameReferenceCatalog.ReadSelectedBuildAsync(processRunner, provenance.WorktreeRoot, pythonPath, token)
            .ConfigureAwait(false);
        if (!selectedBuild.IsSuccess) return new(false, selectedBuild.Diagnostics, selectedBuild.ExitCode);
        if (metadata.MinimumSupportedBuild != selectedBuild.Value)
            return RetailReleaseInputs.Refuse<bool>($"The mod's minimum ONI build differs from the selected reference build {selectedBuild.Value}. Run sync-build-floor.");

        var hasher = new ContentHasher();
        foreach (var input in inputs.Saves)
        {
            token.ThrowIfCancellationRequested();
            var fixture = input.Fixture;
            try
            {
                if (fixture.Id == "proto-legacy" && fixture.ProducerBuild >= RetailAcceptanceProof.FirstReleaseQualificationBuild)
                    return RetailReleaseInputs.Refuse<bool>($"The legacy Proto fixture must predate build {RetailAcceptanceProof.FirstReleaseQualificationBuild}.");
                if (fixture.Id == RetailReleaseInputs.CurrentRole && fixture.ProducerBuild != selectedBuild.Value)
                    return RetailReleaseInputs.Refuse<bool>(
                        $"The current Proto fixture declares build {fixture.ProducerBuild}. Refresh it and its manifest for ONI {selectedBuild.Value}.");
                if (new FileInfo(input.Path).Length != fixture.Bytes)
                    return RetailReleaseInputs.Refuse<bool>($"Retail fixture '{fixture.Id}' does not match the reviewed byte length.");

                if (fixture.Id == RetailReleaseInputs.CurrentRole)
                {
                    var native = SaveFixtureInspector.Read(input.Path, fixture.Sha256, token);
                    if (native.Build != selectedBuild.Value || native.Bytes != fixture.Bytes)
                        return RetailReleaseInputs.Refuse<bool>(
                            $"The current Proto fixture's native producer is {native.Build} or its length has changed. It must match the reviewed ONI {selectedBuild.Value} save.");
                    if (native.PersistenceFixture != "distinct-producer-bounds-present")
                        return RetailReleaseInputs.Refuse<bool>("The current Proto fixture must contain distinct saved bin and tile bounds.");
                }
                else
                {
                    var file = await hasher.HashFileAsync(input.Path, token).ConfigureAwait(false);
                    if (file.Sha256 != fixture.Sha256 || file.ByteLength != fixture.Bytes)
                        return RetailReleaseInputs.Refuse<bool>($"Retail fixture '{fixture.Id}' does not match the reviewed bytes.");
                }
            }
            catch (Exception exception) when (RetailReleaseInputs.IsInputFailure(exception))
            {
                return RetailReleaseInputs.Refuse<bool>($"Retail fixture '{fixture.Id}': {exception.Message}");
            }
        }
        return new(true, [], PipelineExitCode.Success);
    }
}
