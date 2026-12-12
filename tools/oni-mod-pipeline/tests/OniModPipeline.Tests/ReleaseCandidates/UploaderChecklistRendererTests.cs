using System.Net;
using System.Net.Http.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.WorkshopListing;

namespace MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;
public sealed class UploaderChecklistRendererTests
{
    [Test]
    public async Task PrepareAndVerify_RefreshPreviewTaskAgainstThePinnedWorkshopItem()
    {
        const string item = "3759075866";
        using var remote = new PublishedItem(item);
        using var client = new HttpClient(remote);
        var comparer = new PublishedPreviewComparer(client);
        using var fixture = new PreparationFixture(publishedPreviewComparer: comparer);
        var listing = fixture.Profile.WorkshopListing with { PublishedFileId = item };
        var request = fixture.Request with { Profile = fixture.Profile with { WorkshopListing = listing } };
        var preview = await File.ReadAllBytesAsync(Path.Combine(fixture.ModRoot, listing.Preview));
        remote.Preview = preview;
        var prepared = await fixture.Preparer.PrepareAsync(request, CancellationToken.None);
        await Assert.That(prepared.IsSuccess).IsTrue().Because(CandidateFixture.Render(prepared.Diagnostics));
        var path = fixture.Layout.UploaderChecklistPath;
        string matched = await File.ReadAllTextAsync(path);
        await Assert.That(matched).DoesNotContain("preview", StringComparison.OrdinalIgnoreCase);
        await Assert.That(matched).Contains("Update Data", StringComparison.Ordinal);

        var verifier = new ReleaseCandidateVerifier(new ContentHasher(), new ListingTextRenderer(), new PreviewImageInspector(), comparer);
        async Task<string> Refresh()
        {
            var result = await verifier.VerifyAsync(fixture.Layout.CandidateDirectory, CancellationToken.None);
            await Assert.That(result.Value!.State).IsEqualTo(ReleaseCandidateState.AwaitingAcceptance);
            await Assert.That(result.Value.IrreversibleInvalidation).IsNull();
            return await File.ReadAllTextAsync(path);
        }

        remote.Preview = [.. preview, 1];
        string changed = await Refresh();
        await Assert.That(changed).Contains("Select Update Preview Image", StringComparison.Ordinal);
        await Assert.That(changed).Contains("`workshop-listing/preview.png`", StringComparison.Ordinal);
        await Assert.That(changed).DoesNotContain(fixture.ArtifactsDirectory, StringComparison.Ordinal);
        remote.Preview = null;
        string unavailable = await Refresh();
        await Assert.That(unavailable).Contains("Automatic preview comparison was unavailable", StringComparison.Ordinal);
        await Assert.That(unavailable).Contains("`workshop-listing/preview.png`", StringComparison.Ordinal);
        remote.Preview = preview;
        await Assert.That(await Refresh()).IsEqualTo(matched);

        remote.OnDownload = () => File.AppendAllText(Path.Combine(fixture.Layout.WorkshopContentDirectory, "Example.dll"), "changed");
        var tampered = await verifier.VerifyAsync(fixture.Layout.CandidateDirectory, CancellationToken.None);
        await Assert.That(tampered.Value!.State).IsEqualTo(ReleaseCandidateState.VerificationFailed);
        await Assert.That(tampered.Value.IrreversibleInvalidation).IsNotNull();
    }

    private sealed class PublishedItem(string id) : HttpMessageHandler
    {
        internal byte[]? Preview { get; set; }
        internal Action? OnDownload { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (request.Method == HttpMethod.Post)
            {
                var detail = new { result = 1, publishedfileid = id, consumer_app_id = 457140,
                    preview_url = "https://images.steamusercontent.com/ugc/123/ABCDEF/" };
                response.Content = JsonContent.Create(new { response = new { result = 1, resultcount = 1, publishedfiledetails = new[] { detail } } });
            }
            else if (Preview is { } bytes)
            {
                OnDownload?.Invoke();
                response.Content = new ByteArrayContent(bytes);
            }
            else
                response.StatusCode = HttpStatusCode.ServiceUnavailable;
            return Task.FromResult(response);
        }
    }

    [Test]
    public async Task VerifyAsync_WhenReady_RendersExactHumanOnlyUploaderChecklist()
    {
        await using var candidate = await CandidateFixture.CreateReadyAsync();

        var result = await candidate.VerifyAsync();

        await Assert.That(result.IsSuccess).IsTrue().Because(CandidateFixture.Render(result.Diagnostics));
        var checklist = await File.ReadAllTextAsync(candidate.Layout.UploaderChecklistPath);
        await Assert.That(checklist).Contains("[ ] Candidate state is ready-for-upload.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains($"[ ] Update Data points exactly to `{candidate.Layout.WorkshopContentDirectory}`.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains("[ ] The displayed data path is not the mutable Dev/Local test directory.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains($"[ ] Description comes from `{candidate.Layout.DescriptionPath}`.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains("[ ] Paragraphs, blank lines, ---, headings, and [list] blocks remain separate after paste.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains($"[ ] Change notes come from `{candidate.Layout.ChangeNotesPath}`.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains($"[ ] Preview comes from `{Path.Combine(candidate.Layout.WorkshopListingDirectory, "preview.png")}`.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains($"[ ] Title, mod types, tags, and DLC compatibility match `{candidate.Layout.ReleaseSummaryPath}`.", StringComparison.Ordinal);
        await Assert.That(checklist).Contains("[ ] The final form has been reviewed immediately before Publish.", StringComparison.Ordinal);
        await Assert.That(checklist).EndsWith("Publish is a deliberate authenticated human action. ONI Mod Pipeline does not perform or record it.\n", StringComparison.Ordinal);
        await Assert.That(checklist).DoesNotContain("Publication remains blocked", StringComparison.Ordinal);
    }
}
