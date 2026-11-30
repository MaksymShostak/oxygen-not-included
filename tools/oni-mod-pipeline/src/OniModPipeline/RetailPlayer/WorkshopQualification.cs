using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check the candidate's actual Workshop artifacts and the external exact-candidate test row without a game or an Uploader.</summary>
internal static class WorkshopQualification
{
    internal const string RowName = "ProvenanceBoundArtifact_WhenPackageBoundaryIsInspected_ContainsOnlyDeclaredRuntimeFiles (ExactReleaseCandidate)";
    internal sealed record Evidence(string StaticId, string Version, string CandidateRunId, string CandidateDigest,
        string? BuildProvenanceSha256, string ExactTrxSha256, string PassedRow, WorkshopListingProvenance WorkshopListing);

    internal static async Task<Evidence> ReadAsync(string candidate, string expectedDigest, string trx, string expectedTrx, CancellationToken token)
    {
        SmokeWorkspace.CheckPath(candidate); SmokeWorkspace.CheckPath(trx);
        string relative = Path.GetRelativePath(Path.GetFullPath(candidate), Path.GetFullPath(trx));
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Select the external post-preparation TRX outside the candidate directory.");
        var source = await ModInstaller.ReadCandidateSourceAsync(candidate, new ContentHasher(), token, requireIndexedProvenance: true).ConfigureAwait(false);
        if (!string.Equals(source.ContentDigest, expectedDigest, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Candidate digest mismatch.");
        ReleaseCandidateVerifier.CreateDefault().InspectListingForQualification(source);
        using var file = new FileStream(trx, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > 16 * 1024 * 1024) throw new InvalidDataException("Exact-candidate TRX must be between 1 byte and 16 MiB.");
        string sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
        if (!string.Equals(sha, expectedTrx, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The selected external TRX has a different SHA-256.");
        file.Position = 0;
        using var xml = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16 * 1024 * 1024 });
        var document = XDocument.Load(xml);
        CheckRow(document, source.Layout.RunId, source.Provenance.RepositoryCommit, source.ContentDigest);
        return new(source.Layout.StaticId, source.Layout.Version, source.Layout.RunId, source.ContentDigest, source.PreparedProvenanceSha256, sha, RowName, source.Provenance.WorkshopListing);
    }

    internal static void CheckRow(XDocument document, string run, string commit, string digest)
    {
        if (!ReleaseCandidateVerifier.PassedTrx(document)) throw new InvalidDataException("The exact-candidate test run did not pass.");
        var root = document.Root!; var ns = root.Name.Namespace;
        var rows = root.Element(ns + "Results")?.Elements(ns + "UnitTestResult").Where(r => (string?)r.Attribute("testName") == RowName).ToArray();
        if (rows is not { Length: 1 } || (string?)rows[0].Attribute("outcome") != "Passed") throw new InvalidDataException("The passing ExactReleaseCandidate row is missing or ambiguous.");
        var output = ((string?)rows[0].Element(ns + "Output")?.Element(ns + "StdOut") ?? "").Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        string identity = $"Verified candidate run={run} commit={commit} contentDigest={digest}";
        if (output.Count(l => l == "Package contract row: ExactReleaseCandidate") != 1 ||
            !output.Where(l => l.StartsWith("Verified candidate run=", StringComparison.Ordinal)).SequenceEqual(new[] { identity }))
            throw new InvalidDataException("The named row did not verify this candidate run, Git commit and content digest.");
    }
}
