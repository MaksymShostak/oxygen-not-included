using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Candidate identities independently derived by the acceptance recorder and release verifier.</summary>
internal sealed record RetailAcceptanceCandidate(
    string RunId, string ContentDigest, string ProductSha256, string BuildReferenceSha256, string ProvenanceSha256, string FixtureManifestSha256)
{
    internal const string ProductAssemblyFileName = "DeliveryTemperatureLimit.dll";
    internal const string ProductDirectoryName = "DeliveryTemperatureLimit";

    internal static string SelectExternalEvidence(CandidateLayout layout, string path)
    {
        var selection = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(layout.CandidateDirectory, selection);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            throw new InvalidDataException("Select the retail evidence outside the immutable release candidate.");
        return selection;
    }

    internal static RetailAcceptanceCandidate From(CandidateLayout layout, ReleaseContentManifest manifest,
        BuildProvenance provenance, string provenanceSha256)
    {
        var product = manifest.Entries.SingleOrDefault(entry => entry.ContentArea == ContentArea.WorkshopContent &&
            entry.Role == ContentRole.Runtime && entry.RelativePath == ProductAssemblyFileName);
        return Create(layout, provenance, manifest.ContentDigest, product?.Sha256, product?.ByteLength, provenanceSha256);
    }

    internal static RetailAcceptanceCandidate From(ModInstaller.CandidateInstallSource source)
    {
        var product = source.RuntimeFiles.SingleOrDefault(entry => entry.RelativePath == ProductAssemblyFileName);
        return Create(source.Layout, source.Provenance, source.ContentDigest, product?.Sha256, product?.ByteLength, source.PreparedProvenanceSha256);
    }

    private static RetailAcceptanceCandidate Create(CandidateLayout layout, BuildProvenance provenance, string contentDigest,
        string? productSha256, long? productLength, string? provenanceSha256)
    {
        var reference = provenance.GameReferences.SingleOrDefault(file => file.Path.EndsWith("/Assembly-CSharp.dll", StringComparison.Ordinal));
        if (layout.StaticId != SmokeWorkspace.ProductId || productSha256 == null || reference == null || provenanceSha256 == null ||
            provenance.PrimaryOutput is not { } output || output.Sha256 != productSha256 || output.ByteLength != productLength)
            throw new InvalidDataException("Retail-player acceptance requires the exact Delivery Temperature Limit build output and ONI game reference.");
        var report = ModInstaller.ReadJsonFile<ReleaseReadinessReport>(layout.ReleaseReadinessReportPath);
        var planIndex = report.EvidenceIndex.SingleOrDefault(entry => entry.Path == "release-evidence/acceptance-test-plan.json");
        var provenanceIndex = report.EvidenceIndex.SingleOrDefault(entry => entry.Path == "release-evidence/build-provenance.json");
        if (report.SchemaVersion != 1 || report.StaticId != layout.StaticId || report.Version != layout.Version ||
            report.ContentDigest != contentDigest || planIndex == null || planIndex.Sha256 != provenance.AcceptanceTestPlanSha256 ||
            provenanceIndex?.Sha256 != provenanceSha256)
            throw new InvalidDataException("The prepared candidate index does not bind this acceptance plan and build provenance.");
        var plan = ModInstaller.ReadJsonFile<AcceptanceTestPlan>(layout.AcceptanceTestPlanPath, planIndex);
        if (plan.SchemaVersion != 1 || plan.StaticId != layout.StaticId || plan.Version != layout.Version || plan.ContentDigest != contentDigest ||
            plan.Checks.Count != provenance.AcceptanceCheckCount || !plan.UsesRetailEvidence || plan.RetailFixtureManifestSha256 == null ||
            plan.EvidencePolicyIssue() != null)
            throw new InvalidDataException("The indexed acceptance plan must declare the seven retail checks and their reviewed fixture manifest.");
        return new(layout.RunId, contentDigest, productSha256, reference.Sha256, provenanceSha256, plan.RetailFixtureManifestSha256);
    }
}
