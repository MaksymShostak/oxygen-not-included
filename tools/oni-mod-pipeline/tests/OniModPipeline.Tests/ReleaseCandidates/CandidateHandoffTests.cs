using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

/// <summary>Exercises the operator's documents before and after transferring disposable runs.</summary>
public sealed class CandidateHandoffTests
{
    [Test]
    public async Task PreparedCopy_ResolvesFromTheRunBeforeAnyLifecycleWrite()
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        using var destination = new TemporaryDirectory();
        var source = candidate.Layout;
        // The separate report is opaque to the handoff. Its package verdict belongs to inspect-listing.
        var report = Path.Combine(source.ArtifactsDirectory, "exact-candidate.trx");
        await File.WriteAllTextAsync(report, "<TestRun />");
        var copy = await CopyRunAsync(source, destination);
        var external = Path.Combine(copy.ArtifactsDirectory, "exact-candidate.trx");
        File.Copy(report, external);
        await Assert.That(CandidateFixture.Sha256(await File.ReadAllBytesAsync(external)))
            .IsEqualTo(CandidateFixture.Sha256(await File.ReadAllBytesAsync(report)));

        var prior = await candidate.ReadJsonAsync<ReleaseReadinessReport>(copy.ReleaseReadinessReportPath);
        await Assert.That(prior.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        var summary = await File.ReadAllTextAsync(copy.ReleaseSummaryPath);
        var checklist = await File.ReadAllTextAsync(copy.UploaderChecklistPath);
        foreach (var document in new[] { summary, checklist })
        {
            await Assert.That(document).Contains($"run directory `{source.RunId}`", StringComparison.Ordinal);
            await Assert.That(document).Contains(prior.ContentDigest, StringComparison.Ordinal);
            await Assert.That(document).Contains("Publication remains blocked", StringComparison.Ordinal);
            await Assert.That(document).DoesNotContain(source.ArtifactsDirectory, StringComparison.Ordinal);
            await Assert.That(document).DoesNotContain(".staging-", StringComparison.Ordinal);
            await Assert.That(document).Contains("`workshop-content`", StringComparison.Ordinal);
            await Assert.That(Directory.Exists(copy.WorkshopContentDirectory)).IsTrue();
            foreach (var file in new[] { "description.bbcode", "change-notes.bbcode", "preview.png" })
            {
                await Assert.That(document).Contains($"`workshop-listing/{file}`", StringComparison.Ordinal);
                await Assert.That(File.Exists(Path.Combine(copy.WorkshopListingDirectory, file))).IsTrue();
            }
        }
        await Assert.That(summary).Contains("`workshop-listing`", StringComparison.Ordinal);
        await Assert.That(checklist).Contains("`release-evidence/release-summary.md`", StringComparison.Ordinal);
        const string trx = "release-evidence/automated-test-results/example-regressions.trx";
        await Assert.That(summary).Contains($"`{trx}`", StringComparison.Ordinal);
        await Assert.That(File.Exists(Path.Combine(copy.CandidateDirectory, trx))).IsTrue();
    }

