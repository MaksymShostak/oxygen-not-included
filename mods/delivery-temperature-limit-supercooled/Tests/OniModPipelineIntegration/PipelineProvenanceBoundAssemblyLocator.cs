#nullable enable

using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

internal enum PipelineProvenanceBoundAssemblyKind
{
    ExactPipelineBuild,
    ExactReleaseCandidate
}

/// <summary>
/// Exact assembly plus the pipeline evidence and package inventory that bind it.
/// </summary>
internal sealed record PipelineProvenanceBoundAssembly(
    PipelineProvenanceBoundAssemblyKind Kind,
    string AssemblyPath,
    string SourceCommit,
    string AssemblySha256,
    long AssemblyByteLength,
    string EvidencePath,
    IReadOnlyList<string> PackageRelativePaths,
    string? PackageDirectoryPath,
    string RecordedFileVersion,
    string RecordedTargetFrameworkName,
    string? ReleaseContentDigest = null);

internal enum DeliveryTemperatureArtifactContractKind
{
    PublishedBaseline,
    ExactPipelineBuild,
    ExactReleaseCandidate
}

/// <summary>
/// One immutable data row shared by the merged-assembly and package-boundary
/// contracts. Keeping the semantic fields named here prevents either consumer
/// from depending on brittle object-array indexes maintained by the other.
/// </summary>
internal sealed record DeliveryTemperatureArtifactContractCase(
    DeliveryTemperatureArtifactContractKind Kind,
    string ContractRowName,
    string AssemblyPath,
    string AssemblySha256,
    long AssemblyByteLength,
    string SourceCommit,
    string ExpectedTargetFrameworkName,
    string ExpectedFileVersion,
    string EvidencePath,
    IReadOnlyList<string> PackageRelativePaths,
    string? PackageDirectoryPath,
    string? ReleaseContentDigest = null);

/// <summary>
/// Constructs the complete artifact-contract matrix for the current process.
/// The published baseline is unconditional. Exact pipeline artifacts are
/// optional only when their corresponding environment variable is absent; an
/// invalid supplied value propagates as a semantic binding failure.
/// </summary>
internal static class DeliveryTemperatureArtifactContractCaseProvider
{
    private const string PublishedBaselineSourceCommit =
        "5f7bf43aa823bbb4771936b058c6d573484b6d91";
    private const string PublishedBaselineSha256 =
        "02A14F2E123F42BDD87847C15AB434DAFC8A4D4BC92B465F9DCD367364BF465E";
    private const long PublishedBaselineByteLength = 376320;
    private const string PublishedBaselineFileVersion = "2026.8.26.0";
    private const string PublishedBaselineTargetFrameworkName =
        ".NETFramework,Version=v4.8";

    private static readonly string[] ExactPackageRelativePaths =
    [
        "mod.yaml",
        "mod_info.yaml",
        "DeliveryTemperatureLimit.dll"
    ];

    internal static IReadOnlyList<DeliveryTemperatureArtifactContractCase>
        ResolveForCurrentEnvironment()
    {
        var locator = PipelineProvenanceBoundAssemblyLocator
            .CreateForCurrentPipelineEnvironment();
        var contractCases = new List<DeliveryTemperatureArtifactContractCase>
        {
            new(
                DeliveryTemperatureArtifactContractKind.PublishedBaseline,
                nameof(DeliveryTemperatureArtifactContractKind.PublishedBaseline),
                Path.Combine(
                    locator.RepositoryRoot,
                    "mods",
                    "delivery-temperature-limit-supercooled",
                    "DeliveryTemperatureLimit.dll"),
                PublishedBaselineSha256,
                PublishedBaselineByteLength,
                PublishedBaselineSourceCommit,
                PublishedBaselineTargetFrameworkName,
                PublishedBaselineFileVersion,
                EvidencePath: "tracked-published-baseline",
                Array.AsReadOnly(ExactPackageRelativePaths.ToArray()),
                PackageDirectoryPath: null)
        };

        foreach (PipelineProvenanceBoundAssembly assembly in
                 locator.ProbeExactPipelineBuildDataRows())
        {
            contractCases.Add(CreateExactArtifactCase(assembly));
        }

        foreach (PipelineProvenanceBoundAssembly assembly in
                 locator.ProbeExactReleaseCandidateDataRows())
        {
            contractCases.Add(CreateExactArtifactCase(assembly));
        }

        return contractCases.AsReadOnly();
    }

    private static DeliveryTemperatureArtifactContractCase
        CreateExactArtifactCase(PipelineProvenanceBoundAssembly assembly)
    {
        DeliveryTemperatureArtifactContractKind contractKind = assembly.Kind switch
        {
            PipelineProvenanceBoundAssemblyKind.ExactPipelineBuild =>
                DeliveryTemperatureArtifactContractKind.ExactPipelineBuild,
            PipelineProvenanceBoundAssemblyKind.ExactReleaseCandidate =>
                DeliveryTemperatureArtifactContractKind.ExactReleaseCandidate,
            _ => throw new InvalidOperationException(
                $"Unsupported provenance-bound assembly kind {assembly.Kind}.")
        };

        return new DeliveryTemperatureArtifactContractCase(
            contractKind,
            contractKind.ToString(),
            assembly.AssemblyPath,
            // Pipeline JSON uses canonical lowercase hex while the assembly
            // contract uses Convert.ToHexString's canonical uppercase form.
            // Normalize at this representation boundary; casing has no digest
            // semantics and must not create a false artifact mismatch.
            assembly.AssemblySha256.ToUpperInvariant(),
            assembly.AssemblyByteLength,
            assembly.SourceCommit,
            assembly.RecordedTargetFrameworkName,
            assembly.RecordedFileVersion,
            assembly.EvidencePath,
            assembly.PackageRelativePaths,
            assembly.PackageDirectoryPath,
            assembly.ReleaseContentDigest);
    }
}

internal sealed class PipelineProvenanceBindingException : Exception
{
    internal PipelineProvenanceBindingException(string message)
        : base(message)
    {
    }

    internal PipelineProvenanceBindingException(
        string message,
        Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Resolves only explicitly named ONI mod pipeline evidence. It never searches
/// build/candidate directories, chooses a newest artifact, or falls back to the
/// tracked published DLL.
/// </summary>
internal sealed class PipelineProvenanceBoundAssemblyLocator
{
    internal const string BuildResultPathVariable =
        "DELIVERY_TEMPERATURE_LIMIT_BUILD_RESULT_PATH";
    internal const string ReleaseCandidateDirectoryVariable =
        "DELIVERY_TEMPERATURE_LIMIT_RELEASE_CANDIDATE_DIRECTORY";

    /// <summary>
    /// The exact build the pipeline itself bound to this test run, such as the
    /// build release preparation produced moments earlier.
    /// </summary>
    internal const string PipelineBoundBuildResultPathVariable =
        "ONI_MOD_PIPELINE_BUILD_RESULT_PATH";

    /// <summary>
    /// Set to <c>true</c> by pipeline runs whose tests must inspect a bound
    /// build, so a lost binding fails instead of skipping those tests.
    /// </summary>
    internal const string PipelineRequiresBuildResultVariable =
        "ONI_MOD_PIPELINE_REQUIRE_BUILD_RESULT";

    private const string ArtifactsDirectoryVariable =
        "ONI_MOD_PIPELINE_ARTIFACTS_DIRECTORY";
    private const string RepositoryRootVariable =
        "ONI_MOD_PIPELINE_REPOSITORY_ROOT";
    private const string DeliveryTemperatureStaticId =
        "MaksymShostak.DeliveryTemperatureLimit";
    private const string DeliveryTemperatureAssemblyFileName =
        "DeliveryTemperatureLimit.dll";
    private const string RequiredTargetFrameworkMoniker = "netstandard2.1";

    private static readonly string[] ExactPackageRelativePaths =
    [
        "mod.yaml",
        "mod_info.yaml",
        DeliveryTemperatureAssemblyFileName
    ];

    private static readonly Regex BuildRunIdPattern = new(
        "^[0-9]{8}T[0-9]{13}Z-[0-9a-f]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex CandidateRunIdPattern = new(
        "^[0-9]{8}T[0-9]{6}\\.[0-9]{7}Z-[0-9a-f]{16}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex ReleaseWorkDirectoryPattern = new(
        "^\\.[0-9]{8}T[0-9]{6}\\.[0-9]{7}Z-[0-9a-f]{16}\\.work-[0-9a-f]{32}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly string repositoryRoot;
    private readonly string artifactsRoot;
    private readonly string expectedStaticId;
    private readonly string expectedRepositoryCommit;
    private readonly Func<string, string?> readEnvironmentVariable;
    private readonly Func<IReadOnlyDictionary<string, ExpectedWorkshopFile>> readCommittedWorkshopInventory;

    internal string RepositoryRoot => repositoryRoot;

    internal PipelineProvenanceBoundAssemblyLocator(
        string repositoryRoot,
        string artifactsRoot,
        string expectedStaticId,
        string expectedRepositoryCommit,
        Func<string, string?> readEnvironmentVariable,
        Func<IReadOnlyDictionary<string, ExpectedWorkshopFile>>? readCommittedWorkshopInventory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedStaticId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedRepositoryCommit);
        ArgumentNullException.ThrowIfNull(readEnvironmentVariable);
        if (!IsLowercaseHex(expectedRepositoryCommit, expectedLength: 40))
        {
            throw new ArgumentException(
                "The expected repository commit must be lowercase 40-hex.",
                nameof(expectedRepositoryCommit));
        }

        this.repositoryRoot = CanonicalizeExistingPath(
            repositoryRoot,
            ExpectedPathKind.Directory);
        this.artifactsRoot = CanonicalizeExistingPath(
            artifactsRoot,
            ExpectedPathKind.Directory);
        this.expectedStaticId = expectedStaticId;
        this.expectedRepositoryCommit = expectedRepositoryCommit;
        this.readEnvironmentVariable = readEnvironmentVariable;
        this.readCommittedWorkshopInventory = readCommittedWorkshopInventory ??
            (() => CommittedWorkshopInventory.Read(this.repositoryRoot, this.expectedRepositoryCommit));
    }

    internal static PipelineProvenanceBoundAssemblyLocator
        CreateForCurrentPipelineEnvironment()
    {
        string repositoryRoot = ResolveRepositoryRoot();
        string artifactsRoot =
            Environment.GetEnvironmentVariable(ArtifactsDirectoryVariable) ??
            Path.Combine(repositoryRoot, "artifacts");
        return new PipelineProvenanceBoundAssemblyLocator(
            repositoryRoot,
            artifactsRoot,
            DeliveryTemperatureStaticId,
            ReadCurrentRepositoryCommit(repositoryRoot),
            Environment.GetEnvironmentVariable);
    }

    /// <summary>
    /// Returns no row only when no build evidence was supplied and the pipeline
    /// does not require one. A nonblank but invalid value, or a required build
    /// that is missing, fails discovery instead of silently skipping.
    /// </summary>
    internal IReadOnlyList<PipelineProvenanceBoundAssembly>
        ProbeExactPipelineBuildDataRows()
    {
        if (ReadSuppliedBuildResultPath() is not null ||
            PipelineRequiresBuildResult())
        {
            return [ResolveRequiredPipelineBuild()];
        }

        return Array.Empty<PipelineProvenanceBoundAssembly>();
    }

    /// <summary>
    /// Resolves the supplied build for a test that inspects compiled output, or
    /// marks the calling test inconclusive when no build was supplied and the
    /// pipeline does not require one.
    /// </summary>
    internal PipelineProvenanceBoundAssembly ResolvePipelineBuildOrInconclusive()
    {
        IReadOnlyList<PipelineProvenanceBoundAssembly> builds =
            ProbeExactPipelineBuildDataRows();
        if (builds.Count == 0)
        {
            Skip.Test($"Supply {BuildResultPathVariable}, or run through a pipeline " +
                $"operation that binds its build, to inspect compiled output.");
        }

        return builds[0];
    }

    internal PipelineProvenanceBoundAssembly ResolveRequiredPipelineBuild()
    {
        string? suppliedPath = ReadSuppliedBuildResultPath();
        if (suppliedPath is null)
        {
            throw new PipelineProvenanceBindingException(
                $"Required exact pipeline build environment variable " +
                $"{BuildResultPathVariable} or " +
                $"{PipelineBoundBuildResultPathVariable} is absent or whitespace" +
                (PipelineRequiresBuildResult()
                    ? $", although {PipelineRequiresBuildResultVariable} " +
                      "declares that this pipeline run requires a bound build."
                    : "."));
        }

        try
        {
            return ResolvePipelineBuildCore(suppliedPath);
        }
        catch (PipelineProvenanceBindingException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            JsonException or FormatException or ArgumentException or
            InvalidOperationException)
        {
            throw InvalidBuild(
                suppliedPath,
                "the build evidence could not be parsed or validated",
                exception);
        }
    }

    /// <summary>
    /// Returns the single supplied build-result path, or null when neither the
    /// manual nor the pipeline-bound variable names one. Two different paths
    /// are ambiguous and rejected rather than ranked.
    /// </summary>
    private string? ReadSuppliedBuildResultPath()
    {
        string? manualPath = readEnvironmentVariable(BuildResultPathVariable);
        string? pipelineBoundPath =
            readEnvironmentVariable(PipelineBoundBuildResultPathVariable);
        bool hasManualPath = !string.IsNullOrWhiteSpace(manualPath);
        bool hasPipelineBoundPath = !string.IsNullOrWhiteSpace(pipelineBoundPath);
        if (hasManualPath && hasPipelineBoundPath &&
            !PathsEqual(
                ToFullSuppliedPath(BuildResultPathVariable, manualPath!),
                ToFullSuppliedPath(
                    PipelineBoundBuildResultPathVariable,
                    pipelineBoundPath!)))
        {
            throw new PipelineProvenanceBindingException(
                $"{BuildResultPathVariable} '{manualPath}' and " +
                $"{PipelineBoundBuildResultPathVariable} '{pipelineBoundPath}' " +
                "name different builds; supply exactly one build.");
        }

        return hasPipelineBoundPath
            ? pipelineBoundPath
            : hasManualPath ? manualPath : null;
    }

    private static string ToFullSuppliedPath(string variableName, string value)
    {
        try
        {
            return Path.GetFullPath(value);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or
            PathTooLongException)
        {
            throw new PipelineProvenanceBindingException(
                $"{variableName} '{value}' is not a valid path.",
                exception);
        }
    }

    private bool PipelineRequiresBuildResult() =>
        string.Equals(
            readEnvironmentVariable(PipelineRequiresBuildResultVariable),
            "true",
            StringComparison.Ordinal);

    /// <summary>
    /// Returns no row only when no candidate evidence was supplied. It never
    /// discovers or ranks candidate directories.
    /// </summary>
    internal IReadOnlyList<PipelineProvenanceBoundAssembly>
        ProbeExactReleaseCandidateDataRows()
    {
        string? suppliedDirectory = readEnvironmentVariable(
            ReleaseCandidateDirectoryVariable);
        return string.IsNullOrWhiteSpace(suppliedDirectory)
            ? Array.Empty<PipelineProvenanceBoundAssembly>()
            : [ResolveRequiredReleaseCandidate()];
    }

    internal PipelineProvenanceBoundAssembly ResolveRequiredReleaseCandidate()
    {
        string? suppliedDirectory = readEnvironmentVariable(
            ReleaseCandidateDirectoryVariable);
        if (string.IsNullOrWhiteSpace(suppliedDirectory))
        {
            throw new PipelineProvenanceBindingException(
                $"Required exact release candidate environment variable " +
                $"{ReleaseCandidateDirectoryVariable} is absent or whitespace.");
        }

        try
        {
            return ResolveReleaseCandidateCore(suppliedDirectory);
        }
        catch (PipelineProvenanceBindingException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            JsonException or FormatException or ArgumentException or
            InvalidOperationException)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "the candidate evidence could not be parsed or validated",
                exception);
        }
    }

