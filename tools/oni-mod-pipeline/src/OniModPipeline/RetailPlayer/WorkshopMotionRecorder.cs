using System.Diagnostics;
using System.Globalization;
using System.Text;
using CaptureCommands = MaksymShostak.OniModPipeline.RetailPlayer.RetailAttemptLease.MediaRecovery.CaptureCommands;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One uncut private source inside the caller's window, permit and pinned tool lifetime.</summary>
internal sealed class WorkshopMotionRecorder : IAsyncDisposable
{
    internal const string FileName = "delivery-uncut.mkv";
    private const long GiB = 1L << 30;
    private const long MovieLimit = 12 * GiB;
    private const long Reserve = 8 * GiB;
    private const long Stills = GiB;
    // The measured 1080p haul used 710,749,798 bytes. Admit roughly three such takes.
    private const long NominalMovie = 2 * GiB;
    internal const string SpaceRequirement = "Allow at least 11 GiB free on the private output drive before launch and after ONI loads (2 GiB movie, 1 GiB stills, 8 GiB reserve).";
    internal sealed class SpaceException(string message) : IOException(message) { }
    private static readonly TimeSpan Startup = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(5);

    // Progress is a lagging observation, never the presentation timestamp of a game event.
    internal sealed record Marker(int Step, long HostTicks, int ReportedFrames, long ProgressTicks);
    internal sealed record Evidence(string Name, long Size, MediaFileStamp Stamp, long HostFrequency,
        long StartTicks, long StopRequestTicks, Marker[] Markers, WorkshopMotionReadback.Timeline Video)
        : WorkshopStillRecorder.IStill;

    private readonly CaptureCommands commands;
    private readonly string encoder, probe;
    private readonly FileStream output;
    private readonly Process process;
    private readonly CancellationTokenSource stop;
    private readonly Task drain;
    private readonly List<Marker> markers = [];
    private readonly Progress progress = new();
    private long started, requested;

    /// <summary>The operator retains this read handle from readback through exit and reconciliation.</summary>
    internal sealed class Pin : IDisposable
    {
        private FileStream? file;
        private MediaFileStamp? verified;

        internal async Task<FileStream> OpenAsync(string path, MediaFileStamp stamp, CancellationToken token)
        {
            if (file != null) throw new InvalidOperationException("Workshop movie already opened.");
            SmokeWorkspace.CheckPath(path);
            file = File.OpenRead(path);
            if (await WorkshopMotionReadback.StampAsync(file, token) != stamp)
                throw new InvalidDataException("Workshop motion source changed before readback.");
            verified = stamp;
            return file;
        }

        internal void RequireCurrent(Evidence? movie)
        {
            if (file == null || !file.CanRead || movie == null || movie.Stamp != verified ||
                movie.Name != FileName || movie.Size != file.Length ||
                MediaFileStamp.RequireIdentity(file, file.Name) != movie.Stamp.Identity)
                throw new InvalidDataException("Workshop movie changed after readback.");
        }

        public void Dispose() => file?.Dispose();
    }

    internal static long RequireSpace(string root) =>
        MovieBudget(new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace);

    internal static long MovieBudget(long available)
    {
        if (available < Reserve + Stills + NominalMovie)
            throw new SpaceException($"Only {available:N0} bytes available. " + SpaceRequirement);
        return Math.Min(MovieLimit, available - Reserve - Stills);
    }

    internal static void RequireReserve(long available)
    {
        // Leave 256 MiB for concurrent stills and writes between free-space observations.
        if (available < Reserve + GiB / 4)
            throw new SpaceException($"Workshop motion stopped with {available:N0} bytes free to protect the 8 GiB reserve. Free more space on the private output drive before retrying.");
    }

