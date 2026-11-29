using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.ModBuild;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Serialization;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;
using MaksymShostak.OniModPipeline.WorkshopContent;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.Tests.ModInstallation;
public sealed class ModInstallerTests
{
    [Test]
    public async Task InstallCandidateAsync_WhenDestinationExistsWithoutMarker_ReturnsOnip4001AndPreservesBytes()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        Directory.CreateDirectory(fixture.Destination);
        var preservedPath = Path.Combine(fixture.Destination, "preserve.txt");
        await File.WriteAllTextAsync(preservedPath, "user-owned bytes");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.UnownedInstallDestination);
        await Assert.That(await File.ReadAllTextAsync(preservedPath)).IsEqualTo("user-owned bytes");
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    [Arguments("Another.Mod", "ExampleMod")]
    [Arguments("Example.Mod", "DifferentDirectory")]
    public async Task InstallCandidateAsync_WhenMarkerIdentityDiffers_PreservesBytes(string modId, string directoryName)
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        Directory.CreateDirectory(fixture.Destination);
        await fixture.WriteOwnerAsync(
            fixture.Destination,
            new OwnershipMarker(1, modId, directoryName, "old-digest"));
        var preservedPath = Path.Combine(fixture.Destination, "old.dll");
        await File.WriteAllTextAsync(preservedPath, "old bytes");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.UnownedInstallDestination);
        await Assert.That(await File.ReadAllTextAsync(preservedPath)).IsEqualTo("old bytes");
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    public async Task InstallCandidateAsync_WhenDestinationLinksToAnOwnedNeighbor_PreservesBoth()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        string parent = fixture.Environment.DevelopmentModsDirectory;
        string neighbor = Directory.CreateDirectory(Path.Combine(parent, "neighbor")).FullName;
        var marker = new OwnershipMarker(1, "Example.Mod", "ExampleMod", "neighbor-digest");
        await fixture.WriteOwnerAsync(neighbor, marker);
        string sentinel = Path.Combine(neighbor, "user-file.txt");
        await File.WriteAllTextAsync(sentinel, "neighbor bytes");
        string link = await TestDirectoryLink.CreateAsync(parent, "ExampleMod", "neighbor");
        try
        {
            await Assert.That((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0).IsTrue();
            var result = await fixture.Installer.InstallCandidateAsync(fixture.CandidateDirectory,
                InstallTarget.Dev, fixture.Environment, CancellationToken.None);
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(sentinel)).IsEqualTo("neighbor bytes");
            await Assert.That(await fixture.ReadJsonAsync<OwnershipMarker>(
                Path.Combine(neighbor, ModInstaller.OwnershipMarkerFileName))).IsEqualTo(marker);
            await Assert.That((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0).IsTrue();
            await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
            await fixture.AssertNoTransientSiblings();
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Test]
    public async Task InstallCandidateAsync_RejectsALinkedEvidenceDirectoryBeforeReadingAnyMetadata()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        string evidence = Path.GetDirectoryName(fixture.InstallationReceiptPath)!;
        Directory.Move(evidence, evidence + "-fixture-original");
        string outside = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(fixture.CandidateDirectory)!, "empty-evidence")).FullName;
        string link = await TestDirectoryLink.CreateAsync(fixture.CandidateDirectory, "release-evidence", "../empty-evidence");
        try
        {
            var result = await fixture.Installer.InstallCandidateAsync(fixture.CandidateDirectory,
                InstallTarget.Dev, fixture.Environment, CancellationToken.None);
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Diagnostics.Single().Evidence).Contains("release evidence");
            await Assert.That(result.Diagnostics.Single().Evidence).Contains("non-linked directory");
            await Assert.That(Directory.GetFileSystemEntries(outside)).IsEmpty();
            await Assert.That(Directory.Exists(fixture.Destination)).IsFalse();
        }
        finally { Directory.Delete(link); }
    }

    [Test]
    public async Task InstallCandidateAsync_WhenOwnedDestinationExists_ReplacesItThroughVerifiedSiblingStaging()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        Directory.CreateDirectory(fixture.Destination);
        await fixture.WriteOwnerAsync(
            fixture.Destination,
            new OwnershipMarker(1, "Example.Mod", "ExampleMod", "old-digest"));
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Destination, "old.dll"),
            "old bytes");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(InstallerFixture.Render(result.Diagnostics));
        await Assert.That(File.Exists(Path.Combine(fixture.Destination, "old.dll"))).IsFalse();
        await Assert.That(Directory.EnumerateFiles(fixture.Destination)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray()).IsEquivalentTo((new[]
            {
                ".oni-mod-pipeline-owner.json",
                "Example.dll",
                "mod.yaml",
                "mod_info.yaml"
            }).Cast<string?>(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InstallCandidateAsync_WhenReplacementFails_RestoresOwnedPreviousInstallation(bool afterSwap)
    {
        await using var fixture = await InstallerFixture.CreateAsync(
            operationFailure: afterSwap ? InstallationOperationFailure.TamperAfterSwap : InstallationOperationFailure.Swap);
        Directory.CreateDirectory(fixture.Destination);
        await fixture.WriteOwnerAsync(
            fixture.Destination,
            new OwnershipMarker(1, "Example.Mod", "ExampleMod", "old-digest"));
        var oldPath = Path.Combine(fixture.Destination, "old.dll");
        var markerPath = Path.Combine(fixture.Destination, ModInstaller.OwnershipMarkerFileName);
        var originalMarker = await File.ReadAllBytesAsync(markerPath);
        await File.WriteAllTextAsync(oldPath, "old bytes");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory, InstallTarget.Dev, fixture.Environment, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.ExitCode).IsEqualTo(PipelineExitCode.InstallationFailed);
        await Assert.That(await File.ReadAllTextAsync(oldPath)).IsEqualTo("old bytes");
        await Assert.That((await File.ReadAllBytesAsync(markerPath)).SequenceEqual(originalMarker)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Destination, "Example.dll"))).IsFalse();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    public async Task InstallCandidateAsync_WhenCandidateContentDigestDiffers_FailsBeforeTouchingTarget()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        await File.AppendAllTextAsync(
            Path.Combine(fixture.CandidateDirectory, "workshop-content", "mod.yaml"),
            "tamper");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Local,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.InstalledContentMismatch);
        await Assert.That(Directory.Exists(fixture.LocalDestination)).IsFalse();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings(InstallTarget.Local);
    }

    [Test]
    public async Task InstallCandidateAsync_WhenBytesChangeDuringCopy_RejectsBeforeSwap()
    {
        await using var fixture = await InstallerFixture.CreateAsync(
            operationFailure: InstallationOperationFailure.TamperDuringCopy);

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.InstalledContentMismatch);
        await Assert.That(Directory.Exists(fixture.Destination)).IsFalse();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    public async Task InstallCandidateAsync_WhenInstalledBytesDiffer_RollsBackNewDestination()
    {
        await using var fixture = await InstallerFixture.CreateAsync(
            operationFailure: InstallationOperationFailure.TamperAfterSwap);

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.InstalledContentMismatch);
        await Assert.That(Directory.Exists(fixture.Destination)).IsFalse();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    public async Task InstallCandidateAsync_WhenReceiptAlreadyExists_FailsBeforeTouchingDestination()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        await File.WriteAllTextAsync(fixture.InstallationReceiptPath, "existing receipt\n");
        Directory.CreateDirectory(fixture.Destination);
        await fixture.WriteOwnerAsync(
            fixture.Destination,
            new OwnershipMarker(1, "Example.Mod", "ExampleMod", "old-digest"));
        var oldPath = Path.Combine(fixture.Destination, "old.dll");
        await File.WriteAllTextAsync(oldPath, "old bytes");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.InstallationReceiptExists);
        await Assert.That(await File.ReadAllTextAsync(oldPath)).IsEqualTo("old bytes");
        await Assert.That(await File.ReadAllTextAsync(
            fixture.InstallationReceiptPath)).IsEqualTo("existing receipt\n");
        await fixture.AssertNoTransientSiblings();
    }

    [Test]
    public async Task InstallCandidateAsync_WhenSuccessful_WritesOneDigestBoundReceiptAndMarker()
    {
        await using var fixture = await InstallerFixture.CreateAsync();

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Local,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(InstallerFixture.Render(result.Diagnostics));
        Assert.NotNull(result.Value);
        await Assert.That(result.Value.AbsoluteTargetPath).IsEqualTo(fixture.LocalDestination);
        await Assert.That(result.Value.InstallationReceiptWritten).IsTrue();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsTrue();
        var receipt = await fixture.ReadJsonAsync<InstallationReceipt>(
            fixture.InstallationReceiptPath);
        await Assert.That(receipt.StaticId).IsEqualTo("Example.Mod");
        await Assert.That(receipt.Version).IsEqualTo("1.2.3");
        await Assert.That(receipt.ContentDigest).IsEqualTo(result.Value.ContentDigest);
        await Assert.That(receipt.Target).IsEqualTo(InstallTarget.Local);
        await Assert.That(receipt.AbsoluteTargetPath).IsEqualTo(fixture.LocalDestination);
        await Assert.That(receipt.InstalledAtUtc).IsEqualTo(InstallerFixture.InstalledAt);
        await Assert.That(receipt.InstalledFilesVerified).IsTrue();
        var marker = await fixture.ReadJsonAsync<OwnershipMarker>(
            Path.Combine(fixture.LocalDestination, ".oni-mod-pipeline-owner.json"));
        await Assert.That(marker.InstalledContentDigest).IsEqualTo(receipt.ContentDigest);
        await Assert.That(File.Exists(Path.Combine(fixture.LocalDestination, "preview.png"))).IsFalse();
        await fixture.AssertNoTransientSiblings(InstallTarget.Local);
    }

    [Test]
    public async Task InstallCandidateAsync_WhenSubscribedCopySharesStaticId_ReturnsNonBlockingOnip2005()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var subscribedDirectory = Path.Combine(
            fixture.Environment.UserDataDirectory,
            "mods",
            "Steam",
            "1234567890");
        Directory.CreateDirectory(subscribedDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(subscribedDirectory, "mod.yaml"),
            "title: Subscribed Copy\nstaticID: Example.Mod\n");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue();
        var warning = result.Diagnostics.Single(diagnostic =>
            diagnostic.Id == DiagnosticIds.DuplicateInstalledMod);
        await Assert.That(warning.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(warning.Evidence).Contains(subscribedDirectory, StringComparison.Ordinal);
    }

    [Test]
    public async Task InstallCandidateAsync_WhenSubscribedMetadataIsMalformed_DoesNotBlockInstallation()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var subscribedDirectory = Path.Combine(
            fixture.Environment.UserDataDirectory,
            "mods",
            "Steam",
            "1234567890");
        Directory.CreateDirectory(subscribedDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(subscribedDirectory, "mod.yaml"),
            "staticID: [unterminated\n");

        var result = await fixture.Installer.InstallCandidateAsync(
            fixture.CandidateDirectory,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(InstallerFixture.Render(result.Diagnostics));
        await Assert.That(result.Diagnostics).IsEmpty();
        await Assert.That(Directory.Exists(fixture.Destination)).IsTrue();
    }

    [Test]
    [Arguments(".")]
    [Arguments("..")]
    [Arguments("nested/name")]
    [Arguments("CON")]
    [Arguments("nul.txt")]
    public async Task InstallBuildAsync_WhenManagedDirectoryNameIsNotPortable_RejectsWithoutMutation(
        string unsafeDirectoryName)
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var build = await fixture.CreateBuildResultAsync();
        var unsafeProfile = fixture.Profile with
        {
            LocalInstall = new LocalInstallProfile(unsafeDirectoryName)
        };

        var result = await fixture.Installer.InstallBuildAsync(
            unsafeProfile,
            fixture.Metadata,
            build.Path,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.UnownedInstallDestination);
        await Assert.That(Directory.Exists(fixture.Environment.DevelopmentModsDirectory)).IsFalse();
    }

    [Test]
    public async Task InstallBuildAsync_WhenEnvironmentTargetIsNotExactDerivedRoot_RejectsWithoutMutation()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var build = await fixture.CreateBuildResultAsync();
        var unsafeEnvironment = fixture.Environment with
        {
            DevelopmentModsDirectory = fixture.Environment.UserDataDirectory
        };

        var result = await fixture.Installer.InstallBuildAsync(
            fixture.Profile,
            fixture.Metadata,
            build.Path,
            InstallTarget.Dev,
            unsafeEnvironment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.UnownedInstallDestination);
        await Assert.That(Directory.Exists(Path.Combine(
            fixture.Environment.UserDataDirectory,
            "ExampleMod"))).IsFalse();
    }

    [Test]
    public async Task InstallBuildAsync_WhenRecordedInputChanged_RejectsBeforeTargetMutation()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var build = await fixture.CreateBuildResultAsync();
        await File.AppendAllTextAsync(fixture.Profile.ManifestPath, "changed");

        var result = await fixture.Installer.InstallBuildAsync(
            fixture.Profile,
            fixture.Metadata,
            build.Path,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Diagnostics[0].Id).IsEqualTo(DiagnosticIds.InstalledContentMismatch);
        await Assert.That(Directory.Exists(fixture.Destination)).IsFalse();
    }

    [Test]
    public async Task InstallBuildAsync_WhenSuccessful_NeverCreatesCandidateReceipt()
    {
        await using var fixture = await InstallerFixture.CreateAsync();
        var build = await fixture.CreateBuildResultAsync();

        var result = await fixture.Installer.InstallBuildAsync(
            fixture.Profile,
            fixture.Metadata,
            build.Path,
            InstallTarget.Dev,
            fixture.Environment,
            CancellationToken.None);

        await Assert.That(result.IsSuccess).IsTrue().Because(InstallerFixture.Render(result.Diagnostics));
        await Assert.That(result.Value!.InstallationReceiptWritten).IsFalse();
        await Assert.That(File.Exists(fixture.InstallationReceiptPath)).IsFalse();
        await Assert.That(File.Exists(Path.Combine(fixture.Destination, "Example.dll"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(fixture.Destination, "preview.png"))).IsFalse();
        await fixture.AssertNoTransientSiblings();
    }
}

