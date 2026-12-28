using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>In-memory registry choices only. The lease owner verifies the trees and stages the exact byte pair.</summary>
internal sealed class WorkshopMediaActivation
{
    internal const string Expansion = "EXPANSION1_ID";
    internal readonly record struct Registrations(int Product, int Companion, int Other);
    private enum Slot { Other, Product, Companion }
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false };
    private readonly byte[] before;
    private readonly byte[] after;

    private WorkshopMediaActivation(byte[] original, byte[] staged) => (before, after) = (original, staged);

    internal byte[] Before => before.ToArray();
    internal byte[] After => after.ToArray();
    internal bool Changed => !before.AsSpan().SequenceEqual(after);

    /// <summary>Report enabled registrations even when activation would be unsafe. Ignore inactive identities.</summary>
    internal static Registrations Inspect(Stream file)
    {
        using var document = JsonDocument.Parse(file, Options);
        int product = 0, companion = 0, other = 0;
        foreach (var mod in Mods(document.RootElement))
        {
            if (!mod.GetProperty("enabledForDlc").EnumerateArray().Any(id => id.GetString() == Expansion)) continue;
            var label = mod.GetProperty("label");
            switch (Identify(mod, label.GetProperty("distribution_platform").GetInt32(), label.GetProperty("id").GetString()))
            {
                case Slot.Product: product++; break;
                case Slot.Companion: companion++; break;
                default: other++; break;
            }
        }
        return new(product, companion, other);
    }

    private static JsonElement.ArrayEnumerator Mods(JsonElement registry)
    {
        if (registry.GetProperty("version").GetInt32() != 1 || registry.GetProperty("mod_load_in_progress").GetBoolean())
            throw new InvalidDataException();
        return registry.GetProperty("mods").EnumerateArray();
    }

    private static Slot Identify(JsonElement mod, int platform, string? id)
    {
        if (platform != 0) return Slot.Other;
        if (id == RetailAcceptanceCandidate.ProductDirectoryName && mod.GetProperty("staticID").GetString() == SmokeWorkspace.ProductId)
            return Slot.Product;
        if (id == "OniPlayerTests" && mod.GetProperty("staticID").GetString() == SmokeWorkspace.CompanionId)
            return Slot.Companion;
        return Slot.Other;
    }

    /// <summary>Require both installed Local registrations. Never synthesize missing records or change another DLC.</summary>
    internal static WorkshopMediaActivation Create(ReadOnlySpan<byte> original)
    {
        byte[] source = original.ToArray();
        try
        {
            int prefix = original.StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            using var document = JsonDocument.Parse(source.AsMemory(prefix), Options);
            using var output = new MemoryStream(source.Length);
            int copied = 0;
            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new HashSet<Slot>();
            foreach (var mod in Mods(document.RootElement))
            {
                var label = mod.GetProperty("label");
                int platform = label.GetProperty("distribution_platform").GetInt32();
                string? id = label.GetProperty("id").GetString();
                string? staticId = mod.GetProperty("staticID").GetString();
                if (platform < 0 || mod.GetProperty("status").GetInt32() != 1 ||
                    string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(staticId) ||
                    !labels.Add(FormattableString.Invariant($"{platform}/{id}")))
                    throw new InvalidDataException();

                var slot = Identify(mod, platform, id);
                if (slot != Slot.Other)
                {
                    if (!targets.Add(slot))
                        throw new InvalidDataException();
                }
                else if (platform == 0 && (Same(id, RetailAcceptanceCandidate.ProductDirectoryName) ||
                    Same(id, "OniPlayerTests") || Same(staticId, SmokeWorkspace.ProductId) || Same(staticId, SmokeWorkspace.CompanionId)))
                    throw new InvalidDataException();

                EditMembership(source, output, ref copied, mod.GetProperty("enabledForDlc"), slot != Slot.Other);
            }
            if (targets.Count != 2) throw new InvalidDataException();
            output.Write(source.AsSpan(copied));
            output.Position = 0;
            if (Inspect(output) != new Registrations(1, 1, 0)) throw new InvalidDataException();
            byte[] staged = output.ToArray();
            // Recovery must be able to compare every preserved token, even when no memberships changed.
            if (!WorkshopProfileDeltas.MatchesStagedRegistry(staged, staged)) throw new InvalidDataException();
            return new(source, staged);
        }
        catch (Exception problem) when (problem is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Cannot verify the mod registry.");
        }

        static bool Same(string value, string target) => value.Equals(target, StringComparison.OrdinalIgnoreCase);
    }

    // JsonDocument borrows the original memory. Splice only a membership and its comma,
    // preserving unknown fields, number spellings, escaped identifiers and any BOM.
    private static void EditMembership(ReadOnlySpan<byte> source, MemoryStream output, ref int copied,
        JsonElement choices, bool enable)
    {
        int position = -1;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var choice in choices.EnumerateArray())
        {
            string? id = choice.GetString();
            if (id == null || !seen.Add(id)) throw new InvalidDataException();
            if (id == Expansion) position = seen.Count - 1;
        }
        if (enable == (position >= 0)) return;

        int start, end;
        if (enable)
        {
            start = end = Offset(source, choices) + JsonMarshal.GetRawUtf8Value(choices).Length - 1;
        }
        else if (seen.Count == 1)
        {
            // The player writes an empty selection as [], even after a multiline list.
            int array = Offset(source, choices);
            start = array + 1;
            end = array + JsonMarshal.GetRawUtf8Value(choices).Length - 1;
        }
        else
        {
            start = Offset(source, choices[position]);
            end = start + JsonMarshal.GetRawUtf8Value(choices[position]).Length;
            if (position > 0)
                start = Offset(source, choices[position - 1]) + JsonMarshal.GetRawUtf8Value(choices[position - 1]).Length;
            else
                end = Offset(source, choices[1]);
        }
        output.Write(source[copied..start]);
        if (enable)
        {
            if (seen.Count > 0) output.WriteByte((byte)',');
            output.Write(JsonSerializer.SerializeToUtf8Bytes(Expansion));
        }
        copied = end;
    }

    private static int Offset(ReadOnlySpan<byte> source, JsonElement value)
    {
        if (!source.Overlaps(JsonMarshal.GetRawUtf8Value(value), out int offset) || offset < 0)
            throw new InvalidDataException();
        return offset;
    }
}
