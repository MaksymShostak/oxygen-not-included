using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.Processes;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.SourceControl;
using MaksymShostak.OniModPipeline.WorkshopContent;

namespace MaksymShostak.OniModPipeline.ReleaseCandidates;

/// <summary>Source inputs selected from the exact pinned manifest before inspecting release provenance.</summary>
internal sealed class RetailReleaseInputs
{
    private const string FixtureDirectory = "tests/fixtures/retail-player";
    private const string Manifest = FixtureDirectory + "/manifest.json";
    private const string BuildOutputPrefix = "{build-output}/";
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
        if (metadata.StaticId != SmokeWorkspace.ProductId ||
            profile.LocalInstall.DirectoryName != RetailAcceptanceCandidate.ProductDirectoryName ||
            !MapsOnePrimaryOutput(profile))
            return Refuse<RetailReleaseInputs>("Retail-player acceptance requires a compiled Supercooled profile and one primary output mapping to its DLL.");
        try
        {
            if (!MapsMetadataFile(profile, worktreeRoot, profile.ModYamlPath, "mod.yaml", token))
                return Refuse<RetailReleaseInputs>("The packaged mod.yaml must use the source checked for the Supercooled mod identity.");
            if (!MapsMetadataFile(profile, worktreeRoot, profile.ModInfoYamlPath, "mod_info.yaml", token))
                return Refuse<RetailReleaseInputs>("The packaged mod_info.yaml must use the source checked for the minimum ONI build.");
        }
        catch (Exception exception) when (IsInputFailure(exception))
        {
            return Refuse<RetailReleaseInputs>($"Retail package metadata: {exception.Message}");
        }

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

    // The profile validator has already ruled out empty or traversal segments.
    // Match the assembler's separator normalization and host path comparison.
    private static bool MapsOnePrimaryOutput(ModProfile profile)
    {
        if (profile.Build is not { } build) return false;
        var hostComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string primary = build.PrimaryOutput.Replace('\\', '/');
        var mappings = profile.PackageFiles.Where(file =>
        {
            string source = file.Source.Replace('\\', '/');
            return source.StartsWith(BuildOutputPrefix, StringComparison.Ordinal) &&
                string.Equals(source, primary, hostComparison);
        }).Take(2).ToArray();
        return mappings is [var mapping] && mapping.Destination == RetailAcceptanceCandidate.ProductAssemblyFileName;
    }

    private static bool MapsMetadataFile(ModProfile profile, string worktreeRoot, string declaredSource, string packagedPath, CancellationToken token)
    {
        var mappings = profile.PackageFiles.Where(file =>
            WorkshopContentValidator.NormalizeRelativePath(file.Destination) == packagedPath).Take(2).ToArray();
        if (mappings is not [var mapping] || mapping.Source.Replace('\\', '/').StartsWith(BuildOutputPrefix, StringComparison.Ordinal))
            return false;

        var checkedFile = ContainedPathResolver.ResolveExistingFile(profile.ModRoot, declaredSource);
        var packagedFile = ContainedPathResolver.ResolveExistingFile(profile.ModRoot, mapping.Source);
        return checkedFile.IsSuccess && packagedFile.IsSuccess &&
            MetadataPathsMatch(worktreeRoot, profile.ModRoot, checkedFile.Value!, packagedFile.Value!, token);
    }

