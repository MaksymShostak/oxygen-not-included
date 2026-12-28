using System.Text;
using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Compare private UTF-8 snapshots in memory. A match establishes only a content precondition.
/// The caller must independently verify staging, path ownership, writer attribution and safe restoration.
/// </summary>
internal static class WorkshopProfileDeltas
{
    private const string SaveKey = "SaveFilenameKey/";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Allow JSON whitespace and equivalent string escapes while retaining all token order and number spelling.</summary>
    internal static bool MatchesStagedRegistry(ReadOnlyMemory<byte> staged, ReadOnlyMemory<byte> observed)
    {
        try
        {
            var options = new JsonDocumentOptions { AllowDuplicateProperties = false };
            using var before = JsonDocument.Parse(WithoutBom(staged), options);
            using var after = JsonDocument.Parse(WithoutBom(observed), options);
            var root = before.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("version", out var version) && version.GetRawText() == "1" &&
                root.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Array &&
                root.TryGetProperty("mod_load_in_progress", out var loading) && loading.ValueKind == JsonValueKind.False &&
                SameTokens(root, after.RootElement);
        }
        // String decoding can fail lazily, including for unpaired escaped surrogates.
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static ReadOnlyMemory<byte> WithoutBom(ReadOnlyMemory<byte> bytes) =>
        bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;

    private static bool SameTokens(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        switch (left.ValueKind)
        {
            case JsonValueKind.Object:
                var properties = right.EnumerateObject();
                foreach (var item in left.EnumerateObject())
                    if (!properties.MoveNext() || item.Name != properties.Current.Name ||
                        !SameTokens(item.Value, properties.Current.Value)) return false;
                return !properties.MoveNext();
            case JsonValueKind.Array:
                var items = right.EnumerateArray();
                foreach (var item in left.EnumerateArray())
                    if (!items.MoveNext() || !SameTokens(item, items.Current)) return false;
                return !items.MoveNext();
            case JsonValueKind.String:
                return left.GetString() == right.GetString();
            case JsonValueKind.Number:
                return left.GetRawText() == right.GetRawText();
            default:
                return left.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;
        }
    }

    /// <summary>Require the same typed preferences except for the single existing active-save pointer.</summary>
    internal static bool MatchesPlayerPreferences(ReadOnlyMemory<byte> original, ReadOnlyMemory<byte> observed, string privateSavePath)
    {
        try
        {
            if (!Path.IsPathFullyQualified(privateSavePath) || Path.GetFileName(privateSavePath) != "colony.sav" ||
                Path.GetFullPath(privateSavePath) != privateSavePath) return false;
            if (OperatingSystem.IsWindows() && (privateSavePath.StartsWith(@"\\", StringComparison.Ordinal) ||
                privateSavePath.AsSpan(2).Contains(':') ||
                privateSavePath.Split('\\').Any(part => part.EndsWith(' ') || part.EndsWith('.')))) return false;
            var before = ReadPreferences(original);
            var after = ReadPreferences(observed);
            return (after.Save == before.Save || after.Save == privateSavePath) && before.Fields.SequenceEqual(after.Fields);
        }
        // Do not expose parser excerpts, filenames or preference values to a diagnostic sink.
        catch (Exception error) when (error is YamlException or ArgumentException or InvalidDataException or
            InvalidOperationException or IOException or NotSupportedException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Recognize the original active save without reporting or following its private value.</summary>
    internal static void RequireActiveSave(ReadOnlyMemory<byte> bytes, string attempts)
    {
        try
        {
            if (!OutsideAttempts(ReadPreferences(bytes).Save, attempts)) throw new InvalidDataException();
        }
        catch (YamlException) { throw new InvalidDataException("Unrecognized active save preference."); }
    }

    // Keep this lexical. Windows full-path helpers can probe the filesystem to expand short names.
    private static bool OutsideAttempts(string save, string attempts)
    {
        string path = save.Replace('/', '\\');
        bool absolute = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        if (path.StartsWith('\\') || path.AsSpan(absolute ? 2 : 0).Contains(':')) return false;

        int separator = path.LastIndexOf('\\');
        if (separator < 0) return true;
        var parts = new List<string>();
        foreach (string part in path[..separator].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count <= (absolute ? 1 : 0)) return false;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            string name = part.TrimEnd(' ', '.');
            if (name.Length == 0) return false;
            parts.Add(name);
        }

        if (!absolute) return !parts.Any(part => part.Contains('~') || part.Equals("attempts", StringComparison.OrdinalIgnoreCase));

        // Only a mismatch that survives traversal rules out the private prefix.
        string[] root = attempts.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < Math.Min(parts.Count, root.Length); i++)
        {
            if (parts[i].Equals(root[i], StringComparison.OrdinalIgnoreCase)) continue;
            return !CouldBeShortAlias(parts[i]);
        }
        return parts.Count < root.Length;
    }

    private static bool CouldBeShortAlias(string name)
    {
        if (!name.Contains('~') || name.Contains(' ')) return false;
        int dot = name.IndexOf('.');
        return dot < 0 ? name.Length <= 8
            : dot is >= 1 and <= 8 && dot == name.LastIndexOf('.') && name.Length - dot - 1 <= 3;
    }

    private readonly record struct Field(string Table, string Key, bool PlainKey, string Value, bool PlainValue);

    // Consume YamlDotNet events before anchor resolution or implicit scalar conversion can erase distinctions.
    private static (string Save, List<Field> Fields) ReadPreferences(ReadOnlyMemory<byte> bytes)
    {
        string text = StrictUtf8.GetString(bytes.Span);
        if (text.Contains('\0')) throw new InvalidDataException();
        using var input = new StringReader(text);
        var parser = new Parser(new Scanner(input, false));
        parser.Consume<StreamStart>();
        if (!parser.Consume<DocumentStart>().IsImplicit) throw new InvalidDataException();
        ReadMapping(parser);
        var tables = new HashSet<string>(StringComparer.Ordinal);
        var fields = new List<Field>();
        string? save = null;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var table = ReadScalar(parser);
            if (table.Style != ScalarStyle.Plain || table.Value is not ("strings" or "ints" or "floats") ||
                !tables.Add(table.Value)) throw new InvalidDataException();
            ReadMapping(parser);
            fields.Add(new(table.Value, "", true, "", true));
            var keys = new HashSet<string>(StringComparer.Ordinal);
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = ReadScalar(parser);
                var value = ReadScalar(parser);
                if (key.Value is "" or "<<" || !keys.Add(key.Value)) throw new InvalidDataException();
                bool plainKey = key.Style == ScalarStyle.Plain;
                if (key.Value == SaveKey)
                {
                    if (table.Value != "strings" || !value.Value.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    save = value.Value;
                    fields.Add(new(table.Value, key.Value, plainKey, "", false));
                }
                else fields.Add(new(table.Value, key.Value, plainKey, value.Value, value.Style == ScalarStyle.Plain));
            }
        }
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        if (save == null || tables.Count != 3) throw new InvalidDataException();
        return (save, fields);
    }

    private static void ReadMapping(IParser parser)
    {
        var mapping = parser.Consume<MappingStart>();
        if (!mapping.Anchor.IsEmpty || !mapping.Tag.IsEmpty) throw new InvalidDataException();
    }

    private static Scalar ReadScalar(IParser parser)
    {
        var scalar = parser.Consume<Scalar>();
        if (!scalar.Anchor.IsEmpty || !scalar.Tag.IsEmpty ||
            scalar.Style is not (ScalarStyle.Plain or ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted))
            throw new InvalidDataException();
        return scalar;
    }
}