internal enum InstallationOperationFailure
{
    None,
    Swap,
    TamperDuringCopy,
    TamperAfterSwap
}

internal sealed class InstallerFixture : IAsyncDisposable
{
    internal static readonly DateTimeOffset InstalledAt =
        new(2026, 8, 27, 18, 30, 0, TimeSpan.Zero);

    private readonly PreparationFixture preparation;

    private InstallerFixture(
        PreparationFixture preparation,
        InstallationOperationFailure operationFailure)
    {
        this.preparation = preparation;
        Environment = preparation.Environment;
        Profile = preparation.Profile;
        Metadata = preparation.Metadata;
        CandidateDirectory = preparation.Layout.CandidateDirectory;
        InstallationReceiptPath = preparation.Layout.InstallationReceiptPath;
        Destination = Path.Combine(
            Environment.DevelopmentModsDirectory,
            "ExampleMod");
        LocalDestination = Path.Combine(
            Environment.LocalModsDirectory,
            "ExampleMod");
        var operations = new FixtureInstallationOperations(operationFailure);
        Installer = new ModInstaller(
            new ContentHasher(),
            new WorkshopContentAssembler(),
            operations,
            new FixedTimeProvider(InstalledAt),
            () => Guid.Parse("33333333-3333-3333-3333-333333333333"));
    }

