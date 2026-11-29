using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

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

        var profile = OniModPipelineProfileContractReader.Read(
            ReadGit(repository, "cat-file", "blob", Blob("oni-mod-pipeline.toml")));
        if (profile.WorkshopDescription is null || profile.WorkshopChangeNotes is null || profile.WorkshopPreview is null)
            throw new InvalidDataException("The committed mod profile must declare the three Workshop listing inputs.");
        var expected = new Dictionary<string, ExpectedWorkshopFile>(StringComparer.Ordinal);
        foreach (var mapping in profile.PackageFiles)
        {
            string destination = "workshop-content/" + mapping.Destination;
            if (mapping.Source == profile.PrimaryOutput)
                expected.Add(destination, new("runtime", null));
            else if (mapping.Source == profile.CatalogDirectory)
            {
                string prefix = mapping.Source + "/";
                foreach (string path in tree.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    string oid = Blob(path);
                    string name = path[prefix.Length..];
                    // This mod ships its locale catalogs. Generic package-directory mappings have a wider contract.
                    if (!name.Contains('/') && name.EndsWith(".po", StringComparison.Ordinal))
                        expected.Add(destination + "/" + name, new("runtime", oid));
                }
            }
            else expected.Add(destination, new("runtime", Blob(mapping.Source)));
        }

        foreach (var (source, destination, role) in new[]
        {
            (profile.WorkshopDescription, "description.bbcode", "description"),
            (profile.WorkshopChangeNotes, "change-notes.bbcode", "change-notes")
        })
        {
            string original = Utf8.GetString(ReadGit(repository, "cat-file", "blob", Blob(source)));
            string canonicalText = original.Replace("\r\n", "\n").Replace('\r', '\n')
                .TrimEnd('\n').Replace("\n", "\r\n") + "\r\n";
            expected.Add("workshop-listing/" + destination, new(role, BlobId(Utf8.GetBytes(canonicalText))));
        }

        string preview = "workshop-listing/preview" + Path.GetExtension(profile.WorkshopPreview).ToLowerInvariant();
        expected.Add(preview, new("preview", Blob(profile.WorkshopPreview)));
        return expected;
    }

    internal static string BlobId(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return BlobId(stream);
    }

    /// <summary>Compare a staged file to the independently selected Git object while retaining the SHA-256 manifest check.</summary>
    internal static string BlobId(Stream stream)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes("blob " + stream.Length.ToString(CultureInfo.InvariantCulture) + "\0"));
        byte[] buffer = new byte[64 * 1024];
        int count;
        while ((count = stream.Read(buffer)) > 0) hash.AppendData(buffer, 0, count);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static byte[] ReadGit(string repository, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("--no-lazy-fetch");
        start.ArgumentList.Add("--no-replace-objects");
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new IOException("Could not start Git to read release inputs.");
        var errors = child.StandardError.ReadToEndAsync();
        using var bytes = new MemoryStream();
        child.StandardOutput.BaseStream.CopyTo(bytes);
        child.WaitForExit();
        if (child.ExitCode != 0) throw new IOException("Could not read committed release inputs: " + errors.GetAwaiter().GetResult());
        return bytes.ToArray();
    }
}