    internal static string[] CaptureArguments(ulong handle)
    {
        if (handle == 0 || handle > long.MaxValue) throw new InvalidDataException("Invalid capture window.");
        return ["-hide_banner", "-n", "-v", "error", "-xerror", "-nostats", "-progress", "pipe:2",
            "-f", "lavfi", "-i", "gfxcapture=hwnd=" + handle.ToString(CultureInfo.InvariantCulture) +
            ":capture_cursor=0:capture_border=0:display_border=1:max_framerate=24,hwdownload,format=bgra,format=bgr0",
            "-map", "0:v:0", "-an", "-sn", "-dn", "-fps_mode", "passthrough", "-enc_time_base", "1:1000",
            "-c:v", "ffv1", "-pix_fmt", "bgr0", "-f", "matroska", "pipe:1"];
    }

    internal static async Task<WorkshopMotionRecorder> StartAsync(WorkshopMediaWindow window, string encoder,
        string probe, string root, CaptureCommands commands)
    {
        if (window.Width != 1920 || window.Height != 1080)
            throw new InvalidDataException("Expected native 1920 by 1080 workshop motion.");
        long budget = RequireSpace(root);
        var start = WorkshopMediaChild.StartInfo(encoder, CaptureArguments(window.Handle), commands.Capture.Token);
        start.RedirectStandardInput = true;
        var recorder = new WorkshopMotionRecorder(encoder, probe, start, root, commands, budget);
        try
        {
            await recorder.WaitForFramesAsync(1);
            recorder.RequireRecording();
            return recorder;
        }
        catch
        {
            await recorder.DisposeAsync();
            throw;
        }
    }

    private WorkshopMotionRecorder(string encoder, string probe, ProcessStartInfo start, string root, CaptureCommands commands, long budget)
    {
        this.encoder = encoder;
        this.probe = probe;
        this.commands = commands;
        output = commands.ReserveOutput(Path.Combine(root, FileName));
        process = new Process { StartInfo = start };
        stop = CancellationTokenSource.CreateLinkedTokenSource(commands.Capture.Token);
        drain = RecordAsync(budget);
    }

    private async Task RecordAsync(long budget)
    {
        using var peer = new WorkshopMediaChild.WindowsPeer(process);
        using var status = new MemoryStream();
        var drive = new DriveInfo(Path.GetPathRoot(output.Name)!);
        long checkedAt = 0, checkedBytes = 0;
        int offset = 0, scanned = 0;
        commands.StartRecorder(() =>
        {
            started = Stopwatch.GetTimestamp();
            return process.Start();
        });
        await WorkshopMediaChild.DrainAsync(peer, output, budget, status, 1 << 20, stop.Token, commands.Custody, Observe);
        if (requested == 0 || offset != status.Length) throw new InvalidDataException("Unexpected end of workshop recording.");
        progress.RequireEnd(output.Length);

        void Observe()
        {
            if (checkedAt == 0 || output.Position - checkedBytes >= (64L << 20) ||
                Stopwatch.GetElapsedTime(checkedAt) >= TimeSpan.FromSeconds(1))
            {
                RequireReserve(drive.AvailableFreeSpace);
                checkedBytes = output.Position;
                checkedAt = Stopwatch.GetTimestamp();
            }
            byte[] data = status.GetBuffer();
            while (scanned < status.Length)
            {
                if (data[scanned++] != '\n') continue;
                progress.Accept(Encoding.UTF8.GetString(data, offset, scanned - offset).TrimEnd('\r', '\n'));
                offset = scanned;
            }
            if (Volatile.Read(ref requested) == 0)
            {
                if (progress.Ended) throw new InvalidDataException("Workshop recorder stopped early.");
                RequireRecent();
            }
        }
    }

    private void RequireRecent()
    {
        long last = progress.Last.Ticks;
        if (Stopwatch.GetElapsedTime(last == 0 ? started : last) > (last == 0 ? Startup : Stall))
            throw new TimeoutException("Workshop recorder stopped advancing.");
    }

    internal void RequireRecording()
    {
        commands.Capture.Check();
        if (drain.IsCompleted) drain.GetAwaiter().GetResult();
        if (drain.IsCompleted || process.HasExited || requested != 0 || progress.Frames == 0)
            throw new InvalidOperationException("Workshop motion is not recording.");
        RequireRecent();
    }

