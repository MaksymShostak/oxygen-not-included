using System.Drawing;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using Recorder = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopStillRecorder;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopStillRecorderTests
{
    [Test]
    public async Task CallerCancellationStopsWorkButRevocationAlsoStopsExit()
    {
        using var caller = new CancellationTokenSource();
        using var revoked = new CancellationTokenSource();
        using var permit = new WorkshopPermitLifetime(caller.Token, revoked.Token, TimeSpan.FromMinutes(2));
        await using var hold = new WorkshopCaptureLifetime(permit.Work, CancellationToken.None,
            () => true, DateTime.UtcNow.AddMinutes(2), TimeSpan.FromMinutes(2));
        caller.Cancel();
        await Assert.That(permit.Work.IsCancellationRequested).IsTrue();
        await Assert.That(hold.Token.IsCancellationRequested).IsTrue();
        await Assert.That(permit.Exit.IsCancellationRequested).IsFalse();
        revoked.Cancel();
        await Assert.That(permit.Exit.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task StalledRecorderSettlesBeforePermitExpiry()
    {
        using var permit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var hold = new WorkshopCaptureLifetime(permit.Token, CancellationToken.None,
            () => true, DateTime.UtcNow.AddMinutes(2), TimeSpan.FromSeconds(30.5));
        hold.Check();
        var stalled = Task.Delay(Timeout.Infinite, hold.Token);
        await Task.WhenAny(stalled, Task.Delay(Timeout.Infinite, permit.Token));
        await Assert.That(stalled.IsCanceled).IsTrue();
        await Assert.That(permit.IsCancellationRequested).IsFalse();
    }

    [Test]
    public async Task RefusalBetweenEffectsBlocksTheNextLaunch()
    {
        using var permit = new CancellationTokenSource();
        bool connected = true;
        await using var hold = new WorkshopCaptureLifetime(permit.Token, CancellationToken.None,
            () => Volatile.Read(ref connected), DateTime.UtcNow.AddMinutes(2), TimeSpan.FromMinutes(2));
        hold.Check();
        Volatile.Write(ref connected, false);
        await Assert.That(hold.Check).Throws<OperationCanceledException>();
        await Assert.That(hold.Token.IsCancellationRequested).IsTrue();
    }

    [Test]
    public async Task CaptureHasOnlyAnExplicitWindowAndOneVideoOutput()
    {
        await Assert.That(() => Recorder.CaptureArguments(0)).Throws<InvalidDataException>();
        await Assert.That(string.Join(" ", Recorder.CaptureArguments(123456))).IsEqualTo(
            "-nostdin -hide_banner -n -v error -xerror -nostats -progress pipe:2 -f lavfi -i " +
            "gfxcapture=hwnd=123456:capture_cursor=0:capture_border=0:display_border=1,hwdownload,format=bgra,format=rgb24 " +
            "-map 0:v:0 -an -frames:v 1 -c:v png -f image2pipe pipe:1");
    }

    [Test]
    public async Task OnlyTheFinalProgressBlockCanConfirmTheWrittenImage()
    {
        const string first = "frame=0\ntotal_size=0\nprogress=continue\n";
        const string last = "frame=1\nfps=0.00\ntotal_size=37489\nprogress=end\n";
        Recorder.RequireProgress(first + last, 37489);
        foreach (string invalid in new[] { first, last.Replace("37489", "37488"), last.Replace("frame=1", "frame=2"),
            "encoder error\n" + last, last.Replace("end", "continue") + "progress=end\n", last + "unexpected\n" })
            await Assert.That(() => Recorder.RequireProgress(invalid, 37489)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task AllStreamsMustDescribeOneNativePng()
    {
        const string video = """{"codec_type":"video","codec_name":"png","width":6,"height":3,"pix_fmt":"rgb24","nb_read_frames":"1","nb_read_packets":"1"}""";
        static void Check(string streams) => Recorder.RequireStream("{\"streams\":[" + streams + "]}", 6, 3);
        Check(video);
        foreach (string invalid in new[] { "", video + ",{\"codec_type\":\"audio\"}", video.Replace(":6", ":5"),
            video.Replace(":3", ":4"), video.Replace("png", "mjpeg"), video.Replace("\"1\"", "\"2\"") })
            await Assert.That(() => Check(invalid)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task SceneDecodeRequiresOneEntireNativeRgbFrame()
    {
        string packet = $"0, 0, 0, 1, 54, {new string('a', 64)}\n";
        await Assert.That(Recorder.ReadSceneHash("#format: frame checksums\n" + packet, 6, 3))
            .IsEqualTo(new string('A', 64));
        foreach (string invalid in new[] { "", packet + packet, "1" + packet[1..], packet.Replace("54", "53"),
            packet.Replace('a', 'x'), packet[..^2] })
            await Assert.That(() => Recorder.ReadSceneHash(invalid, 6, 3)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task DecodeMustCoverBothDistinctClientFieldsExactlyOnce()
    {
        Rectangle lower = new(0, 0, 2, 1), upper = new(3, 1, 3, 2);
        var layout = new Recorder.Layout(6, 3, lower, upper);
        await Assert.That(layout.Graph).IsEqualTo(
            "[0:v:0]format=rgb24,split=2[a][b];[a]crop=2:1:0:0[minimum];[b]crop=3:2:3:1[maximum]");
        string first = $"0, 0, 0, 1, 6, {new string('a', 64)}\n";
        string second = $"1, 0, 0, 1, 18, {new string('b', 64)}\n";
        var fields = layout.ReadHashes("#format: frame checksums\n" + second + first);
        await Assert.That(fields.Minimum).IsEqualTo(new string('A', 64));
        await Assert.That(fields.Maximum).IsEqualTo(new string('B', 64));
        foreach (string invalid in new[] { first, first + first, first + second + first,
            first + second.Replace("18,", "12,"), first + second.Replace('b', 'x') })
            await Assert.That(() => layout.ReadHashes(invalid)).Throws<InvalidDataException>();
        foreach (var bad in new[] { lower, new Rectangle(-1, 0, 1, 1), new Rectangle(2, 1, int.MaxValue, 1),
            Rectangle.Empty, new Rectangle(3, 2, 3, 2) })
            await Assert.That(() => new Recorder.Layout(6, 3, lower, bad)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task DifferentFilesOrOneChangedFieldCannotStandInForTwoEdits()
    {
        var before = new Recorder.Fields("A", "B");
        before.RequireBothChanged(new("C", "D"));
        foreach (var stale in new[] { before, new Recorder.Fields("C", "B"), new Recorder.Fields("A", "D") })
            await Assert.That(() => before.RequireBothChanged(stale)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task PrivateOutputMustBeEmptyAndSeparateFromTheTools()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows drive paths.");
        using var temp = new TemporaryDirectory();
        string tools = Directory.CreateDirectory(temp.GetPath("bin")).FullName;
        string output = Directory.CreateDirectory(temp.GetPath("stills")).FullName;
        Recorder.RequireDestination(tools, output);
        await Assert.That(() => Recorder.RequireDestination(tools, tools)).Throws<InvalidDataException>();
        string nested = Directory.CreateDirectory(Path.Combine(tools, "stills")).FullName;
        await Assert.That(() => Recorder.RequireDestination(tools, nested)).Throws<InvalidDataException>();
        File.WriteAllText(Path.Combine(output, "previous"), "spent");
        await Assert.That(() => Recorder.RequireDestination(tools, output)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task ReopeningAnIdenticalCopyIsNotReadbackOfTheCreatedFile()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("after.png");
        MediaFileStamp original;
        using (var output = Recorder.Reserve(path))
        {
            output.Write([1, 2, 3]);
            original = MediaFileStamp.Read(output, path);
        }
        using (var input = File.OpenRead(path)) Recorder.RequireUnchanged(input, original);
        string moved = temp.GetPath("original.png");
        File.Move(path, moved);
        File.Copy(moved, path);
        using var replacement = File.OpenRead(path);
        await Assert.That(MediaFileStamp.Read(replacement, path).Sha256).IsEqualTo(original.Sha256);
        await Assert.That(() => Recorder.RequireUnchanged(replacement, original)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task ExistingOutputIsNeverTruncatedAndLostEndChunkIsRefused()
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("Requires Windows file identities.");
        using var temp = new TemporaryDirectory();
        string path = temp.GetPath("before.png");
        using (var reserved = Recorder.Reserve(path))
        {
            reserved.Write([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0]);
            await Assert.That(() => Recorder.RequireEnd(reserved)).Throws<InvalidDataException>();
        }
        await Assert.That(() => Recorder.Reserve(path)).Throws<IOException>();
        await Assert.That(new FileInfo(path).Length).IsEqualTo(12L);
    }
}
