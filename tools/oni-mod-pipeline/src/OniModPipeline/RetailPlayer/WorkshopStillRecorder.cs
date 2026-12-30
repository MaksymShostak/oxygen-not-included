using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Private CHECK-01 stills. Only a settled pair is returned. Unfinished attempts remain spent.</summary>
internal static class WorkshopStillRecorder
{
    private const string Encoder = "3AB4A9C404504EBFF6662D6A48661DB952F88EE7FB7D5949A711CAD7A763B2CF";
    private const string Probe = "FF181A5B52664AAE7A9F673C3A718440706B33511E8A3E38064FF4F21F1A7BED";
    private const int TextLimit = 65536;

    internal interface IStill
    {
        string Name { get; }
        long Size { get; }
        MediaFileStamp Stamp { get; }
    }

    internal sealed record Frame(string Name, long Size, MediaFileStamp Stamp, Fields RgbSha256) : IStill;
    internal sealed record SceneFrame(string Name, long Size, MediaFileStamp Stamp, string RgbSha256) : IStill;
    internal sealed record Pair(int Width, int Height, Frame Before, Frame After, MediaFileStamp Ffmpeg, MediaFileStamp Ffprobe,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SceneFrame? Scene = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SceneFrame? Delivery = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkshopMotionRecorder.Evidence? Movie = null);

    /// <summary>Both field regions must change. Only visual review can establish readable values and ordinary colour.</summary>
    internal sealed record Fields(string Minimum, string Maximum)
    {
        internal void RequireBothChanged(Fields edited)
        {
            if (Minimum == edited.Minimum || Maximum == edited.Maximum)
                throw new InvalidDataException("Stale workshop field pixels.");
        }
    }

