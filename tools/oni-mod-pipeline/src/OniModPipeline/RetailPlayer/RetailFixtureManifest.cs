using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>One pinned manifest shared by release preparation, qualification and historical proof replay.</summary>
internal sealed class RetailFixtureManifest
{
    internal sealed record Fixture(string Id, string Sha256, int ProducerBuild, long Bytes);

    private const int MaximumBytes = 65536;
    private readonly JsonElement root;
    internal string Text { get; }
    internal IReadOnlyDictionary<string, Fixture> Fixtures { get; }

    private RetailFixtureManifest(string text)
    {
        Text = text;
        root = JsonElement.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("fixtures", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The fixture manifest must contain a fixtures array.");
        var items = entries.Deserialize<Fixture[]>(RetailPlayerJson.Options);
        string[] required = ["blueprints-delivery", "blueprints-intervening", "proto-current", "proto-legacy"];
        if (items is not { Length: 4 } || items.Any(f => f == null || !RetailAcceptanceProof.IsHash(f.Sha256) || f.ProducerBuild <= 0 || f.Bytes <= 0) ||
            !items.Select(f => f.Id).Order(StringComparer.Ordinal).SequenceEqual(required) || items.Select(f => f.Sha256).Distinct().Count() != 4)
            throw new InvalidDataException("The candidate fixture policy must identify four distinct named saves, sizes, producers and hashes.");
        Fixtures = items.ToDictionary(f => f.Id, StringComparer.Ordinal);
    }

    internal static async Task<RetailFixtureManifest> ReadAsync(string path, string expectedHash, CancellationToken token)
    {
        byte[] bytes = await RetailEvidenceInput.ReadBytesAsync(path, MaximumBytes, token).ConfigureAwait(false);
        VerifyHash(bytes, expectedHash);
        return new(new UTF8Encoding(false, true).GetString(bytes));
    }

    internal static async Task VerifyFileHashAsync(string path, string expectedHash, CancellationToken token)
    {
        byte[] bytes = await RetailEvidenceInput.ReadBytesAsync(path, MaximumBytes, token).ConfigureAwait(false);
        VerifyHash(bytes, expectedHash);
    }

    internal static RetailFixtureManifest ReadEmbedded(string text, string expectedHash)
    {
        if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) > MaximumBytes)
            throw new InvalidDataException("The fixture manifest differs from the immutable candidate policy.");
        VerifyHash(Encoding.UTF8.GetBytes(text), expectedHash);
        return new(text);
    }

    private static void VerifyHash(byte[] bytes, string expectedHash)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != expectedHash)
            throw new InvalidDataException("The fixture manifest differs from the immutable candidate policy.");
    }

    /// <summary>Only release preparation resolves files. Embedded version-one proofs may omit filenames entirely.</summary>
    internal IReadOnlyDictionary<string, string> ReadFileNames()
    {
        // The qualification driver looks up exact keys, while historical Web deserialization ignores case.
        RejectCaseCollisions(root);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in root.GetProperty("fixtures").EnumerateArray())
        {
            if (!entry.TryGetProperty("sha256", out _) || !entry.TryGetProperty("producerBuild", out _) ||
                !entry.TryGetProperty("bytes", out _))
                throw new InvalidDataException("Retail fixture fields must use the exact names sha256, producerBuild and bytes.");
            if (!entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
                id.GetString() is not string role || !Fixtures.ContainsKey(role) || !entry.TryGetProperty("file", out var file) ||
                file.ValueKind != JsonValueKind.String || file.GetString() is not string name ||
                !IsSaveName(name) || !used.Add(name) || !names.TryAdd(role, name))
                throw new InvalidDataException("Each retail fixture must identify a distinct, portable save filename.");
        }
        return names;
    }

    private static void RejectCaseCollisions(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in value.EnumerateObject())
            {
                if (!keys.Add(property.Name))
                    throw new InvalidDataException("Retail fixture manifest property names must be distinct ignoring case.");
                RejectCaseCollisions(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
                RejectCaseCollisions(item);
        }
    }

    private static bool IsSaveName(string name)
    {
        if (name.Length <= 4 || !name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) ||
            name.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) >= 0 || name.Any(char.IsControl))
            return false;
        // The release checkout can be inspected on a different OS from the Windows player.
        string stem = name.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && stem[..3] is ("COM" or "LPT") && "123456789¹²³".Contains(stem[3]));
    }
}
