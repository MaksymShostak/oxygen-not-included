using LibGit2Sharp;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class CommittedRetailReleaseTests
{
    [Test]
    public async Task ValidateForRelease_AcceptsTheCommittedSupercooledSaveSet()
    {
        using var fixture = new PipelineCommandFixture(includeTests: false);
        using var product = new TemporaryDirectory();
        using var repository = new Repository(Repository.Discover(AppContext.BaseDirectory) ?? Repository.Discover(Directory.GetCurrentDirectory())
            ?? throw new DirectoryNotFoundException("The pipeline tests must run in a repository checkout."));
        // Read one commit, including the independent product pin, without importing local edits or untracked saves.
        var tree = repository.Head.Tip.Tree;
        const string mod = "mods/delivery-temperature-limit-supercooled/";
        const string profile = mod + "oni-mod-pipeline.toml";
        CopyBlob(tree, profile, product.Path);
        var loaded = fixture.Services.ProfileLoader.Load(product.GetPath(profile));
        await Assert.That(loaded.IsSuccess).IsTrue();
        string pin = loaded.Value!.RetailFixtureManifestSha256
            ?? throw new InvalidDataException("Supercooled must pin its reviewed retail fixture manifest.");
        CopyBlob(tree, mod + loaded.Value.ModYamlPath, product.Path);
        CopyBlob(tree, mod + loaded.Value.ModInfoYamlPath, product.Path);
        var metadata = fixture.Services.MetadataReader.Read(loaded.Value);
        await Assert.That(metadata.IsSuccess).IsTrue();

        CopyBlob(tree, "tools/ci/oni-references.json", fixture.WorktreeRoot);
        const string saves = "tests/fixtures/retail-player/";
        CopyBlob(tree, saves + "manifest.json", fixture.WorktreeRoot);
        var manifest = await RetailFixtureManifest.ReadAsync(Path.Combine(fixture.WorktreeRoot, saves + "manifest.json"), pin, CancellationToken.None);
        foreach (string file in manifest.ReadFileNames().Values)
            CopyBlob(tree, saves + file, fixture.WorktreeRoot);
        RetailReleasePreflightCommandTests.WriteRetailProfile(fixture, metadata.Value!.MinimumSupportedBuild, pin);
        TestGitRepository.CommitAll(fixture.WorktreeRoot);

        var result = await DiagnoseCommandTests.InvokeAsync(
            RetailReleasePreflightCommandTests.CreateCommand(fixture), fixture.CreateArguments("validate", "--for-release"));

        await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.Success).Because(result.StandardError);
        await Assert.That(fixture.ProcessRunner.BuildOrTestRequests.Count).IsEqualTo(0);
    }

    private static void CopyBlob(Tree tree, string relativePath, string destinationRoot)
    {
        string destination = Path.GetFullPath(relativePath.Replace('\\', '/'), destinationRoot);
        string path = Path.GetRelativePath(destinationRoot, destination).Replace('\\', '/');
        if (Path.IsPathRooted(path) || path is "." or ".." || path.StartsWith("../", StringComparison.Ordinal) ||
            tree[path] is not { Mode: Mode.NonExecutableFile or Mode.ExecutableFile, Target: Blob blob })
            throw new FileNotFoundException("Missing committed retail input.", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var source = blob.GetContentStream();
        using var output = File.Create(destination);
        source.CopyTo(output);
    }
}