    internal static bool MetadataPathsMatch(string worktreeRoot, string modRoot, string checkedFile, string packagedFile,
        CancellationToken token, Func<string, CancellationToken, IEnumerable<string>>? readNames = null)
    {
        // Start at the deepest shared spelling so metadata inside a checkout needs no ancestor directory listings.
        string? anchor = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worktreeRoot));
        string[] paths = [modRoot, checkedFile, packagedFile];
        while (anchor is { } directory && paths.Any(path => path != directory && !IsPhysicalDescendant(directory, path)))
            anchor = Path.GetDirectoryName(directory);
        if (anchor == null) return false;

        var spelling = new CheckoutPathSpelling(anchor, readNames);
        string physicalWorktree = spelling.ForExistingPath(worktreeRoot, token);
        string physicalMod = spelling.ForExistingPath(modRoot, token);
        if (physicalMod != physicalWorktree && !IsPhysicalDescendant(physicalWorktree, physicalMod)) return false;
        string physicalCheckedFile = spelling.ForExistingPath(checkedFile, token);
        return IsPhysicalDescendant(physicalMod, physicalCheckedFile) &&
            string.Equals(physicalCheckedFile, spelling.ForExistingPath(packagedFile, token), StringComparison.Ordinal);
    }

    private static bool IsPhysicalDescendant(string directory, string path)
    {
        string prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.Ordinal);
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

        var selectedBuild = await GameReferenceCatalog.ReadSelectedBuildAsync(processRunner, provenance.WorktreeRoot, pythonPath, token)
            .ConfigureAwait(false);
        if (!selectedBuild.IsSuccess) return new(false, selectedBuild.Diagnostics, selectedBuild.ExitCode);
        if (selectedBuild.Value < RetailAcceptanceProof.FirstReleaseQualificationBuild)
            return RetailReleaseInputs.Refuse<bool>($"The current Proto fixture requires a selected build of at least {RetailAcceptanceProof.FirstReleaseQualificationBuild}.");
        var synchronized = new OniMetadataReader().SynchronizeMinimumBuild(profile, selectedBuild.Value, write: false);
        if (!synchronized.IsSuccess) return new(false, synchronized.Diagnostics, synchronized.ExitCode);
        if (synchronized.Value != metadata)
            return RetailReleaseInputs.Refuse<bool>("The release metadata changed during input selection.");
        return await VerifyFilesAsync(inputs, selectedBuild.Value, token).ConfigureAwait(false);
    }

    /// <summary>Rehash the selected inputs at promotion without reparsing any native saves.</summary>
    internal static Task<OperationResult<bool>> RecheckAsync(RetailReleaseInputs inputs, CancellationToken token) =>
        VerifyFilesAsync(inputs, inspectCurrentBuild: null, token);

    private static async Task<OperationResult<bool>> VerifyFilesAsync(RetailReleaseInputs inputs, int? inspectCurrentBuild,
        CancellationToken token)
    {
        var currentManifest = await inputs.VerifyManifestFileAsync(token).ConfigureAwait(false);
        if (!currentManifest.IsSuccess) return currentManifest;
        var hasher = new ContentHasher();
        foreach (var input in inputs.Saves)
        {
            token.ThrowIfCancellationRequested();
            var fixture = input.Fixture;
            try
            {
                SmokeWorkspace.CheckPath(input.Path);
                if (fixture.Id == "proto-legacy" && fixture.ProducerBuild >= RetailAcceptanceProof.FirstReleaseQualificationBuild)
                    return RetailReleaseInputs.Refuse<bool>($"The legacy Proto fixture must predate build {RetailAcceptanceProof.FirstReleaseQualificationBuild}.");
                if (new FileInfo(input.Path).Length != fixture.Bytes)
                    return RetailReleaseInputs.Refuse<bool>($"Retail fixture '{fixture.Id}' does not match the reviewed byte length.");
                if (fixture.Id == "blueprints-intervening")
                    SaveFixtureInspector.ValidateByteLength(fixture.Bytes);

                if (fixture.Id == RetailReleaseInputs.CurrentRole && inspectCurrentBuild is int selectedBuild)
                {
                    if (fixture.ProducerBuild != selectedBuild)
                        return RetailReleaseInputs.Refuse<bool>(
                            $"The current Proto fixture declares build {fixture.ProducerBuild}. Refresh it and its manifest for ONI {selectedBuild}.");
                    var native = SaveFixtureInspector.Read(input.Path, fixture.Sha256, token);
                    if (native.Build != selectedBuild || native.Bytes != fixture.Bytes)
                        return RetailReleaseInputs.Refuse<bool>(
                            $"The current Proto fixture's native producer is {native.Build} or its length has changed. It must match the reviewed ONI {selectedBuild} save.");
                    ReleaseSaveReloadTargets.ValidateSource(native);
                }
                else if (fixture.Id == "proto-legacy" && inspectCurrentBuild.HasValue)
                {
                    var native = SaveFixtureInspector.ReadProducer(input.Path, fixture.Sha256);
                    if (native.Build != fixture.ProducerBuild || native.Bytes != fixture.Bytes)
                        return RetailReleaseInputs.Refuse<bool>(
                            $"The legacy Proto fixture's native producer is {native.Build} or its length has changed. It must match the reviewed ONI {fixture.ProducerBuild} save and predate build {RetailAcceptanceProof.FirstReleaseQualificationBuild}.");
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
