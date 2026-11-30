using System.Xml.Linq;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class WorkshopQualificationTests
{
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
