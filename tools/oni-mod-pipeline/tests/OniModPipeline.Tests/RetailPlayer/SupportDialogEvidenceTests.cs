using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Cli;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class SupportDialogEvidenceTests
{
    [Test]
    public async Task SupportCommand_RequiresItsOwnProfileSelection()
    {
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", "support-report", "--help"]);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput).Contains("--shared-profile-support");
        await Assert.That(result.StandardOutput).DoesNotContain("--shared-profile-smoke");
    }

    [Test]
    [Arguments("correct", true)]
    [Arguments("another-issue", false)]
    [Arguments("another-report", false)]
    [Arguments("extra-field", false)]
    [Arguments("unexpected-shortening", false)]
    public async Task CapturedUrl_RequiresOnlyTheFreshBoundedSummary(string variation, bool expected)
    {
        const string id = "113e5d38-e2a7-45b3-a0a5-18062a405741";
        const string start = "https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml&diagnostics=";
        const string summary = "- Report ID: `" + id + "`\n- Operator notes: one & two";
        string url = start + Uri.EscapeDataString(summary);
        if (variation == "another-issue") url = url.Replace("/issues/new", "/issues/1", StringComparison.Ordinal);
        if (variation == "another-report") url = start + Uri.EscapeDataString(summary.Replace(id, Guid.Empty.ToString(), StringComparison.Ordinal));
        if (variation == "extra-field") url += "&body=extra";
        if (variation == "unexpected-shortening") url = start + Uri.EscapeDataString(id + "… [summary shortened; full details are in the local report file]");
        await Assert.That(SupportDialogEvidence.ValidUrl(url, summary, id)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("standard", true)]
    [Arguments("changed-hash", false)]
    [Arguments("untracked-file", false)]
    [Arguments("report-id-mismatch", false)]
    [Arguments("unconsented-log", false)]
    public async Task Inspect_BindsOnePrivateReportToItsBytesAndVisibleIdentity(string trial, bool valid)
    {
        using var root = new TemporaryDirectory();
        const string id = "11de23a0695544c8ad44438c68102cf7";
        const string filename = "temperature-limit-support-20261201-11de23a0.json";
        var stage = root.GetPath("support-qa", "standard");
        var folder = Directory.CreateDirectory(Path.Combine(stage, "DeliveryTemperatureLimit", "support-reports")).FullName;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2,
            reportId = trial == "report-id-mismatch" ? Guid.NewGuid().ToString("N") : id, reportKind = "standard" });
        if (trial == "unconsented-log")
            bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2, reportId = id, reportKind = "standard", playerLog = "unexpected content" });
        await File.WriteAllBytesAsync(Path.Combine(folder, filename), bytes);
        if (trial == "untracked-file") await File.WriteAllTextAsync(Path.Combine(folder, "stale.json"), "{}");
        string summary = "- Report ID: `" + id + "`\n- Local report file: `" + filename + "`";
        await File.WriteAllTextAsync(Path.Combine(stage, "handoff.json"), JsonSerializer.Serialize(new { summary, writerSummary = summary, url = (string?)null }));
        var row = new { stage = "standard", file = filename, requestedLink = false, fileSha256 =
            trial == "changed-hash" ? new string('f', 64) : Convert.ToHexStringLower(SHA256.HashData(bytes)) };
        var facts = JsonSerializer.SerializeToElement(new { cases = new[] { row } });
        if (!valid)
        {
            await Assert.That(() => SupportDialogEvidence.Inspect(root.Path, new string('a',32), facts)).Throws<InvalidDataException>();
            return;
        }
        var actual = SupportDialogEvidence.Inspect(root.Path, new string('a',32), facts).Single();
        await Assert.That(actual.Id).IsEqualTo(id);
        await Assert.That(actual.SummaryMatches && actual.UrlMatches).IsTrue();
        await Assert.That(actual.LogState).IsEqualTo("not-included");
    }

    [Test]
    public async Task MissingConsentObservation_CannotPassDefaultLocalCreation()
    {
        var raw = JsonSerializer.SerializeToElement(new { cases = Array.Empty<object>(), complete = true, handoffVerified = true });
        var result = SupportDialogEvidence.Evaluate(raw, []);
        await Assert.That(result.Combined.Status).IsEqualTo("inconclusive");
    }
}
