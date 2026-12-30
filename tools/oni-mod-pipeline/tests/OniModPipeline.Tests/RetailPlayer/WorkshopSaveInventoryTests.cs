using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopSaveInventoryTests
{
    private static RetailProfilePaths Setup(TemporaryDirectory temp)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Windows NTFS identities are required.");
        var drive = new DriveInfo(Path.GetPathRoot(temp.Path)!);
        if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS")
            Skip.Test("The fixture requires a fixed local NTFS temporary directory.");
        var paths = new RetailProfilePaths(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
        Directory.CreateDirectory(paths.KleiRoot);
        return paths;
    }

    [Test]
    public async Task OrdinaryDirectoryPinAllowsInboundReplacementButPreventsRelocation()
    {
        using var temp = new TemporaryDirectory();
        Setup(temp);
        string directory = Directory.CreateDirectory(temp.GetPath("Local")).FullName;
        string original = Path.Combine(directory, "occupied.bin");
        string copy = temp.GetPath("copy"), backup = temp.GetPath("backup"), moved = temp.GetPath("moved");
        File.WriteAllText(original, "same");
        File.Copy(original, copy);
        var prior = MediaFileStamp.Inspect(original)!;
        var replacement = MediaFileStamp.Inspect(copy)!;
        using (var pin = WorkshopDirectoryHandle.Open(directory))
        {
            File.Replace(copy, original, backup);
            await Assert.That(MediaFileStamp.Inspect(original)).IsEqualTo(replacement);
            await Assert.That(MediaFileStamp.Inspect(backup)).IsEqualTo(prior);
            await Assert.That(() => Directory.Move(directory, moved)).Throws<IOException>();
            WorkshopDirectoryHandle.RequireSame(pin, directory);
        }
        Directory.Move(directory, moved);
    }

    [Test]
    public async Task OriginalSavesStayReadableAndProtectedUntilRelease()
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string root = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files", "private")).FullName;
        string save = Path.Combine(root, "colony.SAV");
        File.WriteAllText(save, "first");
        string digest;
        using (var inventory = WorkshopSaveInventory.Capture(paths, null, default))
        {
            digest = inventory.BaselineSha256;
            await Assert.That(() => inventory.RequireHeld(paths, null, digest, new CancellationToken(true)))
                .Throws<OperationCanceledException>();
            inventory.RequireHeld(paths, null, digest);
            await Assert.That(() => inventory.RequireHeld(paths, temp.Path, digest)).Throws<InvalidDataException>();
            await Assert.That(() => inventory.RequireHeld(paths, null, "")).Throws<InvalidDataException>();
            await Assert.That(File.ReadAllText(save)).IsEqualTo("first");
            await Assert.That(() => File.WriteAllText(save, "other")).Throws<IOException>();
            await Assert.That(() => File.Delete(save)).Throws<IOException>();
            inventory.Verify(default);
        }
        using (var resumed = WorkshopSaveInventory.Resume(paths, null, digest, default))
        {
            resumed.Verify(default);
            resumed.Dispose();
            await Assert.That(() => resumed.RequireHeld(paths, null, digest)).Throws<ObjectDisposedException>();
        }
        File.WriteAllText(save, "other");
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Resume(paths, null, digest, default); })
            .Throws<InvalidDataException>();
        File.Delete(save);
    }

    [Test]
    public async Task AncestorReplacementAndHistoryRenamesPreserveSaveAndDirectoryProtection()
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string root = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files")).FullName;
        string empty = Directory.CreateDirectory(Path.Combine(root, "empty")).FullName;
        string save = Path.Combine(root, "colony.sav"), history = Path.Combine(root, "preview.bin");
        File.WriteAllText(save, "save");
        File.WriteAllText(history, "preview");
        string original = temp.GetPath("other"), copy = temp.GetPath("copy"), backup = temp.GetPath("backup");
        File.WriteAllText(original, "same");
        File.Copy(original, copy);
        var prior = MediaFileStamp.Inspect(original)!;
        var replacement = MediaFileStamp.Inspect(copy)!;
        string digest;
        using (var inventory = WorkshopSaveInventory.Capture(paths, null, default))
        {
            digest = inventory.BaselineSha256;
            File.Replace(copy, original, backup);
            await Assert.That(MediaFileStamp.Inspect(original)).IsEqualTo(replacement);
            await Assert.That(MediaFileStamp.Inspect(backup)).IsEqualTo(prior);
            inventory.Verify(default);
        }
        using (var resumed = WorkshopSaveInventory.Resume(paths, null, digest, default))
        {
            File.Move(history, history + ".moved");
            await Assert.That(() => resumed.Verify(default)).Throws<InvalidDataException>();
            await Assert.That(() => File.Move(save, save + ".moved")).Throws<IOException>();
            await Assert.That(() => File.WriteAllText(save, "changed")).Throws<IOException>();
            await Assert.That(() => Directory.Move(empty, empty + ".moved")).Throws<IOException>();
            File.Move(history + ".moved", history);
            resumed.Verify(default);
        }
        Directory.Move(empty, empty + ".moved");
        File.Move(save, save + ".moved");
    }

    [Test]
    [Arguments("bytes")]
    [Arguments("identity")]
    [Arguments("rename")]
    [Arguments("remove")]
    [Arguments("addition")]
    [Arguments("empty")]
    [Arguments("absence")]
    public async Task CompareAllHistoryIncludingEmptyDirectoriesAndAbsence(string mutation)
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string retired = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "RetiredColonies")).FullName;
        string empty = Directory.CreateDirectory(Path.Combine(retired, "empty")).FullName;
        string file = Path.Combine(retired, "private-name.bin");
        File.WriteAllText(file, "abc");
        string timelapses = Path.Combine(paths.KleiRoot, "Timelapses");
        using var inventory = WorkshopSaveInventory.Capture(paths, null, default);
        await Assert.That(Directory.Exists(timelapses)).IsFalse();
        inventory.Verify(default);
        switch (mutation)
        {
            case "bytes": File.WriteAllText(file, "xyz"); break;
            case "identity":
                File.Move(file, temp.GetPath("original"));
                File.WriteAllText(file, "abc");
                break;
            case "rename": File.Move(file, file + ".new"); break;
            case "remove": File.Delete(file); break;
            case "addition": File.WriteAllText(Path.Combine(empty, "added"), "abc"); break;
            case "empty": Directory.CreateDirectory(Path.Combine(empty, "added")); break;
            case "absence": Directory.CreateDirectory(timelapses); break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation));
        }
        await Assert.That(() => inventory.RequireHeld(paths, null, inventory.BaselineSha256)).Throws<InvalidDataException>();
        await Assert.That(() => inventory.Verify(default)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task CancellationAndFailedCaptureDoNotLeakHandlesOrPersonalNames()
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string saves = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files")).FullName;
        string save = Path.Combine(saves, "private-name.sav");
        File.WriteAllText(save, "abc");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, null, cancelled.Token); })
            .Throws<OperationCanceledException>();
        using (var inventory = WorkshopSaveInventory.Capture(paths, null, default))
        {
            await Assert.That(() => inventory.Verify(cancelled.Token)).Throws<OperationCanceledException>();
            inventory.Verify(default);
        }
        using (var writer = File.Open(save, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            try
            {
                using var bad = WorkshopSaveInventory.Capture(paths, null, default);
                throw new InvalidOperationException("Busy save admitted.");
            }
            catch (InvalidDataException failure)
            {
                await Assert.That(failure.ToString().Contains("private-name", StringComparison.Ordinal)).IsFalse();
                await Assert.That(failure.InnerException).IsNull();
            }
        }
        File.Delete(save);
    }

    [Test]
    public async Task JunctionsAreNeverApprovedEvenWithMatchingTarget()
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string target = Directory.CreateDirectory(temp.GetPath("fixture")).FullName;
        await TestDirectoryLink.CreateAsync(paths.KleiRoot, "cloud_save_files", "../../../fixture");
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, target, default); })
            .Throws<InvalidDataException>();
    }

    [Test]
    [Arguments("lease")]
    [Arguments("attempts")]
    [Arguments("lease-parent")]
    [Arguments("logs")]
    [Arguments("logs-child")]
    [Arguments("logs-parent")]
    public async Task MatchingCloudSymlinkCannotShareMutableStorageEvenOnResume(string location)
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string target = Directory.CreateDirectory(location switch
        {
            "lease" => paths.LeaseRoot,
            "attempts" => Path.Combine(paths.LeaseRoot, "attempts"),
            "lease-parent" => Path.GetDirectoryName(paths.LeaseRoot)!,
            "logs" => paths.PersistentData,
            "logs-child" => Path.Combine(paths.PersistentData, "storage"),
            "logs-parent" => Path.GetDirectoryName(paths.PersistentData)!,
            _ => throw new ArgumentOutOfRangeException(nameof(location))
        }).FullName;
        CreateCloudLink(Path.Combine(paths.KleiRoot, "cloud_save_files"), target);
        // Keep the identical namespace and digest, shifting only the account's mutable roots.
        var separate = paths with { AppData = temp.GetPath("other-local"), Profile = temp.GetPath("other-profile") };
        string digest;
        using (var baseline = WorkshopSaveInventory.Capture(separate, target, default))
            digest = baseline.BaselineSha256;
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, target, default); })
            .Throws<InvalidDataException>();
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Resume(paths, target, digest, default); })
            .Throws<InvalidDataException>();
    }

    private static void CreateCloudLink(string cloud, string target)
    {
        try { Directory.CreateSymbolicLink(cloud, target); }
        catch (Exception error) when (error is UnauthorizedAccessException || (error is IOException && (error.HResult & 0xFFFF) == 1314))
        {
            Skip.Test("Creating a test directory symlink requires Windows permission.");
        }
    }

    [Test]
    public async Task AbsoluteCloudSymlinkRequiresMatchingTargetAndOriginalLinkObject()
    {
        using var temp = new TemporaryDirectory();
        var paths = Setup(temp);
        string target = Directory.CreateDirectory(temp.GetPath("storage")).FullName;
        string other = Directory.CreateDirectory(temp.GetPath("other")).FullName;
        string cloud = Path.Combine(paths.KleiRoot, "cloud_save_files");
        CreateCloudLink(cloud, target);
        string file = Path.Combine(target, "preview.bin");
        File.WriteAllText(file, "a");
        foreach (string? unexpected in new string?[] { null, "storage", other })
            await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, unexpected, default); })
                .Throws<InvalidDataException>();
        string digest;
        using (var inventory = WorkshopSaveInventory.Capture(paths, target, default))
        {
            digest = inventory.BaselineSha256;
            inventory.Verify(default);
            File.Move(file, file + ".moved");
            await Assert.That(() => inventory.Verify(default)).Throws<InvalidDataException>();
            File.Move(file + ".moved", file);
            inventory.Verify(default);
            File.WriteAllText(file, "b");
            await Assert.That(() => inventory.Verify(default)).Throws<InvalidDataException>();
            File.WriteAllText(file, "a");
            inventory.Verify(default);
        }
        string original = temp.GetPath("original-storage");
        Directory.Move(target, original);
        Directory.CreateDirectory(target);
        File.Move(Path.Combine(original, "preview.bin"), file);
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Resume(paths, target, digest, default); })
            .Throws<InvalidDataException>();
        File.Move(file, Path.Combine(original, "preview.bin"));
        Directory.Move(target, temp.GetPath("replacement-storage"));
        Directory.Move(original, target);
        using (var resumed = WorkshopSaveInventory.Resume(paths, target, digest, default))
            resumed.Verify(default);
        Directory.Move(cloud, temp.GetPath("parked"));
        Directory.CreateSymbolicLink(cloud, target);
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Resume(paths, target, digest, default); })
            .Throws<InvalidDataException>();
        await TestDirectoryLink.CreateAsync(target, "nested", "../other");
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, target, default); })
            .Throws<InvalidDataException>();
    }
}
