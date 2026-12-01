using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ModProfiles;

namespace MaksymShostak.OniModPipeline.WorkshopListing;

internal enum PublishedPreviewStatus { Unknown, Matches, Differs }

/// <summary>Compare the candidate digest with the original published preview, using only Valve's public item metadata.</summary>
internal sealed class PublishedPreviewComparer(HttpClient client)
{
    private static readonly Uri DetailsEndpoint = new("https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/");
    internal const int MaximumDetailsBytes = 256 * 1024;
    internal const int MaximumPreviewBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);

    internal static PublishedPreviewComparer Default { get; } = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        MaxResponseHeadersLength = 16,
        MaxResponseDrainSize = 0
    }));

    internal async Task<PublishedPreviewStatus> CompareAsync(string? publishedFileId, string candidatePreviewSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (publishedFileId == null || !WorkshopListingProfile.IsValidPublishedFileId(publishedFileId) ||
            candidatePreviewSha256 is not { Length: 64 } || !candidatePreviewSha256.All(char.IsAsciiHexDigit))
            return PublishedPreviewStatus.Unknown;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(LookupTimeout);
        try
        {
            var preview = await FindOriginalPreviewAsync(publishedFileId, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (preview == null) return PublishedPreviewStatus.Unknown;
            using var request = new HttpRequestMessage(HttpMethod.Get, preview);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            if (!HasCompleteRepresentation(response, preview)) return PublishedPreviewStatus.Unknown;
            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType != null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase)) return PublishedPreviewStatus.Unknown;

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] signature = new byte[PreviewImageInspector.SignatureBytes];
            int signatureLength = 0;
            void ReadPreviewChunk(byte[] buffer, int count)
            {
                int retained = Math.Min(signature.Length - signatureLength, count);
                buffer.AsSpan(0, retained).CopyTo(signature.AsSpan(signatureLength));
                signatureLength += retained;
                hash.AppendData(buffer, 0, count);
            }
            if (!await ReadBoundedAsync(response.Content, MaximumPreviewBytes, ReadPreviewChunk, deadline.Token).ConfigureAwait(false) ||
                PreviewImageInspector.Detect(signature.AsSpan(0, signatureLength)) == null)
                return PublishedPreviewStatus.Unknown;
            deadline.Token.ThrowIfCancellationRequested();
            return string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), candidatePreviewSha256, StringComparison.OrdinalIgnoreCase)
                ? PublishedPreviewStatus.Matches : PublishedPreviewStatus.Differs;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException or TimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return PublishedPreviewStatus.Unknown;
        }
    }

    private async Task<Uri?> FindOriginalPreviewAsync(string publishedFileId, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, DetailsEndpoint)
        {
            Content = new FormUrlEncodedContent([new("itemcount", "1"), new("publishedfileids[0]", publishedFileId)])
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!HasCompleteRepresentation(response, DetailsEndpoint)) return null;
        using var bytes = new MemoryStream();
        if (!await ReadBoundedAsync(response.Content, MaximumDetailsBytes, (b, n) => bytes.Write(b, 0, n), token).ConfigureAwait(false)) return null;
        using var doc = JsonDocument.Parse(bytes.GetBuffer().AsMemory(0, (int)bytes.Length),
            new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("response", out var envelope) ||
            !HasNumber(envelope, "result", 1) || !HasNumber(envelope, "resultcount", 1) ||
            !envelope.TryGetProperty("publishedfiledetails", out var details) || details.ValueKind != JsonValueKind.Array || details.GetArrayLength() != 1)
            return null;
        var item = details[0];
        if (!HasNumber(item, "result", 1) || !HasNumber(item, "consumer_app_id", 457140) ||
            !item.TryGetProperty("publishedfileid", out var returnedId) || returnedId.ValueKind != JsonValueKind.String ||
            returnedId.GetString() != publishedFileId || !item.TryGetProperty("preview_url", out var address) ||
            address.ValueKind != JsonValueKind.String || address.GetString() is not { Length: > 0 and <= 2048 } url ||
            !Uri.TryCreate(url, UriKind.Absolute, out var preview)) return null;

        // A query on Steam's UGC image host can request a resized or reformatted thumbnail.
        return preview.Scheme == Uri.UriSchemeHttps && preview.IsDefaultPort && preview.UserInfo.Length == 0 &&
            preview.Host is "images.steamusercontent.com" or "steamuserimages-a.akamaihd.net" &&
            preview.Query.Length == 0 && preview.Fragment.Length == 0 && preview.AbsolutePath.StartsWith("/ugc/", StringComparison.Ordinal) &&
            preview.AbsolutePath.Length > "/ugc/".Length ? preview : null;
    }

    private static bool HasNumber(JsonElement row, string name, int expected) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number) && number == expected;

    private static bool HasCompleteRepresentation(HttpResponseMessage response, Uri requested) =>
        response.StatusCode == HttpStatusCode.OK && (response.RequestMessage?.RequestUri == null || response.RequestMessage.RequestUri == requested) &&
        response.Content.Headers.ContentRange == null && response.Content.Headers.ContentEncoding.All(e => e.Equals("identity", StringComparison.OrdinalIgnoreCase));

    private static async Task<bool> ReadBoundedAsync(HttpContent content, int maximum, Action<byte[], int> consume, CancellationToken token)
    {
        long? length = content.Headers.ContentLength;
        if (length <= 0 || length > maximum) return false;
        int limit = length.HasValue ? (int)length.Value : maximum;
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        byte[] buffer = new byte[16 * 1024];
        int total = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - total + 1)), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (count == 0) return total > 0 && (length == null || total == length);
            total += count;
            if (total > limit) return false;
            consume(buffer, count);
        }
    }
}