    internal PipelineEnvironment Environment { get; }
    internal ModProfile Profile { get; }
    internal OniMetadata Metadata { get; }
    internal string CandidateDirectory { get; }
    internal string InstallationReceiptPath { get; }
    internal string Destination { get; }
    internal string LocalDestination { get; }
    internal ModInstaller Installer { get; }

    internal static async Task<InstallerFixture> CreateAsync(
        InstallationOperationFailure operationFailure =
            InstallationOperationFailure.None)
    {
        var preparation = new PreparationFixture();
        var prepared = await preparation.Preparer.PrepareAsync(
            preparation.Request,
            CancellationToken.None);
        await Assert.That(prepared.IsSuccess).IsTrue().Because(Render(prepared.Diagnostics));
        return new InstallerFixture(preparation, operationFailure);
    }

    internal async Task<(string Path, BuildResult Result)> CreateBuildResultAsync()
    {
        var runRoot = Path.Combine(
            Environment.ArtifactsDirectory,
            "builds",
            Metadata.StaticId,
            $"dev-{Guid.NewGuid():N}");
        var result = await preparation.Builder.BuildAsync(
            new BuildRequest(
                Profile,
                Environment,
                "Release",
                runRoot,
                Metadata.Version,
                PreparationFixture.Commit),
            CancellationToken.None);
        await Assert.That(result.IsSuccess).IsTrue().Because(Render(result.Diagnostics));
        var path = Path.Combine(runRoot, "build-result.json");
        await new Utf8ArtifactWriter().WriteJsonAtomicallyAsync(
            path,
            result.Value,
            CancellationToken.None);
        return (path, result.Value!);
    }

