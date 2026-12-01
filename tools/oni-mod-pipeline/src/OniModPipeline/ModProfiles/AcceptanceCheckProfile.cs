using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.ModProfiles;

[JsonConverter(typeof(AcceptanceEvidenceSourceConverter))]
internal enum AcceptanceEvidenceSource { Human, RetailPlayer }

internal sealed class AcceptanceEvidenceSourceConverter : JsonConverter<AcceptanceEvidenceSource>
{
    public override AcceptanceEvidenceSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? reader.GetString() switch
        {
            "human" => AcceptanceEvidenceSource.Human,
            "retail-player" => AcceptanceEvidenceSource.RetailPlayer,
            _ => throw new JsonException("Unknown acceptance evidence source.")
        } : throw new JsonException("The acceptance evidence source must be a string.");

    public override void Write(Utf8JsonWriter writer, AcceptanceEvidenceSource value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            AcceptanceEvidenceSource.Human => "human",
            AcceptanceEvidenceSource.RetailPlayer => "retail-player",
            _ => throw new JsonException("Unknown acceptance evidence source.")
        });
}

internal static class AcceptanceEvidencePolicy
{
    internal static IReadOnlyList<string> RetailCheckIds { get; } = Array.AsReadOnly(new[]
    {
        "storage-bin-temperature-filter", "storage-tile-rocket-temperature-filter", "construction-temperature-filter",
        "temperature-side-screen-editing", "temperature-side-screen-keyboard", "save-load-temperature-limits", "delivery-temperature-log-review"
    });

    internal const string UploaderCheckId = "workshop-description-uploader-line-structure";
    internal static string? Check(IEnumerable<(string Id, bool Required, AcceptanceEvidenceSource Source)> checks, string? fixtureManifestSha256)
    {
        var rows = checks.ToArray();
        if (rows.Any(row => !Enum.IsDefined(row.Source))) return "Unknown acceptance evidence source.";
        var retail = rows.Where(row => row.Source == AcceptanceEvidenceSource.RetailPlayer).ToArray();
        if (retail.Length == 0) return fixtureManifestSha256 == null ? null : "A human-only plan cannot declare a retail fixture manifest.";
        if (fixtureManifestSha256 is not { Length: 64 } || !fixtureManifestSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return "Retail-player acceptance requires a canonical lowercase SHA-256 in retail-fixture-manifest-sha256.";
        if (retail.Length != RetailCheckIds.Count ||
            retail.Any(row => !row.Required) ||
            !retail.Select(row => row.Id).ToHashSet(StringComparer.Ordinal).SetEquals(RetailCheckIds))
            return "Retail-player acceptance requires exactly the seven supported, required check IDs.";
        if (!rows.Any(row => row.Id == UploaderCheckId && row.Required && row.Source == AcceptanceEvidenceSource.Human))
            return "Retail-player acceptance requires the separate human Workshop Uploader check.";
        return null;
    }
}

internal sealed record AcceptanceCheckProfile(
    string Id,
    string Title,
    bool Required,
    string Setup,
    string Action,
    string Expected,
    AcceptanceEvidenceSource EvidenceSource = AcceptanceEvidenceSource.Human);
