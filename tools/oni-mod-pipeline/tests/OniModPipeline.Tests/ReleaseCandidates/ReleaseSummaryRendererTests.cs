using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.ModProfiles;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;
public sealed class ReleaseSummaryRendererTests
{
    [Test]
    public async Task PreparedMixedCandidate_IdentifiesTheOnlyHumanCheck()
    {
        using var fixture = new PreparationFixture();
        var checks = AcceptanceEvidencePolicy.RetailCheckIds.Select(id =>
            new AcceptanceCheckProfile(id, id, true, "setup", "action", "expected", AcceptanceEvidenceSource.RetailPlayer)).ToList();
        checks.Add(new("workshop-description-uploader-line-structure", "Uploader rehearsal", true, "setup", "paste and cancel", "line structure retained"));
        var profile = fixture.Profile with { AcceptanceChecks = checks, RetailFixtureManifestSha256 = new string('a',64) };
        var prepared = await fixture.Preparer.PrepareAsync(fixture.Request with { Profile = profile }, CancellationToken.None);
        await Assert.That(prepared.IsSuccess).IsTrue().Because(CandidateFixture.Render(prepared.Diagnostics));
        var summary = await File.ReadAllTextAsync(fixture.Layout.ReleaseSummaryPath);
        await Assert.That(summary).Contains("Retail gameplay checks: `7`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Human observations: `1`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Uploader rehearsal", StringComparison.Ordinal);
    }

    [Test]
    public async Task VerifyAsync_WhenReady_RendersCompleteHumanUploaderSummary()
    {
        await using var candidate = await CandidateFixture.CreateReadyAsync();

        var result = await candidate.VerifyAsync();

        await Assert.That(result.IsSuccess).IsTrue().Because(CandidateFixture.Render(result.Diagnostics));
        var summary = await File.ReadAllTextAsync(candidate.Layout.ReleaseSummaryPath);
        await Assert.That(summary).Contains("Candidate state: `ready-for-upload`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Static ID: `Example.Mod`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Title: Example Mod", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Version: `1.2.3`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Repository commit:", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Release-content digest:", StringComparison.Ordinal);
        await Assert.That(summary).Contains(".NET SDK:", StringComparison.Ordinal);
        await Assert.That(summary).Contains("ONI game build metadata:", StringComparison.Ordinal);
        await Assert.That(summary).Contains("| Automated test | Required | Result | TRX |", StringComparison.Ordinal);
        await Assert.That(summary).Contains("| Acceptance check | Required | Outcome | Note |", StringComparison.Ordinal);
        await Assert.That(summary).Contains("First check", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Second check", StringComparison.Ordinal);
        await Assert.That(summary).Contains(candidate.Layout.WorkshopContentDirectory, StringComparison.Ordinal);
        await Assert.That(summary).Contains(candidate.Layout.DescriptionPath, StringComparison.Ordinal);
        await Assert.That(summary).Contains(candidate.Layout.ChangeNotesPath, StringComparison.Ordinal);
        await Assert.That(summary).Contains(Path.Combine(candidate.Layout.WorkshopListingDirectory, "preview.png"), StringComparison.Ordinal);
        await Assert.That(summary).Contains("Preview format and size: `png`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Mod types / tags: `tweaks`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("DLC compatibility: `Base Game`", StringComparison.Ordinal);
        await Assert.That(summary).Contains("Steam publication has not occurred.", StringComparison.Ordinal);
    }
}
