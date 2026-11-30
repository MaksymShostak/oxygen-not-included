using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>A specific immutable release and the separately identified QA save for an attempt.</summary>
internal sealed record RetailPlayerInputs(ModInstaller.CandidateInstallSource Candidate, FileDigest Fixture)
{
    /// <summary>Verify both inputs against independently supplied identities before any QA writes.</summary>
    internal static async Task<RetailPlayerInputs> ReadAsync(
        string candidatePath, string expectedCandidateDigest, string fixturePath,
        string expectedFixtureSha256, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fixturePath);
        if (!string.Equals(Path.GetExtension(fixturePath), ".sav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The QA fixture must be an explicitly selected .sav file.");

        var hasher = new ContentHasher();
        SmokeWorkspace.CheckPath(candidatePath);
        SmokeWorkspace.CheckPath(fixturePath);
        var candidate = await ModInstaller.ReadCandidateSourceAsync(
            candidatePath, hasher, cancellationToken, requireIndexedProvenance: true).ConfigureAwait(false);
        if (!string.Equals(candidate.ContentDigest, expectedCandidateDigest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Candidate digest differs from the expected release-content digest.");

        var fixture = await hasher.HashFileAsync(Path.GetFullPath(fixturePath), cancellationToken)
            .ConfigureAwait(false);
        if (fixture.ByteLength == 0 || !string.Equals(fixture.Sha256, expectedFixtureSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Fixture SHA-256 differs from the expected identity or the save is empty.");
        return new(candidate, fixture);
    }
}
