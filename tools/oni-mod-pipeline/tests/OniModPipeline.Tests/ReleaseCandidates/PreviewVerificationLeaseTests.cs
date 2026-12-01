using System.Net;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.WorkshopListing;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

public sealed class PreviewVerificationLeaseTests
{
    [Test]
    public async Task ConcurrentPreviewVerification_CannotRewriteOrInvalidateTheCandidate()
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        await PinWorkshopItemAsync(candidate);
        var layout = candidate.Layout;
        var originalReadiness = await File.ReadAllBytesAsync(layout.ReleaseReadinessReportPath);
        var originalChecklist = await File.ReadAllBytesAsync(layout.UploaderChecklistPath);
        var previewPath = Directory.GetFiles(layout.WorkshopListingDirectory, "preview.*").Single();
        var stagedPreview = await File.ReadAllBytesAsync(previewPath);
        using var handler = new BlockingPreviewHandler(stagedPreview);
        using var client = new HttpClient(handler);
        var comparer = new PublishedPreviewComparer(client);
        var firstVerifier = new ReleaseCandidateVerifier(new ContentHasher(), new ListingTextRenderer(), new PreviewImageInspector(), comparer);
        var secondVerifier = new ReleaseCandidateVerifier(new ContentHasher(), new ListingTextRenderer(), new PreviewImageInspector(), comparer);
        var first = firstVerifier.VerifyAsync(candidate.Root, CancellationToken.None);
        try
        {
            await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            var contended = await secondVerifier.VerifyAsync(candidate.Root, CancellationToken.None);
            await Assert.That(contended.ExitCode).IsEqualTo(PipelineExitCode.ReleaseNotReady);
            await Assert.That(contended.Value).IsNull();
            await Assert.That(CandidateFixture.Render(contended.Diagnostics)).Contains("verification lease");
            await Assert.That((await File.ReadAllBytesAsync(layout.ReleaseReadinessReportPath)).SequenceEqual(originalReadiness)).IsTrue();
            await Assert.That((await File.ReadAllBytesAsync(layout.UploaderChecklistPath)).SequenceEqual(originalChecklist)).IsTrue();
            await Assert.That(handler.PreviewRequests).IsEqualTo(1);
        }
        finally
        {
            handler.Release.TrySetResult();
            await first;
        }

        await Assert.That((await first).Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        await Assert.That(File.ReadAllText(layout.UploaderChecklistPath)).DoesNotContain("Update Preview Image");

        var retried = await secondVerifier.VerifyAsync(candidate.Root, CancellationToken.None);
        await Assert.That(retried.Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        await Assert.That(retried.Value!.IrreversibleInvalidation).IsNull();
        await Assert.That(handler.PreviewRequests).IsEqualTo(2);
        await Assert.That(File.ReadAllText(layout.UploaderChecklistPath)).Contains("Select Update Preview Image");
        var checklist = retried.Value!.EvidenceIndex.Single(entry => entry.Path == "release-evidence/uploader-checklist.md");
        await Assert.That(checklist.Sha256).IsEqualTo(CandidateFixture.Sha256(await File.ReadAllBytesAsync(layout.UploaderChecklistPath)));
        var leasePath = Path.Combine(layout.VersionDirectory, $".verify-{layout.RunId}.lock");
        await Assert.That(new FileInfo(leasePath).Length).IsEqualTo(0);
    }

    [Test]
    public async Task HistoricalCandidateWithoutPublishedItem_DoesNotWriteToTheVersionDirectory()
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        string[] initial = Directory.GetFileSystemEntries(candidate.Layout.VersionDirectory).Order(StringComparer.Ordinal).ToArray();
        var verified = await candidate.VerifyAsync();
        await Assert.That(verified.Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
        await Assert.That(Directory.GetFileSystemEntries(candidate.Layout.VersionDirectory).Order(StringComparer.Ordinal).SequenceEqual(initial)).IsTrue();
    }

    private static async Task PinWorkshopItemAsync(CandidateFixture candidate)
    {
        var layout = candidate.Layout;
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(layout.BuildProvenancePath);
        await candidate.WriteJsonAsync(layout.BuildProvenancePath, provenance with
        {
            WorkshopListing = provenance.WorkshopListing with { PublishedFileId = "3759075866" }
        });
        var digest = await new ContentHasher().HashFileAsync(layout.BuildProvenancePath, CancellationToken.None);
        var readiness = await candidate.ReadJsonAsync<ReleaseReadinessReport>(layout.ReleaseReadinessReportPath);
        await candidate.WriteJsonAsync(layout.ReleaseReadinessReportPath, readiness with
        {
            EvidenceIndex = readiness.EvidenceIndex.Select(entry => entry.Path == "release-evidence/build-provenance.json"
                ? entry with { ByteLength = digest.ByteLength, Sha256 = digest.Sha256 } : entry).ToArray()
        });
    }

    private sealed class BlockingPreviewHandler(byte[] matchingImage) : HttpMessageHandler
    {
        private int previewRequests;
        internal int PreviewRequests => Volatile.Read(ref previewRequests);
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                var metadata = new { response = new
                {
                    result = 1, resultcount = 1, publishedfiledetails = new[] { new
                    {
                        publishedfileid = "3759075866", result = 1, consumer_app_id = 457140,
                        preview_url = "https://images.steamusercontent.com/ugc/123/ABCDEF/"
                    } }
                } };
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(metadata)) };
            }

            if (Interlocked.Increment(ref previewRequests) == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(matchingImage) };
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent([.. matchingImage, 0x7f]) };
        }
    }
}
