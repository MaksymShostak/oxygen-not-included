using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using Output = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMediaOutput;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMediaOutputTests
{
    [Test]
    public async Task SelectionDoesNotCreateAndLateCollisionPreservesTheOtherAttempt()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows directory identities.");
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("take");
        using var first = Output.Select(path, [temp.GetPath("source.sav")]);
        using var second = Output.Select(path, [temp.GetPath("source.sav")]);
        first.RequireFresh();
        await Assert.That(() => first.Create(new CancellationToken(true))).Throws<OperationCanceledException>();
        await Assert.That(Directory.Exists(path)).IsFalse();
        first.Create();
        first.RequireCurrent();
        await Assert.That(() => second.Create()).Throws<InvalidDataException>();
        await Assert.That(Directory.EnumerateFileSystemEntries(path).Any()).IsFalse();
        await Assert.That(() => Directory.Move(path, temp.GetPath("moved"))).Throws<IOException>();
        first.Dispose();
        Directory.Move(path, temp.GetPath("moved"));
        await Assert.That(() => first.RequireCurrent()).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task RefusesOverlapsInEitherDirectionButAllowsASibling()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows drive paths.");
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("take");
        foreach (string forbidden in new[] { temp.Path, temp.GetPath("TAKE"), temp.GetPath("take", "save.sav") })
            await Assert.That(() => Output.Select(path, [forbidden])).Throws<InvalidDataException>();
        using var selected = Output.Select(path, [temp.GetPath("take-backup"), temp.GetPath("save.sav")]);
        selected.RequireFresh();
    }

    [Test]
    public async Task RejectsAmbiguousNamesRemotePathsAndMissingParentsBeforeWriting()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows drive paths.");
        using var temp = new TemporaryDirectory();
        foreach (string path in new[] { @"\\server\share\take", @"C:take", "take", temp.GetPath("take."),
            temp.GetPath("one", "..", "take"), temp.GetPath("take "), temp.GetPath("take:stream"),
            temp.GetPath("NUL.txt"), temp.GetPath("take") + @"\", temp.GetPath("missing", "take") })
            await Assert.That(() => Output.Select(path, [temp.GetPath("game")])).Throws<InvalidDataException>();
        await Assert.That(Directory.EnumerateFileSystemEntries(temp.Path).Any()).IsFalse();
    }

    [Test]
    public async Task ExcludesOtherCheckoutsCandidatesAndCloudFoldersAndRechecksNewMarkers()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows drive paths.");
        using var temp = new TemporaryDirectory();
        string[] roots = [temp.GetPath("game")];
        foreach (string name in new[] { "OneDrive - Work", "Dropbox", "release-candidates", "release-evidence" })
        {
            string parent = Directory.CreateDirectory(temp.GetPath(name)).FullName;
            await Assert.That(() => Output.Select(Path.Combine(parent, "take"), roots)).Throws<InvalidDataException>();
        }
        Directory.CreateDirectory(temp.GetPath("copied", "workshop-content"));
        Directory.CreateDirectory(temp.GetPath("copied", "release-evidence"));
        await Assert.That(() => Output.Select(temp.GetPath("copied", "take"), roots)).Throws<InvalidDataException>();
        using var selection = Output.Select(temp.GetPath("take"), roots);
        File.WriteAllText(temp.GetPath(".git"), "worktree marker");
        await Assert.That(() => selection.Create()).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(selection.DirectoryPath)).IsFalse();
    }

    [Test]
    public async Task RejectsAHardLinkedLeafAndRetainsTheOriginal()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows hard links.");
        using var temp = new TemporaryDirectory();
        string original = temp.GetPath("source.sav"), leaf = temp.GetPath("take");
        File.WriteAllText(original, "protected");
        await Assert.That(CreateHardLink(leaf, original, IntPtr.Zero)).IsTrue();
        await Assert.That(() => Output.Select(leaf, [original])).Throws<InvalidDataException>();
        var paths = new RetailProfilePaths(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
        var saves = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files"));
        File.Move(leaf, Path.Combine(saves.FullName, "linked.sav"));
        await Assert.That(() => { using var bad = WorkshopSaveInventory.Capture(paths, null, default); })
            .Throws<InvalidDataException>();
        await Assert.That(File.ReadAllText(original)).IsEqualTo("protected");
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

    [Test]
    public async Task RefusesARedirectedAncestor()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows directory links.");
        using var temp = new TemporaryDirectory();
        string target = Directory.CreateDirectory(temp.GetPath("ordinary")).FullName;
        string link = temp.GetPath("link");
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception error) when (error is UnauthorizedAccessException || (error is IOException && (error.HResult & 0xFFFF) == 1314))
        {
            Skip.Test("Directory symbolic links require Windows developer mode or privilege.");
        }
        await Assert.That(() => Output.Select(Path.Combine(link, "take"), [temp.GetPath("game")]))
            .Throws<InvalidDataException>();
        await Assert.That(Directory.EnumerateFileSystemEntries(target).Any()).IsFalse();
    }

    [Test]
    public async Task PairReadbackRefusesWrongCaseEvenWithTheOriginalFileIdentity()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        using var output = Output.Select(temp.GetPath("take"), [temp.GetPath("source.sav")]);
        output.Create();
        // The private directory denies inbound renames. Create the unexpected spelling directly.
        var pair = WritePair(output, "BEFORE.png");
        await Assert.That(() => output.RequirePair(pair)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task OnlyProofOfConceptRequiresTheOriginalSceneAndExactlyThreeEntries()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        using var output = Output.Select(temp.GetPath("take"), [temp.GetPath("source.sav")]);
        output.Create();
        var pair = WritePair(output, "before.png");
        await Assert.That(System.Text.Json.JsonSerializer.Serialize(pair, System.Text.Json.JsonSerializerOptions.Web))
            .DoesNotContain("\"scene\"");
        await Assert.That(() => output.RequirePair(pair, true)).Throws<InvalidDataException>();
        string path = Path.Combine(output.DirectoryPath, "scene.png");
        File.WriteAllBytes(path, [3]);
        var scene = new WorkshopStillRecorder.SceneFrame("scene.png", 1, MediaFileStamp.Inspect(path)!, new string('A', 64));
        var proof = pair with { Scene = scene };
        output.RequirePair(proof, true);
        await Assert.That(() => output.RequirePair(proof)).Throws<InvalidDataException>();
        await Assert.That(() => output.RequirePair(pair)).Throws<InvalidDataException>();
        foreach (var bad in new[] { scene with { Name = "before.png" }, scene with { Size = 2 },
            scene with { Stamp = pair.Before.Stamp } })
            await Assert.That(() => output.RequirePair(pair with { Scene = bad }, true)).Throws<InvalidDataException>();
        File.WriteAllBytes(Path.Combine(output.DirectoryPath, "extra.png"), [4]);
        await Assert.That(() => output.RequirePair(proof, true)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task FilmInventoryRequiresTheLivePinAndItsVerifiedStamp()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        using var output = Output.Select(temp.GetPath("take"), [temp.GetPath("source.sav")]);
        output.Create();
        var pair = WritePair(output, "before.png");
        string path = Path.Combine(output.DirectoryPath, WorkshopMotionRecorder.FileName);
        File.WriteAllBytes(path, [5]);
        var stamp = MediaFileStamp.Inspect(path)!;
        var movie = new WorkshopMotionRecorder.Evidence(WorkshopMotionRecorder.FileName, 1, stamp,
            1, 0, 1, [], new(1, 1, 0, 0, 0, stamp.Sha256));
        var film = pair with { Scene = Still("scene.png"), Delivery = Still("02-delivery.png"), Movie = movie };
        using var pin = new WorkshopMotionRecorder.Pin();
        await Assert.That(() => output.RequirePair(film, true, true, true)).Throws<InvalidDataException>();
        await pin.OpenAsync(path, stamp, CancellationToken.None);
        output.RequirePair(film, true, true, true, pin);
        var wrong = movie with { Stamp = stamp with { Sha256 = pair.Before.Stamp.Sha256 } };
        await Assert.That(() => output.RequirePair(film with { Movie = wrong }, true, true, true, pin))
            .Throws<InvalidDataException>();
        pin.Dispose();
        await Assert.That(() => output.RequirePair(film, true, true, true, pin)).Throws<InvalidDataException>();

        WorkshopStillRecorder.SceneFrame Still(string name)
        {
            string image = Path.Combine(output.DirectoryPath, name);
            File.WriteAllBytes(image, [3]);
            return new(name, 1, MediaFileStamp.Inspect(image)!, new string('A', 64));
        }
    }

    [Test]
    public async Task PairReadbackRefusesAnIdenticalReplacementAndUnknownEntries()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        using var output = Output.Select(temp.GetPath("take"), [temp.GetPath("source.sav")]);
        output.Create();
        string first = Path.Combine(output.DirectoryPath, "before.png");
        var pair = WritePair(output, "before.png");
        output.RequirePair(pair);
        string extra = Path.Combine(output.DirectoryPath, "other");
        File.WriteAllText(extra, "unexpected");
        await Assert.That(() => output.RequirePair(pair)).Throws<InvalidDataException>();
        File.Move(extra, temp.GetPath("other"));
        output.RequirePair(pair);
        File.Move(first, temp.GetPath("original"));
        File.Copy(temp.GetPath("original"), first);
        await Assert.That(() => output.RequirePair(pair)).Throws<InvalidDataException>();
    }

    private static WorkshopStillRecorder.Pair WritePair(Output output, string firstName)
    {
        string first = Path.Combine(output.DirectoryPath, firstName);
        string second = Path.Combine(output.DirectoryPath, "after.png");
        File.WriteAllBytes(first, [1]);
        File.WriteAllBytes(second, [2]);
        var a = MediaFileStamp.Inspect(first)!;
        var b = MediaFileStamp.Inspect(second)!;
        return new(1, 1, new("before.png", 1, a, new("a", "b")),
            new("after.png", 1, b, new("c", "d")), a, b);
    }
}
