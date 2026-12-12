using System.Xml.Linq;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Cli;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopQualificationTests
{
    [Test]
    [Arguments("exact", true)]
    [Arguments("renamed-row", false)]
    [Arguments("missing-marker", false)]
    [Arguments("duplicate-marker", false)]
    [Arguments("competing-proof", false)]
    [Arguments("stale-report-hash", false)]
    [Arguments("changed-candidate-bytes", false)]
    [Arguments("internal-report", false)]
    public async Task InspectListing_EvaluatesTheOriginalExternalReportWithoutChangingReadiness(string example, bool valid)
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        using var external = new TemporaryDirectory();
        var layout = candidate.Layout;
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(layout.BuildProvenancePath);
        byte[] readiness = await File.ReadAllBytesAsync(layout.ReleaseReadinessReportPath);
        string digest = provenance.ReleaseContentDigest;
        string identity = $"Verified candidate run={layout.RunId} commit={provenance.RepositoryCommit} contentDigest={digest}";
        string stdout = example == "missing-marker" ? identity : "Package contract row: ExactReleaseCandidate\n" + identity;
        if (example == "duplicate-marker") stdout += "\nPackage contract row: ExactReleaseCandidate";
        if (example == "competing-proof") stdout += "\n" + identity + "extra";
        string testName = example == "renamed-row"
            ? "RenamedPackageCheck (ExactReleaseCandidate)"
            : WorkshopQualification.RowName;
        XNamespace n = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var report = new XDocument(new XElement(n + "TestRun",
            new XElement(n + "Results",
                new XElement(n + "UnitTestResult", new XAttribute("testName", testName), new XAttribute("outcome", "Passed"),
                    new XElement(n + "Output", new XElement(n + "StdOut", stdout)))),
            new XElement(n + "ResultSummary", new XAttribute("outcome", "Completed"),
                new XElement(n + "Counters", new XAttribute("total", 1), new XAttribute("executed", 1), new XAttribute("passed", 1),
                    new XAttribute("failed", 0), new XAttribute("error", 0), new XAttribute("timeout", 0), new XAttribute("aborted", 0)))));
        string trx = example == "internal-report"
            ? Path.Combine(layout.ReleaseEvidenceDirectory, "exact-candidate.trx")
            : external.GetPath("exact-candidate.trx");
        report.Save(trx);
        string hash = CandidateFixture.Sha256(await File.ReadAllBytesAsync(trx));
        if (example == "stale-report-hash") await File.AppendAllTextAsync(trx, "\n");
        if (example == "changed-candidate-bytes") await File.AppendAllTextAsync(layout.DescriptionPath, "changed");

        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", "inspect-listing",
            "--candidate", candidate.Root, "--candidate-digest", digest, "--exact-candidate-trx", trx, "--trx-sha256", hash]);

        await Assert.That(result.ExitCode).IsEqualTo(valid ? 0 : 2).Because(result.StandardError);
        if (valid)
        {
            using var output = JsonDocument.Parse(result.StandardOutput);
            await Assert.That(output.RootElement.GetProperty("candidateRunId").GetString()).IsEqualTo(layout.RunId);
            await Assert.That(output.RootElement.GetProperty("exactTrxSha256").GetString()).IsEqualTo(hash);
        }
        await Assert.That((await File.ReadAllBytesAsync(layout.ReleaseReadinessReportPath)).SequenceEqual(readiness)).IsTrue();
        await Assert.That(File.Exists(layout.InstallationReceiptPath)).IsFalse();
    }

    [Test]
    public async Task ReadAsync_RejectsATrxInsideTheCandidateBeforeInspectingItsContents()
    {
        using var temp = new TemporaryDirectory();
        var root = temp.GetPath("candidate");
        var ex = await Assert.That(async () => await WorkshopQualification.ReadAsync(root, new string('a',64),
            Path.Combine(root, "release-evidence", "extra.trx"), new string('b',64), CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(ex!.Message).Contains("outside the candidate");
    }

    [Test]
    [Arguments("exact", true)]
    [Arguments("different-digest", false)]
    [Arguments("different-run", false)]
    [Arguments("other-row-stdout", false)]
    [Arguments("duplicate-row", false)]
    [Arguments("failed-summary", false)]
    public async Task CheckRow_RequiresTheExactCandidateIdentityInThePassingNamedRow(string test, bool valid)
    {
        XNamespace n = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        string text = "Package contract row: ExactReleaseCandidate\nVerified candidate run=r1 commit=abc contentDigest=" + (test == "different-digest" ? "other" : "0123");
        XElement Row(string name, string output) => new(n + "UnitTestResult", new XAttribute("testName", name), new XAttribute("outcome", "Passed"),
            new XElement(n + "Output", new XElement(n + "StdOut", output)));
        var rows = new XElement(n + "Results", Row(WorkshopQualification.RowName, test == "other-row-stdout" ? "" : text));
        if (test == "other-row-stdout") rows.Add(Row("PublishedBaseline", text));
        if (test == "duplicate-row") rows.Add(Row(WorkshopQualification.RowName, text));
        var counters = new XElement(n + "Counters", new XAttribute("total", 1), new XAttribute("executed", 1), new XAttribute("passed", 1),
            new XAttribute("failed", test == "failed-summary" ? 1 : 0), new XAttribute("error", 0), new XAttribute("timeout", 0), new XAttribute("aborted", 0));
        var doc = new XDocument(new XElement(n + "TestRun", rows, new XElement(n + "ResultSummary", new XAttribute("outcome", "Completed"), counters)));
        bool accepted;
        try { WorkshopQualification.CheckRow(doc, test == "different-run" ? "r2" : "r1", "abc", "0123"); accepted = true; }
        catch (InvalidDataException) { accepted = false; }
        await Assert.That(accepted).IsEqualTo(valid);
    }
}