    private PipelineProvenanceBoundAssembly ResolvePipelineBuildCore(
        string suppliedPath)
    {
        if (!Path.IsPathFullyQualified(suppliedPath))
        {
            throw InvalidBuild(
                suppliedPath,
                "the supplied path must be fully qualified");
        }

        if (!string.Equals(
                Path.GetFileName(suppliedPath),
                "build-result.json",
                PathComparison))
        {
            throw InvalidBuild(
                suppliedPath,
                "the supplied file name must be exactly build-result.json");
        }

        string canonicalBuildResultPath;
        try
        {
            canonicalBuildResultPath = CanonicalizeExistingPath(
                suppliedPath,
                ExpectedPathKind.File);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException)
        {
            throw InvalidBuild(
                suppliedPath,
                "the supplied build-result.json does not resolve to one " +
                "existing canonical file",
                exception);
        }

        RequireDescendant(
            artifactsRoot,
            canonicalBuildResultPath,
            () => InvalidBuild(
                suppliedPath,
                $"the build result must remain beneath pipeline artifacts " +
                $"root '{artifactsRoot}'"));
        string[] relativeSegments = SplitRelativePath(
            artifactsRoot,
            canonicalBuildResultPath);
        bool isStandaloneBuild =
            relativeSegments.Length == 4 &&
            string.Equals(relativeSegments[0], "builds", PathComparison) &&
            string.Equals(relativeSegments[1], expectedStaticId, PathComparison) &&
            BuildRunIdPattern.IsMatch(relativeSegments[2]) &&
            string.Equals(relativeSegments[3], "build-result.json", PathComparison);
        // Release preparation builds into a transient work directory beside the
        // candidate it is preparing, then binds that build to its test run.
        bool isReleaseWorkBuild =
            relativeSegments.Length == 5 &&
            string.Equals(
                relativeSegments[0],
                "release-candidates",
                PathComparison) &&
            string.Equals(relativeSegments[1], expectedStaticId, PathComparison) &&
            ReleaseWorkDirectoryPattern.IsMatch(relativeSegments[3]) &&
            string.Equals(relativeSegments[4], "build-result.json", PathComparison);
        if (!isStandaloneBuild && !isReleaseWorkBuild)
        {
            throw InvalidBuild(
                suppliedPath,
                "the file must use artifacts/builds/<static-id>/<pipeline-run-id>/" +
                "build-result.json, or release preparation's " +
                "artifacts/release-candidates/<static-id>/<version>/" +
                ".<candidate-run-id>.work-<suffix>/build-result.json, for the " +
                "expected mod static ID");
        }

        using JsonDocument buildResultDocument = JsonDocument.Parse(
            File.ReadAllBytes(canonicalBuildResultPath));
        JsonElement buildResult = buildResultDocument.RootElement;
        RequireObject(buildResult, "build result", suppliedPath, isCandidate: false);

        if (isReleaseWorkBuild)
        {
            string recordedReleaseVersion = RequireString(
                buildResult,
                "releaseVersion",
                suppliedPath,
                isCandidate: false);
            if (!string.Equals(
                    recordedReleaseVersion,
                    relativeSegments[2],
                    StringComparison.Ordinal))
            {
                throw InvalidBuild(
                    suppliedPath,
                    $"recorded releaseVersion '{recordedReleaseVersion}' does " +
                    $"not match release version directory '{relativeSegments[2]}'");
            }
        }

        string recordedRunRoot = RequireString(
            buildResult,
            "runRoot",
            suppliedPath,
            isCandidate: false);
        string canonicalRunRoot = CanonicalizeBuildPath(
            recordedRunRoot,
            ExpectedPathKind.Directory,
            suppliedPath,
            "recorded runRoot");
        string expectedRunRoot = Path.GetDirectoryName(
            canonicalBuildResultPath)!;
        if (!PathsEqual(canonicalRunRoot, expectedRunRoot))
        {
            throw InvalidBuild(
                suppliedPath,
                $"recorded runRoot '{recordedRunRoot}' does not equal the exact " +
                $"build-result parent '{expectedRunRoot}'");
        }

        string sourceCommit = RequireString(
            buildResult,
            "sourceCommit",
            suppliedPath,
            isCandidate: false);
        if (!string.Equals(
                sourceCommit,
                expectedRepositoryCommit,
                StringComparison.Ordinal))
        {
            throw InvalidBuild(
                suppliedPath,
                $"sourceCommit '{sourceCommit}' does not match current commit " +
                $"'{expectedRepositoryCommit}'");
        }

        if (!RequireBoolean(
                buildResult,
                "sourceBytesUnchanged",
                suppliedPath,
                isCandidate: false))
        {
            throw InvalidBuild(
                suppliedPath,
                "sourceBytesUnchanged must be true");
        }

        string recordedPrimaryOutputPath = RequireString(
            buildResult,
            "primaryOutputPath",
            suppliedPath,
            isCandidate: false);
        string canonicalPrimaryOutputPath = CanonicalizeBuildPath(
            recordedPrimaryOutputPath,
            ExpectedPathKind.File,
            suppliedPath,
            "primary output");
        string canonicalBuildOutputDirectory = CanonicalizeBuildPath(
            Path.Combine(canonicalRunRoot, "output"),
            ExpectedPathKind.Directory,
            suppliedPath,
            "declared build output directory");
        RequireDescendant(
            canonicalBuildOutputDirectory,
            canonicalPrimaryOutputPath,
            () => InvalidBuild(
                suppliedPath,
                "primary output must remain beneath the run's output directory"));
        if (!string.Equals(
                Path.GetFileName(canonicalPrimaryOutputPath),
                DeliveryTemperatureAssemblyFileName,
                PathComparison))
        {
            throw InvalidBuild(
                suppliedPath,
                $"primary output must be {DeliveryTemperatureAssemblyFileName}");
        }

        JsonElement outputArray = RequireArray(
            buildResult,
            "outputs",
            suppliedPath,
            isCandidate: false);
        RecordedFileDigest? primaryOutputDigest = null;
        var observedOutputPaths = new HashSet<string>(PathComparer);
        foreach (JsonElement outputElement in outputArray.EnumerateArray())
        {
            RecordedFileDigest outputDigest = ReadRecordedFileDigest(
                outputElement,
                suppliedPath,
                isCandidate: false,
                "build output");
            string canonicalOutputPath = CanonicalizeBuildPath(
                outputDigest.Path,
                ExpectedPathKind.File,
                suppliedPath,
                "recorded output");
            RequireDescendant(
                canonicalBuildOutputDirectory,
                canonicalOutputPath,
                () => InvalidBuild(
                    suppliedPath,
                    $"recorded output '{outputDigest.Path}' is outside the " +
                    "run's output directory"));
            if (!observedOutputPaths.Add(canonicalOutputPath))
            {
                throw InvalidBuild(
                    suppliedPath,
                    $"recorded output '{outputDigest.Path}' is duplicated");
            }

            if (PathsEqual(
                    canonicalOutputPath,
                    canonicalPrimaryOutputPath))
            {
                if (primaryOutputDigest is not null)
                {
                    throw InvalidBuild(
                        suppliedPath,
                        "outputs contains duplicate primary-output evidence");
                }

                primaryOutputDigest = outputDigest;
            }
        }

        if (observedOutputPaths.Count != 1)
        {
            throw InvalidBuild(
                suppliedPath,
                "outputs must contain exactly the merged " +
                $"{DeliveryTemperatureAssemblyFileName}; sidecars and " +
                "additional build outputs are outside the package contract");
        }

        if (primaryOutputDigest is null)
        {
            throw InvalidBuild(
                suppliedPath,
                "outputs does not declare the primary output");
        }

        VerifyFileDigest(
            canonicalPrimaryOutputPath,
            primaryOutputDigest,
            () => InvalidBuild(
                suppliedPath,
                "primary output length or SHA-256 differs from outputs evidence"));

        JsonElement inputArray = RequireArray(
            buildResult,
            "inputs",
            suppliedPath,
            isCandidate: false);
        var observedInputPaths = new HashSet<string>(PathComparer);
        foreach (JsonElement inputElement in inputArray.EnumerateArray())
        {
            RecordedFileDigest inputDigest = ReadRecordedFileDigest(
                inputElement,
                suppliedPath,
                isCandidate: false,
                "build input");
            string canonicalInputPath = CanonicalizeBuildPath(
                inputDigest.Path,
                ExpectedPathKind.File,
                suppliedPath,
                "build input");
            RequireDescendant(
                repositoryRoot,
                canonicalInputPath,
                () => InvalidBuild(
                    suppliedPath,
                    $"build input '{inputDigest.Path}' is outside current " +
                    "repository root"));
            if (!observedInputPaths.Add(canonicalInputPath))
            {
                throw InvalidBuild(
                    suppliedPath,
                    $"build input '{inputDigest.Path}' is duplicated");
            }

            VerifyFileDigest(
                canonicalInputPath,
                inputDigest,
                () => InvalidBuild(
                    suppliedPath,
                    $"current input '{inputDigest.Path}' differs from the " +
                    "recorded working-tree fingerprint"));
        }

        if (observedInputPaths.Count == 0)
        {
            throw InvalidBuild(
                suppliedPath,
                "inputs must contain the nonempty working-tree fingerprint " +
                "used by the pipeline build");
        }

        string recordedTargetFrameworkMoniker = RequireString(
            buildResult,
            "primaryAssemblyTargetFrameworkMoniker",
            suppliedPath,
            isCandidate: false);
        if (!string.Equals(
                recordedTargetFrameworkMoniker,
                RequiredTargetFrameworkMoniker,
                StringComparison.Ordinal))
        {
            throw InvalidBuild(
                suppliedPath,
                "primaryAssemblyTargetFrameworkMoniker must be " +
                RequiredTargetFrameworkMoniker);
        }

        // Keep the CLR TargetFrameworkAttribute name distinct from the short
        // SDK target-framework moniker. The merged-assembly contract compares
        // this exact recorded name with the exact artifact's metadata.
        string recordedTargetFrameworkName = RequireString(
            buildResult,
            "primaryAssemblyTargetFrameworkName",
            suppliedPath,
            isCandidate: false);
        string recordedFileVersion = RequireCanonicalFourComponentVersion(
            RequireObjectProperty(
                buildResult,
                "primaryAssemblyVersion",
                suppliedPath,
                isCandidate: false),
            "fileVersion",
            suppliedPath,
            isCandidate: false);

        return new PipelineProvenanceBoundAssembly(
            PipelineProvenanceBoundAssemblyKind.ExactPipelineBuild,
            canonicalPrimaryOutputPath,
            sourceCommit,
            primaryOutputDigest.Sha256,
            primaryOutputDigest.ByteLength,
            canonicalBuildResultPath,
            Array.AsReadOnly(ExactPackageRelativePaths.ToArray()),
            PackageDirectoryPath: null,
            recordedFileVersion,
            recordedTargetFrameworkName);
    }