    internal async Task WriteOwnerAsync(string directory, OwnershipMarker marker) =>
        await new Utf8ArtifactWriter().WriteJsonAtomicallyAsync(
            Path.Combine(directory, ".oni-mod-pipeline-owner.json"),
            marker,
            CancellationToken.None);

    internal async Task<T> ReadJsonAsync<T>(string path) =>
        JsonSerializer.Deserialize<T>(
            await File.ReadAllBytesAsync(path),
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            })!;

    internal async Task AssertNoTransientSiblings(
        InstallTarget target = InstallTarget.Dev)
    {
        var root = target == InstallTarget.Dev
            ? Environment.DevelopmentModsDirectory
            : Environment.LocalModsDirectory;
        if (!Directory.Exists(root))
        {
            return;
        }

        await Assert.That(Directory.EnumerateFileSystemEntries(root)
            .Select(Path.GetFileName)
            .Any(name => name is not null &&
                (name.Contains(".staging-", StringComparison.Ordinal) ||
                 name.Contains(".backup-", StringComparison.Ordinal)))).IsFalse();
    }

    internal static string Render(IReadOnlyList<Diagnostic> diagnostics) =>
        string.Join(
            System.Environment.NewLine,
            diagnostics.Select(diagnostic =>
                $"{diagnostic.Id}: {diagnostic.Summary} {diagnostic.Evidence}"));

    public ValueTask DisposeAsync()
    {
        preparation.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FixtureInstallationOperations(
    InstallationOperationFailure failure) : IModInstallationOperations
{
    private readonly ModInstallationOperations inner = new();
    private bool copiedTamper;

    public bool EntryExists(string path) => inner.EntryExists(path);

    public void CreateDirectory(string path) => inner.CreateDirectory(path);

    public async Task CopyFileNewAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        await inner.CopyFileNewAsync(
            sourcePath,
            destinationPath,
            cancellationToken);
        if (failure == InstallationOperationFailure.TamperDuringCopy &&
            !copiedTamper &&
            !destinationPath.EndsWith(
                ".oni-mod-pipeline-owner.json",
                StringComparison.Ordinal))
        {
            copiedTamper = true;
            await File.AppendAllTextAsync(
                destinationPath,
                "tamper",
                cancellationToken);
        }
    }

    public void MoveDirectory(string sourcePath, string destinationPath)
    {
        var isStagingSwap = Path.GetFileName(sourcePath)
            .Contains(".staging-", StringComparison.Ordinal);
        if (failure == InstallationOperationFailure.Swap && isStagingSwap)
        {
            throw new IOException("Injected staging swap failure.");
        }

        inner.MoveDirectory(sourcePath, destinationPath);
        if (failure == InstallationOperationFailure.TamperAfterSwap && isStagingSwap)
        {
            File.AppendAllText(Path.Combine(destinationPath, "mod.yaml"), "tamper");
        }
    }

    public void DeleteDirectory(string path) => inner.DeleteDirectory(path);

    public Task WriteJsonCreateNewAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken) =>
        inner.WriteJsonCreateNewAsync(path, value, cancellationToken);
}
