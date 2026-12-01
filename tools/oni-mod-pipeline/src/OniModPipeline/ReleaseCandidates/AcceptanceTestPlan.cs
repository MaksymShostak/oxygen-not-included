using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.RetailPlayer;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.ReleaseCandidates;

internal sealed record AcceptanceTestPlanCheck(
    string Id,
    string Title,
    bool Required,
    string Setup,
    string Action,
    string Expected,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    AcceptanceEvidenceSource EvidenceSource = AcceptanceEvidenceSource.Human);

internal sealed record AcceptanceTestPlan(
    int SchemaVersion,
    string StaticId,
    string Version,
    string ContentDigest,
    DateTimeOffset PreparedAtUtc,
    IReadOnlyList<AcceptanceTestPlanCheck> Checks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RetailFixtureManifestSha256 = null)
{
    internal bool UsesRetailEvidence => Checks.Any(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer);
    internal bool IsRetailOnly => Checks.Count != 0 && Checks.All(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer);
    internal string MissingResultsReason => IsRetailOnly ? "The retail-player acceptance results have not been recorded for this content digest." : UsesRetailEvidence
        ? "Retail-player evidence and human acceptance have not been recorded for this content digest."
        : "Human acceptance results have not been recorded for this content digest.";

    internal string? EvidencePolicyIssue() =>
        AcceptanceEvidencePolicy.Check(Checks.Select(check => (check.Id, check.Required, check.EvidenceSource)), RetailFixtureManifestSha256);

    internal void ValidateRetailProof(RetailAcceptanceProof proof, RetailAcceptanceCandidate candidate)
    {
        proof.Validate(candidate);
        var declared = Checks.Where(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer)
            .Select(check => check.Id).ToHashSet(StringComparer.Ordinal);
        if (proof.CheckIds.Count != declared.Count || !declared.SetEquals(proof.CheckIds))
            throw new InvalidDataException("The retail proof's covered check IDs differ from the immutable acceptance plan.");
    }

    internal static AcceptanceTestPlan Create(
        ModProfile profile,
        OniMetadata metadata,
        string contentDigest,
        DateTimeOffset preparedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentDigest);

        return new AcceptanceTestPlan(
            1,
            metadata.StaticId,
            metadata.Version,
            contentDigest,
            preparedAtUtc.ToUniversalTime(),
            profile.AcceptanceChecks
                .Select(check => new AcceptanceTestPlanCheck(
                    check.Id,
                    check.Title,
                    check.Required,
                    check.Setup,
                    check.Action,
                    check.Expected,
                    check.EvidenceSource))
                .ToArray(),
            profile.RetailFixtureManifestSha256);
    }
}