    private PipelineProvenanceBoundAssembly ResolveReleaseCandidateCore(
        string suppliedDirectory)
    {
        if (!Path.IsPathFullyQualified(suppliedDirectory))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "the supplied candidate directory must be fully qualified");
        }

        string canonicalCandidateDirectory;
        try
        {
            canonicalCandidateDirectory = CanonicalizeExistingPath(
                suppliedDirectory,
                ExpectedPathKind.Directory);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "the supplied candidate does not resolve to one existing " +
                "canonical directory",
                exception);
        }

        RequireDescendant(
            artifactsRoot,
            canonicalCandidateDirectory,
            () => InvalidCandidate(
                suppliedDirectory,
                $"the candidate must remain beneath pipeline artifacts root " +
                $"'{artifactsRoot}'"));
        string[] relativeSegments = SplitRelativePath(
            artifactsRoot,
            canonicalCandidateDirectory);
        if (relativeSegments.Length != 4 ||
            !string.Equals(
                relativeSegments[0],
                "release-candidates",
                PathComparison) ||
            !string.Equals(relativeSegments[1], expectedStaticId, PathComparison) ||
            string.IsNullOrWhiteSpace(relativeSegments[2]) ||
            !CandidateRunIdPattern.IsMatch(relativeSegments[3]))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "the directory must use artifacts/release-candidates/<static-id>/" +
                "<version>/<pipeline-run-id> for the expected mod static ID");
        }

        string workshopContentDirectory = CanonicalizeCandidatePath(
            Path.Combine(canonicalCandidateDirectory, "workshop-content"),
            ExpectedPathKind.Directory,
            canonicalCandidateDirectory,
            "workshop-content directory");
        string workshopListingDirectory = CanonicalizeCandidatePath(
            Path.Combine(canonicalCandidateDirectory, "workshop-listing"),
            ExpectedPathKind.Directory,
            canonicalCandidateDirectory,
            "workshop-listing directory");
        string releaseEvidenceDirectory = CanonicalizeCandidatePath(
            Path.Combine(canonicalCandidateDirectory, "release-evidence"),
            ExpectedPathKind.Directory,
            canonicalCandidateDirectory,
            "release-evidence directory");
        string manifestPath = CanonicalizeCandidatePath(
            Path.Combine(
                releaseEvidenceDirectory,
                "release-content-manifest.json"),
            ExpectedPathKind.File,
            canonicalCandidateDirectory,
            "release-content manifest");
        string provenancePath = CanonicalizeCandidatePath(
            Path.Combine(releaseEvidenceDirectory, "build-provenance.json"),
            ExpectedPathKind.File,
            canonicalCandidateDirectory,
            "build provenance");

        using JsonDocument manifestDocument = JsonDocument.Parse(
            OperatingSystem.IsWindows() ? File.ReadAllBytes(manifestPath)
                : UnixCandidateReader.ReadEvidence(canonicalCandidateDirectory, "release-content-manifest.json"));
        JsonElement manifest = manifestDocument.RootElement;
        RequireObject(manifest, "release content manifest", suppliedDirectory, true);
        if (RequireInt32(
                manifest,
                "schemaVersion",
                suppliedDirectory,
                isCandidate: true) != 1)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "release-content-manifest.json schemaVersion must be 1");
        }

        JsonElement manifestEntries = RequireArray(
            manifest,
            "entries",
            suppliedDirectory,
            isCandidate: true);
        var entries = new List<ReleaseContentEvidenceEntry>();
        var expectedInventory = readCommittedWorkshopInventory();
        var manifestPathIdentities = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement entryElement in manifestEntries.EnumerateArray())
        {
            ReleaseContentEvidenceEntry entry = ReadReleaseContentEntry(
                entryElement,
                suppliedDirectory);
            string identity = entry.ContentArea + "\0" + entry.RelativePath;
            if (!manifestPathIdentities.Add(identity))
            {
                throw InvalidCandidate(
                    suppliedDirectory,
                    $"manifest contains a portable duplicate at " +
                    $"{entry.ContentArea}/{entry.RelativePath}");
            }

            string candidatePath = entry.ContentArea + "/" + entry.RelativePath;
            if (!expectedInventory.TryGetValue(candidatePath, out var expected) || entry.Role != expected.Role)
                throw InvalidCandidate(suppliedDirectory, $"Unexpected path or role for '{candidatePath}'.");
            entries.Add(entry);
        }
        if (entries.Count != expectedInventory.Count)
            throw InvalidCandidate(suppliedDirectory, "The manifest is missing committed Workshop inputs.");


        string recordedContentDigest = RequireLowercaseSha256(
            RequireString(
                manifest,
                "contentDigest",
                suppliedDirectory,
                isCandidate: true),
            suppliedDirectory,
            isCandidate: true,
            "manifest contentDigest");
        string calculatedContentDigest = CalculateReleaseContentDigest(entries);
        if (!string.Equals(
                recordedContentDigest,
                calculatedContentDigest,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "release-content-manifest.json contentDigest does not match " +
                "its canonical entries");
        }

        ReleaseContentEvidenceEntry[] packageEntries = entries
            .Where(entry => entry.ContentArea == "workshop-content")
            .OrderBy(entry => entry.RelativePath, StringComparer.Ordinal)
            .ToArray();

        ReleaseContentEvidenceEntry assemblyEntry = packageEntries.Single(
            entry => entry.RelativePath == DeliveryTemperatureAssemblyFileName);
        if (!string.Equals(assemblyEntry.Role, "runtime", StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "DeliveryTemperatureLimit.dll must have runtime manifest role");
        }

        string candidateAssemblyPath = CanonicalizeCandidatePath(
            Path.Combine(
                workshopContentDirectory,
                DeliveryTemperatureAssemblyFileName),
            ExpectedPathKind.File,
            canonicalCandidateDirectory,
            "candidate assembly");

        using JsonDocument provenanceDocument = JsonDocument.Parse(
            OperatingSystem.IsWindows() ? File.ReadAllBytes(provenancePath)
                : UnixCandidateReader.ReadEvidence(canonicalCandidateDirectory, "build-provenance.json"));
        JsonElement provenance = provenanceDocument.RootElement;
        RequireObject(provenance, "build provenance", suppliedDirectory, true);
        if (RequireInt32(
                provenance,
                "schemaVersion",
                suppliedDirectory,
                isCandidate: true) != 1 ||
            RequireInt32(
                provenance,
                "profileSchemaVersion",
                suppliedDirectory,
                isCandidate: true) != 1)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "build-provenance.json schema versions must both be 1");
        }

        string provenanceStaticId = RequireString(
            provenance,
            "staticId",
            suppliedDirectory,
            isCandidate: true);
        if (!string.Equals(
                provenanceStaticId,
                expectedStaticId,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"provenance staticId '{provenanceStaticId}' does not match " +
                $"'{expectedStaticId}'");
        }

        string provenanceVersion = RequireString(
            provenance,
            "version",
            suppliedDirectory,
            isCandidate: true);
        if (!string.Equals(
                provenanceVersion,
                relativeSegments[2],
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"provenance version '{provenanceVersion}' does not match " +
                $"candidate hierarchy version '{relativeSegments[2]}'");
        }

        string sourceCommit = RequireString(
            provenance,
            "repositoryCommit",
            suppliedDirectory,
            isCandidate: true);
        if (!string.Equals(
                sourceCommit,
                expectedRepositoryCommit,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"provenance repositoryCommit '{sourceCommit}' does not match " +
                $"current commit '{expectedRepositoryCommit}'");
        }

        if (!RequireBoolean(
                provenance,
                "relevantPathsClean",
                suppliedDirectory,
                isCandidate: true) ||
            !RequireBoolean(
                provenance,
                "sourceBytesUnchanged",
                suppliedDirectory,
                isCandidate: true))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "candidate provenance requires relevantPathsClean and " +
                "sourceBytesUnchanged to be true");
        }

        string targetFramework = RequireString(
            provenance,
            "targetFramework",
            suppliedDirectory,
            isCandidate: true);
        if (!string.Equals(
                targetFramework,
                RequiredTargetFrameworkMoniker,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "candidate provenance targetFramework must be " +
                RequiredTargetFrameworkMoniker);
        }

        string recordedTargetFrameworkName = RequireString(
            provenance,
            "primaryAssemblyTargetFrameworkName",
            suppliedDirectory,
            isCandidate: true);
        string recordedFileVersion = RequireCanonicalFourComponentVersion(
            RequireObjectProperty(
                provenance,
                "primaryAssemblyVersion",
                suppliedDirectory,
                isCandidate: true),
            "fileVersion",
            suppliedDirectory,
            isCandidate: true);

        if (!string.Equals(
                RequireString(
                    provenance,
                    "configuration",
                    suppliedDirectory,
                    isCandidate: true),
                "Release",
                StringComparison.Ordinal) ||
            !string.Equals(
                RequireString(
                    provenance,
                    "artifactsDirectory",
                    suppliedDirectory,
                    isCandidate: true),
                "${ARTIFACTS}",
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "candidate provenance must record Release configuration and " +
                "the canonical ${ARTIFACTS} root token");
        }

        string provenanceContentDigest = RequireLowercaseSha256(
            RequireString(
                provenance,
                "releaseContentDigest",
                suppliedDirectory,
                isCandidate: true),
            suppliedDirectory,
            isCandidate: true,
            "provenance releaseContentDigest");
        if (!string.Equals(
                provenanceContentDigest,
                recordedContentDigest,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "provenance releaseContentDigest does not match the manifest");
        }

        JsonElement primaryOutputElement = RequireObjectProperty(
            provenance,
            "primaryOutput",
            suppliedDirectory,
            isCandidate: true);
        RecordedFileDigest primaryOutputDigest = ReadRecordedFileDigest(
            primaryOutputElement,
            suppliedDirectory,
            isCandidate: true,
            "provenance primary output");
        if (!primaryOutputDigest.Path.StartsWith(
                "${ARTIFACTS}/",
                StringComparison.Ordinal) ||
            !primaryOutputDigest.Path.EndsWith(
                $"/{DeliveryTemperatureAssemblyFileName}",
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "provenance primary output must be the canonical artifacts-" +
                $"rooted {DeliveryTemperatureAssemblyFileName} path");
        }

        if (primaryOutputDigest.ByteLength != assemblyEntry.ByteLength ||
            !string.Equals(
                primaryOutputDigest.Sha256,
                assemblyEntry.Sha256,
                StringComparison.Ordinal))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "provenance primary output digest does not match packaged " +
                "DeliveryTemperatureLimit.dll");
        }

        JsonElement buildOutputs = RequireArray(
            provenance,
            "buildOutputs",
            suppliedDirectory,
            isCandidate: true);
        int matchingBuildOutputCount = 0;
        var observedBuildOutputPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement buildOutputElement in buildOutputs.EnumerateArray())
        {
            RecordedFileDigest buildOutput = ReadRecordedFileDigest(
                buildOutputElement,
                suppliedDirectory,
                isCandidate: true,
                "provenance build output");
            if (!observedBuildOutputPaths.Add(buildOutput.Path))
            {
                throw InvalidCandidate(
                    suppliedDirectory,
                    $"provenance build output path '{buildOutput.Path}' is " +
                    "duplicated");
            }

            if (buildOutput == primaryOutputDigest)
            {
                matchingBuildOutputCount++;
            }
        }

        if (matchingBuildOutputCount != 1)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "provenance buildOutputs must contain the primary output " +
                "digest exactly once");
        }

        VerifyFinalCandidateFiles(canonicalCandidateDirectory, workshopContentDirectory, workshopListingDirectory,
            entries, assemblyEntry, expectedInventory);
        return new PipelineProvenanceBoundAssembly(
            PipelineProvenanceBoundAssemblyKind.ExactReleaseCandidate,
            candidateAssemblyPath,
            sourceCommit,
            assemblyEntry.Sha256,
            assemblyEntry.ByteLength,
            canonicalCandidateDirectory,
            Array.AsReadOnly(packageEntries.Select(entry => entry.RelativePath).ToArray()),
            workshopContentDirectory,
            recordedFileVersion,
            recordedTargetFrameworkName,
            recordedContentDigest);
    }

    private static void VerifyFinalCandidateFiles(string candidate, string contentRoot, string listingRoot,
        IReadOnlyList<ReleaseContentEvidenceEntry> entries, ReleaseContentEvidenceEntry primaryDll,
        IReadOnlyDictionary<string, ExpectedWorkshopFile> expectedInventory)
    {
        if (!OperatingSystem.IsWindows())
        {
            var measurements = UnixCandidateReader.Measure(candidate,
                entries.ToDictionary(e => e.ContentArea + "/" + e.RelativePath, e => e.ByteLength, StringComparer.Ordinal));
            foreach (var entry in entries)
            {
                string key = entry.ContentArea + "/" + entry.RelativePath;
                string? sourceBlob = expectedInventory[key].GitBlobId;
                if (!measurements.TryGetValue(key, out var measured) || measured.Length != entry.ByteLength ||
                    measured.Sha256 != entry.Sha256 || sourceBlob is not null && measured.Blob != sourceBlob)
                    throw InvalidCandidate(candidate, $"'{key}' differs from its manifest or committed input.");
            }
            return;
        }

        AssertExactManifestInventory(contentRoot, "workshop-content", entries, candidate);
        AssertExactManifestInventory(listingRoot, "workshop-listing", entries, candidate);
        void MeasureFile(ReleaseContentEvidenceEntry entry)
        {
            string key = entry.ContentArea + "/" + entry.RelativePath;
            string root = entry.ContentArea == "workshop-content" ? contentRoot : listingRoot;
            string path = CanonicalizeCandidatePath(Path.Combine(root, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)),
                ExpectedPathKind.File, candidate, key);
            string? sourceBlob = expectedInventory[key].GitBlobId;
            try
            {
                using var content = File.OpenRead(path);
                var observed = CommittedWorkshopInventory.Measure(content, entry.ByteLength, sourceBlob is not null);
                if (observed.Sha256 != entry.Sha256 || observed.Blob != sourceBlob)
                    throw InvalidCandidate(candidate, $"'{key}' differs from its manifest or committed input.");
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                throw InvalidCandidate(candidate, $"Could not bind bytes for '{key}'.", error);
            }
        }

        foreach (var entry in entries)
            if (entry != primaryDll) MeasureFile(entry);
        // The bound DLL path is handed to the assembly contract. Observe its bytes last.
        MeasureFile(primaryDll);
    }

    private static ReleaseContentEvidenceEntry ReadReleaseContentEntry(
        JsonElement entry,
        string suppliedDirectory)
    {
        RequireObject(entry, "manifest entry", suppliedDirectory, true);
        string contentArea = RequireString(
            entry,
            "contentArea",
            suppliedDirectory,
            isCandidate: true);
        if (contentArea is not ("workshop-content" or "workshop-listing"))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"manifest content area '{contentArea}' is unknown");
        }

        string relativePath = NormalizeManifestRelativePath(
            RequireString(
                entry,
                "relativePath",
                suppliedDirectory,
                isCandidate: true),
            suppliedDirectory);
        long byteLength = RequireInt64(
            entry,
            "byteLength",
            suppliedDirectory,
            isCandidate: true);
        if (byteLength < 0)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"manifest entry '{relativePath}' has negative length");
        }

        string sha256 = RequireLowercaseSha256(
            RequireString(
                entry,
                "sha256",
                suppliedDirectory,
                isCandidate: true),
            suppliedDirectory,
            isCandidate: true,
            $"manifest entry '{relativePath}' SHA-256");
        string role = RequireString(
            entry,
            "role",
            suppliedDirectory,
            isCandidate: true);
        if (role is not (
            "runtime" or "description" or "change-notes" or "preview"))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"manifest role '{role}' is unknown");
        }

        return new(contentArea, relativePath, byteLength, sha256, role);
    }

    private static string NormalizeManifestRelativePath(
        string relativePath,
        string suppliedDirectory)
    {
        if (string.IsNullOrEmpty(relativePath) ||
            relativePath.IndexOfAny(['\0', '\r', '\n']) >= 0)
        {
            throw InvalidCandidate(
                suppliedDirectory,
                "manifest relative paths must contain portable nonempty text");
        }

        string normalized = relativePath
            .Replace('\\', '/')
            .Normalize(NormalizationForm.FormC);
        if (normalized[0] == '/' ||
            normalized.Length >= 2 &&
            char.IsAsciiLetter(normalized[0]) &&
            normalized[1] == ':')
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"manifest path '{relativePath}' must be relative");
        }

        string[] segments = normalized.Split('/');
        if (segments.Any(segment =>
                segment.Length == 0 || segment is "." or ".."))
        {
            throw InvalidCandidate(
                suppliedDirectory,
                $"manifest path '{relativePath}' contains empty or traversal " +
                "segments");
        }

        return normalized;
    }

    private static void AssertExactManifestInventory(
        string contentDirectory,
        string contentArea,
        IReadOnlyList<ReleaseContentEvidenceEntry> manifestEntries,
        string suppliedDirectory)
    {
        var declaredRelativePaths = manifestEntries.Where(entry => entry.ContentArea == contentArea)
            .Select(entry => entry.RelativePath).ToHashSet(StringComparer.Ordinal);
        var actualRelativePaths = new HashSet<string>(StringComparer.Ordinal);
        var directories = new Stack<DirectoryInfo>();
        directories.Push(new DirectoryInfo(contentDirectory));
        while (directories.TryPop(out var directory))
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null)
                    throw InvalidCandidate(suppliedDirectory, $"Linked entry in {contentArea}: {entry.Name}");
                if (entry is DirectoryInfo child) directories.Push(child);
                else
                {
                    string relative = Path.GetRelativePath(contentDirectory, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (!actualRelativePaths.Add(relative))
                        throw InvalidCandidate(suppliedDirectory, $"Duplicate physical {contentArea} path: {relative}");
                }
            }
        }

        if (!actualRelativePaths.SetEquals(declaredRelativePaths))
        {
            string undeclared = string.Join(", ", actualRelativePaths.Except(declaredRelativePaths, StringComparer.Ordinal));
            string missing = string.Join(", ", declaredRelativePaths.Except(actualRelativePaths, StringComparer.Ordinal));
            throw InvalidCandidate(suppliedDirectory,
                $"{contentArea} inventory differs from the manifest; undeclared=[{undeclared}], missing=[{missing}]");
        }
    }

    internal static string CalculateReleaseContentDigest(
        IReadOnlyList<ReleaseContentEvidenceEntry> entries)
    {
        var canonicalText = new StringBuilder(
            "oni-release-content-manifest-v1\n");
        foreach (ReleaseContentEvidenceEntry entry in entries
                     .OrderBy(entry => entry.RelativePath, StringComparer.Ordinal)
                     .ThenBy(entry => entry.ContentArea, StringComparer.Ordinal))
        {
            canonicalText.Append(entry.ContentArea);
            canonicalText.Append('\0');
            canonicalText.Append(entry.RelativePath);
            canonicalText.Append('\0');
            canonicalText.Append(
                entry.ByteLength.ToString(CultureInfo.InvariantCulture));
            canonicalText.Append('\0');
            canonicalText.Append(entry.Sha256);
            canonicalText.Append('\0');
            canonicalText.Append(entry.Role);
            canonicalText.Append('\n');
        }

        return Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(canonicalText.ToString())))
            .ToLowerInvariant();
    }

    private string CanonicalizeBuildPath(
        string path,
        ExpectedPathKind expectedPathKind,
        string suppliedBuildResultPath,
        string semanticName)
    {
        try
        {
            return CanonicalizeExistingPath(path, expectedPathKind);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException)
        {
            throw InvalidBuild(
                suppliedBuildResultPath,
                $"{semanticName} '{path}' is not one canonical existing " +
                expectedPathKind.ToString().ToLowerInvariant(),
                exception);
        }
    }

    private static string CanonicalizeCandidatePath(
        string path,
        ExpectedPathKind expectedPathKind,
        string canonicalCandidateDirectory,
        string semanticName)
    {
        try
        {
            string resolved = CanonicalizeExistingPath(path, expectedPathKind, rejectLinks: true);
            RequireDescendant(canonicalCandidateDirectory, resolved,
                () => InvalidCandidate(canonicalCandidateDirectory, $"{semanticName} escapes the selected candidate."));
            return resolved;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException)
        {
            throw InvalidCandidate(
                canonicalCandidateDirectory,
                $"{semanticName} '{path}' is not one canonical existing " +
                expectedPathKind.ToString().ToLowerInvariant(),
                exception);
        }
    }

    /// <summary>
    /// Walks each existing path segment and resolves every reparse target before
    /// containment is evaluated. This prevents textual prefix checks from
    /// accepting a link that leaves the diagnosed artifacts root.
    /// </summary>
    private static string CanonicalizeExistingPath(
        string path,
        ExpectedPathKind expectedPathKind,
        bool rejectLinks = false)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException(
                "Path must be fully qualified.",
                nameof(path));
        }

        string fullPath = Path.GetFullPath(path);
        string pathRoot = Path.GetPathRoot(fullPath) ??
            throw new ArgumentException("Path has no filesystem root.", nameof(path));
        string currentPath = new DirectoryInfo(pathRoot).FullName;
        string relativePath = Path.GetRelativePath(pathRoot, fullPath);
        string[] segments = relativePath == "."
            ? Array.Empty<string>()
            : relativePath.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);

        for (int segmentIndex = 0;
             segmentIndex < segments.Length;
             segmentIndex++)
        {
            string candidatePath = Path.Combine(
                currentPath,
                segments[segmentIndex]);
            bool isDirectory = Directory.Exists(candidatePath);
            bool isFile = File.Exists(candidatePath);
            if (!isDirectory && !isFile)
            {
                throw new FileNotFoundException(
                    $"Path segment does not exist: {candidatePath}",
                    candidatePath);
            }

            if (segmentIndex < segments.Length - 1 && !isDirectory)
            {
                throw new IOException(
                    $"Intermediate path segment is not a directory: " +
                    $"{candidatePath}");
            }

            FileSystemInfo fileSystemInfo = isDirectory
                ? new DirectoryInfo(candidatePath)
                : new FileInfo(candidatePath);
            fileSystemInfo.Refresh();
            if ((fileSystemInfo.Attributes & FileAttributes.ReparsePoint) != 0 || rejectLinks && fileSystemInfo.LinkTarget is not null)
            {
                if (rejectLinks) throw new IOException($"Linked entry in inspected path: {candidatePath}");
                FileSystemInfo resolvedTarget =
                    fileSystemInfo.ResolveLinkTarget(returnFinalTarget: true) ??
                    throw new IOException(
                        $"Reparse path has no resolvable target: {candidatePath}");
                currentPath = Path.GetFullPath(resolvedTarget.FullName);
            }
            else
            {
                currentPath = Path.GetFullPath(fileSystemInfo.FullName);
            }
        }

        bool finalIsDirectory = Directory.Exists(currentPath);
        bool finalIsFile = File.Exists(currentPath);
        if (expectedPathKind == ExpectedPathKind.Directory && !finalIsDirectory ||
            expectedPathKind == ExpectedPathKind.File && !finalIsFile)
        {
            throw new IOException(
                $"Canonical path is not an existing {expectedPathKind}: " +
                $"{currentPath}");
        }

        return currentPath;
    }

    internal static string ResolveCheckoutFile(string directory, string declaration)
    {
        string relative = declaration.Replace('\\', '/');
        if (Path.IsPathRooted(relative) || relative.Length >= 2 && relative[1] == ':')
            throw new InvalidDataException($"The declared input '{declaration}' must be relative to its source directory.");

        string root = CanonicalizeExistingPath(directory, ExpectedPathKind.Directory);
        string path = Path.GetFullPath(relative, root);
        RequireDescendant(root, path,
            () => new PipelineProvenanceBindingException($"The declared input '{declaration}' escapes its source directory."));
        return CanonicalizeExistingPath(path, ExpectedPathKind.File, rejectLinks: true);
    }

    private static string[] SplitRelativePath(string root, string descendant) =>
        Path.GetRelativePath(root, descendant).Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

    private static void RequireDescendant(
        string root,
        string candidate,
        Func<PipelineProvenanceBindingException> createException)
    {
        string relative = Path.GetRelativePath(
            Path.GetFullPath(root),
            Path.GetFullPath(candidate));
        if (relative == "." ||
            Path.IsPathRooted(relative) ||
            relative == ".." ||
            relative.StartsWith(
                $"..{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) ||
            relative.StartsWith(
                $"..{Path.AltDirectorySeparatorChar}",
                StringComparison.Ordinal))
        {
            throw createException();
        }
    }

    private static void VerifyFileDigest(
        string filePath,
        RecordedFileDigest expected,
        Func<PipelineProvenanceBindingException> createException)
    {
        FileInfo file = new(filePath);
        if (file.Length != expected.ByteLength ||
            !string.Equals(
                CalculateFileSha256(filePath),
                expected.Sha256,
                StringComparison.Ordinal))
        {
            throw createException();
        }
    }

    private static string CalculateFileSha256(string filePath)
    {
        using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static RecordedFileDigest ReadRecordedFileDigest(
        JsonElement element,
        string suppliedEvidencePath,
        bool isCandidate,
        string semanticName)
    {
        RequireObject(
            element,
            semanticName,
            suppliedEvidencePath,
            isCandidate);
        string path = RequireString(
            element,
            "path",
            suppliedEvidencePath,
            isCandidate);
        long byteLength = RequireInt64(
            element,
            "byteLength",
            suppliedEvidencePath,
            isCandidate);
        if (byteLength < 0)
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"{semanticName} byteLength cannot be negative");
        }

        string sha256 = RequireLowercaseSha256(
            RequireString(
                element,
                "sha256",
                suppliedEvidencePath,
                isCandidate),
            suppliedEvidencePath,
            isCandidate,
            $"{semanticName} SHA-256");
        return new(path, byteLength, sha256);
    }

    private static string RequireLowercaseSha256(
        string value,
        string suppliedEvidencePath,
        bool isCandidate,
        string semanticName)
    {
        if (!IsLowercaseHex(value, expectedLength: 64))
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"{semanticName} must be lowercase 64-hex");
        }

        return value;
    }

    private static bool IsLowercaseHex(string value, int expectedLength) =>
        value.Length == expectedLength &&
        value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string RequireString(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.String)
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required string property '{propertyName}' is missing or invalid");
        }

        string? value = property.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required string property '{propertyName}' is blank");
        }

        return value;
    }

    private static string RequireCanonicalFourComponentVersion(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        string value = RequireString(
            parent,
            propertyName,
            suppliedEvidencePath,
            isCandidate);
        if (!Version.TryParse(value, out Version? version) ||
            version.Build < 0 ||
            version.Revision < 0 ||
            !string.Equals(
                version.ToString(4),
                value,
                StringComparison.Ordinal))
        {
            // FileVersionInfo exposes four numeric components. Requiring the
            // same canonical representation here prevents equivalent-looking
            // but textually ambiguous evidence from reaching the byte-level
            // assembly contract.
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required version property '{propertyName}' must use its " +
                "canonical four-component numeric form");
        }

        return value;
    }

    private static bool RequireBoolean(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind is not (
                JsonValueKind.True or JsonValueKind.False))
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required Boolean property '{propertyName}' is missing or invalid");
        }

        return property.GetBoolean();
    }

    private static int RequireInt32(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetInt32(out int value))
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required Int32 property '{propertyName}' is missing or invalid");
        }

        return value;
    }

    private static long RequireInt64(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Number ||
            !property.TryGetInt64(out long value))
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required Int64 property '{propertyName}' is missing or invalid");
        }

        return value;
    }

    private static JsonElement RequireArray(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Array)
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required array property '{propertyName}' is missing or invalid");
        }

        return property;
    }

    private static JsonElement RequireObjectProperty(
        JsonElement parent,
        string propertyName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Object)
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"required object property '{propertyName}' is missing or invalid");
        }

        return property;
    }

    private static void RequireObject(
        JsonElement value,
        string semanticName,
        string suppliedEvidencePath,
        bool isCandidate)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw InvalidEvidence(
                suppliedEvidencePath,
                isCandidate,
                $"{semanticName} must be a JSON object");
        }
    }

    private static PipelineProvenanceBindingException InvalidEvidence(
        string suppliedEvidencePath,
        bool isCandidate,
        string reason) =>
        isCandidate
            ? InvalidCandidate(suppliedEvidencePath, reason)
            : InvalidBuild(suppliedEvidencePath, reason);

    private static PipelineProvenanceBindingException InvalidBuild(
        string suppliedPath,
        string reason,
        Exception? innerException = null)
    {
        string message =
            $"Invalid exact pipeline build result '{suppliedPath}': {reason}.";
        return innerException is null
            ? new PipelineProvenanceBindingException(message)
            : new PipelineProvenanceBindingException(message, innerException);
    }

    private static PipelineProvenanceBindingException InvalidCandidate(
        string suppliedDirectory,
        string reason,
        Exception? innerException = null)
    {
        string message =
            $"Invalid exact release candidate '{suppliedDirectory}': {reason}.";
        return innerException is null
            ? new PipelineProvenanceBindingException(message)
            : new PipelineProvenanceBindingException(message, innerException);
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            PathComparison);

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    internal static string ResolveRepositoryRoot() =>
        Environment.GetEnvironmentVariable(RepositoryRootVariable) ?? ResolveRepositoryRootFromTestLocation();

    private static string ResolveRepositoryRootFromTestLocation()
    {
        DirectoryInfo? candidate = new(AppContext.BaseDirectory);
        while (candidate is not null)
        {
            if (File.Exists(Path.Combine(
                    candidate.FullName,
                    "mods",
                    "delivery-temperature-limit-supercooled",
                    "oni-mod-pipeline.toml")))
            {
                return candidate.FullName;
            }

            candidate = candidate.Parent;
        }

        throw new PipelineProvenanceBindingException(
            $"{RepositoryRootVariable} was not supplied and the repository " +
            $"root could not be resolved from {AppContext.BaseDirectory}.");
    }

    private static string ReadCurrentRepositoryCommit(string repositoryRoot)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = repositoryRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("rev-parse");
        startInfo.ArgumentList.Add("HEAD");
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new PipelineProvenanceBindingException(
                "git rev-parse could not start while binding pipeline evidence.");
        }

        string standardOutput = process.StandardOutput.ReadToEnd();
        string standardError = process.StandardError.ReadToEnd();
        process.WaitForExit();
        string commit = standardOutput.Trim();
        if (process.ExitCode != 0 ||
            !IsLowercaseHex(commit, expectedLength: 40))
        {
            throw new PipelineProvenanceBindingException(
                $"Current repository commit could not be resolved. " +
                $"git exit={process.ExitCode}; stderr={standardError}");
        }

        return commit;
    }

    private enum ExpectedPathKind
    {
        File,
        Directory
    }

    private sealed record RecordedFileDigest(
        string Path,
        long ByteLength,
        string Sha256);

    internal sealed record ReleaseContentEvidenceEntry(
        string ContentArea,
        string RelativePath,
        long ByteLength,
        string Sha256,
        string Role);
}
public sealed class PipelineProvenanceBoundAssemblyLocatorTests
{
    private const string ExpectedStaticId =
        "MaksymShostak.DeliveryTemperatureLimit";
    private const string ExpectedRepositoryCommit =
        "0123456789abcdef0123456789abcdef01234567";
    private const string FixtureReleaseVersion = "2026.8.30";
    private const string FixtureAssemblyFileVersion = "2026.8.30.0";
    private const string FixtureTargetFrameworkName =
        ".NETStandard,Version=v2.1";