    internal void Mark(int step)
    {
        RequireRecording();
        if (step != markers.Count + 5 || step > 18) throw new InvalidDataException("Unexpected workshop motion step.");
        var last = progress.Last;
        markers.Add(new(step, Stopwatch.GetTimestamp(), last.Frames, last.Ticks));
    }

    private async Task WaitForFramesAsync(int minimum)
    {
        while (progress.Frames < minimum)
        {
            if (drain.IsCompleted)
            {
                await drain;
                throw new InvalidDataException("Insufficient workshop motion.");
            }
            await Task.Delay(25, stop.Token);
        }
    }

    internal async Task<Evidence> FinishAsync(Pin pin)
    {
        RequireRecording();
        if (markers.Count != 14) throw new InvalidDataException("Missing workshop motion observations.");
        // Hold the final scene through more than one progress interval before the sole stdin write.
        await Task.Delay(TimeSpan.FromSeconds(1.25), stop.Token);
        await WaitForFramesAsync(progress.Frames + 2);
        RequireRecording();
        stop.CancelAfter(Stall);
        Volatile.Write(ref requested, Stopwatch.GetTimestamp());
        process.StandardInput.Write('q');
        process.StandardInput.Flush();
        await drain;
        commands.Capture.Check();
        output.Flush(true);
        string path = output.Name;
        RequireReserve(new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace);
        var stamp = await WorkshopMotionReadback.StampAsync(output, commands.Capture.Token);
        output.Dispose();
        commands.Capture.Check();
        var input = await pin.OpenAsync(path, stamp, commands.Capture.Token);
        var timeline = await WorkshopMotionReadback.VerifyAsync(encoder, probe, input, stamp, progress.Frames, commands);
        return new(FileName, input.Length, stamp, Stopwatch.Frequency, started, requested, markers.ToArray(), timeline);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            stop.Cancel();
            try { await drain; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
        finally
        {
            stop.Dispose();
            process.Dispose();
            output.Dispose();
        }
    }

    /// <summary>One producer publishes only complete positive frame advances to the command side.</summary>
    internal sealed class Progress
    {
        internal sealed record Sample(int Frames, long Ticks);
        internal volatile Sample Last = new(0, 0);
        internal int Frames => Last.Frames;
        internal bool Ended { get; private set; }
        private readonly Dictionary<string, string> block = new(StringComparer.Ordinal);

        internal void Accept(string line)
        {
            int split = line.IndexOf('=');
            if (Ended || split <= 0 || !block.TryAdd(line[..split], line[(split + 1)..]))
                throw new InvalidDataException("Malformed workshop motion progress.");
            switch (line[..split])
            {
                case "progress":
                    if (block["progress"] is not ("continue" or "end") ||
                        !int.TryParse(block.GetValueOrDefault("frame"), NumberStyles.None, CultureInfo.InvariantCulture, out int frames) ||
                        frames < Frames || block.GetValueOrDefault("dup_frames") != "0" || block.GetValueOrDefault("drop_frames") != "0")
                        throw new InvalidDataException("Unexpected workshop motion progress.");
                    if (frames > Frames) Last = new(frames, Stopwatch.GetTimestamp());
                    Ended = block["progress"] == "end";
                    if (!Ended) block.Clear();
                    break;
                case "frame" or "fps" or "stream_0_0_q" or "bitrate" or "total_size" or "out_time_us" or
                    "out_time_ms" or "out_time" or "dup_frames" or "drop_frames" or "speed":
                    break;
                default:
                    throw new InvalidDataException("Unexpected workshop recorder diagnostic.");
            }
        }

        internal void RequireEnd(long bytes)
        {
            if (!Ended || Frames == 0 || bytes <= 0 || block.GetValueOrDefault("total_size") != bytes.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("Workshop motion encoder did not settle.");
        }
    }
}
