using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokeWorkspaceTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task VerifyGame_SeparateCompatibilityTrialKeepsBothBuildIdentities(bool selectRuntime)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("This check binds Windows profile paths.");
            return;
        }
        using var temp = new TemporaryDirectory();
        await using var example = await CandidateFixture.CreateAwaitingAsync();
        const string runtime = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        string reference = new('a', 64);
        var provenance = (await example.ReadJsonAsync<BuildProvenance>(example.Layout.BuildProvenancePath)) with
        {
            ManagedDirectoryName = "DeliveryTemperatureLimit",
            GameReferences = [new("references/Assembly-CSharp.dll", 3, reference)]
        };
        var layout = CandidateLayout.Create(temp.GetPath("artifacts"), SmokeWorkspace.ProductId, "1.0", example.Layout.RunId);
        var source = new ModInstaller.CandidateInstallSource(layout, provenance, new string('c', 64),
            [new("DeliveryTemperatureLimit.dll", 3, runtime, null)]);
        var inputs = new RetailPlayerInputs(source, new FileDigest(temp.GetPath("colony.sav"), 3, runtime));
        var managed = Directory.CreateDirectory(temp.GetPath("game", "OxygenNotIncluded_Data", "Managed"));
        await File.WriteAllBytesAsync(Path.Combine(managed.FullName, "Assembly-CSharp.dll"), "abc"u8.ToArray());
        var workspace = new SmokeWorkspace(inputs, temp.GetPath("game"), selectRuntime ? runtime : null,
            temp.GetPath("bundle"), temp.GetPath("results"), Guid.NewGuid().ToString("N"), true, null);
        await Assert.That(workspace.BuildReferenceHash).IsEqualTo(reference);
        if (selectRuntime) await workspace.VerifyGameAsync(default);
        else await Assert.That(async () => await workspace.VerifyGameAsync(default)).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(workspace.PrivateDirectory)).IsFalse();
    }

    [Test]
    public async Task VerifyTree_QaCopyIsExactAndDoesNotAcquireAnInstallationReceipt()
    {
        using var temp = new TemporaryDirectory();
        const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var dll = temp.GetPath("Product.dll");
        await File.WriteAllBytesAsync(dll, "abc"u8.ToArray());
        var inventory = new[] { new ModInstaller.RuntimeFileIdentity("Product.dll", 3, hash, null) };
        var installer = ModInstaller.CreateDefault();
        await Assert.That(await installer.VerifyInstalledTreeAsync(temp.Path, inventory, null, default)).IsNull();
        var marker = new OwnershipMarker(1, "Example", "Example", hash);
        await Assert.That(await installer.VerifyInstalledTreeAsync(temp.Path, inventory, marker, default)).IsNotNull();
        await File.WriteAllTextAsync(temp.GetPath("unexpected.dll"), "new");
        await Assert.That(await installer.VerifyInstalledTreeAsync(temp.Path, inventory, null, default)).IsNotNull();
        await Assert.That(File.Exists(temp.GetPath(ModInstaller.OwnershipMarkerFileName))).IsFalse();
    }

    [Test]
    public async Task CheckPath_RejectsALinkedAncestorOfAFutureOutput()
    {
        using var temp = new TemporaryDirectory();
        Directory.CreateDirectory(temp.GetPath("other"));
        var link = await TestDirectoryLink.CreateAsync(temp.Path, "linked", "other");
        try
        {
            var proposed = Path.Combine(link, "not-created", "colony.sav");
            await Assert.That(() => SmokeWorkspace.CheckPath(proposed)).Throws<InvalidDataException>();
            await Assert.That(Directory.GetFileSystemEntries(temp.GetPath("other"))).IsEmpty();
        }
        finally { Directory.Delete(link); }
    }
}
