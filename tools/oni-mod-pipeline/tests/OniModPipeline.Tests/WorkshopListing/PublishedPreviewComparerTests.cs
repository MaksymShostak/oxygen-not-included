using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.WorkshopListing;

namespace MaksymShostak.OniModPipeline.Tests.WorkshopListing;

public sealed class PublishedPreviewComparerTests
{
    private const string Item = "3759075866";
    private const string Details = "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";
    private const string Preview = "https://images.steamusercontent.com/ugc/123/ABCDEF/";
    private static readonly byte[] Image = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x01];
    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Compare_ReadsOnlyTheSelectedItemAndHashesItsOriginalBytes(bool publishedChanged)
    {
        var calls = new List<string>();
        using var client = Client(async (request, token) =>
        {
            calls.Add(request.Method + " " + request.RequestUri!.AbsoluteUri);
            await Assert.That(request.Headers.Authorization).IsNull();
            if (request.Method == HttpMethod.Post)
            {
                await Assert.That(await request.Content!.ReadAsStringAsync(token)).IsEqualTo("itemcount=1&publishedfileids%5B0%5D=" + Item);
                return Metadata();
            }
            await Assert.That(request.Content).IsNull();
            return Bytes(publishedChanged ? [.. Image, 0x02] : Image);
        });
        var status = await new PublishedPreviewComparer(client).CompareAsync(Item, Digest(Image).ToUpperInvariant(), CancellationToken.None);
        await Assert.That(status).IsEqualTo(publishedChanged ? PublishedPreviewStatus.Differs : PublishedPreviewStatus.Matches);
        await Assert.That(calls.ToArray()).IsEquivalentTo(new[] { "POST " + Details, "GET " + Preview }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("item-absent")]
    [Arguments("wrong-id")]
    [Arguments("wrong-app")]
    [Arguments("extra-detail")]
    [Arguments("metadata-error")]
    [Arguments("malformed-json")]
    [Arguments("bad-envelope")]
    [Arguments("missing-preview")]
    [Arguments("third-party-host")]
    [Arguments("http")]
    [Arguments("thumbnail")]
    [Arguments("wrong-port")]
    [Arguments("user-info")]
    [Arguments("fragment")]
    [Arguments("unrelated-path")]
    public async Task InvalidMetadataOrDestination_LeavesThePreviewUnrequested(string trial)
    {
        int calls = 0;
        using var client = Client((_, _) =>
        {
            calls++;
            var response = trial switch
            {
                "item-absent" => Metadata(itemResult: 9),
                "wrong-id" => Metadata(id: "123"),
                "wrong-app" => Metadata(app: 4000),
                "extra-detail" => Metadata(copies: 2),
                "metadata-error" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                "malformed-json" => Bytes([0xff, 0xfe, 0x20]),
                "bad-envelope" => Metadata(result: 2),
                "missing-preview" => Metadata(url: ""),
                "third-party-host" => Metadata(url: "https://images.steamusercontent.com.example.org/ugc/123/ABCDEF/"),
                "http" => Metadata(url: Preview.Replace("https:", "http:")),
                "thumbnail" => Metadata(url: Preview + "?imw=80"),
                "wrong-port" => Metadata(url: Preview.Replace(".com/", ".com:8443/")),
                "user-info" => Metadata(url: Preview.Replace("https://", "https://user@")),
                "fragment" => Metadata(url: Preview + "#preview"),
                "unrelated-path" => Metadata(url: Preview.Replace("/ugc/", "/other/")),
                _ => throw new ArgumentOutOfRangeException(nameof(trial))
            };
            return Task.FromResult(response);
        });
        await Assert.That(await new PublishedPreviewComparer(client).CompareAsync(Item, Digest(Image), CancellationToken.None))
            .IsEqualTo(PublishedPreviewStatus.Unknown);
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    [Arguments("metadata-size", 1)]
    [Arguments("metadata-stream-size", 1)]
    [Arguments("preview-size", 2)]
    [Arguments("preview-stream-size", 2)]
    [Arguments("truncated", 2)]
    [Arguments("empty", 2)]
    [Arguments("partial", 2)]
    [Arguments("missing", 2)]
    [Arguments("redirect", 2)]
    [Arguments("html-error", 2)]
    [Arguments("encoding", 2)]
    [Arguments("network", 2)]
    [Arguments("timeout", 2)]
    public async Task IncompleteUnsuccessfulOrOversizedResponses_AreUnknown(string trial, int expectedCalls)
    {
        int calls = 0;
        using var client = Client((_, _) =>
        {
            calls++;
            if (calls == 1)
            {
                if (trial == "metadata-size") return Task.FromResult(ReportedSize(PublishedPreviewComparer.MaximumDetailsBytes + 1));
                if (trial == "metadata-stream-size") return Task.FromResult(UnreportedSize(PublishedPreviewComparer.MaximumDetailsBytes + 1));
                return Task.FromResult(Metadata());
            }
            var result = trial switch
            {
                "preview-size" => ReportedSize(PublishedPreviewComparer.MaximumPreviewBytes + 1),
                "preview-stream-size" => UnreportedSize(PublishedPreviewComparer.MaximumPreviewBytes + 1),
                "truncated" => ReportedSize(Image.Length + 1),
                "empty" => Bytes([]),
                "partial" => new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(Image) },
                "missing" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "redirect" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(Preview) } },
                "html-error" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("temporarily unavailable", Encoding.UTF8, "text/html") },
                "encoding" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Image) { Headers = { ContentEncoding = { "gzip" } } } },
                "network" => throw new HttpRequestException("Temporary CDN failure."),
                "timeout" => throw new OperationCanceledException("Transport timed out."),
                _ => throw new ArgumentOutOfRangeException(nameof(trial))
            };
            return Task.FromResult(result);
        });
        await Assert.That(await new PublishedPreviewComparer(client).CompareAsync(Item, Digest(Image), CancellationToken.None))
            .IsEqualTo(PublishedPreviewStatus.Unknown);
        await Assert.That(calls).IsEqualTo(expectedCalls);
    }

    [Test]
    public async Task CallerCancellationDuringComparison_Propagates()
    {
        using var cancel = new CancellationTokenSource();
        using var client = Client((request, token) =>
        {
            if (request.Method == HttpMethod.Post) return Task.FromResult(Metadata());
            cancel.Cancel(); token.ThrowIfCancellationRequested();
            return Task.FromResult(Bytes(Image));
        });
        var comparer = new PublishedPreviewComparer(client);
        await Assert.That(async () => await comparer.CompareAsync(Item, Digest(Image), cancel.Token)).Throws<OperationCanceledException>();
    }

    [Test]
    [Arguments(null, true)]
    [Arguments("0", true)]
    [Arguments("not-an-id", true)]
    [Arguments(Item, false)]
    public async Task InvalidInput_MakesZeroRequests(string? id, bool validDigest)
    {
        int calls = 0;
        using var client = Client((_, _) => { calls++; return Task.FromResult(Metadata()); });
        var status = await new PublishedPreviewComparer(client).CompareAsync(id, validDigest ? Digest(Image) : "not-a-digest", CancellationToken.None);
        await Assert.That(status).IsEqualTo(PublishedPreviewStatus.Unknown);
        await Assert.That(calls).IsEqualTo(0);
    }

    [Test]
    public async Task LegacySteamUgcHost_IsComparedAtItsOriginalUrl()
    {
        const string legacy = "https://steamuserimages-a.akamaihd.net/ugc/123/ABCDEF/";
        using var client = Client((request, _) => Task.FromResult(request.Method == HttpMethod.Post ? Metadata(url: legacy) :
            request.RequestUri!.AbsoluteUri == legacy ? Bytes(Image) : new HttpResponseMessage(HttpStatusCode.NotFound)));
        await Assert.That(await new PublishedPreviewComparer(client).CompareAsync(Item, Digest(Image), CancellationToken.None))
            .IsEqualTo(PublishedPreviewStatus.Matches);
    }

    [Test]
    [Arguments("89504E470D0A1A0A", "image/png", true)]
    [Arguments("FFD8FF", "application/octet-stream", true)]
    [Arguments("474946383761", "image/gif", true)]
    [Arguments("474946383961", null, true)]
    [Arguments("89504E470D0A1A", "image/png", false)]
    [Arguments("FFD8", "image/jpeg", false)]
    [Arguments("474946383861", "image/gif", false)]
    [Arguments("3C68746D6C3E", "application/octet-stream", false)]
    [Arguments("524946460800000057454250", "image/webp", false)]
    public async Task Compare_RequiresASupportedSignatureAcrossNetworkReads(string hex, string? contentType, bool supported)
    {
        byte[] body = Convert.FromHexString(hex);
        using var client = Client((request, _) =>
        {
            if (request.Method == HttpMethod.Post) return Task.FromResult(Metadata());
            var content = new StreamContent(new FragmentedStream(body));
            if (contentType != null) content.Headers.ContentType = new(contentType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        var comparer = new PublishedPreviewComparer(client);
        await Assert.That(await comparer.CompareAsync(Item, Digest(body), CancellationToken.None))
            .IsEqualTo(supported ? PublishedPreviewStatus.Matches : PublishedPreviewStatus.Unknown);
        await Assert.That(await comparer.CompareAsync(Item, Digest([.. body, 0x11]), CancellationToken.None))
            .IsEqualTo(supported ? PublishedPreviewStatus.Differs : PublishedPreviewStatus.Unknown);
    }

    [Test]
    public async Task OverallDeadline_CancelsAStalledPreviewBodyAfterHeaders()
    {
        using var caller = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = Client((request, _) => Task.FromResult(request.Method == HttpMethod.Post ? Metadata() :
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) }));
        await Assert.That(await new PublishedPreviewComparer(client).CompareAsync(Item, Digest(Image), caller.Token)).IsEqualTo(PublishedPreviewStatus.Unknown);
        await Assert.That(caller.IsCancellationRequested).IsFalse();
    }

    private static HttpResponseMessage Metadata(string id = Item, string url = Preview, int result = 1, int itemResult = 1, int app = 457140, int copies = 1)
    {
        var detail = new { result = itemResult, publishedfileid = id, consumer_app_id = app, preview_url = url };
        var payload = new { response = new { result, resultcount = copies, publishedfiledetails = Enumerable.Repeat(detail, copies) } };
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload)) };
    }

    private static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    private static HttpResponseMessage ReportedSize(int length) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(Image) { Headers = { ContentLength = length } } };
    private static HttpResponseMessage UnreportedSize(int length) => new(HttpStatusCode.OK)
        { Content = new StreamContent(new NonSeekableStream(new byte[length])) };

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    private sealed class FragmentedStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], token);
    }

    private sealed class StalledStream : MemoryStream
    {
        public override bool CanSeek => false;
        private bool sentSignature;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (!sentSignature)
            {
                Image.AsMemory().CopyTo(buffer);
                sentSignature = true;
                return Image.Length;
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return 0;
        }
    }

    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new Handler(send));
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
