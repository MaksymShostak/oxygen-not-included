using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

public sealed class RetailAcceptanceRecordingTests
{
    private const string Observation = "Notepad 11, Uploader 1. Paragraphs, headings and lists retained their line breaks. Cancelled with all updates disabled.";

    [Test]
    public async Task HumanOnlyCandidate_PreservesTheHistoricalPlanAndReceiptBytes()
    {
        await using var candidate = await CandidateFixture.CreateReadyAsync();
        var plan = await candidate.ReadJsonAsync<AcceptanceTestPlan>(candidate.Layout.AcceptanceTestPlanPath);
        var result = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.AcceptanceTestResultsPath);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        string OldFile(object value) => JsonSerializer.Serialize(value, options).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        string oldPlan = OldFile(new { plan.SchemaVersion, plan.StaticId, plan.Version, plan.ContentDigest, plan.PreparedAtUtc,
            Checks = plan.Checks.Select(c => new { c.Id, c.Title, c.Required, c.Setup, c.Action, c.Expected }) });
        string oldResults = OldFile(new { result.SchemaVersion, result.Tester, result.RecordedAtUtc, result.ContentDigest, result.AcceptancePlanSha256,
            Checks = result.Checks.Select(c => new { c.Id, c.Title, c.Setup, c.Action, c.Expected, c.Outcome, c.Note }) });
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.AcceptanceTestPlanPath)).IsEqualTo(oldPlan);
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.AcceptanceTestResultsPath)).IsEqualTo(oldResults);
        await Assert.That((await candidate.VerifyAsync()).Value!.State).IsEqualTo(ReleaseCandidateState.ReadyForUpload);
    }

    [Test]
    public async Task MixedPlan_PromptsOnlyForUploaderAndReplaysOriginalEvidenceOnEveryVerification()
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        var console = new FakeAcceptanceConsole(true);
        var recorder = AcceptanceRecorder.CreateDefault(console);
        await candidate.InstallAsync();
        await Assert.That((await candidate.VerifyAsync()).Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        await Assert.That((await recorder.RecordAsync(candidate.Root, "Tester", CancellationToken.None)).IsSuccess).IsFalse();
        await Assert.That(console.InteractionCount).IsEqualTo(0);
        await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();

        console.Outcomes.Enqueue(AcceptanceOutcome.Passed);
        console.RequiredValues.Enqueue(Observation);
        var recorded = await recorder.RecordAsync(candidate.Root, "Tester", bundle, CancellationToken.None);
        await Assert.That(recorded.IsSuccess).IsTrue().Because(CandidateFixture.Render(recorded.Diagnostics));
        await Assert.That(console.InteractionCount).IsEqualTo(2);
        var original = await File.ReadAllBytesAsync(candidate.Layout.AcceptanceTestResultsPath);
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.AcceptanceTestResultsPath);
        var proof = receipt.RetailEvidence!;
        await Assert.That(proof.Candidate.RunId).IsEqualTo(candidate.Layout.RunId);
        await Assert.That(receipt.Checks.Count(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer)).IsEqualTo(7);
        await Assert.That(receipt.Checks.Single(check => check.EvidenceSource == AcceptanceEvidenceSource.Human).Note).IsEqualTo(Observation);
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.AcceptanceTestResultsPath)).DoesNotContain(bundle);
        await Assert.That((await candidate.VerifyAsync()).Value!.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-required");
        var verified = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(verified.IsSuccess).IsTrue().Because(CandidateFixture.Render(verified.Diagnostics));
        var summary = await File.ReadAllTextAsync(candidate.Layout.ReleaseSummaryPath);
        await Assert.That(summary).Contains("Retail player");
        await Assert.That(summary).Contains("Human");

        string resultPath = Path.Combine(bundle, proof.Candidate.ContentDigest, proof.Runs[0].AttemptId, "result.json");
        byte[] sourceBytes = await File.ReadAllBytesAsync(resultPath);
        await File.AppendAllTextAsync(resultPath, " ");
        var stale = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(stale.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        await Assert.That(stale.Value.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-invalid");
        await Assert.That(stale.Value.IrreversibleInvalidation).IsNull();
        await File.WriteAllBytesAsync(resultPath, sourceBytes);
        await Assert.That((await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None)).IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(candidate.Layout.AcceptanceTestResultsPath)).IsEquivalentTo(original);
    }

    [Test]
    [Arguments("wrong-run")]
    [Arguments("blank-uploader")]
    [Arguments("cancel")]
    [Arguments("changed-embedded-proof")]
    [Arguments("false-human-attribution")]
    [Arguments("missing-embedded-proof")]
    [Arguments("blank-stored-uploader")]
    [Arguments("failed-uploader")]
    [Arguments("changed-during-uploader")]
    public async Task MixedPlan_RejectsInvalidOrIncompleteAttestations(string example)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var external = new TemporaryDirectory();
        string selection = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        if (example == "wrong-run")
        {
            string manifestPath = Path.Combine(selection, RetailAcceptanceEvidence.ManifestName);
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
            manifest["candidate"]!["runId"] = "20261201T120000.0000000Z-0123456789abcdef";
            await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());
        }
        using var cancel = new CancellationTokenSource();
        var console = new FakeAcceptanceConsole(true);
        console.Outcomes.Enqueue(example == "failed-uploader" ? AcceptanceOutcome.Failed : AcceptanceOutcome.Passed);
        console.RequiredValues.Enqueue(example == "blank-uploader" ? "  " : Observation);
        if (example == "failed-uploader") console.Notes.Enqueue("The pasted lines were joined. Cancelled.");
        if (example == "cancel") console.BeforeFirstOutcome = cancel.Cancel;
        if (example == "changed-during-uploader")
        {
            string source = Directory.EnumerateFiles(selection, "result.json", SearchOption.AllDirectories).First();
            console.BeforeFirstOutcome = () => File.AppendAllText(source, " ");
        }
        var recorder = AcceptanceRecorder.CreateDefault(console);
        if (example == "cancel")
        {
            await Assert.That(async () => await recorder.RecordAsync(candidate.Root, "Tester", selection, cancel.Token))
                .Throws<OperationCanceledException>();
            await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();
            return;
        }
        var result = await recorder.RecordAsync(candidate.Root, "Tester", selection, cancel.Token);
        if (example == "failed-uploader")
        {
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That((await candidate.Verifier.VerifyAsync(candidate.Root, selection, cancel.Token)).Value!.State)
                .IsEqualTo(ReleaseCandidateState.AcceptanceFailed);
            return;
        }
        if (example is "blank-uploader" or "wrong-run" or "changed-during-uploader")
        {
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();
            if (example == "wrong-run") await Assert.That(console.InteractionCount).IsEqualTo(0);
            return;
        }
        await Assert.That(result.IsSuccess).IsTrue().Because(CandidateFixture.Render(result.Diagnostics));
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.AcceptanceTestResultsPath);
        if (example == "changed-embedded-proof")
        {
            var proof = receipt.RetailEvidence!;
            var different = RetailAcceptanceProof.Create(proof.Candidate, proof.FixtureManifest, proof.Runs.Select((run, i) =>
                i == 0 ? run with { ResultSha256 = new string('b', 64) } : run), proof.BundleManifestSha256);
            receipt = receipt with { RetailEvidence = different };
        }
        else if (example == "missing-embedded-proof") receipt = receipt with { RetailEvidence = null };
        else if (example == "blank-stored-uploader") receipt = receipt with { Checks = receipt.Checks.Select(check =>
            check.Id == AcceptanceEvidencePolicy.UploaderCheckId ? check with { Note = "" } : check).ToArray() };
        else receipt = receipt with { Checks = receipt.Checks.Select((check, i) => i == 0
            ? check with { EvidenceSource = AcceptanceEvidenceSource.Human } : check).ToArray() };
        await candidate.WriteJsonAsync(candidate.Layout.AcceptanceTestResultsPath, receipt);
        var tampered = await candidate.Verifier.VerifyAsync(candidate.Root, selection, cancel.Token);
        await Assert.That(tampered.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        if (example == "changed-embedded-proof")
            await Assert.That(tampered.Value.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-mismatch");
        else await Assert.That(tampered.Value.IrreversibleInvalidation).IsNotNull();
    }
}