    /// <summary>
    /// The caller supplies a held scene, an empty private output directory outside protected trees,
    /// top-left client coordinates and one acknowledged edit at the same layout under the host deadline.
    /// </summary>
    internal static async Task<Pair> CaptureAsync(WorkshopMediaWindow window, string recorderDirectory,
        string attemptDirectory, bool proofOfConcept, Func<Task<WorkshopBinEvidence>> prepareAndHold, Func<Task> editAndHold,
        RetailAttemptLease.MediaRecovery.CaptureCommands commands, Func<Task>? holdDelivery = null, Func<Task>? confirmDelivery = null,
        WorkshopMotionRecorder.Pin? movie = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var lifetime = commands.Capture;
        Check();
        int width = window.Width, height = window.Height;
        // Allow filter bytes, compression overhead and chunk headers even for incompressible RGB.
        long maxPngBytes = checked(6L * width * height + 65536);
        string tools = RequireDirectory(recorderDirectory), root = attemptDirectory;
        RequireDestination(tools, root);
        string encoder = Path.Combine(tools, "ffmpeg.exe"), probe = Path.Combine(tools, "ffprobe.exe");
        using var ffmpeg = OpenPhysical(encoder);
        using var ffprobe = OpenPhysical(probe);
        var (encoderStamp, probeStamp) = VerifyTools(ffmpeg, ffprobe);

        string original = Path.Combine(root, "scene.png");
        using var sceneOutput = proofOfConcept ? commands.ReserveOutput(original) : null;
        var sceneStamp = sceneOutput == null ? null : await WriteAsync(sceneOutput);
        using var sceneInput = sceneStamp == null ? null : OpenPhysical(original);
        SceneFrame? scene = null;
        if (sceneInput != null)
        {
            string decoded = await DecodeAsync(sceneInput, sceneStamp!, ["-map", "0:v:0"]);
            scene = new("scene.png", sceneInput.Length, sceneStamp!, ReadSceneHash(decoded, width, height));
        }

        Check();
        await using var motion = movie == null ? null :
            await WorkshopMotionRecorder.StartAsync(window, encoder, probe, root, commands);
        commands.Motion = motion;
        var view = await prepareAndHold();
        Check();
        var layout = new Layout(width, height, view.Minimum, view.Maximum);
        string first = Path.Combine(root, "before.png"), second = Path.Combine(root, "after.png");
        using var beforeOutput = commands.ReserveOutput(first);
        using var afterOutput = commands.ReserveOutput(second);
        var beforeStamp = await WriteAsync(beforeOutput);
        using var beforeInput = OpenPhysical(first);
        var before = await VerifyAsync(beforeInput, beforeStamp);
        Check();
        await editAndHold();
        Check();
        var afterStamp = await WriteAsync(afterOutput);
        using var afterInput = OpenPhysical(second);
        var after = await VerifyAsync(afterInput, afterStamp);
        before.RgbSha256.RequireBothChanged(after.RgbSha256);
        if (scene != null) RequireUnchanged(sceneInput!, scene.Stamp);
        RequireUnchanged(beforeInput, beforeStamp);
        RequireUnchanged(afterInput, afterStamp);
        Check();
        SceneFrame? delivery = null;
        if (holdDelivery != null)
        {
            await holdDelivery();
            Check();
            const string name = "02-delivery.png";
            string path = Path.Combine(root, name);
            using var output = commands.ReserveOutput(path);
            var stamp = await WriteAsync(output);
            using var input = OpenPhysical(path);
            string decoded = await DecodeAsync(input, stamp, ["-map", "0:v:0"]);
            delivery = new(name, input.Length, stamp, ReadSceneHash(decoded, width, height));
            RequireUnchanged(input, stamp);
            Check();
            await confirmDelivery!();
            RequireUnchanged(input, stamp);
            Check();
        }
        // The last confirmed haul has settled. Only stop, drain and readback remain.
        commands.Motion = null;
        var evidence = motion == null ? null : await motion.FinishAsync(movie!);
        return new(width, height, before, after, encoderStamp, probeStamp, scene, delivery, evidence);

        void Check()
        {
            lifetime.Check();
            window.RequireCurrent();
            lifetime.Check();
        }

        async Task<MediaFileStamp> WriteAsync(FileStream output)
        {
            Check();
            await EncodeAsync(encoder, window.Handle, output, maxPngBytes, commands);
            Check();
            output.Flush(true);
            RequireEnd(output);
            var expected = MediaFileStamp.Read(output, output.Name);
            // Readers need a write-denying read handle. Bind the reopen to this exclusive creation.
            output.Dispose();
            return expected;
        }

        async Task<Frame> VerifyAsync(FileStream file, MediaFileStamp expected)
        {
            string decoded = await DecodeAsync(file, expected,
                ["-filter_complex", layout.Graph, "-map", "[minimum]", "-map", "[maximum]"]);
            return new(Path.GetFileName(file.Name), file.Length, expected, layout.ReadHashes(decoded));
        }

        async Task<string> DecodeAsync(FileStream file, MediaFileStamp expected, string[] mapping)
        {
            RequireUnchanged(file, expected);
            string metadata = await RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file",
                "-count_frames", "-count_packets", "-show_streams", "-of", "json", "-i", file.Name]);
            RequireStream(metadata, width, height);
            return await RunAsync(encoder, ["-nostdin", "-v", "error", "-xerror", "-err_detect",
                "crccheck+explode", "-protocol_whitelist", "file", "-i", file.Name, .. mapping,
                "-an", "-c:v", "rawvideo", "-pix_fmt", "rgb24",
                "-f", "framehash", "-hash", "sha256", "pipe:1"]);
        }

        async Task<string> RunAsync(string program, string[] arguments)
        {
            Check();
            using var output = new MemoryStream();
            string error = await WorkshopMediaChild.RunAsync(program, arguments, output, TextLimit, TextLimit, commands);
            Check();
            if (!string.IsNullOrWhiteSpace(error))
                throw new InvalidDataException("Workshop still readback failed.");
            return System.Text.Encoding.UTF8.GetString(output.ToArray());
        }
    }

    /// <summary>Inspect the exact encoder and probe without executing either or authorizing later use.</summary>
    internal static void RequireTools(string directory)
    {
        string tools = RequireDirectory(directory);
        using var ffmpeg = OpenPhysical(Path.Combine(tools, "ffmpeg.exe"));
        using var ffprobe = OpenPhysical(Path.Combine(tools, "ffprobe.exe"));
        VerifyTools(ffmpeg, ffprobe);
    }

    private static (MediaFileStamp, MediaFileStamp) VerifyTools(FileStream ffmpeg, FileStream ffprobe)
    {
        var encoder = MediaFileStamp.Read(ffmpeg, ffmpeg.Name);
        var probe = MediaFileStamp.Read(ffprobe, ffprobe.Name);
        if (encoder.Sha256 != Encoder || probe.Sha256 != Probe)
            throw new InvalidDataException("Unqualified workshop recorder binaries.");
        return (encoder, probe);
    }

    /// <summary>Reserve a dedicated directory for this pair, separate from the verified installation.</summary>
    internal static void RequireDestination(string tools, string root)
    {
        RequireDirectory(root);
        if (SmokeWorkspace.Within(root, tools) || SmokeWorkspace.Within(tools, root) ||
            Directory.EnumerateFileSystemEntries(root).Any())
            throw new InvalidDataException("An empty, separate workshop output directory is required.");
    }

    private static string RequireDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetFullPath(path) != path)
            throw new InvalidDataException("A physical absolute workshop directory is required.");
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            throw new InvalidDataException("A local recorder and attempt are required.");
        SmokeWorkspace.CheckPath(path);
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        return path;
    }

    private static FileStream OpenPhysical(string path)
    {
        SmokeWorkspace.CheckPath(path);
        return File.OpenRead(path);
    }

    internal static void RequireUnchanged(FileStream file, MediaFileStamp expected)
    {
        if (MediaFileStamp.Read(file, file.Name) != expected)
            throw new InvalidDataException("A workshop still changed after capture.");
    }

    internal static FileStream Reserve(string path)
    {
        SmokeWorkspace.CheckPath(path);
        var file = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            MediaFileStamp.RequireIdentity(file, path);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    // Some decoders can return a complete frame before encountering a missing terminal chunk.
    internal static void RequireEnd(FileStream file)
    {
        Span<byte> end = stackalloc byte[12];
        if (file.Length < end.Length) throw new InvalidDataException("Incomplete PNG.");
        file.Seek(-end.Length, SeekOrigin.End);
        file.ReadExactly(end);
        if (!end.SequenceEqual(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 }))
            throw new InvalidDataException("Missing terminal PNG chunk.");
    }

    internal static void RequireStream(string metadata, int width, int height)
    {
        using var json = JsonDocument.Parse(metadata);
        var streams = json.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() != 1) throw new InvalidDataException("Expected one still stream.");
        var video = streams[0];
        if (video.GetProperty("codec_type").GetString() != "video" || video.GetProperty("codec_name").GetString() != "png" ||
            video.GetProperty("width").GetInt32() != width || video.GetProperty("height").GetInt32() != height ||
            video.GetProperty("pix_fmt").GetString() != "rgb24" || video.GetProperty("nb_read_frames").GetString() != "1" ||
            video.GetProperty("nb_read_packets").GetString() != "1")
            throw new InvalidDataException("Expected a single native RGB PNG frame.");
    }

    /// <summary>One fixed crop per edited control. Hash raw RGB packets independently, without a frame limit on decode.</summary>
    internal sealed class Layout
    {
        private readonly long minimumBytes, maximumBytes;
        internal string Graph { get; }

        internal Layout(int width, int height, Rectangle minimum, Rectangle maximum)
        {
            bool Inside(Rectangle r) => r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
                r.X <= width - r.Width && r.Y <= height - r.Height;
            if (width <= 0 || height <= 0 || !Inside(minimum) || !Inside(maximum) || minimum.IntersectsWith(maximum))
                throw new InvalidDataException("Expected two distinct client fields.");
            minimumBytes = checked(3L * minimum.Width * minimum.Height);
            maximumBytes = checked(3L * maximum.Width * maximum.Height);
            static string Crop(Rectangle r) => FormattableString.Invariant($"crop={r.Width}:{r.Height}:{r.X}:{r.Y}");
            Graph = $"[0:v:0]format=rgb24,split=2[a][b];[a]{Crop(minimum)}[minimum];[b]{Crop(maximum)}[maximum]";
        }

        internal Fields ReadHashes(string text)
        {
            var hashes = ReadPackets(text, minimumBytes, maximumBytes);
            return new(hashes[0], hashes[1]);
        }
    }

    internal static string ReadSceneHash(string text, int width, int height) =>
        ReadPackets(text, checked(3L * width * height))[0];

    private static string[] ReadPackets(string text, params long[] sizes)
    {
        var hashes = new string[sizes.Length];
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('#')) continue;
            string[] cells = line.Split(',', StringSplitOptions.TrimEntries);
            if (cells.Length != 6 || cells[0] is not ("0" or "1"))
                throw new InvalidDataException("Unexpected workshop decode output.");
            int index = cells[0][0] - '0';
            if (index >= sizes.Length || hashes[index] != null || cells[4] != sizes[index].ToString(CultureInfo.InvariantCulture) ||
                cells[5].Length != 64 || !cells[5].All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Unexpected workshop packet.");
            hashes[index] = cells[5].ToUpperInvariant();
        }
        if (hashes.Any(hash => hash == null)) throw new InvalidDataException("Missing workshop pixels.");
        return hashes;
    }

    internal static string[] CaptureArguments(ulong handle)
    {
        if (handle == 0 || handle > long.MaxValue) throw new InvalidDataException("Invalid capture window.");
        return ["-nostdin", "-hide_banner", "-n", "-v", "error", "-xerror", "-nostats", "-progress", "pipe:2",
            "-f", "lavfi", "-i", "gfxcapture=hwnd=" + handle.ToString(CultureInfo.InvariantCulture) +
            ":capture_cursor=0:capture_border=0:display_border=1,hwdownload,format=bgra,format=rgb24",
            "-map", "0:v:0", "-an", "-frames:v", "1", "-c:v", "png", "-f", "image2pipe", "pipe:1"];
    }

    /// <summary>FFmpeg shares stderr with progress. Reject diagnostics and require a complete final block.</summary>
    internal static void RequireProgress(string report, long bytes)
    {
        var block = new Dictionary<string, string>(StringComparer.Ordinal);
        bool ended = false;
        foreach (var line in report.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int split = line.IndexOf('=');
            if (ended || split <= 0 || !block.TryAdd(line[..split], line[(split + 1)..]))
                throw new InvalidDataException("Malformed workshop recorder progress.");
            switch (line[..split])
            {
                case "progress":
                    if (block["progress"] == "end" && block.GetValueOrDefault("frame") == "1" &&
                        bytes > 0 && block.GetValueOrDefault("total_size") == bytes.ToString(CultureInfo.InvariantCulture))
                        ended = true;
                    else if (block["progress"] != "continue")
                        throw new InvalidDataException("Unexpected workshop recorder frame or size.");
                    block.Clear();
                    break;
                case "frame" or "fps" or "stream_0_0_q" or "bitrate" or "total_size" or "out_time_us" or
                    "out_time_ms" or "out_time" or "dup_frames" or "drop_frames" or "speed":
                    break;
                default:
                    throw new InvalidDataException("Unexpected workshop recorder diagnostic.");
            }
        }
        if (!ended) throw new InvalidDataException("Workshop still encoder did not settle.");
    }

    private static async Task EncodeAsync(string encoder, ulong handle, FileStream output, long limit,
        RetailAttemptLease.MediaRecovery.CaptureCommands commands)
    {
        string progress = await WorkshopMediaChild.RunAsync(encoder, CaptureArguments(handle), output,
            limit, TextLimit, commands);
        RequireProgress(progress, output.Length);
    }
}
