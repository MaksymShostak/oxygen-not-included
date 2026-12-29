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

    internal static void RequireRestoredChoices(FileStream backup, FileStream merged)
    {
        using var before = ReadRegistry(backup);
        using var after = ReadRegistry(merged);
        var originals = before.RootElement.GetProperty("mods").EnumerateArray().ToDictionary(Label);
        foreach (var mod in after.RootElement.GetProperty("mods").EnumerateArray())
        {
            var choices = mod.GetProperty("enabledForDlc");
            if (originals.Remove(Label(mod), out var prior))
            {
                if (prior.GetProperty("staticID").GetString() != mod.GetProperty("staticID").GetString() ||
                    !SameTokens(prior.GetProperty("enabledForDlc"), choices))
                    throw new InvalidDataException();
            }
            else if (choices.GetArrayLength() != 0) throw new InvalidDataException();
        }
        // Only Steam can remove registrations during synchronization.
        if (originals.Keys.Any(key => key.Platform != 1)) throw new InvalidDataException();

        static (int Platform, string Id) Label(JsonElement mod)
        {
            var label = mod.GetProperty("label");
            return (label.GetProperty("distribution_platform").GetInt32(), label.GetProperty("id").GetString()!);
        }

        static JsonDocument ReadRegistry(FileStream file)
        {
            file.Position = 0;
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            // Validate version, loading state, unique labels, DLC lists and both Local registrations.
            _ = WorkshopMediaActivation.Create(bytes);
            return JsonDocument.Parse(WithoutBom(bytes));
        }
    }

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
            return before.Save != null && after.Save != null &&
                (after.Save.Value == before.Save.Value || after.Save.Value == privateSavePath) &&
                before.Fields.SequenceEqual(after.Fields);
        }
        // Do not expose parser excerpts, filenames or preference values to a diagnostic sink.
        catch (Exception error) when (error is YamlException or ArgumentException or InvalidDataException or
            InvalidOperationException or IOException or NotSupportedException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Recognize a safe original selection or its absence without following a private path.</summary>
    internal static void RequireActiveSave(ReadOnlyMemory<byte> bytes, string attempts) =>
        ReadBaseline(bytes, attempts);

    private static Preferences ReadBaseline(ReadOnlyMemory<byte> bytes, string attempts)
    {
        var profile = ParseSnapshot(bytes);
        if (profile.Save != null && !OutsideAttempts(profile.Save.Value, attempts)) throw new InvalidDataException();
        return profile;
    }

    private static Preferences ParseSnapshot(ReadOnlyMemory<byte> bytes, Dictionary<string, Scalar>? window = null)
    {
        try
        {
            return ReadPreferences(bytes, window);
        }
        catch (Exception error) when (error is YamlException or ArgumentException or InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("Unrecognized active save preference.");
        }
    }

    /// <summary>Propose bytes only. The lease owner must pin the verified copy before staging them.</summary>
    internal static byte[] PlanPrivateSave(ReadOnlyMemory<byte> bytes, RetailProfilePaths paths, string attemptId)
    {
        if (!Guid.TryParseExact(attemptId, "N", out var guid) || guid.ToString("N") != attemptId)
            throw new InvalidDataException();
        string attempts = Path.Combine(paths.LeaseRoot, "attempts");
        string target = Path.Combine(attempts, attemptId, "colony.sav");
        if (!Path.IsPathFullyQualified(target) || target.Any(UnsafeCharacter) ||
            (OperatingSystem.IsWindows() && (!char.IsAsciiLetter(target[0]) || target[1] != ':' || target.Contains('/'))))
            throw new InvalidDataException();
        foreach (string part in target[Path.GetPathRoot(target)!.Length..].Split(Path.DirectorySeparatorChar))
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException();

        var before = ReadBaseline(bytes, attempts);
        // Match the native plain drive path so an ordinary player rewrite preserves the staged bytes.
        bool plain = OperatingSystem.IsWindows() && before.Strings.Style == MappingStyle.Block &&
            before.Save is null or { Style: ScalarStyle.Plain } &&
            target.All(c => char.IsLetterOrDigit(c) || c is ':' or '\\' or ' ' or '.' or '-' or '_');
        string scalar = plain ? target : "'" + target.Replace("'", "''", StringComparison.Ordinal) + "'";
        string text = before.Text;
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (text.ReplaceLineEndings(newline) != text) throw new InvalidDataException();
        string edited;
        if (before.Save is { } save)
        {
            if (save.Start.Line != save.End.Line) throw new InvalidDataException();
            edited = text[..(int)save.Start.Index] + scalar + text[(int)save.End.Index..];
        }
        else if (before.Strings.Style == MappingStyle.Flow)
        {
            int start = (int)before.Strings.Start.Index;
            if (!text.AsSpan(start).StartsWith("{", StringComparison.Ordinal)) throw new InvalidDataException();
            string separator = before.LastKey is null ? "" : ", ";
            edited = text.Insert(start + 1, $"{SaveKey}: {scalar}{separator}");
        }
        else if (before.LastKey is { } key && before.LastValue is { } value)
        {
            int start = (int)key.Start.Index;
            string indent = text[(text.LastIndexOf('\n', start) + 1)..start];
            if (before.Strings.Style != MappingStyle.Block || indent.Length == 0 || indent.Any(c => c != ' ') ||
                key.Start.Line != value.End.Line) throw new InvalidDataException();
            int end = (int)value.End.Index;
            while (end < text.Length && text[end] == ' ') end++;
            if (end < text.Length && !text.AsSpan(end).StartsWith(newline, StringComparison.Ordinal))
                throw new InvalidDataException();
            edited = text.Insert(end, $"{newline}{indent}{SaveKey}: {scalar}");
        }
        else throw new InvalidDataException();

        byte[] proposed = StrictUtf8.GetBytes(bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? "\uFEFF" + edited : edited);
        var after = ParseSnapshot(proposed);
        if (after.Save?.Value != target || !before.Fields.SequenceEqual(
            before.Save == null ? after.Fields.Where(field => field.Key != SaveKey) : after.Fields))
            throw new InvalidDataException();
        return proposed;
    }

    /// <summary>Derive the expected digest from the registered backup without producing a writable recovery file.</summary>
    internal static string CounterDigest(ReadOnlyMemory<byte> bytes, int expected)
    {
        var before = ParseSnapshot(bytes);
        if (expected <= 0 || before.Counter is not { } value || value.Value.StartsWith('0') ||
            !value.Value.All(char.IsAsciiDigit) || !int.TryParse(value.Value, out int original) || original <= 0)
            throw new InvalidDataException("Expected one plain positive ints.NextUniqueID.");
        int start = (int)value.Start.Index, end = (int)value.End.Index;
        if (end > before.Text.Length || before.Text[start..end] != value.Value) throw new InvalidDataException();
        string replacement = expected.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string text = before.Text[..start] + replacement + before.Text[end..];
        byte[] proposed = StrictUtf8.GetBytes(bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? "\uFEFF" + text : text);
        if (ParseSnapshot(proposed).Counter?.Value != replacement) throw new InvalidDataException();
        return MediaFileStamp.Hash(proposed);
    }

    /// <summary>Splice only existing native window dimensions in the proposed private-save preferences.</summary>
    internal static byte[] PlanWindowed1080p(ReadOnlyMemory<byte> bytes)
    {
        var window = new Dictionary<string, Scalar>(StringComparer.Ordinal);
        var before = ParseSnapshot(bytes, window);
        if (window.Count != 3 || window["FullScreen"].Value != "0") throw new InvalidDataException();
        string text = before.Text;
        foreach (var (key, value) in window.OrderByDescending(item => item.Value.Start.Index))
        {
            if (key == "FullScreen") continue;
            int start = (int)value.Start.Index, end = (int)value.End.Index;
            if (value.Value.StartsWith('0') || !value.Value.All(char.IsAsciiDigit) ||
                !int.TryParse(value.Value, out int dimension) || dimension <= 0 ||
                end > text.Length || text[start..end] != value.Value) throw new InvalidDataException();
            text = text[..start] + (key == "ResolutionWidth" ? "1920" : "1080") + text[end..];
        }

        byte[] proposed = StrictUtf8.GetBytes(bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? "\uFEFF" + text : text);
        var after = ParseSnapshot(proposed);
        if (before.Save?.Value != after.Save?.Value || !after.Fields.SequenceEqual(before.Fields.Select(field =>
            (field.Table, field.Key) switch
            {
                ("ints", "ResolutionWidth") => field with { Value = "1920" },
                ("ints", "ResolutionHeight") => field with { Value = "1080" },
                _ => field
            }))) throw new InvalidDataException();
        return proposed;
    }

    private static bool UnsafeCharacter(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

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
    private sealed record Preferences(string Text, MappingStart Strings, Scalar? LastKey, Scalar? LastValue,
        Scalar? Save, List<Field> Fields, Scalar? Counter);

    private static Preferences ReadPreferences(ReadOnlyMemory<byte> bytes, Dictionary<string, Scalar>? window = null)
    {
        string text = StrictUtf8.GetString(WithoutBom(bytes).Span);
        if (text.Contains('\0')) throw new InvalidDataException();
        using var input = new StringReader(text);
        var parser = new Parser(new Scanner(input, false));
        parser.Consume<StreamStart>();
        if (!parser.Consume<DocumentStart>().IsImplicit) throw new InvalidDataException();
        ReadMapping(parser);
        var tables = new HashSet<string>(StringComparer.Ordinal);
        var fields = new List<Field>();
        MappingStart? strings = null;
        Scalar? save = null, lastKey = null, lastValue = null, counter = null;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            var table = ReadScalar(parser);
            if (table.Style != ScalarStyle.Plain || table.Value is not ("strings" or "ints" or "floats") ||
                !tables.Add(table.Value)) throw new InvalidDataException();
            var mapping = ReadMapping(parser);
            if (table.Value == "strings") strings = mapping;
            fields.Add(new(table.Value, "", true, "", true));
            var keys = new HashSet<string>(StringComparer.Ordinal);
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = ReadScalar(parser);
                var value = ReadScalar(parser);
                bool plainKey = key.Style == ScalarStyle.Plain;
                if (string.IsNullOrWhiteSpace(key.Value) || key.Value == "<<" || key.Value.Any(UnsafeCharacter) ||
                    (plainKey && key.Value is "~" or "null" or "Null" or "NULL") || !keys.Add(key.Value))
                    throw new InvalidDataException();
                if (table.Value == "ints" && key.Value == "NextUniqueID" && mapping.Style == MappingStyle.Block &&
                    plainKey && value.Style == ScalarStyle.Plain && key.Start.Line == value.End.Line)
                    counter = value;
                if (window != null && table.Value == "ints" &&
                    key.Value is "FullScreen" or "ResolutionWidth" or "ResolutionHeight")
                {
                    if (mapping.Style != MappingStyle.Block || !plainKey || value.Style != ScalarStyle.Plain ||
                        key.Start.Line != value.End.Line) throw new InvalidDataException();
                    window.Add(key.Value, value);
                }
                if (table.Value == "strings") (lastKey, lastValue) = (key, value);
                if (key.Value == SaveKey)
                {
                    if (table.Value != "strings" || value.Value.Any(UnsafeCharacter) ||
                        !value.Value.EndsWith(".sav", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    save = value;
                    fields.Add(new(table.Value, key.Value, plainKey, "", false));
                }
                else fields.Add(new(table.Value, key.Value, plainKey, value.Value, value.Style == ScalarStyle.Plain));
            }
        }
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        if (strings == null || tables.Count != 3) throw new InvalidDataException();
        return new(text, strings, lastKey, lastValue, save, fields, counter);
    }

    private static MappingStart ReadMapping(IParser parser)
    {
        var mapping = parser.Consume<MappingStart>();
        if (!mapping.Anchor.IsEmpty || !mapping.Tag.IsEmpty) throw new InvalidDataException();
        return mapping;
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