    [Test]
    public async Task FailedAcceptance_KeepsBothDocumentsPortableAndBlocked()
    {
        await using var candidate = await CandidateFixture.CreateAcceptanceFailedAsync();
        var result = await candidate.VerifyAsync();
        await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.AcceptanceFailed);
        foreach (var path in new[] { candidate.Layout.ReleaseSummaryPath, candidate.Layout.UploaderChecklistPath })
        {
            var document = await File.ReadAllTextAsync(path);
            await Assert.That(document).Contains("`workshop-content`", StringComparison.Ordinal);
            await Assert.That(document).Contains("Publication remains blocked", StringComparison.Ordinal);
            await Assert.That(document).DoesNotContain(candidate.Layout.ArtifactsDirectory, StringComparison.Ordinal);
        }
    }

    [Test]
    public async Task VerifyAfterEachMove_ReindexesLocalPathsWithoutRetargetingTheInstallation()
    {
        await using var candidate = await CandidateFixture.CreateReadyAsync();
        using var second = new TemporaryDirectory();
        using var third = new TemporaryDirectory();
        var source = candidate.Layout;
        var original = await candidate.ReadJsonAsync<ReleaseReadinessReport>(source.ReleaseReadinessReportPath);
        var receipt = await File.ReadAllTextAsync(source.InstallationReceiptPath);
        foreach (var destination in new[] { second, third })
        {
            var copy = await CopyRunAsync(source, destination);
            var result = await candidate.Verifier.VerifyAsync(copy.CandidateDirectory, CancellationToken.None);
            await Assert.That(result.IsSuccess).IsTrue().Because(CandidateFixture.Render(result.Diagnostics));
            var current = await candidate.ReadJsonAsync<ReleaseReadinessReport>(copy.ReleaseReadinessReportPath);
            await Assert.That(current.State).IsEqualTo(ReleaseCandidateState.ReadyForUpload);
            await Assert.That(current.ContentDigest).IsEqualTo(original.ContentDigest);
            await Assert.That(await File.ReadAllTextAsync(copy.InstallationReceiptPath)).IsEqualTo(receipt);
            foreach (var path in new[] { copy.ReleaseSummaryPath, copy.UploaderChecklistPath })
            {
                var document = await File.ReadAllTextAsync(path);
                await Assert.That(document).DoesNotContain(candidate.Layout.ArtifactsDirectory, StringComparison.Ordinal);
                await Assert.That(document).DoesNotContain(source.ArtifactsDirectory, StringComparison.Ordinal);
                foreach (var target in new[]
                {
                    copy.WorkshopContentDirectory,
                    copy.DescriptionPath,
                    copy.ChangeNotesPath,
                    Path.Combine(copy.WorkshopListingDirectory, "preview.png")
                })
                    await Assert.That(document).Contains($"`{target}`", StringComparison.Ordinal);
                var entry = current.EvidenceIndex.Single(item => item.Path == "release-evidence/" + Path.GetFileName(path));
                var bytes = await File.ReadAllBytesAsync(path);
                await Assert.That(entry.Sha256).IsEqualTo(CandidateFixture.Sha256(bytes));
                await Assert.That(entry.ByteLength).IsEqualTo(bytes.LongLength);
            }
            var summary = await File.ReadAllTextAsync(copy.ReleaseSummaryPath);
            await Assert.That(summary).Contains(Path.Combine(copy.AutomatedTestResultsDirectory, "example-regressions.trx"), StringComparison.Ordinal);
            source = copy;
        }
    }

    [Test]
    [Arguments("missing-installation")]
    [Arguments("altered-checklist")]
    [Arguments("missing-summary")]
    [Arguments("extra-file")]
    public async Task OldReadyChecklist_CannotAuthorizeADamagedTransfer(string defect)
    {
        await using var candidate = await CandidateFixture.CreateReadyAsync();
        using var destination = new TemporaryDirectory();
        var first = await candidate.VerifyAsync();
        await Assert.That(first.IsSuccess).IsTrue().Because(CandidateFixture.Render(first.Diagnostics));
        var copy = await CopyRunAsync(candidate.Layout, destination);
        await Assert.That(await File.ReadAllTextAsync(copy.UploaderChecklistPath)).Contains(candidate.Root, StringComparison.Ordinal);
        switch (defect)
        {
            case "missing-installation":
                Directory.Move(candidate.InstalledDirectory!, candidate.InstalledDirectory + ".absent");
                break;
            case "altered-checklist":
                await File.AppendAllTextAsync(copy.UploaderChecklistPath, "modified");
                break;
            case "missing-summary":
                File.Delete(copy.ReleaseSummaryPath);
                break;
            case "extra-file":
                await File.WriteAllTextAsync(Path.Combine(copy.ReleaseEvidenceDirectory, "extra.txt"), "extra");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(defect));
        }
        var result = await candidate.Verifier.VerifyAsync(copy.CandidateDirectory, CancellationToken.None);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
    }

    [Test]
    public async Task InterruptedFinalReplacement_LeavesTheVisibleReadyChecklistUntrusted()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Requires Windows delete-sharing semantics.");
            return;
        }
        await using var candidate = await CandidateFixture.CreateReadyAsync();
        var path = candidate.Layout.ReleaseReadinessReportPath;
        var prior = await File.ReadAllTextAsync(path);
        // Permit reading the index but block its replacement after both documents have changed.
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = await candidate.VerifyAsync();
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        }
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(prior);
        var checklist = await File.ReadAllTextAsync(candidate.Layout.UploaderChecklistPath);
        await Assert.That(checklist).Contains("Current state: `ready-for-upload`", StringComparison.Ordinal);
        var retry = await candidate.VerifyAsync();
        await Assert.That(retry.IsSuccess).IsFalse();
        await Assert.That(retry.Value!.IrreversibleInvalidation).IsNotNull();
    }

    /// <summary>Copy the original hierarchy and compare every file before the verifier can refresh evidence.</summary>
    private static async Task<CandidateLayout> CopyRunAsync(CandidateLayout source, TemporaryDirectory destination)
    {
        var root = destination.GetPath("downloaded artifacts", "release-candidates", source.StaticId, source.Version, source.RunId);
        foreach (var file in Directory.EnumerateFiles(source.CandidateDirectory, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(source.CandidateDirectory, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
            await Assert.That(CandidateFixture.Sha256(await File.ReadAllBytesAsync(target)))
                .IsEqualTo(CandidateFixture.Sha256(await File.ReadAllBytesAsync(file))).Because(file);
        }
        var copy = CandidateLayout.FromCandidateDirectory(root);
        await Assert.That(copy.RunId).IsEqualTo(source.RunId);
        return copy;
    }
}
