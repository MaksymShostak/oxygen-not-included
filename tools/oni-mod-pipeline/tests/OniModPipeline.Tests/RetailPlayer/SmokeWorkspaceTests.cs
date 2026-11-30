using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SmokeWorkspaceTests
{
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
