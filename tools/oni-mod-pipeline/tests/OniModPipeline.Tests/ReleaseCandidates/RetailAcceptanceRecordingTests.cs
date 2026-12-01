using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.Cli;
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
    [Arguments(null)]
    [Arguments("Named caller")]
    public async Task RetailOnlyPlan_RecordsAllSevenChecksWithoutReadingInput(string? suppliedTester)
    {
        await using var candidate = await CandidateFixture.CreateRetailOnlyAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        var plain = await candidate.VerifyAsync();
        await Assert.That(plain.Value!.BlockingConditions.Single().Id).IsEqualTo("acceptance-test-results-missing");
        await Assert.That(plain.Value.BlockingConditions.Single().Summary).DoesNotContain("human", StringComparison.OrdinalIgnoreCase);
        var inspected = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(inspected.Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        var pending = inspected.Value.BlockingConditions.Single();
        await Assert.That(pending.Id).IsEqualTo("retail-acceptance-record-pending");
        await Assert.That(pending.Summary).Contains("7/7");
        await Assert.That(pending.Summary).Contains("record-acceptance");
        await Assert.That(pending.Summary).DoesNotContain("human", StringComparison.OrdinalIgnoreCase);
        var unrecorded = await File.ReadAllTextAsync(candidate.Layout.ReleaseSummaryPath);
        await Assert.That(unrecorded).Contains("Retail gameplay checks: `7`");
        await Assert.That(unrecorded).DoesNotContain("Human observations:");
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();

        var console = new FakeAcceptanceConsole(interactive: false);
        using var commandFixture = new PipelineCommandFixture(includeTests: false);
        var root = CliApplication.CreateRootCommand(commandFixture.Services with { AcceptanceRecorder = AcceptanceRecorder.CreateDefault(console) });
        string[] command = ["record-acceptance", "--candidate", candidate.Root, "--retail-evidence", bundle];
        if (suppliedTester != null) command = [.. command, "--tester", suppliedTester];
        var missing = await DiagnoseCommandTests.InvokeAsync(root, ["record-acceptance", "--candidate", candidate.Root]);
        await Assert.That(missing.ExitCode).IsEqualTo((int)PipelineExitCode.ReleaseNotReady);
        var invalid = await DiagnoseCommandTests.InvokeAsync(root, ["record-acceptance", "--candidate", candidate.Root,
            "--retail-evidence", external.GetPath("absent-bundle")]);
        await Assert.That(invalid.ExitCode).IsEqualTo((int)PipelineExitCode.ReleaseNotReady);
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        var recorded = await DiagnoseCommandTests.InvokeAsync(root, command);
        await Assert.That(recorded.ExitCode).IsEqualTo(0).Because(recorded.StandardError);
        await Assert.That(recorded.StandardOutput).Contains(candidate.Layout.RecordedAcceptanceResultsPath);
        await Assert.That(console.InteractionCount).IsEqualTo(0);
        byte[] receiptBytes = await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath);
        using var receipt = JsonDocument.Parse(receiptBytes);
        await Assert.That(receipt.RootElement.GetProperty("tester").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(receipt.RootElement.GetProperty("recordingSource").GetString()).IsEqualTo("retail-player");
        var checks = receipt.RootElement.GetProperty("checks").EnumerateArray().ToArray();
        await Assert.That(checks.Select(row => row.GetProperty("id").GetString()).SequenceEqual(AcceptanceEvidencePolicy.RetailCheckIds)).IsTrue();
        await Assert.That(checks.All(row => row.GetProperty("evidenceSource").GetString() == "retail-player" &&
            row.GetProperty("outcome").GetString() == "passed" && row.GetProperty("note").ValueKind == JsonValueKind.Null)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.RecordedAcceptanceSealPath))
            .IsEqualTo(Convert.ToHexStringLower(SHA256.HashData(receiptBytes)) + "\n");
        await Assert.That((await DiagnoseCommandTests.InvokeAsync(root, command)).ExitCode).IsEqualTo((int)PipelineExitCode.ReleaseNotReady);
        await Assert.That(await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath)).IsEquivalentTo(receiptBytes);
        await Assert.That((await candidate.VerifyAsync()).Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        var ready = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(ready.Value!.State).IsEqualTo(ReleaseCandidateState.ReadyForUpload).Because(CandidateFixture.Render(ready.Diagnostics));
        await Assert.That(ready.Value.AcceptanceTester).IsNull();
        var summary = await File.ReadAllTextAsync(candidate.Layout.ReleaseSummaryPath);
        await Assert.That(summary).Contains("ONI Mod Pipeline recorded the verified retail-player evidence.");
        await Assert.That(summary).DoesNotContain("Human observer:");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RetailOnlyPlan_RejectsHumanAttributionEvenWithARecomputedSeal(bool setTester)
    {
        await using var candidate = await CandidateFixture.CreateRetailOnlyAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        var recorder = AcceptanceRecorder.CreateDefault(new FakeAcceptanceConsole(false));
        await Assert.That((await recorder.RecordAsync(candidate.Root, null, bundle, CancellationToken.None)).IsSuccess).IsTrue();
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.RecordedAcceptanceResultsPath);
        receipt = setTester ? receipt with { Tester = "invented observer" } : receipt with { RecordingSource = AcceptanceEvidenceSource.Human };
        await candidate.WriteJsonAsync(candidate.Layout.RecordedAcceptanceResultsPath, receipt);
        await File.WriteAllTextAsync(candidate.Layout.RecordedAcceptanceSealPath,
            Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath))) + "\n");
        var result = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        await Assert.That(result.Value.IrreversibleInvalidation).IsNotNull();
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
        var unattended = new FakeAcceptanceConsole(false);
        var denied = await AcceptanceRecorder.CreateDefault(unattended).RecordAsync(candidate.Root, "Named tester", bundle, CancellationToken.None);
        await Assert.That(denied.Diagnostics.Single().Id).IsEqualTo(DiagnosticIds.AcceptanceRequiresInteractiveTerminal);
        await Assert.That(unattended.InteractionCount).IsEqualTo(0);
        await Assert.That((await candidate.VerifyAsync()).Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        var invalidSelection = await candidate.Verifier.VerifyAsync(candidate.Root, external.GetPath("absent"), CancellationToken.None);
        await Assert.That(invalidSelection.Value!.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-invalid");
        await Assert.That(invalidSelection.Value.IrreversibleInvalidation).IsNull();
        var preHuman = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            ["verify-release", "--candidate", candidate.Root, "--retail-evidence", bundle, "--format", "json"]);
        await Assert.That(preHuman.ExitCode).IsEqualTo((int)PipelineExitCode.ReleaseNotReady);
        using var rendered = JsonDocument.Parse(preHuman.StandardOutput);
        var report = rendered.RootElement.GetProperty("value");
        await Assert.That(report.GetProperty("state").GetString()).IsEqualTo("awaiting-acceptance");
        var pending = report.GetProperty("blockingConditions").EnumerateArray().Single();
        await Assert.That(pending.GetProperty("id").GetString()).IsEqualTo("human-acceptance-pending");
        await Assert.That(pending.GetProperty("summary").GetString()).Contains("7/7");
        await Assert.That(pending.GetProperty("summary").GetString()).Contains(AcceptanceEvidencePolicy.UploaderCheckId);
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        await Assert.That((await recorder.RecordAsync(candidate.Root, "Tester", CancellationToken.None)).IsSuccess).IsFalse();
        await Assert.That(console.InteractionCount).IsEqualTo(0);
        await Assert.That(File.Exists(candidate.Layout.RecordedAcceptanceResultsPath)).IsFalse();

        console.Outcomes.Enqueue(AcceptanceOutcome.Passed);
        console.RequiredValues.Enqueue(Observation);
        var recorded = await recorder.RecordAsync(candidate.Root, "Tester", bundle, CancellationToken.None);
        await Assert.That(recorded.IsSuccess).IsTrue().Because(CandidateFixture.Render(recorded.Diagnostics));
        await Assert.That(recorded.Value!.ResultsPath).IsEqualTo(candidate.Layout.RecordedAcceptanceResultsPath);
        await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();
        await Assert.That(console.InteractionCount).IsEqualTo(2);
        var original = await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath);
        string originalHash = Convert.ToHexStringLower(SHA256.HashData(original));
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.RecordedAcceptanceSealPath)).IsEqualTo(originalHash + "\n");
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.RecordedAcceptanceResultsPath);
        var proof = receipt.RetailEvidence!;
        await Assert.That(proof.Candidate.RunId).IsEqualTo(candidate.Layout.RunId);
        await Assert.That(receipt.Checks.Count(check => check.EvidenceSource == AcceptanceEvidenceSource.RetailPlayer)).IsEqualTo(7);
        await Assert.That(receipt.Checks.Single(check => check.EvidenceSource == AcceptanceEvidenceSource.Human).Note).IsEqualTo(Observation);
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.RecordedAcceptanceResultsPath)).DoesNotContain(bundle);
        await Assert.That((await candidate.VerifyAsync()).Value!.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-required");
        var verified = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(verified.IsSuccess).IsTrue().Because(CandidateFixture.Render(verified.Diagnostics));
        var index = verified.Value!.EvidenceIndex.Where(entry => entry.Path.StartsWith("release-evidence/recorded-acceptance/", StringComparison.Ordinal)).ToArray();
        await Assert.That(index.Length).IsEqualTo(2);
        await Assert.That(index.Single(entry => entry.Path.EndsWith(".json", StringComparison.Ordinal)).Sha256).IsEqualTo(originalHash);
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
        await Assert.That(await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath)).IsEquivalentTo(original);
    }

    [Test]
    [Arguments("wrong-run")]
    [Arguments("blank-uploader")]
    [Arguments("cancel")]
    [Arguments("changed-embedded-proof")]
    [Arguments("false-human-attribution")]
    [Arguments("automated-mixed-observer")]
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
            await Assert.That(File.Exists(candidate.Layout.RecordedAcceptanceResultsPath)).IsFalse();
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
            await Assert.That(File.Exists(candidate.Layout.RecordedAcceptanceResultsPath)).IsFalse();
            if (example == "wrong-run") await Assert.That(console.InteractionCount).IsEqualTo(0);
            return;
        }
        await Assert.That(result.IsSuccess).IsTrue().Because(CandidateFixture.Render(result.Diagnostics));
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.RecordedAcceptanceResultsPath);
        if (example == "changed-embedded-proof")
        {
            var proof = receipt.RetailEvidence!;
            var different = RetailAcceptanceProof.Create(proof.Candidate, proof.FixtureManifest, proof.Runs.Select((run, i) =>
                i == 0 ? run with { ResultSha256 = new string('b', 64) } : run), proof.BundleManifestSha256);
            receipt = receipt with { RetailEvidence = different };
        }
        else if (example == "missing-embedded-proof") receipt = receipt with { RetailEvidence = null };
        else if (example == "automated-mixed-observer") receipt = receipt with { Tester = null, RecordingSource = AcceptanceEvidenceSource.RetailPlayer };
        else if (example == "blank-stored-uploader") receipt = receipt with { Checks = receipt.Checks.Select(check =>
            check.Id == AcceptanceEvidencePolicy.UploaderCheckId ? check with { Note = "" } : check).ToArray() };
        else receipt = receipt with { Checks = receipt.Checks.Select((check, i) => i == 0
            ? check with { EvidenceSource = AcceptanceEvidenceSource.Human } : check).ToArray() };
        await candidate.WriteJsonAsync(candidate.Layout.RecordedAcceptanceResultsPath, receipt);
        // Exercise the independent semantic and private-evidence gates even for a deliberately reconstructed pair.
        await File.WriteAllTextAsync(candidate.Layout.RecordedAcceptanceSealPath,
            Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(candidate.Layout.RecordedAcceptanceResultsPath))) + "\n");
        var tampered = await candidate.Verifier.VerifyAsync(candidate.Root, selection, cancel.Token);
        await Assert.That(tampered.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        if (example == "changed-embedded-proof")
            await Assert.That(tampered.Value.BlockingConditions.Single().Id).IsEqualTo("retail-evidence-mismatch");
        else await Assert.That(tampered.Value.IrreversibleInvalidation).IsNotNull();
    }

    [Test]
    [Arguments("human-outcome")]
    [Arguments("human-note")]
    [Arguments("unsealed-flat")]
    [Arguments("missing-seal")]
    [Arguments("extra-file")]
    public async Task MixedReceipt_RejectsChangesBeforeFirstVerification(string change)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        var console = new FakeAcceptanceConsole(true);
        console.Outcomes.Enqueue(change == "human-outcome" ? AcceptanceOutcome.Failed : AcceptanceOutcome.Passed);
        if (change == "human-outcome") console.Notes.Enqueue("The pasted lines joined. Cancelled.");
        else console.RequiredValues.Enqueue(Observation);
        var recorder = AcceptanceRecorder.CreateDefault(console);
        var recorded = await recorder.RecordAsync(candidate.Root, "Tester", bundle, CancellationToken.None);
        await Assert.That(recorded.Value).IsNotNull();
        switch (change)
        {
            case "unsealed-flat":
                File.Copy(candidate.Layout.RecordedAcceptanceResultsPath, candidate.Layout.AcceptanceTestResultsPath);
                Directory.Move(candidate.Layout.RecordedAcceptanceDirectory, external.GetPath("preserved-receipt"));
                break;
            case "missing-seal":
                File.Delete(candidate.Layout.RecordedAcceptanceSealPath);
                break;
            case "extra-file":
                await File.WriteAllTextAsync(Path.Combine(candidate.Layout.RecordedAcceptanceDirectory, "extra.txt"), "extra");
                break;
            default:
                var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.RecordedAcceptanceResultsPath);
                var edited = receipt with { Checks = receipt.Checks.Select(check => check.EvidenceSource == AcceptanceEvidenceSource.Human
                    ? check with { Outcome = AcceptanceOutcome.Passed, Note = "Changed observation after recording." } : check).ToArray() };
                await candidate.WriteJsonAsync(candidate.Layout.RecordedAcceptanceResultsPath, edited);
                break;
        }

        var result = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
        await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        await Assert.That(result.Value.IrreversibleInvalidation).IsNotNull();
        if (change is "human-outcome" or "human-note")
            await Assert.That(result.Value.IrreversibleInvalidation).Contains("sealed by the recorder");
        await Assert.That((await recorder.RecordAsync(candidate.Root, "Other tester", bundle, CancellationToken.None)).IsSuccess).IsFalse();
    }

    [Test]
    public async Task MixedReceipt_ConcurrentRecordersPublishOneCompleteHumanDisposition()
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        using var both = new Barrier(2);
        Task<OperationResult<AcceptanceRecordingResult>> Start(string name) => Task.Run(async () =>
        {
            var console = new FakeAcceptanceConsole(true);
            console.Outcomes.Enqueue(AcceptanceOutcome.Passed);
            console.RequiredValues.Enqueue(Observation + " " + name);
            console.BeforeFirstOutcome = () =>
            {
                if (!both.SignalAndWait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Both recorders must reach the human check.");
            };
            return await AcceptanceRecorder.CreateDefault(console).RecordAsync(candidate.Root, name, bundle, CancellationToken.None);
        });
        var completed = await Task.WhenAll(Start("First"), Start("Second"));
        await Assert.That(completed.Count(result => result.IsSuccess)).IsEqualTo(1);
        var receipt = await candidate.ReadJsonAsync<AcceptanceTestResults>(candidate.Layout.RecordedAcceptanceResultsPath);
        await Assert.That(receipt.Checks.Single(c => c.EvidenceSource == AcceptanceEvidenceSource.Human).Note).IsEqualTo(Observation + " " + receipt.Tester);
        await Assert.That((await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None)).IsSuccess).IsTrue();
        await Assert.That(Directory.EnumerateDirectories(candidate.Layout.VersionDirectory, ".recorded-acceptance-*.tmp").Any()).IsFalse();
    }

    [Test]
    public async Task MixedReceipt_RetriesAfterPublicationFailureAndChecksTheLockedSnapshot()
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var external = new TemporaryDirectory();
        string bundle = await RetailAcceptanceEvidenceTests.CaptureSyntheticBundleAsync(candidate, external.Path);
        await candidate.InstallAsync();
        // A pre-existing destination prevents the final atomic move; the staged pair cannot leak into this candidate.
        await File.WriteAllTextAsync(candidate.Layout.RecordedAcceptanceDirectory, "occupied");
        await Assert.That(async () => await RecordedAcceptance.PublishAsync(candidate.Layout, [1, 2, 3], CancellationToken.None)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(candidate.Layout.RecordedAcceptanceDirectory)).IsEqualTo("occupied");
        await Assert.That(Directory.EnumerateDirectories(candidate.Layout.VersionDirectory, ".recorded-acceptance-*.tmp").Any()).IsFalse();
        File.Delete(candidate.Layout.RecordedAcceptanceDirectory);

        string abandoned = Directory.CreateDirectory(Path.Combine(candidate.Layout.VersionDirectory, $".recorded-acceptance-{Guid.NewGuid():N}.tmp")).FullName;
        string uncommitted = Path.Combine(abandoned, "acceptance-test-results.json");
        await File.WriteAllTextAsync(uncommitted, "partial staging from an interrupted run");
        await Assert.That((await candidate.VerifyAsync()).Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        var console = new FakeAcceptanceConsole(true);
        console.Outcomes.Enqueue(AcceptanceOutcome.Passed);
        console.RequiredValues.Enqueue(Observation);
        await Assert.That((await AcceptanceRecorder.CreateDefault(console).RecordAsync(candidate.Root, "Tester", bundle, CancellationToken.None)).IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(uncommitted)).IsEqualTo("partial staging from an interrupted run");
        using (File.Open(candidate.Layout.RecordedAcceptanceSealPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var busy = await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None);
            await Assert.That(busy.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
            await Assert.That(busy.Value.IrreversibleInvalidation).IsNull();
        }
        using (var snapshot = await RecordedAcceptance.OpenIfPresentAsync(candidate.Layout, 16 * 1024 * 1024,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }, CancellationToken.None))
        {
            await Assert.That(snapshot!.Results.Tester).IsEqualTo("Tester");
            foreach (string path in new[] { candidate.Layout.RecordedAcceptanceResultsPath, candidate.Layout.RecordedAcceptanceSealPath })
                await Assert.That(() => { using var other = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }).Throws<IOException>();
        }
        await Assert.That((await candidate.Verifier.VerifyAsync(candidate.Root, bundle, CancellationToken.None)).IsSuccess).IsTrue();
    }
}
