using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.ModBuild;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.WorkshopContent;
using System.Security.Cryptography;

namespace MaksymShostak.OniModPipeline.Tests.WorkshopContent;
public sealed class WorkshopContentAssemblerTests
{
    [Test]
    public async Task AssembleAsync_WhenDeliveryProfileIsValid_ProducesExactRuntimeInventory()
    {
        using var fixture = new WorkshopContentFixture();

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(RenderDiagnostics(result.Diagnostics));
        await Assert.That(Directory.EnumerateFiles(fixture.StagingRoot)
                .Select(Path.GetFileName)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray()).IsEquivalentTo((new[] { "DeliveryTemperatureLimit.dll", "mod.yaml", "mod_info.yaml" }).Cast<string?>(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(result.Value?
                .Select(file => Path.GetRelativePath(fixture.StagingRoot, file.Path)
                    .Replace('\\', '/'))
                .ToArray()).IsEquivalentTo(new[] { "DeliveryTemperatureLimit.dll", "mod.yaml", "mod_info.yaml" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(File.Exists(Path.Combine(fixture.StagingRoot, "Preview.png"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fixture.StagingRoot, "Source"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fixture.StagingRoot, "Tests"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fixture.StagingRoot, "release-evidence"))).IsFalse();
    }

    [Test]
    public async Task AssembleAsync_WhenContainedDirectoryIsDeclared_CopiesOnlyRegularDescendants()
    {
        using var fixture = new WorkshopContentFixture();
        var assets = Path.Combine(fixture.ModRoot, "assets");
        Directory.CreateDirectory(Path.Combine(assets, "nested"));
        File.WriteAllText(Path.Combine(assets, "config.json"), "{}");
        File.WriteAllBytes(Path.Combine(assets, "nested", "data.bin"), [1, 2, 3]);
        fixture.Profile = fixture.Profile with
        {
            PackageFiles =
            [
                .. fixture.Profile.PackageFiles,
                new PackageFileMapping("assets", "assets")
            ]
        };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(RenderDiagnostics(result.Diagnostics));
        await Assert.That(result.Value?
                .Select(file => Path.GetRelativePath(fixture.StagingRoot, file.Path)
                    .Replace('\\', '/'))
                .ToArray()).IsEquivalentTo(new[]
            {
                "DeliveryTemperatureLimit.dll",
                "assets/config.json",
                "assets/nested/data.bin",
                "mod.yaml",
                "mod_info.yaml"
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task AssembleAsync_WhenDeclaredDirectoryContainsForbiddenOrIgnoredExtensions_StripsThemAutomatically()
    {
        using var fixture = new WorkshopContentFixture();
        var translations = Path.Combine(fixture.ModRoot, "translations");
        Directory.CreateDirectory(translations);
        File.WriteAllText(Path.Combine(translations, "de.po"), "msgid \"\"\nmsgstr \"\"\n");
        File.WriteAllText(Path.Combine(translations, "delivery_temperature_limit.pot"), "msgid \"\"\nmsgstr \"\"\n");
        File.WriteAllText(Path.Combine(translations, "TRANSLATOR_GUIDE.md"), "# Guide\n");
        fixture.Profile = fixture.Profile with
        {
            PackageFiles =
            [
                .. fixture.Profile.PackageFiles,
                new PackageFileMapping("translations", "translations")
            ]
        };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(RenderDiagnostics(result.Diagnostics));
        await Assert.That(result.Value?
                .Select(file => Path.GetRelativePath(fixture.StagingRoot, file.Path)
                    .Replace('\\', '/'))
                .ToArray()).IsEquivalentTo(new[]
            {
                "DeliveryTemperatureLimit.dll",
                "mod.yaml",
                "mod_info.yaml",
                "translations/de.po"
            }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(File.Exists(Path.Combine(fixture.StagingRoot, "translations", "delivery_temperature_limit.pot"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(fixture.StagingRoot, "translations", "TRANSLATOR_GUIDE.md"))).IsFalse();
    }

    [Test]
    public async Task AssembleAsync_WhenBuildOutputIsNotInHashedOutputs_RejectsBeforeCopy()
    {
        using var fixture = new WorkshopContentFixture();
        fixture.BuildResult = fixture.BuildResult with { Outputs = [] };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
    }

    [Test]
    public async Task AssembleAsync_WhenPrimaryAssemblyIsEmpty_RejectsAndCleansStaging()
    {
        using var fixture = new WorkshopContentFixture(primaryBytes: []);

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics.Single().Id).IsEqualTo("ONIP5002");
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
    }

    [Test]
    public async Task AssembleAsync_WhenDestinationsCollidePortably_RejectsBeforeCopy()
    {
        using var fixture = new WorkshopContentFixture();
        File.WriteAllText(Path.Combine(fixture.ModRoot, "duplicate.yaml"), "duplicate");
        fixture.Profile = fixture.Profile with
        {
            PackageFiles =
            [
                .. fixture.Profile.PackageFiles,
                new PackageFileMapping("duplicate.yaml", "MOD.YAML")
            ]
        };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
    }

    [Test]
    public async Task AssembleAsync_WhenDestinationEscapesStaging_RejectsBeforeCopy()
    {
        using var fixture = new WorkshopContentFixture();
        fixture.Profile = fixture.Profile with
        {
            PackageFiles =
            [
                .. fixture.Profile.PackageFiles,
                new PackageFileMapping("mod.yaml", "../escape.yaml")
            ]
        };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(
            Path.GetDirectoryName(fixture.StagingRoot)!,
            "escape.yaml"))).IsFalse();
    }

    [Test]
    public async Task AssembleAsync_WhenBuildResultRepeatsOutputPath_RejectsAmbiguousEvidence()
    {
        using var fixture = new WorkshopContentFixture();
        fixture.BuildResult = fixture.BuildResult with
        {
            Outputs = [.. fixture.BuildResult.Outputs, .. fixture.BuildResult.Outputs]
        };

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
    }

    [Test]
    public async Task AssembleAsync_WhenSourceIsReportedAsLink_RejectsBeforeCopy()
    {
        using var fixture = new WorkshopContentFixture();
        var linkedSource = Path.Combine(fixture.ModRoot, "mod.yaml");
        var assembler = new WorkshopContentAssembler(
            new WorkshopContentValidator(),
            new ContentHasher(),
            path => string.Equals(
                Path.GetFullPath(path),
                Path.GetFullPath(linkedSource),
                StringComparison.OrdinalIgnoreCase)
                ? File.GetAttributes(path) | FileAttributes.ReparsePoint
                : File.GetAttributes(path),
            _ => null);

        var result = await assembler.AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(Directory.EnumerateFileSystemEntries(fixture.StagingRoot).Count()).IsEqualTo(0);
    }

    [Test]
    public async Task AssembleAsync_WhenStagingContainsStaleFile_RejectsWithoutChangingIt()
    {
        using var fixture = new WorkshopContentFixture();
        var stalePath = Path.Combine(fixture.StagingRoot, "stale.txt");
        File.WriteAllText(stalePath, "keep");

        var result = await new WorkshopContentAssembler().AssembleAsync(
            fixture.Profile,
            fixture.BuildResult,
            fixture.StagingRoot,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(File.ReadAllText(stalePath)).IsEqualTo("keep");
        await Assert.That(Directory.EnumerateFiles(fixture.StagingRoot).ToArray()).IsEquivalentTo(new[] { stalePath }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static string RenderDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.Evidence));

    private static FileDigest CreateDigest(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return new FileDigest(
            Path.GetFullPath(path),
            bytes.LongLength,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private sealed class WorkshopContentFixture : IDisposable
    {
        private readonly TemporaryDirectory temporaryDirectory = new();

        internal WorkshopContentFixture(byte[]? primaryBytes = null)
        {
            ModRoot = temporaryDirectory.GetPath("mod");
            Directory.CreateDirectory(ModRoot);
            File.WriteAllText(Path.Combine(ModRoot, "mod.yaml"), "title: Example\n");
            File.WriteAllText(Path.Combine(ModRoot, "mod_info.yaml"), "version: 1.0.0\n");
            File.WriteAllBytes(Path.Combine(ModRoot, "Preview.png"), [1, 2, 3]);
            File.WriteAllText(Path.Combine(ModRoot, "STEAM_DESCRIPTION.bbcode"), "Description\n");
            File.WriteAllText(Path.Combine(ModRoot, "STEAM_CHANGE_NOTES.bbcode"), "Changes\n");
            Directory.CreateDirectory(Path.Combine(ModRoot, "Source"));
            File.WriteAllText(Path.Combine(ModRoot, "Source", "Mod.cs"), "class Mod { }");
            Directory.CreateDirectory(Path.Combine(ModRoot, "Tests"));
            File.WriteAllText(Path.Combine(ModRoot, "Tests", "ModTests.cs"), "class Tests { }");

            RunRoot = temporaryDirectory.GetPath("build-run");
            PrimaryOutputPath = Path.Combine(
                RunRoot,
                "output",
                "DeliveryTemperatureLimit.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(PrimaryOutputPath)!);
            File.WriteAllBytes(PrimaryOutputPath, primaryBytes ?? [4, 5, 6]);
            var outputDigest = Digest(PrimaryOutputPath);
            BuildResult = new BuildResult(
                RunRoot,
                PrimaryOutputPath,
                [],
                [outputDigest],
                [],
                [],
                "0123456789abcdef0123456789abcdef01234567",
                "1.0.0",
                DotnetSdkPolicy.MinimumVersion.ToString(),
                [],
                null,
                true,
                null,
                null);
            Profile = new ModProfile(
                1,
                Path.Combine(ModRoot, "oni-mod-pipeline.toml"),
                ModRoot,
                "mod.yaml",
                "mod_info.yaml",
                new BuildProfile(
                    "Source/DeliveryTemperatureLimit.csproj",
                    "Release",
                    "OniManagedAssemblyDirectory",
                    "{build-output}/DeliveryTemperatureLimit.dll",
                    ["PLib"]),
                [
                    new PackageFileMapping("mod.yaml", "mod.yaml"),
                    new PackageFileMapping("mod_info.yaml", "mod_info.yaml"),
                    new PackageFileMapping(
                        "{build-output}/DeliveryTemperatureLimit.dll",
                        "DeliveryTemperatureLimit.dll")
                ],
                new WorkshopListingProfile(
                    "STEAM_DESCRIPTION.bbcode",
                    "STEAM_CHANGE_NOTES.bbcode",
                    "Preview.png",
                    ["tweaks"],
                    ["base-game"],
                    8000,
                    8000),
                new LocalInstallProfile("ExampleMod"),
                [],
                []);
            StagingRoot = temporaryDirectory.GetPath("candidate", "workshop-content");
            Directory.CreateDirectory(StagingRoot);
        }

        internal string ModRoot { get; }

        internal string RunRoot { get; }

        internal string PrimaryOutputPath { get; }

        internal string StagingRoot { get; }

        internal ModProfile Profile { get; set; }

        internal BuildResult BuildResult { get; set; }

        public void Dispose() => temporaryDirectory.Dispose();

        private static FileDigest Digest(string path)
        {
            var bytes = File.ReadAllBytes(path);
            return new FileDigest(
                Path.GetFullPath(path),
                bytes.LongLength,
                Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
    }
}
