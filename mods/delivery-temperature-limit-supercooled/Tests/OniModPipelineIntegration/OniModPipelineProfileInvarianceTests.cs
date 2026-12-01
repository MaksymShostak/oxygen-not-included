using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

internal sealed record OniModPipelinePackageFileContract(
    string Source,
    string Destination);

internal sealed record OniModPipelineTestProjectContract(
    string Id,
    string Path,
    bool Required);

internal sealed record OniModPipelineAcceptanceCheckContract(string Id, bool Required, string EvidenceSource);

internal sealed record OniModPipelineProfileContract(
    string BuildEntryPoint,
    string BuildConfiguration,
    string ManagedDirectoryProperty,
    string PrimaryOutput,
    IReadOnlyList<string> MergeInputs,
    IReadOnlyList<OniModPipelinePackageFileContract> PackageFiles,
    string? PublishedFileId,
    string LocalInstallDirectory,
    IReadOnlyList<OniModPipelineTestProjectContract> TestProjects,
    IReadOnlyList<OniModPipelineAcceptanceCheckContract> AcceptanceChecks);

internal static partial class OniModPipelineProfileContractReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    internal static OniModPipelineProfileContract Read(string profilePath) =>
        Read(File.ReadAllBytes(profilePath));

    internal static OniModPipelineProfileContract Read(byte[] profileBytes)
    {
        ArgumentNullException.ThrowIfNull(profileBytes);
        string profileText;
        try
        {
            profileText = StrictUtf8.GetString(profileBytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException(
                "The ONI mod pipeline profile must contain strict UTF-8 text.",
                exception);
        }

        var lines = profileText.Split('\n');
        var section = string.Empty;
        var buildValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var packageFiles = new List<OniModPipelinePackageFileContract>();
        string? publishedFileId = null;
        var localInstallValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var testProjects = new List<OniModPipelineTestProjectContract>();
        var acceptanceChecks = new List<OniModPipelineAcceptanceCheckContract>();
        string? pendingPackageSource = null;
        string? pendingTestProjectId = null;
        string? pendingTestProjectPath = null;
        var pendingTestProjectRequired = false;
        string? pendingAcceptanceCheckId = null;
        var pendingAcceptanceCheckRequired = false;
        var pendingAcceptanceEvidenceSource = "human";

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('['))
            {
                if (section == "package-files" && pendingPackageSource is not null)
                {
                    throw new InvalidDataException(
                        "A package-files table ended without a destination.");
                }

                if (section == "test-projects")
                {
                    AddPendingTestProject(
                        testProjects,
                        pendingTestProjectId,
                        pendingTestProjectPath,
                        pendingTestProjectRequired);
                }

                if (section == "acceptance-checks")
                {
                    AddPendingAcceptanceCheck(
                        acceptanceChecks,
                        pendingAcceptanceCheckId,
                        pendingAcceptanceCheckRequired,
                        pendingAcceptanceEvidenceSource);
                }

                section = line.Trim('[', ']');
                pendingPackageSource = null;
                pendingTestProjectId = null;
                pendingTestProjectPath = null;
                pendingTestProjectRequired = false;
                pendingAcceptanceCheckId = null;
                pendingAcceptanceCheckRequired = false;
                pendingAcceptanceEvidenceSource = "human";
                continue;
            }

            var assignment = AssignmentPattern().Match(line);
            if (!assignment.Success)
            {
                continue;
            }

            var key = assignment.Groups["key"].Value;
            var rawValue = assignment.Groups["value"].Value.Trim();
            switch (section)
            {
                case "build":
                    buildValues.Add(key, rawValue);
                    break;
                case "package-files" when key == "source":
                    pendingPackageSource = ReadQuotedValue(rawValue);
                    break;
                case "package-files" when key == "destination":
                    if (pendingPackageSource is null)
                    {
                        throw new InvalidDataException(
                            "A package destination appeared before its source.");
                    }

                    packageFiles.Add(new(
                        pendingPackageSource,
                        ReadQuotedValue(rawValue)));
                    pendingPackageSource = null;
                    break;
                case "workshop-listing" when key == "published-file-id":
                    publishedFileId = ReadQuotedValue(rawValue);
                    break;
                case "local-install":
                    localInstallValues.Add(key, ReadQuotedValue(rawValue));
                    break;
                case "test-projects" when key == "id":
                    pendingTestProjectId = ReadQuotedValue(rawValue);
                    break;
                case "test-projects" when key == "path":
                    pendingTestProjectPath = ReadQuotedValue(rawValue);
                    break;
                case "test-projects" when key == "required":
                    pendingTestProjectRequired = bool.Parse(rawValue);
                    break;
                case "acceptance-checks" when key == "id":
                    pendingAcceptanceCheckId = ReadQuotedValue(rawValue);
                    break;
                case "acceptance-checks" when key == "required":
                    pendingAcceptanceCheckRequired = bool.Parse(rawValue);
                    break;
                case "acceptance-checks" when key == "evidence-source":
                    pendingAcceptanceEvidenceSource = ReadQuotedValue(rawValue);
                    break;
            }
        }

        if (section == "test-projects")
        {
            AddPendingTestProject(
                testProjects,
                pendingTestProjectId,
                pendingTestProjectPath,
                pendingTestProjectRequired);
        }

        if (section == "acceptance-checks")
        {
            AddPendingAcceptanceCheck(
                acceptanceChecks,
                pendingAcceptanceCheckId,
                pendingAcceptanceCheckRequired,
                pendingAcceptanceEvidenceSource);
        }

        return new(
            ReadQuotedBuildValue(buildValues, "entry-point"),
            ReadQuotedBuildValue(buildValues, "configuration"),
            ReadQuotedBuildValue(buildValues, "game-managed-directory-property"),
            ReadQuotedBuildValue(buildValues, "primary-output"),
            ReadQuotedArray(buildValues["merge-inputs"]),
            packageFiles,
            publishedFileId,
            localInstallValues["directory-name"],
            testProjects,
            acceptanceChecks);
    }

    private static void AddPendingTestProject(
        ICollection<OniModPipelineTestProjectContract> testProjects,
        string? id,
        string? path,
        bool required)
    {
        if (id is null || path is null)
        {
            throw new InvalidDataException(
                "Every test-projects table must declare both id and path.");
        }

        testProjects.Add(new(id, path, required));
    }

    private static void AddPendingAcceptanceCheck(
        ICollection<OniModPipelineAcceptanceCheckContract> checks,
        string? id,
        bool required,
        string source)
    {
        if (id is null)
        {
            throw new InvalidDataException(
                "Every acceptance-checks table must declare an id.");
        }

        checks.Add(new(id, required, source));
    }

    private static string ReadQuotedBuildValue(
        IReadOnlyDictionary<string, string> values,
        string key) =>
        ReadQuotedValue(values[key]);

    private static string ReadQuotedValue(string rawValue)
    {
        var match = QuotedValuePattern().Match(rawValue);
        if (!match.Success)
        {
            throw new InvalidDataException(
                $"Expected one TOML basic string, observed: {rawValue}");
        }

        return match.Groups["value"].Value;
    }

    private static IReadOnlyList<string> ReadQuotedArray(string rawValue)
    {
        var match = QuotedArrayPattern().Match(rawValue);
        if (!match.Success)
        {
            throw new InvalidDataException(
                $"Expected one single-line TOML string array, observed: {rawValue}");
        }

        var body = match.Groups["body"].Value;
        return QuotedArrayItemPattern()
            .Matches(body)
            .Select(item => item.Groups["value"].Value)
            .ToArray();
    }

    [GeneratedRegex(
        @"^(?<key>[A-Za-z0-9-]+)\s*=\s*(?<value>.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentPattern();

    [GeneratedRegex(
        "^\\\"(?<value>[^\\\"]*)\\\"$",
        RegexOptions.CultureInvariant)]
    private static partial Regex QuotedValuePattern();

    [GeneratedRegex(
        @"^\[(?<body>.*)\]$",
        RegexOptions.CultureInvariant)]
    private static partial Regex QuotedArrayPattern();

    [GeneratedRegex(
        "\\\"(?<value>[^\\\"]*)\\\"",
        RegexOptions.CultureInvariant)]
    private static partial Regex QuotedArrayItemPattern();
}
public sealed class OniModPipelineProfileInvarianceTests
{
    [Test]
    public async Task Profile_WhenInspected_ContainsStrictUtf8WithoutBom()
    {
        var bytes = File.ReadAllBytes((await ProfilePath()));
        await Assert.That(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF).IsFalse().Because("oni-mod-pipeline.toml must not contain a UTF-8 Byte Order Mark (BOM).");
        await Assert.That(bytes.Length > 0).IsTrue().Because("oni-mod-pipeline.toml must not be empty.");
    }

    [Test]
    public async Task Profile_WhenParsed_RetainsAuthoritativeDevelopmentPipelineContract()
    {
        byte[] semanticInputCopy = File.ReadAllBytes((await ProfilePath())).ToArray();
        var profile = OniModPipelineProfileContractReader.Read(
            semanticInputCopy);

        await Assert.That(profile.BuildEntryPoint).IsEqualTo("Source/DeliveryTemperatureLimit.csproj");
        await Assert.That(profile.BuildConfiguration).IsEqualTo("Release");
        await Assert.That(profile.ManagedDirectoryProperty).IsEqualTo("OniManagedAssemblyDirectory");
        await Assert.That(profile.PrimaryOutput).IsEqualTo("{build-output}/DeliveryTemperatureLimit.dll");
        await Assert.That(profile.MergeInputs.ToArray()).IsEquivalentTo(new[] { "PLib" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(profile.PackageFiles.ToArray()).IsEquivalentTo(new[]
            {
                new OniModPipelinePackageFileContract("mod.yaml", "mod.yaml"),
                new OniModPipelinePackageFileContract(
                    "mod_info.yaml",
                    "mod_info.yaml"),
                new OniModPipelinePackageFileContract(
                    "{build-output}/DeliveryTemperatureLimit.dll",
                    "DeliveryTemperatureLimit.dll"),
                new OniModPipelinePackageFileContract(
                    "translations",
                    "translations")
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(profile.LocalInstallDirectory).IsEqualTo("DeliveryTemperatureLimit");
        await Assert.That(profile.PublishedFileId).IsEqualTo("3759075866");
        await Assert.That(profile.TestProjects.ToArray()).IsEquivalentTo(new[]
            {
                new OniModPipelineTestProjectContract(
                    "delivery-temperature-limit-regressions",
                    "Tests/DeliveryTemperatureLimit.Tests.csproj",
                    Required: true)
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(profile.AcceptanceChecks.ToArray()).IsEquivalentTo(new[]
            {
                "storage-bin-temperature-filter",
                "storage-tile-rocket-temperature-filter",
                "construction-temperature-filter",
                "temperature-side-screen-editing",
                "temperature-side-screen-keyboard",
                "save-load-temperature-limits",
                "delivery-temperature-log-review"
            }.Select(id => new OniModPipelineAcceptanceCheckContract(id, true, "retail-player")).ToArray(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static async Task<string> ProfilePath() =>
        Path.Combine(
            (await RequiredEnvironmentVariable("ONI_MOD_PIPELINE_REPOSITORY_ROOT")),
            "mods",
            "delivery-temperature-limit-supercooled",
            "oni-mod-pipeline.toml");

    private static async Task<string> RequiredEnvironmentVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        await Assert.That(string.IsNullOrWhiteSpace(value)).IsFalse().Because($"Required environment variable {name} was not provided by oni-mod-pipeline.");
        return value!;
    }
}