    [Test]
    public async Task BuildDataRowProbe_WhenVariableIsMissing_YieldsNoRowWhileRequiredResolverRejectsAbsence()
    {
        using var fixture = new ProvenanceBindingFixture();
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(buildResultPath: null, candidateDirectory: null);

        await Assert.That(locator.ProbeExactPipelineBuildDataRows().ToArray()).IsEmpty();
        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredPipelineBuild).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator.BuildResultPathVariable);
    }

    [Test]
    public async Task BuildDataRowProbe_WhenSuppliedValueIsInvalid_ThrowsInsteadOfSuppressingRow()
    {
        using var fixture = new ProvenanceBindingFixture();
        string invalidSuppliedPath = Path.Combine(
            fixture.RepositoryRoot,
            "README.md");
        File.WriteAllText(invalidSuppliedPath, "not a build result");
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(invalidSuppliedPath, candidateDirectory: null);

        PipelineProvenanceBindingException exception =
            (await Assert.That(() => locator.ProbeExactPipelineBuildDataRows().ToArray()).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(invalidSuppliedPath);
        await Assert.That(exception.Message).Contains("build-result.json");
    }

    [Test]
    public async Task RequiredBuildResolver_WhenExactBuildResultIsValid_ReturnsProvenanceBoundAssembly()
    {
        using var fixture = new ProvenanceBindingFixture();
        string buildResultPath = fixture.CreateValidBuildResult();
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(buildResultPath, candidateDirectory: null);

        PipelineProvenanceBoundAssembly assembly =
            locator.ResolveRequiredPipelineBuild();

        await Assert.That(assembly.Kind).IsEqualTo(PipelineProvenanceBoundAssemblyKind.ExactPipelineBuild);
        await Assert.That(assembly.AssemblyPath).IsEqualTo(fixture.BuildAssemblyPath);
        await Assert.That(assembly.SourceCommit).IsEqualTo(ExpectedRepositoryCommit);
        await Assert.That(assembly.RecordedFileVersion).IsEqualTo(FixtureAssemblyFileVersion);
        await Assert.That(assembly.RecordedTargetFrameworkName).IsEqualTo(FixtureTargetFrameworkName);
        await Assert.That(assembly.PackageRelativePaths.ToArray()).IsEquivalentTo(new[]
            {
                "mod.yaml",
                "mod_info.yaml",
                "DeliveryTemperatureLimit.dll"
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(locator.ProbeExactPipelineBuildDataRows().ToArray()).Count().IsEqualTo(1);
    }

    [Test]
    public async Task PipelineBoundBuild_WhenReleasePreparationBindsItsWorkBuild_ResolvesThatBuild()
    {
        using var fixture = new ProvenanceBindingFixture();
        string buildResultPath = fixture.CreateValidReleaseWorkBuildResult();
        PipelineProvenanceBoundAssemblyLocator locator = fixture.CreateLocator(
            buildResultPath: null,
            candidateDirectory: null,
            pipelineBoundBuildResultPath: buildResultPath,
            pipelineRequiresBuildResult: "true");

        PipelineProvenanceBoundAssembly assembly =
            locator.ResolveRequiredPipelineBuild();

        await Assert.That(assembly.Kind).IsEqualTo(PipelineProvenanceBoundAssemblyKind.ExactPipelineBuild);
        await Assert.That(assembly.AssemblyPath).IsEqualTo(fixture.BuildAssemblyPath);
        await Assert.That(locator.ProbeExactPipelineBuildDataRows().ToArray()).Count().IsEqualTo(1);
    }

    [Test]
    public async Task PipelineBoundBuild_WhenManualVariableNamesAnotherBuild_RejectsAmbiguousBinding()
    {
        using var fixture = new ProvenanceBindingFixture();
        string releaseWorkBuildResultPath =
            fixture.CreateValidReleaseWorkBuildResult();
        string manualBuildResultPath = fixture.CreateValidBuildResult();
        PipelineProvenanceBoundAssemblyLocator locator = fixture.CreateLocator(
            manualBuildResultPath,
            candidateDirectory: null,
            pipelineBoundBuildResultPath: releaseWorkBuildResultPath);

        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredPipelineBuild).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator.BuildResultPathVariable);
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator
                .PipelineBoundBuildResultPathVariable);
    }

    [Test]
    public async Task PipelineBoundBuild_WhenManualVariableIsNotAPath_ReportsBindingFailureNamingIt()
    {
        using var fixture = new ProvenanceBindingFixture();
        string releaseWorkBuildResultPath =
            fixture.CreateValidReleaseWorkBuildResult();
        const string malformedPath = "C:\\builds\0\\build-result.json";
        PipelineProvenanceBoundAssemblyLocator locator = fixture.CreateLocator(
            malformedPath,
            candidateDirectory: null,
            pipelineBoundBuildResultPath: releaseWorkBuildResultPath);

        PipelineProvenanceBindingException exception =
            (await Assert.That(() => locator.ProbeExactPipelineBuildDataRows().ToArray()).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator.BuildResultPathVariable);
    }

    [Test]
    public async Task BuildDataRowProbe_WhenPipelineRequiresABuildButNoneIsBound_ThrowsInsteadOfSkipping()
    {
        using var fixture = new ProvenanceBindingFixture();
        PipelineProvenanceBoundAssemblyLocator locator = fixture.CreateLocator(
            buildResultPath: null,
            candidateDirectory: null,
            pipelineRequiresBuildResult: "true");

        PipelineProvenanceBindingException exception =
            (await Assert.That(() => locator.ProbeExactPipelineBuildDataRows().ToArray()).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator
                .PipelineRequiresBuildResultVariable);
    }

    [Test]
    [Arguments("2026.8.29", ".20260830T120000.0000000Z-0123456789abcdef.work-0123456789abcdef0123456789abcdef")]
    [Arguments("2026.8.30", ".20260830T120000.0000000Z-0123456789abcdef.staging-0123456789abcdef0123456789abcdef")]
    [Arguments("2026.8.30", "20260830T120000.0000000Z-0123456789abcdef")]
    public async Task PipelineBoundBuild_WhenReleaseWorkLocationIsNotExact_RejectsBinding(
        string versionSegment,
        string workDirectoryName)
    {
        using var fixture = new ProvenanceBindingFixture();
        string buildResultPath = fixture.CreateValidReleaseWorkBuildResult(
            versionSegment,
            workDirectoryName);
        PipelineProvenanceBoundAssemblyLocator locator = fixture.CreateLocator(
            buildResultPath: null,
            candidateDirectory: null,
            pipelineBoundBuildResultPath: buildResultPath);

        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredPipelineBuild).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(buildResultPath);
    }

    [Test]
    [Arguments(BuildResultMutation.WrongSourceCommit)]
    [Arguments(BuildResultMutation.ChangedSourceInput)]
    [Arguments(BuildResultMutation.ChangedPrimaryOutput)]
    [Arguments(BuildResultMutation.PrimaryOutputOutsideBuildOutput)]
    [Arguments(BuildResultMutation.MismatchedStaticIdRunRoot)]
    [Arguments(BuildResultMutation.AdditionalBuildOutput)]
    [Arguments(BuildResultMutation.EmptyInputFingerprint)]
    [Arguments(BuildResultMutation.MissingPrimaryAssemblyFileVersion)]
    [Arguments(BuildResultMutation.NonCanonicalPrimaryAssemblyFileVersion)]
    [Arguments(BuildResultMutation.MissingPrimaryAssemblyTargetFrameworkName)]
    [Arguments(BuildResultMutation.WrongPrimaryAssemblyTargetFrameworkMoniker)]
    public async Task RequiredBuildResolver_WhenBuildEvidenceIsMutated_RejectsBinding(
        BuildResultMutation mutation)
    {
        using var fixture = new ProvenanceBindingFixture();
        string buildResultPath = fixture.CreateValidBuildResult();
        await fixture.ApplyBuildResultMutation(mutation);
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(buildResultPath, candidateDirectory: null);

        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredPipelineBuild).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(buildResultPath);
    }

    [Test]
    public async Task ReleaseCandidateDataRowProbe_WhenVariableIsWhitespace_YieldsNoRowWhileRequiredResolverRejectsAbsence()
    {
        using var fixture = new ProvenanceBindingFixture();
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(
                buildResultPath: null,
                candidateDirectory: "   ");

        await Assert.That(locator.ProbeExactReleaseCandidateDataRows().ToArray()).IsEmpty();
        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredReleaseCandidate).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(PipelineProvenanceBoundAssemblyLocator
                .ReleaseCandidateDirectoryVariable);
    }

    [Test]
    public async Task RequiredReleaseCandidateResolver_WhenManifestAndProvenanceAreValid_ReturnsExactPackagedAssembly()
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidateDirectory = fixture.CreateValidReleaseCandidate();
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(
                buildResultPath: null,
                candidateDirectory);

        PipelineProvenanceBoundAssembly assembly =
            locator.ResolveRequiredReleaseCandidate();

        await Assert.That(assembly.Kind).IsEqualTo(PipelineProvenanceBoundAssemblyKind.ExactReleaseCandidate);
        await Assert.That(assembly.AssemblyPath).IsEqualTo(fixture.CandidateAssemblyPath);
        await Assert.That(assembly.SourceCommit).IsEqualTo(ExpectedRepositoryCommit);
        await Assert.That(assembly.RecordedFileVersion).IsEqualTo(FixtureAssemblyFileVersion);
        await Assert.That(assembly.RecordedTargetFrameworkName).IsEqualTo(FixtureTargetFrameworkName);
        await Assert.That(assembly.PackageRelativePaths.ToArray()).IsEquivalentTo(new[]
            {
                "DeliveryTemperatureLimit.dll",
                "mod.yaml",
                "mod_info.yaml",
                "translations/de.po"
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(locator.ProbeExactReleaseCandidateDataRows().ToArray()).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(ReleaseCandidateMutation.ManifestPathEscape)]
    [Arguments(ReleaseCandidateMutation.WrongStaticId)]
    [Arguments(ReleaseCandidateMutation.ChangedCandidateAssembly)]
    [Arguments(ReleaseCandidateMutation.ChangedPrimaryOutputDigest)]
    [Arguments(ReleaseCandidateMutation.MismatchedReleaseContentDigest)]
    [Arguments(ReleaseCandidateMutation.UndeclaredPackageFile)]
    [Arguments(ReleaseCandidateMutation.PrimaryOutputPathMismatch)]
    [Arguments(ReleaseCandidateMutation.CandidateVersionMismatch)]
    [Arguments(ReleaseCandidateMutation.MissingPrimaryAssemblyFileVersion)]
    [Arguments(ReleaseCandidateMutation.NonCanonicalPrimaryAssemblyFileVersion)]
    [Arguments(ReleaseCandidateMutation.MissingPrimaryAssemblyTargetFrameworkName)]
    [Arguments(ReleaseCandidateMutation.WrongTargetFrameworkMoniker)]
    public async Task RequiredReleaseCandidateResolver_WhenCandidateBindingIsMutated_RejectsEvidence(
        ReleaseCandidateMutation mutation)
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidateDirectory = fixture.CreateValidReleaseCandidate();
        await fixture.ApplyReleaseCandidateMutation(mutation);
        PipelineProvenanceBoundAssemblyLocator locator =
            fixture.CreateLocator(
                buildResultPath: null,
                candidateDirectory);

        PipelineProvenanceBindingException exception =
            (await Assert.That(locator.ResolveRequiredReleaseCandidate).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(exception.Message).Contains(candidateDirectory);
    }

    public enum BuildResultMutation
    {
        WrongSourceCommit,
        ChangedSourceInput,
        ChangedPrimaryOutput,
        PrimaryOutputOutsideBuildOutput,
        MismatchedStaticIdRunRoot,
        AdditionalBuildOutput,
        EmptyInputFingerprint,
        MissingPrimaryAssemblyFileVersion,
        NonCanonicalPrimaryAssemblyFileVersion,
        MissingPrimaryAssemblyTargetFrameworkName,
        WrongPrimaryAssemblyTargetFrameworkMoniker
    }

    public enum ReleaseCandidateMutation
    {
        ManifestPathEscape,
        WrongStaticId,
        ChangedCandidateAssembly,
        ChangedPrimaryOutputDigest,
        MismatchedReleaseContentDigest,
        UndeclaredPackageFile,
        PrimaryOutputPathMismatch,
        CandidateVersionMismatch,
        MissingPrimaryAssemblyFileVersion,
        NonCanonicalPrimaryAssemblyFileVersion,
        MissingPrimaryAssemblyTargetFrameworkName,
        WrongTargetFrameworkMoniker
    }

    [Test]
    [Arguments("picture.jpeg", "workshop-listing/preview.jpg")]
    [Arguments("picture.JPG", "workshop-listing/preview.jpg")]
    [Arguments("picture.GIF", "workshop-listing/preview.gif")]
    [Arguments("picture.png", "workshop-listing/preview.png")]
    public async Task ReleaseCandidate_UsesTheCanonicalUploaderPreviewName(string input, string expected) =>
        await Assert.That(CommittedWorkshopInventory.CanonicalPreviewPath(input)).IsEqualTo(expected);

    [Test]
    public async Task ReleaseCandidate_RejectsPhysicalListingCaseDifferences()
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidate = fixture.CreateValidReleaseCandidate();
        string expected = Path.Combine(candidate, "workshop-listing", "preview.png");
        string alternate = Path.Combine(candidate, "workshop-listing", "PREVIEW.PNG");
        if (File.Exists(alternate))
        {
            // Case-insensitive volume: retain the content but change its actual directory spelling.
            string temporary = expected + ".rename";
            File.Move(expected, temporary);
            File.Move(temporary, alternate);
        }
        else File.Copy(expected, alternate);
        var locator = fixture.CreateLocator(null, candidate);
        await Assert.That(locator.ResolveRequiredReleaseCandidate).ThrowsExactly<PipelineProvenanceBindingException>();
    }

    [Test]
    public async Task CommittedProfile_AcceptsTomlStringsAndInlineComments()
    {
        byte[] content = "[catalogs]\ndirectory = 'translations' # runtime locales\n[workshop-listing]\npreview = 'picture#1.jpeg' # source"u8.ToArray();
        using var profile = CommittedWorkshopInventory.ParseProfile(Directory.GetCurrentDirectory(), content);
        await Assert.That(profile.RootElement.GetProperty("catalogs").GetProperty("directory").GetString()).IsEqualTo("translations");
        await Assert.That(profile.RootElement.GetProperty("workshop-listing").GetProperty("preview").GetString()).IsEqualTo("picture#1.jpeg");
    }

    [Test]
    public async Task CandidateFile_UsesOneForwardReadForBothContentIdentities()
    {
        using var packed = new MemoryStream();
        using (var writer = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            writer.Write("abc"u8);
        packed.Position = 0;
        using var forwardOnly = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Decompress);
        await Assert.That(forwardOnly.CanSeek).IsFalse();
        var observed = CommittedWorkshopInventory.Measure(forwardOnly, 3, true);
        await Assert.That(observed.Sha256).IsEqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        await Assert.That(observed.Blob).IsEqualTo("f2ba8f84ab5c1bce84a7b441cb1959cfc7093b7f");
        using var content = new MemoryStream("abc"u8.ToArray());
        await Assert.That(() => CommittedWorkshopInventory.Measure(content, 2, true)).ThrowsExactly<InvalidDataException>();
        content.Position = 0;
        await Assert.That(() => CommittedWorkshopInventory.Measure(content, 4, true)).ThrowsExactly<EndOfStreamException>();
    }

    [Test]
    [Arguments("workshop-content")]
    [Arguments("workshop-listing")]
    [Arguments("release-evidence")]
    public async Task ReleaseCandidate_RejectsLinkedAreaEvenWhenEveryByteMatches(string area)
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidate = fixture.CreateValidReleaseCandidate();
        string link = Path.Combine(candidate, area);
        string external = Path.Combine(Path.GetDirectoryName(candidate)!, "external-" + area);
        Directory.Move(link, external);
        if (OperatingSystem.IsWindows())
        {
            // The only shell arguments are fixed test-case names relative to the disposable candidate.
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                WorkingDirectory = candidate, UseShellExecute = false, CreateNoWindow = true
            };
            foreach (string arg in new[] { "/d", "/c", "mklink", "/j", area, "..\\external-" + area })
                start.ArgumentList.Add(arg);
            using var child = Process.Start(start)!;
            await child.WaitForExitAsync();
            await Assert.That(child.ExitCode).IsEqualTo(0);
        }
        else Directory.CreateSymbolicLink(link, external);
        try
        {
            await Assert.That((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0).IsTrue();
            var error = (await Assert.That(fixture.CreateLocator(null, candidate).ResolveRequiredReleaseCandidate)
                .ThrowsExactly<PipelineProvenanceBindingException>())!;
            await Assert.That(error.ToString()).Contains(area);
        }
        finally { Directory.Delete(link); }
    }

    [Test]
    public async Task CandidateHandoff_RequiresThePublicNameToIdentifyTheHeldObject()
    {
        using var scratch = new PipelineTestTemporaryDirectory();
        string selected = Path.Combine(scratch.Path, "selected");
        string other = Path.Combine(scratch.Path, "other");
        await File.WriteAllTextAsync(selected, "same bytes");
        await File.WriteAllTextAsync(other, "same bytes");
        const string observation = UnixCandidateReader.PublicIdentityCheck +
            "\nimport sys\nwith open(sys.argv[1], 'rb') as f:\n require_public_identity(f.fileno(), os.stat(sys.argv[2]), sys.argv[2])";
        CommittedWorkshopInventory.RunPython(scratch.Path, [observation, selected, selected], null);
        var error = (await Assert.That(() => CommittedWorkshopInventory.RunPython(scratch.Path,
            [observation, selected, other], null)).ThrowsExactly<IOException>())!;
        await Assert.That(error.Message).Contains("Public candidate path changed");
    }

    [Test]
    public async Task ReleaseCandidate_ValidatesProvenanceBeforeItsFinalDllMeasurement()
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidate = fixture.CreateValidReleaseCandidate();
        await fixture.ApplyReleaseCandidateMutation(ReleaseCandidateMutation.WrongStaticId);
        await fixture.ApplyReleaseCandidateMutation(ReleaseCandidateMutation.ChangedCandidateAssembly);
        var error = (await Assert.That(fixture.CreateLocator(null, candidate).ResolveRequiredReleaseCandidate)
            .ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(error.Message).Contains("provenance staticId");
    }

    [Test]
    public async Task ReleaseCandidate_RejectsANonregularPayload()
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidate = fixture.CreateValidReleaseCandidate();
        string path = Path.Combine(candidate, "workshop-content", "translations", "de.po");
        File.Delete(path);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else CommittedWorkshopInventory.RunPython(Directory.GetCurrentDirectory(),
            ["import os,sys; os.mkfifo(sys.argv[1])", path], null);
        var locator = fixture.CreateLocator(null, candidate);
        var error = (await Assert.That(locator.ResolveRequiredReleaseCandidate).ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(error.ToString()).Contains("de.po");
        if (!OperatingSystem.IsWindows()) await Assert.That(error.ToString()).Contains("regular file");
        Console.WriteLine(OperatingSystem.IsWindows() ? "Rejected a directory payload." : "Rejected a POSIX FIFO payload.");
    }

    [Test]
    public async Task CandidateContentDigest_MatchesTheSpecifiedTwoEntryVector()
    {
        string digest = PipelineProvenanceBoundAssemblyLocator.CalculateReleaseContentDigest(
        [
            new("workshop-content", "mod.yaml", 42, "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "runtime"),
            new("workshop-listing", "description.bbcode", 17, "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", "description")
        ]);
        await Assert.That(digest).IsEqualTo("c599e8d8dd6d307064e20c85381dfe17a1c1b340b688bb3a3cbab40741a2b8ca");
    }

    public enum CandidateInventoryVariation { Valid, MissingLocale, ExtraLocale, IncludedTemplate, WrongLocaleBytes, SwappedListingRoles, PortableCollision }

    [Test]
    [Arguments(CandidateInventoryVariation.MissingLocale)]
    [Arguments(CandidateInventoryVariation.ExtraLocale)]
    [Arguments(CandidateInventoryVariation.IncludedTemplate)]
    [Arguments(CandidateInventoryVariation.WrongLocaleBytes)]
    [Arguments(CandidateInventoryVariation.SwappedListingRoles)]
    [Arguments(CandidateInventoryVariation.PortableCollision)]
    public async Task ReleaseCandidate_RejectsSelfConsistentContentOutsideTheSourceContract(CandidateInventoryVariation variation)
    {
        using var fixture = new ProvenanceBindingFixture();
        string candidate = fixture.CreateValidReleaseCandidate(variation);
        var locator = fixture.CreateLocator(null, candidate);
        var failure = (await Assert.That(locator.ResolveRequiredReleaseCandidate)
            .ThrowsExactly<PipelineProvenanceBindingException>())!;
        await Assert.That(failure.Message).Contains(candidate);
    }

    private sealed class ProvenanceBindingFixture : IDisposable
    {
        private const string BuildRunId =
            "20260830T1200000000000Z-0123456789abcdef0123456789abcdef";
        private const string CandidateRunId =
            "20260830T120000.0000000Z-0123456789abcdef";
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        private readonly PipelineTestTemporaryDirectory temporaryDirectory =
            new();
        private string? buildResultPath;
        private string? buildSourceInputPath;
        private string? releaseContentManifestPath;
        private string? buildProvenancePath;
        private IReadOnlyList<FixtureReleaseContentEntry>? releaseEntries;

        internal ProvenanceBindingFixture()
        {
            RepositoryRoot = Path.Combine(
                temporaryDirectory.Path,
                "repository-under-test");
            ArtifactsRoot = Path.Combine(RepositoryRoot, "artifacts");
            Directory.CreateDirectory(RepositoryRoot);
            Directory.CreateDirectory(ArtifactsRoot);
        }

        internal string RepositoryRoot { get; }

        internal string ArtifactsRoot { get; }

        internal string BuildAssemblyPath { get; private set; } = string.Empty;

        internal string CandidateAssemblyPath { get; private set; } =
            string.Empty;

        internal PipelineProvenanceBoundAssemblyLocator CreateLocator(
            string? buildResultPath,
            string? candidateDirectory,
            string? pipelineBoundBuildResultPath = null,
            string? pipelineRequiresBuildResult = null)
        {
            var environment = new Dictionary<string, string?>(
                StringComparer.Ordinal)
            {
                [PipelineProvenanceBoundAssemblyLocator
                    .BuildResultPathVariable] = buildResultPath,
                [PipelineProvenanceBoundAssemblyLocator
                    .ReleaseCandidateDirectoryVariable] = candidateDirectory,
                [PipelineProvenanceBoundAssemblyLocator
                    .PipelineBoundBuildResultPathVariable] =
                        pipelineBoundBuildResultPath,
                [PipelineProvenanceBoundAssemblyLocator
                    .PipelineRequiresBuildResultVariable] =
                        pipelineRequiresBuildResult
            };
            return new PipelineProvenanceBoundAssemblyLocator(
                RepositoryRoot,
                ArtifactsRoot,
                ExpectedStaticId,
                ExpectedRepositoryCommit,
                variableName => environment.TryGetValue(
                    variableName,
                    out string? value)
                        ? value
                        : null,
                FixtureWorkshopInventory);
        }

        // The fixture's independent source-side inputs exist before any candidate mutation.
        private static IReadOnlyDictionary<string, ExpectedWorkshopFile> FixtureWorkshopInventory() =>
            new Dictionary<string, ExpectedWorkshopFile>(StringComparer.Ordinal)
            {
                ["workshop-content/mod.yaml"] = new("runtime", CommittedWorkshopInventory.BlobId("staticID: MaksymShostak.DeliveryTemperatureLimit\n"u8.ToArray())),
                ["workshop-content/mod_info.yaml"] = new("runtime", CommittedWorkshopInventory.BlobId("minimumSupportedBuild: 744825\n"u8.ToArray())),
                ["workshop-content/DeliveryTemperatureLimit.dll"] = new("runtime", null),
                ["workshop-content/translations/de.po"] = new("runtime", CommittedWorkshopInventory.BlobId("catalog bytes\n"u8.ToArray())),
                ["workshop-listing/description.bbcode"] = new("description", CommittedWorkshopInventory.BlobId("Description\r\n"u8.ToArray())),
                ["workshop-listing/change-notes.bbcode"] = new("change-notes", CommittedWorkshopInventory.BlobId("Changes\r\n"u8.ToArray())),
                ["workshop-listing/preview.png"] = new("preview", CommittedWorkshopInventory.BlobId([0x89, 0x50, 0x4E, 0x47]))
            };

        internal string CreateValidBuildResult() =>
            CreateValidBuildResultAt(Path.Combine(
                ArtifactsRoot,
                "builds",
                ExpectedStaticId,
                BuildRunId));

        /// <summary>
        /// Creates the transient build that release preparation writes beside
        /// its candidate before running the declared tests.
        /// </summary>
        internal string CreateValidReleaseWorkBuildResult(
            string versionSegment = FixtureReleaseVersion,
            string workDirectoryName =
                "." + CandidateRunId + ".work-0123456789abcdef0123456789abcdef") =>
            CreateValidBuildResultAt(Path.Combine(
                ArtifactsRoot,
                "release-candidates",
                ExpectedStaticId,
                versionSegment,
                workDirectoryName));

        private string CreateValidBuildResultAt(string runRoot)
        {
            string buildOutputDirectory = Path.Combine(runRoot, "output");
            Directory.CreateDirectory(buildOutputDirectory);
            BuildAssemblyPath = Path.Combine(
                buildOutputDirectory,
                "DeliveryTemperatureLimit.dll");
            File.WriteAllBytes(BuildAssemblyPath, [1, 3, 5, 7, 9]);

            buildSourceInputPath = Path.Combine(
                RepositoryRoot,
                "mods",
                "delivery-temperature-limit-supercooled",
                "Source",
                "FixtureSource.cs");
            Directory.CreateDirectory(
                Path.GetDirectoryName(buildSourceInputPath)!);
            File.WriteAllText(
                buildSourceInputPath,
                "internal sealed class FixtureSource { }\n");
            buildResultPath = Path.Combine(runRoot, "build-result.json");
            WriteJson(
                buildResultPath,
                new
                {
                    runRoot,
                    primaryOutputPath = BuildAssemblyPath,
                    inputs = new[] { Digest(buildSourceInputPath) },
                    outputs = new[] { Digest(BuildAssemblyPath) },
                    mergeInputs = Array.Empty<object>(),
                    gameReferences = Array.Empty<object>(),
                    sourceCommit = ExpectedRepositoryCommit,
                    releaseVersion = FixtureReleaseVersion,
                    dotnetSdkVersion = "8.0.123",
                    structuredBuildArguments = Array.Empty<string>(),
                    primaryAssemblyVersion = new
                    {
                        assemblyVersion = FixtureAssemblyFileVersion,
                        fileVersion = FixtureAssemblyFileVersion,
                        informationalVersion =
                            FixtureReleaseVersion +
                            "+0123456789ab.0123456789abcdef"
                    },
                    primaryAssemblyTargetFrameworkMoniker = "netstandard2.1",
                    primaryAssemblyTargetFrameworkName =
                        FixtureTargetFrameworkName,
                    sourceBytesUnchanged = true
                });
            return buildResultPath;
        }

        internal async Task ApplyBuildResultMutation(BuildResultMutation mutation)
        {
            Assert.NotNull(buildResultPath);
            Assert.NotNull(buildSourceInputPath);
            JsonObject document = ReadJsonObject(buildResultPath);
            switch (mutation)
            {
                case BuildResultMutation.WrongSourceCommit:
                    document["sourceCommit"] = new string('f', 40);
                    break;
                case BuildResultMutation.ChangedSourceInput:
                    File.AppendAllText(buildSourceInputPath, "// changed\n");
                    break;
                case BuildResultMutation.ChangedPrimaryOutput:
                    File.AppendAllText(BuildAssemblyPath, "changed");
                    break;
                case BuildResultMutation.PrimaryOutputOutsideBuildOutput:
                    document["primaryOutputPath"] = buildSourceInputPath;
                    break;
                case BuildResultMutation.MismatchedStaticIdRunRoot:
                    document["runRoot"] = Path.Combine(
                        ArtifactsRoot,
                        "builds",
                        "Another.Mod",
                        BuildRunId);
                    break;
                case BuildResultMutation.AdditionalBuildOutput:
                    string sidecarPath = Path.Combine(
                        Path.GetDirectoryName(BuildAssemblyPath)!,
                        "DeliveryTemperatureLimit.pdb");
                    File.WriteAllBytes(sidecarPath, [2, 4, 6, 8]);
                    document["outputs"]!.AsArray().Add(
                        JsonSerializer.SerializeToNode(
                            Digest(sidecarPath),
                            JsonOptions));
                    break;
                case BuildResultMutation.EmptyInputFingerprint:
                    document["inputs"] = new JsonArray();
                    break;
                case BuildResultMutation.MissingPrimaryAssemblyFileVersion:
                    document["primaryAssemblyVersion"]!
                        .AsObject()
                        .Remove("fileVersion");
                    break;
                case BuildResultMutation
                    .NonCanonicalPrimaryAssemblyFileVersion:
                    document["primaryAssemblyVersion"]!["fileVersion"] =
                        "2026.8.30";
                    break;
                case BuildResultMutation
                    .MissingPrimaryAssemblyTargetFrameworkName:
                    document.Remove("primaryAssemblyTargetFrameworkName");
                    break;
                case BuildResultMutation
                    .WrongPrimaryAssemblyTargetFrameworkMoniker:
                    document["primaryAssemblyTargetFrameworkMoniker"] = "net48";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mutation));
            }

            WriteJsonNode(buildResultPath, document);
        }

        internal string CreateValidReleaseCandidate(CandidateInventoryVariation variation = CandidateInventoryVariation.Valid)
        {
            string candidateDirectory = Path.Combine(
                ArtifactsRoot,
                "release-candidates",
                ExpectedStaticId,
                FixtureReleaseVersion,
                CandidateRunId);
            string workshopContentDirectory = Path.Combine(
                candidateDirectory,
                "workshop-content");
            string workshopListingDirectory = Path.Combine(
                candidateDirectory,
                "workshop-listing");
            string releaseEvidenceDirectory = Path.Combine(
                candidateDirectory,
                "release-evidence");
            Directory.CreateDirectory(workshopContentDirectory);
            Directory.CreateDirectory(workshopListingDirectory);
            Directory.CreateDirectory(releaseEvidenceDirectory);
            Directory.CreateDirectory(Path.Combine(workshopContentDirectory, "translations"));
            string catalogPath = Path.Combine(workshopContentDirectory, "translations", "de.po");
            File.WriteAllText(catalogPath, variation == CandidateInventoryVariation.WrongLocaleBytes ? "different\n" : "catalog bytes\n");

            CandidateAssemblyPath = Path.Combine(
                workshopContentDirectory,
                "DeliveryTemperatureLimit.dll");
            File.WriteAllBytes(CandidateAssemblyPath, [2, 4, 6, 8, 10]);
            File.WriteAllText(
                Path.Combine(workshopContentDirectory, "mod.yaml"),
                "staticID: MaksymShostak.DeliveryTemperatureLimit\n");
            File.WriteAllText(
                Path.Combine(workshopContentDirectory, "mod_info.yaml"),
                "minimumSupportedBuild: 744825\n");
            File.WriteAllText(
                Path.Combine(workshopListingDirectory, "description.bbcode"),
                "Description\r\n");
            File.WriteAllText(
                Path.Combine(workshopListingDirectory, "change-notes.bbcode"),
                "Changes\r\n");
            File.WriteAllBytes(
                Path.Combine(workshopListingDirectory, "preview.png"),
                [0x89, 0x50, 0x4E, 0x47]);

            releaseEntries =
            [
                ManifestEntry("workshop-content", "translations/de.po", catalogPath, "runtime"),
                ManifestEntry(
                    "workshop-content",
                    "DeliveryTemperatureLimit.dll",
                    CandidateAssemblyPath,
                    "runtime"),
                ManifestEntry(
                    "workshop-content",
                    "mod.yaml",
                    Path.Combine(workshopContentDirectory, "mod.yaml"),
                    "runtime"),
                ManifestEntry(
                    "workshop-content",
                    "mod_info.yaml",
                    Path.Combine(workshopContentDirectory, "mod_info.yaml"),
                    "runtime"),
                ManifestEntry(
                    "workshop-listing",
                    "description.bbcode",
                    Path.Combine(
                        workshopListingDirectory,
                        "description.bbcode"),
                    "description"),
                ManifestEntry(
                    "workshop-listing",
                    "change-notes.bbcode",
                    Path.Combine(
                        workshopListingDirectory,
                        "change-notes.bbcode"),
                    "change-notes"),
                ManifestEntry(
                    "workshop-listing",
                    "preview.png",
                    Path.Combine(workshopListingDirectory, "preview.png"),
                    "preview")
            ];
            if (variation == CandidateInventoryVariation.MissingLocale)
            {
                File.Delete(catalogPath);
                releaseEntries = releaseEntries.Where(e => e.RelativePath != "translations/de.po").ToArray();
            }
            else if (variation is CandidateInventoryVariation.ExtraLocale or CandidateInventoryVariation.IncludedTemplate)
            {
                string extra = variation == CandidateInventoryVariation.ExtraLocale ? "translations/extra.po" : "translations/template.pot";
                string path = Path.Combine(workshopContentDirectory, extra);
                File.WriteAllText(path, "extra fixture bytes");
                releaseEntries = [.. releaseEntries, ManifestEntry("workshop-content", extra, path, "runtime")];
            }
            else if (variation == CandidateInventoryVariation.SwappedListingRoles)
            {
                releaseEntries = releaseEntries.Select(e => e.Role switch
                {
                    "description" => e with { Role = "change-notes" },
                    "change-notes" => e with { Role = "description" },
                    _ => e
                }).ToArray();
            }
            else if (variation == CandidateInventoryVariation.PortableCollision)
            {
                var catalog = releaseEntries.Single(e => e.RelativePath == "translations/de.po");
                releaseEntries = [.. releaseEntries, catalog with { RelativePath = "translations/DE.po" }];
            }

            string releaseContentDigest =
                CalculateReleaseContentDigest(releaseEntries);
            releaseContentManifestPath = Path.Combine(
                releaseEvidenceDirectory,
                "release-content-manifest.json");
            WriteJson(
                releaseContentManifestPath,
                new
                {
                    schemaVersion = 1,
                    entries = releaseEntries,
                    contentDigest = releaseContentDigest
                });

            object primaryOutput = DigestWithPath(
                "${ARTIFACTS}/release-candidates/work/output/" +
                "DeliveryTemperatureLimit.dll",
                CandidateAssemblyPath);
            buildProvenancePath = Path.Combine(
                releaseEvidenceDirectory,
                "build-provenance.json");
            WriteJson(
                buildProvenancePath,
                new
                {
                    schemaVersion = 1,
                    profileSchemaVersion = 1,
                    staticId = ExpectedStaticId,
                    version = FixtureReleaseVersion,
                    repositoryCommit = ExpectedRepositoryCommit,
                    relevantPathsClean = true,
                    targetFramework = "netstandard2.1",
                    primaryAssemblyTargetFrameworkName =
                        FixtureTargetFrameworkName,
                    configuration = "Release",
                    artifactsDirectory = "${ARTIFACTS}",
                    buildOutputs = new[] { primaryOutput },
                    primaryOutput,
                    primaryAssemblyVersion = new
                    {
                        assemblyVersion = FixtureAssemblyFileVersion,
                        fileVersion = FixtureAssemblyFileVersion,
                        informationalVersion =
                            FixtureReleaseVersion +
                            "+0123456789ab.0123456789abcdef"
                    },
                    sourceBytesUnchanged = true,
                    releaseContentDigest
                });
            return candidateDirectory;
        }

        internal async Task ApplyReleaseCandidateMutation(
            ReleaseCandidateMutation mutation)
        {
            Assert.NotNull(releaseContentManifestPath);
            Assert.NotNull(buildProvenancePath);
            switch (mutation)
            {
                case ReleaseCandidateMutation.ManifestPathEscape:
                {
                    JsonObject manifest = ReadJsonObject(
                        releaseContentManifestPath);
                    JsonArray entries = manifest["entries"]!.AsArray();
                    entries[0]!["relativePath"] = "../escaped.dll";
                    WriteJsonNode(releaseContentManifestPath, manifest);
                    break;
                }
                case ReleaseCandidateMutation.WrongStaticId:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["staticId"] = "Another.Mod";
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation.ChangedCandidateAssembly:
                    File.AppendAllText(CandidateAssemblyPath, "changed");
                    break;
                case ReleaseCandidateMutation.ChangedPrimaryOutputDigest:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["primaryOutput"]!["sha256"] =
                        new string('0', 64);
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation.MismatchedReleaseContentDigest:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["releaseContentDigest"] = new string('0', 64);
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation.UndeclaredPackageFile:
                    File.WriteAllText(
                        Path.Combine(
                            Path.GetDirectoryName(CandidateAssemblyPath)!,
                            "undeclared-sidecar.dll"),
                        "undeclared");
                    break;
                case ReleaseCandidateMutation.PrimaryOutputPathMismatch:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["primaryOutput"]!["path"] =
                        "${ARTIFACTS}/another-output/DeliveryTemperatureLimit.dll";
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation.CandidateVersionMismatch:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["version"] = "2099.1.1";
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation
                    .MissingPrimaryAssemblyFileVersion:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["primaryAssemblyVersion"]!
                        .AsObject()
                        .Remove("fileVersion");
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation
                    .NonCanonicalPrimaryAssemblyFileVersion:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["primaryAssemblyVersion"]!["fileVersion"] =
                        "2026.8.30";
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation
                    .MissingPrimaryAssemblyTargetFrameworkName:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance.Remove("primaryAssemblyTargetFrameworkName");
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                case ReleaseCandidateMutation.WrongTargetFrameworkMoniker:
                {
                    JsonObject provenance = ReadJsonObject(buildProvenancePath);
                    provenance["targetFramework"] = "net48";
                    WriteJsonNode(buildProvenancePath, provenance);
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(mutation));
            }
        }

        public void Dispose() => temporaryDirectory.Dispose();

        private static FixtureReleaseContentEntry ManifestEntry(
            string contentArea,
            string relativePath,
            string sourcePath,
            string role)
        {
            FileInfo source = new(sourcePath);
            return new(
                contentArea,
                relativePath,
                source.Length,
                Sha256(sourcePath),
                role);
        }

        private static object Digest(string path) =>
            DigestWithPath(path, path);

        private static object DigestWithPath(
            string recordedPath,
            string sourcePath)
        {
            FileInfo source = new(sourcePath);
            return new
            {
                path = recordedPath,
                byteLength = source.Length,
                sha256 = Sha256(sourcePath)
            };
        }

        private static string Sha256(string path) =>
            Convert.ToHexString(
                    SHA256.HashData(File.ReadAllBytes(path)))
                .ToLowerInvariant();

        private static string CalculateReleaseContentDigest(
            IReadOnlyList<FixtureReleaseContentEntry> entries)
        {
            var canonicalText = new StringBuilder(
                "oni-release-content-manifest-v1\n");
            foreach (FixtureReleaseContentEntry entry in entries
                         .OrderBy(entry =>
                             entry.RelativePath,
                             StringComparer.Ordinal)
                         .ThenBy(entry =>
                             entry.ContentArea,
                             StringComparer.Ordinal))
            {
                canonicalText.Append(entry.ContentArea);
                canonicalText.Append('\0');
                canonicalText.Append(entry.RelativePath);
                canonicalText.Append('\0');
                canonicalText.Append(
                    entry.ByteLength.ToString(CultureInfo.InvariantCulture));
                canonicalText.Append('\0');
                canonicalText.Append(entry.Sha256);
                canonicalText.Append('\0');
                canonicalText.Append(entry.Role);
                canonicalText.Append('\n');
            }

            return Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(canonicalText.ToString())))
                .ToLowerInvariant();
        }

        private static JsonObject ReadJsonObject(string path) =>
            JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        private static void WriteJson(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(value, JsonOptions));
        }

        private static void WriteJsonNode(string path, JsonNode value) =>
            File.WriteAllText(path, value.ToJsonString(JsonOptions));
    }

    private sealed record FixtureReleaseContentEntry(
        string ContentArea,
        string RelativePath,
        long ByteLength,
        string Sha256,
        string Role);
}
