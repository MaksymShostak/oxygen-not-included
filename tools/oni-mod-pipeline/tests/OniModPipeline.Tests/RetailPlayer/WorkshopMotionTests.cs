using System.Text;
using Recorder = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMotionRecorder;
using Readback = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMotionReadback;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopMotionTests
{
    private const long GiB = 1L << 30;

    [Test]
    public async Task MovieBudgetUsesFreeSpaceAfterLoadAndNeverExceedsTwelveGiB()
    {
        await Assert.That(Recorder.MovieBudget(30 * GiB)).IsEqualTo(12 * GiB);
        long afterLoad = 203 * GiB / 10;
        await Assert.That(Recorder.MovieBudget(afterLoad)).IsEqualTo(afterLoad - 9 * GiB);
        await Assert.That(Recorder.MovieBudget(11 * GiB)).IsEqualTo(2 * GiB);
        await Assert.That(() => Recorder.MovieBudget(11 * GiB - 1)).Throws<Recorder.SpaceException>();
    }

    [Test]
    public async Task DrainProtectsTheReserveWithoutReservingTheMaximumMovie()
    {
        Recorder.RequireReserve(11 * GiB - 710_749_798);
        Recorder.RequireReserve(8 * GiB + GiB / 4);
        await Assert.That(() => Recorder.RequireReserve(8 * GiB + GiB / 4 - 1)).Throws<Recorder.SpaceException>();
        await Assert.That(() => Recorder.RequireReserve(8 * GiB - 1)).Throws<Recorder.SpaceException>();
    }

    [Test]
    public async Task CaptureUsesOnlyTheSelectedWindowAndSilentLosslessVideo()
    {
        await Assert.That(() => Recorder.CaptureArguments(0)).Throws<InvalidDataException>();
        await Assert.That(() => Recorder.CaptureArguments(ulong.MaxValue)).Throws<InvalidDataException>();
        await Assert.That(string.Join(" ", Recorder.CaptureArguments(33165688))).IsEqualTo(
            "-hide_banner -n -v error -xerror -nostats -progress pipe:2 -f lavfi -i " +
            "gfxcapture=hwnd=33165688:capture_cursor=0:capture_border=0:display_border=1:max_framerate=24," +
            "hwdownload,format=bgra,format=bgr0 -map 0:v:0 -an -sn -dn -fps_mode passthrough " +
            "-enc_time_base 1:1000 -c:v ffv1 -pix_fmt bgr0 -f matroska pipe:1");
    }

    private static void Report(Recorder.Progress progress, string fields)
    {
        foreach (string line in fields.Split('\n')) progress.Accept(line);
    }

    private const string First = "frame=1\ndup_frames=0\ndrop_frames=0\nprogress=continue";
    private const string Final = "frame=3\ntotal_size=8442\ndup_frames=0\ndrop_frames=0\nprogress=end";

    [Test]
    public async Task OnlyCompleteAdvancesRefreshTheStallClockAndOnlyTheFinalSizeSettles()
    {
        var progress = new Recorder.Progress();
        Report(progress, First);
        var first = progress.Last;
        await Assert.That(first.Frames).IsEqualTo(1);
        Report(progress, First);
        Report(progress, "frame=2\ndup_frames=0\ndrop_frames=0");
        await Assert.That(progress.Last).IsSameReferenceAs(first);
        progress.Accept("progress=continue");
        await Assert.That(progress.Frames).IsEqualTo(2);
        await Assert.That(() => progress.RequireEnd(8442)).Throws<InvalidDataException>();
        Report(progress, Final);
        await Assert.That(progress.Frames).IsEqualTo(3);
        progress.RequireEnd(8442);
        await Assert.That(() => progress.RequireEnd(8441)).Throws<InvalidDataException>();
        await Assert.That(() => progress.Accept("frame=4")).Throws<InvalidDataException>();
    }

    [Test]
    public async Task RejectsMalformedRegressingOrLossyProgress()
    {
        foreach (string invalid in new[] { "encoder error", "frame=2\nframe=3", Final.Replace("frame=3", "frame=0"),
            Final.Replace("frame=3", "frame=?"), Final.Replace("dup_frames=0", "dup_frames=1"),
            Final.Replace("drop_frames=0", "drop_frames=1"), Final.Replace("progress=end", "progress=stop") })
        {
            var progress = new Recorder.Progress();
            Report(progress, First);
            await Assert.That(() => Report(progress, invalid)).Throws<InvalidDataException>();
        }
    }

    [Test]
    public async Task RequiresOneNativeVideoStreamWithEveryPacket()
    {
        const string video = """
            {"codec_type":"video","codec_name":"ffv1","width":1920,"height":1080,
             "pix_fmt":"bgr0","time_base":"1/1000","nb_read_packets":"3"}
            """;
        static void Check(string streams) => Readback.RequireStream(Encoding.UTF8.GetBytes(
            "{\"streams\":[" + streams + "],\"format\":{\"format_name\":\"matroska,webm\"}}"), 3);
        Check(video);
        foreach (string invalid in new[] { video + ",{\"codec_type\":\"audio\"}", video.Replace("\"3\"", "\"2\""),
            video.Replace("1920", "1280"), video.Replace("ffv1", "h264") })
            await Assert.That(() => Check(invalid)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task AllowsRepeatedPixelsButRequiresMotionAndStrictlyIncreasingTimestamps()
    {
        static string Frame(string pts, char pixel) => $"0, {pts}, {pts}, 42, 8294400, {new string(pixel, 64)}\n";
        string start = "#tb 0: 1/1000\n" + Frame("7", 'a') + Frame("49", 'a');
        static Readback.Timeline Read(string report) => Readback.ReadFrames(Encoding.UTF8.GetBytes(report), 3);
        var video = Read(start + Frame("141", 'b'));
        await Assert.That(video.Frames).IsEqualTo(3);
        await Assert.That(video.UniqueFrames).IsEqualTo(2);
        await Assert.That(video.FirstPtsMs).IsEqualTo(7L);
        await Assert.That(video.LastPtsMs).IsEqualTo(141L);
        await Assert.That(video.MaxGapMs).IsEqualTo(92L);
        foreach (string tail in new[] { "", Frame("49", 'b'), Frame("48", 'b'), Frame("141", 'a') })
            await Assert.That(() => Read(start + tail)).Throws<InvalidDataException>();
    }
}
