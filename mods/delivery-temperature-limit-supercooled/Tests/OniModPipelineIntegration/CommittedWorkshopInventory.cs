using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

/// <summary>Independent source expectation for one candidate path. The build provenance supplies the DLL identity.</summary>
internal sealed record ExpectedWorkshopFile(string Role, string? GitBlobId);

internal static class CommittedWorkshopInventory
{
    private const string ModRoot = "mods/delivery-temperature-limit-supercooled";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Read the selected Git tree, independent of mutable checkout and candidate files.</summary>
    internal static IReadOnlyDictionary<string, ExpectedWorkshopFile> Read(string repository, string commit)
    {
        var tree = new Dictionary<string, (string Mode, string Oid)>(StringComparer.Ordinal);
        string records = Utf8.GetString(ReadGit(repository, "ls-tree", "-r", "-z", commit + ":" + ModRoot));
        foreach (string record in records.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = record.IndexOf('\t');
            string[] metadata = record[..tab].Split(' ');
            tree.Add(record[(tab + 1)..], (metadata[0], metadata[2]));
        }

        string Blob(string path)
        {
            if (!tree.TryGetValue(path, out var entry) || entry.Mode is not ("100644" or "100755"))
                throw new InvalidDataException($"Expected a committed regular mod input at '{path}'.");
            return entry.Oid;
        }

        using var profile = ParseProfile(repository, ReadGit(repository, "cat-file", "blob", Blob("oni-mod-pipeline.toml")));
        var config = profile.RootElement;
        var listing = config.GetProperty("workshop-listing");
        string previewSource = listing.GetProperty("preview").GetString()!;
        var expected = new Dictionary<string, ExpectedWorkshopFile>(StringComparer.Ordinal);
        foreach (var mapping in config.GetProperty("package-files").EnumerateArray())
        {
            string source = mapping.GetProperty("source").GetString()!;
            string destination = "workshop-content/" + mapping.GetProperty("destination").GetString();
            if (source == config.GetProperty("build").GetProperty("primary-output").GetString())
                expected.Add(destination, new("runtime", null));
            else if (source == config.GetProperty("catalogs").GetProperty("directory").GetString())
            {
                string prefix = source + "/";
                foreach (string path in tree.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    string oid = Blob(path);
                    string name = path[prefix.Length..];
                    // This mod ships its locale catalogs. Generic package-directory mappings have a wider contract.
                    if (!name.Contains('/') && name.EndsWith(".po", StringComparison.Ordinal))
                        expected.Add(destination + "/" + name, new("runtime", oid));
                }
            }
            else expected.Add(destination, new("runtime", Blob(source)));
        }

        foreach (var (source, destination, role) in new[]
        {
            (listing.GetProperty("description").GetString()!, "description.bbcode", "description"),
            (listing.GetProperty("change-notes").GetString()!, "change-notes.bbcode", "change-notes")
        })
        {
            string original = Utf8.GetString(ReadGit(repository, "cat-file", "blob", Blob(source)));
            string canonicalText = original.Replace("\r\n", "\n").Replace('\r', '\n')
                .TrimEnd('\n').Replace("\n", "\r\n") + "\r\n";
            expected.Add("workshop-listing/" + destination, new(role, BlobId(Utf8.GetBytes(canonicalText))));
        }

        string preview = CanonicalPreviewPath(previewSource);
        expected.Add(preview, new("preview", Blob(previewSource)));
        return expected;
    }

    internal static string BlobId(byte[] bytes)
    {
        using var hash = GitBlobHash(bytes.LongLength);
        hash.AppendData(bytes);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>The ONI listing uses one canonical filename for each accepted image format.</summary>
    internal static string CanonicalPreviewPath(string source) => Path.GetExtension(source).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "workshop-listing/preview.jpg",
        ".png" => "workshop-listing/preview.png",
        ".gif" => "workshop-listing/preview.gif",
        _ => throw new InvalidDataException($"Unsupported preview image extension in '{source}'.")
    };

    private static IncrementalHash GitBlobHash(long length)
    {
        var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes("blob " + length.ToString(CultureInfo.InvariantCulture) + "\0"));
        return hash;
    }

    /// <summary>Hash each observed byte once into both identities, with an independent exact-length check.</summary>
    internal static (string Sha256, string? Blob) Measure(Stream content, long length, bool compareGitBlob)
    {
        using var manifest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var blob = compareGitBlob ? GitBlobHash(length) : null;
        byte[] buffer = new byte[64 * 1024];
        for (long remaining = length; remaining > 0;)
        {
            int count = content.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (count == 0) throw new EndOfStreamException("Candidate file ended before its declared length.");
            manifest.AppendData(buffer, 0, count);
            blob?.AppendData(buffer, 0, count);
            remaining -= count;
        }
        if (content.ReadByte() != -1) throw new InvalidDataException("Candidate file exceeds its declared length.");
        return (Convert.ToHexStringLower(manifest.GetHashAndReset()),
            blob is null ? null : Convert.ToHexStringLower(blob.GetHashAndReset()));
    }

    /// <summary>Use the repository's Python TOML reader for syntax, independently derive the expected package in this reader.</summary>
    internal static JsonDocument ParseProfile(string repository, byte[] source)
    {
        const string reader = "import json,sys,tomllib; print(json.dumps(tomllib.load(sys.stdin.buffer)))";
        return JsonDocument.Parse(RunPython(repository, [reader], source));
    }

    internal static byte[] RunPython(string directory, string[] scriptAndArguments, byte[]? input) =>
        Run(directory, Environment.GetEnvironmentVariable("ONI_MOD_PIPELINE_PYTHON")
            ?? (OperatingSystem.IsWindows() ? "python" : "python3"), ["-I", "-B", "-c", .. scriptAndArguments], input);

    internal static byte[] ReadCommittedFile(string repository, string commit, string path) =>
        ReadGit(repository, "cat-file", "blob", commit + ":" + path);

    private static byte[] ReadGit(string repository, params string[] arguments) =>
        Run(repository, "git", ["--no-lazy-fetch", "--no-replace-objects", .. arguments], null);

    private static byte[] Run(string repository, string program, string[] arguments, byte[]? input)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input is not null
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new IOException($"Could not start {program} to read release inputs.");
        var errors = child.StandardError.ReadToEndAsync();
        using var bytes = new MemoryStream();
        var output = child.StandardOutput.BaseStream.CopyToAsync(bytes);
        if (input is not null)
        {
            child.StandardInput.BaseStream.Write(input);
            child.StandardInput.Close();
        }
        output.GetAwaiter().GetResult();
        child.WaitForExit();
        if (child.ExitCode != 0) throw new IOException("Could not read committed release inputs: " + errors.GetAwaiter().GetResult());
        return bytes.ToArray();
    }
}
