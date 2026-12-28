using System.Reflection;
using System.Reflection.Emit;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaLocalPairTests
{
    [Test]
    [Arguments("exact")]
    [Arguments("upgrade")]
    [Arguments("replace-product")]
    [Arguments("replace-companion")]
    [Arguments("replace-nested")]
    [Arguments("digest")]
    [Arguments("bundle")]
    [Arguments("receipt-target")]
    [Arguments("receipt-path")]
    [Arguments("receipt-id")]
    [Arguments("receipt-version")]
    [Arguments("receipt-digest")]
    [Arguments("receipt-unverified")]
    [Arguments("marker")]
    [Arguments("foreign")]
    [Arguments("changed")]
    [Arguments("extra-directory")]
    [Arguments("self-bundle")]
    [Arguments("unresolved-root")]
    [Arguments("save-root")]
    [Arguments("receipt-bytes")]
    [Arguments("changed-path-set")]
    public async Task ExistingPairRequiresBothCompleteOriginals(string trial)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Local media planning requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        var paths = new RetailProfilePaths(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
        using var prior = new PreparationFixture(initializeWorktree: root =>
        {
            RetailAcceptanceEvidenceTests.WriteReleaseInputs(root);
            if (trial == "replace-nested")
                File.WriteAllText(Path.Combine(root, "mods", "example", "labels.txt"), "synthetic labels");
        });
        var request = await CandidateFixture.RetailRequestAsync(prior, includeUploader: true);
        if (trial == "replace-nested")
            request = request with { Profile = request.Profile with
            {
                PackageFiles = [.. request.Profile.PackageFiles, new("labels.txt", "assets/text/labels.txt")]
            } };
        else request = request with
        {
            Profile = request.Profile with
            {
                RetailFixtureManifestSha256 = null,
                AcceptanceChecks = prior.Profile.AcceptanceChecks
            },
            RetailInputs = null
        };
        if (trial == "changed-path-set")
            request = request with { Profile = request.Profile with
            {
                PackageFiles = request.Profile.PackageFiles.Select(mapping => mapping.Destination == "DeliveryTemperatureLimit.dll"
                    ? mapping with { Destination = "Legacy.dll" } : mapping).ToArray()
            } };
        await File.AppendAllTextAsync(Path.Combine(prior.ModRoot, "mod.yaml"), "\n");
        var prepared = await prior.Preparer.PrepareAsync(request, CancellationToken.None);
        await Assert.That(prepared.IsSuccess).IsTrue().Because(CandidateFixture.Render(prepared.Diagnostics));
        await using var current = await CandidateFixture.CreateMixedAsync();
        var selected = await ReadAsync(trial == "replace-nested" ? prepared.Value!.Layout.CandidateDirectory : current.Root);
        var original = trial is "upgrade" or "changed-path-set" ? await ReadAsync(prepared.Value!.Layout.CandidateDirectory) : selected;
        if (trial == "upgrade")
            await Assert.That(() => RetailAcceptanceCandidate.From(original)).Throws<InvalidDataException>();
        var candidate = RetailAcceptanceCandidate.From(selected);
        string player = Path.Combine(prior.GameDirectory, "OxygenNotIncluded.exe");
        await File.WriteAllTextAsync(player, "unused");
        string bundle = CreateBundle(temp.GetPath("selected"));
        string previous = trial switch
        {
            "upgrade" => CreateBundle(temp.GetPath("prior"), revision: 1),
            "save-root" => CreateBundle(temp.GetPath("bundle.SAV")),
            _ => bundle
        };
        var companion = await SmokeWorkspace.ReadPlayerSourcesAsync(player, candidate.BuildReferenceSha256,
            bundle, DllHash(bundle), CancellationToken.None);
        var inputs = new WorkshopMediaInputs(new(selected, new("unused", 1, "unused")), candidate,
            new("blueprints-delivery", "unused", 764961, 1), player, bundle, companion.DllSha256, companion.Inventory);
        var baseline = new MediaLocalSources(original.Layout.CandidateDirectory,
            trial == "digest" ? new string('0', 64) : original.ContentDigest, previous,
            trial == "bundle" ? new string('0', 64) : DllHash(previous));

        Directory.CreateDirectory(paths.ProductDirectory);
        Directory.CreateDirectory(paths.CompanionDirectory);
        foreach (var file in original.RuntimeFiles)
        {
            string target = Path.Combine(paths.ProductDirectory, file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file.SourcePath!, target);
        }
        foreach (var file in Directory.EnumerateFiles(previous))
            File.Copy(file, Path.Combine(paths.CompanionDirectory, Path.GetFileName(file)));

        var installer = new ModInstallationOperations();
        string marker = Path.Combine(paths.ProductDirectory, ModInstaller.OwnershipMarkerFileName);
        await installer.WriteJsonCreateNewAsync(marker, SmokeWorkspace.ProductMarker(original), CancellationToken.None);
        string receipt = original.Layout.InstallationReceiptPath;
        await installer.WriteJsonCreateNewAsync(receipt, new InstallationReceipt(1,
            trial == "receipt-id" ? "other" : SmokeWorkspace.ProductId,
            trial == "receipt-version" ? "0" : original.Layout.Version,
            trial == "receipt-digest" ? "other" : original.ContentDigest,
            trial == "receipt-target" ? InstallTarget.Dev : InstallTarget.Local,
            trial == "receipt-path" ? paths.CompanionDirectory : paths.ProductDirectory,
            DateTimeOffset.UtcNow, trial != "receipt-unverified"), CancellationToken.None);
        if (trial == "receipt-bytes") await File.AppendAllTextAsync(receipt, " ");
        var receiptStamp = MediaFileStamp.Inspect(receipt);
        if (trial == "self-bundle") baseline = baseline with { CompanionBundle = paths.CompanionDirectory };
        if (trial == "unresolved-root") baseline = baseline with { CompanionBundle = Path.Combine(previous, ".") };
        string stable = Path.Combine(paths.CompanionDirectory, "mod.yaml");
        if (trial == "marker") await File.AppendAllTextAsync(marker, " ");
        if (trial == "foreign") await File.WriteAllTextAsync(Path.Combine(paths.ProductDirectory, "unexpected.txt"), "foreign");
        if (trial == "changed") await File.AppendAllTextAsync(stable, " ");
        if (trial == "extra-directory") Directory.CreateDirectory(Path.Combine(paths.CompanionDirectory, "extra"));

        Task<WorkshopMediaLocalPair> Plan() => WorkshopMediaLocalPair.ReadAsync(paths, baseline, inputs, CancellationToken.None);
        if (trial is not ("exact" or "upgrade" or "replace-product" or "replace-companion" or "replace-nested"))
        {
            await Assert.That(async () => { await Plan(); }).Throws<InvalidDataException>();
            await Assert.That(MediaFileStamp.Inspect(receipt)).IsEqualTo(receiptStamp);
            return;
        }

        var plan = await Plan();
        plan.RequireOriginal();
        if (trial.StartsWith("replace-", StringComparison.Ordinal))
        {
            plan.RequireSelected();
            string directory = trial switch
            {
                "replace-product" => paths.ProductDirectory,
                "replace-companion" => paths.CompanionDirectory,
                _ => Path.Combine(paths.ProductDirectory, "assets", "text")
            };
            string held = temp.GetPath("held-directory");
            var originalDirectory = plan.Directories.Single(stamp => stamp.Path == directory);
            Directory.Move(directory, held);
            Directory.CreateDirectory(directory);
            foreach (string file in Directory.GetFiles(held))
                File.Move(file, Path.Combine(directory, Path.GetFileName(file)));
            await Assert.That(WorkshopMediaLocalPair.DirectoryStamp.Capture(directory).Identity)
                .IsNotEqualTo(originalDirectory.Identity);
            foreach (var leaf in plan.Leaves)
                await Assert.That(MediaFileStamp.Inspect(leaf.Path)).IsEqualTo(leaf.Original);
            await Assert.That(() => plan.RequireOriginal()).Throws<InvalidDataException>();
            await Assert.That(() => plan.RequireSelected()).Throws<InvalidDataException>();
            return;
        }
        await Assert.That(plan.Changes.Length).IsEqualTo(trial == "upgrade" ? 3 : 0);
        if (trial == "upgrade")
        {
            await Assert.That(() => plan.RequireSelected()).Throws<InvalidDataException>();
            await Assert.That(plan.Changes.Count(change => change.Role == MediaLocalRole.OwnershipMarker)).IsEqualTo(1);
            await Assert.That(plan.Changes.Count(change => change.Role == MediaLocalRole.Companion)).IsEqualTo(1);
            await Assert.That(plan.Changes.Count(change => change.Role == MediaLocalRole.Product)).IsEqualTo(1);
            foreach (var change in plan.Changes)
            {
                await Assert.That(MediaFileStamp.Inspect(change.Path)).IsEqualTo(change.Original);
                await Assert.That(change.Original.Identity).IsEqualTo(change.Selected.Identity);
                await File.WriteAllBytesAsync(change.Path, change.ReadSelectedBytes());
            }
            await Assert.That(() => plan.RequireOriginal()).Throws<InvalidDataException>();
        }
        plan.RequireSelected();
        await Assert.That(MediaFileStamp.Inspect(receipt)).IsEqualTo(receiptStamp);
        File.Move(stable, temp.GetPath("held"));
        File.Copy(temp.GetPath("held"), stable);
        await Assert.That(() => plan.RequireSelected()).Throws<InvalidDataException>();
    }

    private static Task<ModInstaller.CandidateInstallSource> ReadAsync(string path) =>
        ModInstaller.ReadCandidateSourceAsync(path, new ContentHasher(), CancellationToken.None, requireIndexedProvenance: true);

    private static string DllHash(string directory) =>
        CandidateFixture.Sha256(File.ReadAllBytes(Path.Combine(directory, "OniPlayerTests.dll")));

    private static string CreateBundle(string directory, int revision = 2)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "mod.yaml"),
            "title: QA\ndescription: Tests\nstaticID: MaksymShostak.OniPlayerTests\n");
        File.WriteAllText(Path.Combine(directory, "mod_info.yaml"),
            "supportedContent: ALL\nminimumSupportedBuild: 764961\nversion: 1.0.0\nAPIVersion: 2\n");
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("OniPlayerTests") { Version = new Version(1, 0, 0, revision) }, typeof(object).Assembly);
        assembly.DefineDynamicModule("OniPlayerTests");
        assembly.Save(Path.Combine(directory, "OniPlayerTests.dll"));
        return directory;
    }
}
