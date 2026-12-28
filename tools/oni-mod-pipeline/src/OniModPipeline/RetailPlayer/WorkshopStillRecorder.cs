using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Processes;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Private CHECK-01 stills. Only a settled pair is returned. Unfinished attempts remain spent.</summary>
internal static class WorkshopStillRecorder
{
    private const string Encoder = "3AB4A9C404504EBFF6662D6A48661DB952F88EE7FB7D5949A711CAD7A763B2CF";
    private const string Probe = "FF181A5B52664AAE7A9F673C3A718440706B33511E8A3E38064FF4F21F1A7BED";
    private const int TextLimit = 65536;

    internal sealed record Frame(string Name, long Size, MediaFileStamp Stamp, Fields RgbSha256);
    internal sealed record Pair(int Width, int Height, Frame Before, Frame After, MediaFileStamp Ffmpeg, MediaFileStamp Ffprobe);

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
        string attemptDirectory, Rectangle minimum, Rectangle maximum, Func<CancellationToken, Task> editAndHold,
        CancellationToken deadline)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!deadline.CanBeCanceled) throw new ArgumentException("A host deadline is required.", nameof(deadline));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(deadline, window.Lost);
        CancellationToken token = lifetime.Token;
        Check();
        int width = window.Width, height = window.Height;
        var layout = new Layout(width, height, minimum, maximum);
        string tools = RequireDirectory(recorderDirectory), root = attemptDirectory;
        RequireDestination(tools, root);
        string encoder = Path.Combine(tools, "ffmpeg.exe"), probe = Path.Combine(tools, "ffprobe.exe");
        using var ffmpeg = OpenPhysical(encoder);
        using var ffprobe = OpenPhysical(probe);
        var encoderStamp = MediaFileStamp.Read(ffmpeg, encoder);
        var probeStamp = MediaFileStamp.Read(ffprobe, probe);
        if (encoderStamp.Sha256 != Encoder || probeStamp.Sha256 != Probe)
            throw new InvalidDataException("Unqualified workshop recorder binaries.");

        string first = Path.Combine(root, "before.png"), second = Path.Combine(root, "after.png");
        Check();
        using var beforeOutput = Reserve(first);
        using var afterOutput = Reserve(second);
        var beforeStamp = await WriteAsync(beforeOutput);
        using var beforeInput = OpenPhysical(first);
        var before = await VerifyAsync(beforeInput, beforeStamp);
        Check();
        await editAndHold(token);
        Check();
        var afterStamp = await WriteAsync(afterOutput);
        using var afterInput = OpenPhysical(second);
        var after = await VerifyAsync(afterInput, afterStamp);
        before.RgbSha256.RequireBothChanged(after.RgbSha256);
        RequireUnchanged(beforeInput, beforeStamp);
        RequireUnchanged(afterInput, afterStamp);
        Check();
        return new(width, height, before, after, encoderStamp, probeStamp);

        void Check()
        {
            token.ThrowIfCancellationRequested();
            window.RequireCurrent();
            token.ThrowIfCancellationRequested();
        }

        async Task<MediaFileStamp> WriteAsync(FileStream output)
        {
            Check();
            await EncodeAsync(encoder, window.Handle, output, layout.MaxPngBytes, token);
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
            RequireUnchanged(file, expected);
            string metadata = await RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file",
                "-count_frames", "-count_packets", "-show_streams", "-of", "json", "-i", file.Name]);
            RequireStream(metadata, width, height);
            string decoded = await RunAsync(encoder, ["-nostdin", "-v", "error", "-xerror", "-err_detect",
                "crccheck+explode", "-protocol_whitelist", "file", "-i", file.Name, "-filter_complex", layout.Graph,
                "-map", "[minimum]", "-map", "[maximum]", "-an", "-c:v", "rawvideo", "-pix_fmt", "rgb24",
                "-f", "framehash", "-hash", "sha256", "pipe:1"]);
            return new(Path.GetFileName(file.Name), file.Length, expected, layout.ReadHashes(decoded));
        }

        async Task<string> RunAsync(string program, string[] arguments)
        {
            Check();
            // The Windows child environment omits null-valued entries. Empty FFREPORT would enable logging.
            var environment = new Dictionary<string, string> { ["FFREPORT"] = null! };
            var result = await new ExternalProcessRunner().RunAsync(new ProcessRequest(program, arguments, tools,
                environment, OutputLimitCharacters: TextLimit), token);
            Check();
            if (result.ExitCode != 0 || !string.IsNullOrWhiteSpace(result.StandardError))
                throw new InvalidDataException("Workshop still readback failed.");
            return result.StandardOutput;
        }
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
        internal long MaxPngBytes { get; }

        internal Layout(int width, int height, Rectangle minimum, Rectangle maximum)
        {
            bool Inside(Rectangle r) => r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
                r.X <= width - r.Width && r.Y <= height - r.Height;
            if (width <= 0 || height <= 0 || !Inside(minimum) || !Inside(maximum) || minimum.IntersectsWith(maximum))
                throw new InvalidDataException("Expected two distinct client fields.");
            minimumBytes = checked(3L * minimum.Width * minimum.Height);
            maximumBytes = checked(3L * maximum.Width * maximum.Height);
            // Allow filter bytes, compression overhead and chunk headers even for incompressible RGB.
            MaxPngBytes = checked(6L * width * height + 65536);
            static string Crop(Rectangle r) => FormattableString.Invariant($"crop={r.Width}:{r.Height}:{r.X}:{r.Y}");
            Graph = $"[0:v:0]format=rgb24,split=2[a][b];[a]{Crop(minimum)}[minimum];[b]{Crop(maximum)}[maximum]";
        }

        internal Fields ReadHashes(string text)
        {
            string?[] hashes = new string?[2];
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith('#')) continue;
                string[] cells = line.Split(',', StringSplitOptions.TrimEntries);
                if (cells.Length != 6 || cells[0] is not ("0" or "1"))
                    throw new InvalidDataException("Unexpected workshop decode output.");
                int index = cells[0][0] - '0';
                long size = index == 0 ? minimumBytes : maximumBytes;
                if (hashes[index] != null || cells[4] != size.ToString(CultureInfo.InvariantCulture) ||
                    cells[5].Length != 64 || !cells[5].All(char.IsAsciiHexDigit))
                    throw new InvalidDataException("Unexpected field packet.");
                hashes[index] = cells[5].ToUpperInvariant();
            }
            return hashes[0] is string min && hashes[1] is string max ? new(min, max)
                : throw new InvalidDataException("Missing workshop field pixels.");
        }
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

    // Only the capture transport is binary. Never feed an image to ExternalProcessRunner's text readers.
    private static async Task EncodeAsync(string encoder, ulong handle, FileStream output, long limit, CancellationToken token)
    {
        var start = new ProcessStartInfo(encoder)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(encoder)!,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment.Remove("FFREPORT");
        foreach (string arg in CaptureArguments(handle)) start.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var progress = new MemoryStream();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Workshop recorder did not start.");
        var image = CopyAsync(process.StandardOutput.BaseStream, output, limit);
        var status = CopyAsync(process.StandardError.BaseStream, progress, TextLimit);
        try
        {
            await process.WaitForExitAsync(stop.Token);
        }
        finally
        {
            // A pipe or disk error can block the encoder before exit. Join both readers before releasing files.
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(image, status);
        }
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new InvalidDataException("Workshop still encoder failed.");
        RequireProgress(System.Text.Encoding.UTF8.GetString(progress.ToArray()), output.Length);

        async Task CopyAsync(Stream from, Stream to, long remaining)
        {
            try
            {
                byte[] buffer = new byte[16384];
                int read;
                while ((read = await from.ReadAsync(buffer, token)) != 0)
                {
                    if (read > remaining) throw new InvalidDataException("Excessive workshop recorder output.");
                    remaining -= read;
                    await to.WriteAsync(buffer.AsMemory(0, read), token);
                }
            }
            catch
            {
                // Only the waiter owns process termination, even when both pipes fail concurrently.
                stop.Cancel();
                throw;
            }
        }
    }
}
