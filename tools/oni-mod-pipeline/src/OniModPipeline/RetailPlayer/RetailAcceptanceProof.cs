using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal sealed record RetailRunIdentity(int GameBuild, string GameSha256, string CompanionSha256,
    string ActiveDlcSha256, string OrderedModsSha256);

internal sealed record RetailLogProof(string Sha256, long Bytes, int Lines, GameplayLogSet.Markers Markers);

internal sealed record RetailRestoredTarget(int SavedId, int World, int Cell, int LowK, int HighK);

internal sealed record RetailRestoredColony(int SourceBuild, string SourceColony, string SentinelSha256,
    string SentinelColony, string CheckpointSha256, int CraftId, RetailRestoredTarget Bin, RetailRestoredTarget RocketTile);

internal sealed record RetailAcceptanceRun(string Role, string AttemptId, string RunId, int ProcessId,
    DateTimeOffset StartedUtc, string FixtureSha256, string ResultSha256, RetailRunIdentity Player,
    RetailLogProof Log, string? ConstructionComparison, RetailRestoredColony? Save);

/// <summary>Compact, candidate-bound measurements retained after the six original result and log pairs were replayed.</summary>
internal sealed record RetailAcceptanceProof(int SchemaVersion, RetailAcceptanceCandidate Candidate,
    string FixtureManifest, RetailAcceptanceRun[] Runs, string BundleManifestSha256, string EvidenceSha256)
{
    // Version one seals the original compact UTF-8 envelope, including the original manifest string.
    // Keep this encoding separate from the protocol readers and any formatting of reports.
    private static readonly JsonSerializerOptions VersionOneEncoding = new(JsonSerializerDefaults.Web);

    internal static IReadOnlyList<string> Roles { get; } = Array.AsReadOnly(new[]
        { "bin", "construction-enabled", "construction-disabled", "side-screen", "save-current", "save-legacy" });
    internal IReadOnlyList<string> CheckIds => AcceptanceEvidencePolicy.RetailCheckIds;
    internal static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    internal static RetailAcceptanceProof Create(RetailAcceptanceCandidate candidate, string fixtureManifest, IEnumerable<RetailAcceptanceRun> observations,
        string bundleManifestSha256)
    {
        var sorted = observations.OrderBy(r => r.Role, StringComparer.Ordinal).ToArray();
        var proof = new RetailAcceptanceProof(1, candidate, fixtureManifest, sorted, bundleManifestSha256,
            Digest(candidate, fixtureManifest, sorted, bundleManifestSha256));
        proof.Validate(candidate);
        return proof;
    }

    internal void Validate(RetailAcceptanceCandidate candidate)
    {
        if (SchemaVersion != 1 || !IsHash(BundleManifestSha256) || candidate == null || Candidate != candidate || !CandidateLayout.IsCanonicalRunId(candidate.RunId) ||
            !new[] { candidate.ContentDigest, candidate.ProductSha256, candidate.BuildReferenceSha256, candidate.ProvenanceSha256,
                candidate.FixtureManifestSha256 }.All(IsHash))
            throw new InvalidDataException("The retail proof does not identify this prepared candidate and its fixture policy.");
        var fixtures = ReadFixturePolicy(FixtureManifest, candidate.FixtureManifestSha256);
        if (Runs is not { Length: 6 } || Runs.Any(r => r == null) ||
            !Runs.Select(r => r.Role).SequenceEqual(Roles.Order(StringComparer.Ordinal), StringComparer.Ordinal) ||
            Runs.Select(r => r.AttemptId).Distinct(StringComparer.Ordinal).Count() != Runs.Length ||
            Runs.Select(r => r.RunId).Distinct(StringComparer.Ordinal).Count() != Runs.Length ||
            Runs.Select(r => (r.ProcessId, r.StartedUtc)).Distinct().Count() != Runs.Length ||
            Runs.Select(r => r.ResultSha256).Distinct(StringComparer.Ordinal).Count() != Runs.Length ||
            Runs.Any(r => r.Log == null) || Runs.Select(r => r.Log.Sha256).Distinct(StringComparer.Ordinal).Count() != Runs.Length ||
            Runs.Select(r => r.Player).Distinct().Count() != 1)
            throw new InvalidDataException("The release requires six distinct roles, processes, results and logs for the same game, companion and loadout.");
        foreach (var run in Runs)
        {
            if (!Guid.TryParseExact(run.AttemptId, "N", out _) || !Guid.TryParseExact(run.RunId, "N", out _) ||
                run.ProcessId <= 0 || run.StartedUtc == default || !IsHash(run.ResultSha256) || run.Player == null ||
                run.Player.GameBuild < 764025 || !new[] { run.Player.GameSha256, run.Player.CompanionSha256,
                    run.Player.ActiveDlcSha256, run.Player.OrderedModsSha256, run.Log.Sha256 }.All(IsHash))
                throw new InvalidDataException("A release process has incomplete identity or measurement hashes.");
            var m = run.Log.Markers;
            if (m == null || run.Log.Bytes is <= 0 or > 32 * 1024 * 1024 || run.Log.Lines > run.Log.Bytes ||
                m.Initialized <= 0 || m.Prefabs <= m.Initialized || m.Load <= m.Prefabs || m.Ticks <= m.Load ||
                (run.Role == "side-screen" ? m.Activity != m.Ticks : m.Activity <= m.Ticks) ||
                m.Complete <= m.Activity || m.Quit <= m.Complete || m.Quit > run.Log.Lines)
                throw new InvalidDataException("A release log lacks its complete ordered scenario and shutdown interval.");
            bool construction = run.Role.StartsWith("construction-", StringComparison.Ordinal);
            if (construction ? !Guid.TryParseExact(run.ConstructionComparison, "N", out _) : run.ConstructionComparison != null)
                throw new InvalidDataException("The construction comparison identity is absent or used by an unrelated role.");
            string fixture = run.Role switch { "save-current" => "proto-current", "save-legacy" => "proto-legacy", _ => "blueprints-delivery" };
            if (run.FixtureSha256 != fixtures[fixture].Sha256)
                throw new InvalidDataException("A process used different source save bytes from the candidate fixture policy.");
            if (fixture == "blueprints-delivery")
            {
                if (run.Save != null) throw new InvalidDataException("Unexpected restored colony in a non-save role.");
                continue;
            }
            var save = run.Save;
            if (save == null || save.SourceBuild != fixtures[fixture].ProducerBuild || save.SentinelSha256 != fixtures["blueprints-intervening"].Sha256 ||
                (fixture == "proto-current" ? save.SourceBuild != run.Player.GameBuild : save.SourceBuild >= 764025) ||
                !IsHash(save.SourceColony) || !IsHash(save.SentinelColony) || save.SourceColony == save.SentinelColony ||
                !IsHash(save.CheckpointSha256) || save.CheckpointSha256 == run.FixtureSha256 || save.CraftId < 0 ||
                !ValidTarget(save.Bin) || !ValidTarget(save.RocketTile) || save.Bin.SavedId == save.RocketTile.SavedId ||
                save.Bin.World == save.RocketTile.World ||
                (save.Bin.LowK, save.Bin.HighK) == (save.RocketTile.LowK, save.RocketTile.HighK))
                throw new InvalidDataException("The restored bin and rocket-interior tile do not identify their source, bounds and distinct colony control.");
        }
        if (Runs.Single(r => r.Role == "construction-enabled").ConstructionComparison !=
            Runs.Single(r => r.Role == "construction-disabled").ConstructionComparison ||
            Digest(candidate, FixtureManifest, Runs, BundleManifestSha256) != EvidenceSha256)
            throw new InvalidDataException("Retail evidence differs from its paired construction inputs or its recorded provenance digest.");
    }

    private static bool ValidTarget(RetailRestoredTarget? t) =>
        t != null && t.SavedId >= 0 && t.World >= 0 && t.Cell >= 0 && t.LowK >= 0 && t.HighK > t.LowK && t.HighK <= 10000;

    private static string Digest(RetailAcceptanceCandidate candidate, string fixtureManifest, RetailAcceptanceRun[] runs, string bundleManifestSha256) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { schemaVersion = 1, candidate, fixtureManifest, runs, bundleManifestSha256 }, VersionOneEncoding)));

    internal sealed record Fixture(string Id, string Sha256, int ProducerBuild, long Bytes);

    internal static Dictionary<string, Fixture> ReadFixturePolicy(string text, string expectedHash)
    {
        if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) > 65536 ||
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) != expectedHash)
            throw new InvalidDataException("The fixture manifest differs from the immutable candidate policy.");
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var items = document.RootElement.GetProperty("fixtures").Deserialize<Fixture[]>(RetailPlayerJson.Options);
        string[] required = ["blueprints-delivery", "blueprints-intervening", "proto-current", "proto-legacy"];
        if (items is not { Length: 4 } || items.Any(f => f == null || !IsHash(f.Sha256) || f.ProducerBuild <= 0 || f.Bytes <= 0) ||
            !items.Select(f => f.Id).Order(StringComparer.Ordinal).SequenceEqual(required) || items.Select(f => f.Sha256).Distinct().Count() != 4)
            throw new InvalidDataException("The candidate fixture policy must identify four distinct named saves, sizes, producers and hashes.");
        return items.ToDictionary(f => f.Id, StringComparer.Ordinal);
    }
}
