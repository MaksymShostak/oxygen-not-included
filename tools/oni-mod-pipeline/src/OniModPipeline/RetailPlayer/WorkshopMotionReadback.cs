using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CaptureCommands = MaksymShostak.OniModPipeline.RetailPlayer.RetailAttemptLease.MediaRecovery.CaptureCommands;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Inspect all streams, then decode every frame without synthesizing a constant cadence.</summary>
internal static class WorkshopMotionReadback
{
    internal sealed record Timeline(int Frames, int UniqueFrames, long FirstPtsMs, long LastPtsMs,
        long MaxGapMs, string FramehashSha256);

    // Unlike the PNGs, a source may span several GiB. Keep hashing within the capture deadline.
    internal static async Task<MediaFileStamp> StampAsync(FileStream file, CancellationToken token)
    {
        string identity = MediaFileStamp.RequireIdentity(file, file.Name);
        file.Position = 0;
        return new(identity, Convert.ToHexString(await SHA256.HashDataAsync(file, token)));
    }

    internal static async Task<Timeline> VerifyAsync(string encoder, string probe, FileStream input,
        MediaFileStamp stamp, int frames, CaptureCommands commands)
    {
        if (await StampAsync(input, commands.Capture.Token) != stamp)
            throw new InvalidDataException("Workshop motion source changed before readback.");
        var metadata = await ReadAsync(probe, ["-v", "error", "-protocol_whitelist", "file",
            "-f", "matroska", "-count_packets", "-show_streams", "-show_format", "-of", "json", "-i", input.Name], 65536);
        RequireStream(metadata, frames);
        var hashes = await ReadAsync(encoder, ["-nostdin", "-v", "error", "-xerror", "-err_detect",
            "crccheck+explode", "-protocol_whitelist", "file", "-f", "matroska", "-i", input.Name,
            "-map", "0:v:0", "-an", "-fps_mode", "passthrough", "-enc_time_base", "1:1000",
            "-c:v", "rawvideo", "-pix_fmt", "bgr0", "-f", "framehash", "-hash", "sha256", "pipe:1"], 8 << 20);
        var result = ReadFrames(hashes, frames);
        // The same write- and delete-denying handle has been open through both commands.
        if (MediaFileStamp.RequireIdentity(input, input.Name) != stamp.Identity)
            throw new InvalidDataException("Workshop motion source changed.");
        commands.Capture.Check();
        return result;

        async Task<byte[]> ReadAsync(string program, string[] arguments, int limit)
        {
            using var output = new MemoryStream();
            string error = await WorkshopMediaChild.RunAsync(program, arguments, output, limit, 65536, commands);
            if (!string.IsNullOrWhiteSpace(error)) throw new InvalidDataException("Workshop motion readback failed.");
            return output.ToArray();
        }
    }

    internal static void RequireStream(byte[] metadata, int frames)
    {
        using var json = JsonDocument.Parse(metadata);
        var streams = json.RootElement.GetProperty("streams");
        if (streams.GetArrayLength() != 1 ||
            json.RootElement.GetProperty("format").GetProperty("format_name").GetString() != "matroska,webm")
            throw new InvalidDataException("Expected a single Matroska stream.");
        var video = streams[0];
        if (video.GetProperty("codec_type").GetString() != "video" || video.GetProperty("codec_name").GetString() != "ffv1" ||
            video.GetProperty("width").GetInt32() != 1920 || video.GetProperty("height").GetInt32() != 1080 ||
            video.GetProperty("pix_fmt").GetString() != "bgr0" || video.GetProperty("time_base").GetString() != "1/1000" ||
            video.GetProperty("nb_read_packets").GetString() != frames.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("Expected native silent workshop footage matching the encoder count.");
    }

    internal static Timeline ReadFrames(byte[] report, int expected)
    {
        // A pipe-written Matroska need not declare a duration. Retain the actual displayed PTS span.
        using var lines = new StringReader(Encoding.UTF8.GetString(report));
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int frames = 0;
        long first = -1, last = -1, gap = 0;
        bool milliseconds = false;
        while (lines.ReadLine() is { } line)
        {
            if (line == "#tb 0: 1/1000") milliseconds = true;
            if (line.StartsWith('#')) continue;
            string[] cells = line.Split(',', StringSplitOptions.TrimEntries);
            if (!milliseconds || cells.Length != 6 || cells[0] != "0" || cells[1] != cells[2] ||
                !long.TryParse(cells[2], NumberStyles.None, CultureInfo.InvariantCulture, out long pts) || pts <= last ||
                cells[4] != "8294400" || cells[5].Length != 64 || !cells[5].All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Unexpected workshop motion frame or timestamp.");
            unique.Add(cells[5]);
            if (frames++ == 0) first = pts;
            else gap = Math.Max(gap, pts - last);
            last = pts;
        }
        if (frames != expected || unique.Count < 2)
            throw new InvalidDataException("Incomplete or frozen workshop recording.");
        return new(frames, unique.Count, first, last, gap, MediaFileStamp.Hash(report));
    }
}
