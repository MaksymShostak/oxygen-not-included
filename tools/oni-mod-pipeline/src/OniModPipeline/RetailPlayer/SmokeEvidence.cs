using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Independent host verdict for a specific working copy at two native simulation ticks.</summary>
internal sealed record SmokeVerdict(string Status, string Reason);

internal static class SmokeEvidence
{
    internal static bool IsExpectedFrame(JsonElement frame, string attempt, string nonce, string kind) =>
        frame.ValueKind == JsonValueKind.Object &&
        frame.TryGetProperty("schemaVersion", out var version) && version.ValueKind == JsonValueKind.Number &&
        version.TryGetInt32(out int value) && value == 1 &&
        Text(frame, "attemptId") == attempt && Text(frame, "nonce") == nonce && Text(frame, "kind") == kind;

    internal static SmokeVerdict EvaluateTicks(JsonElement frame, string fixture, string sha256, out bool fixtureIdentityMatched)
    {
        fixtureIdentityMatched = SamePath(Text(frame, "loadedPath"), fixture) && Text(frame, "fixtureSha256") == sha256;
        return EvaluateTicks(frame, fixtureIdentityMatched);
    }

    internal static SmokeVerdict EvaluateTicks(JsonElement frame, bool fixtureIdentityMatched)
    {
        if (!fixtureIdentityMatched)
            return new("failed", "The loaded colony did not match the verified working copy.");
        int firstFrame = frame.GetProperty("firstFrame").GetInt32();
        if (!AdvancedInSameWorld(frame) ||
            firstFrame < 0 || frame.GetProperty("lastFrame").GetInt32() < firstFrame)
            return new("inconclusive", "The samples do not establish advancing simulation in the same world.");
        return new("passed", "Two native simulation ticks advanced in the selected colony.");
    }

    internal static bool AdvancedInSameWorld(JsonElement record)
    {
        double first = record.GetProperty("firstTime").GetDouble(), last = record.GetProperty("lastTime").GetDouble();
        int world = record.GetProperty("firstWorld").GetInt32();
        return double.IsFinite(first) && double.IsFinite(last) && first >= 0 && last > first &&
            world >= 0 && record.GetProperty("lastWorld").GetInt32() == world;
    }

    internal static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() : null;

    internal static bool SamePath(string? observed, string expected) =>
        !string.IsNullOrWhiteSpace(observed) && Path.IsPathFullyQualified(observed) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(observed)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
