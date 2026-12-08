using System.Text.Json;
using MaksymShostak.OniModPipeline.ModProfiles;
using MaksymShostak.OniModPipeline.Processes;

namespace MaksymShostak.OniModPipeline.Readme;

/// <summary>Exchange generated README bytes with the local Markdown bridge.</summary>
internal sealed class InstalledMarkdownCanonicalizer(IExternalProcessRunner runner) : IReadmeCanonicalizer
{
    private const int ProtocolVersion = 1;
    private const int DocumentLimit = 2_097_152;
    private const int EncodedDocumentLimit = (DocumentLimit + 2) / 3 * 4;
    private const int TransportLimit = 8_388_608;
    private const int DiagnosticLimit = 256;

    public async Task<byte[]> CanonicalizeAsync(string repositoryRoot, string readmePath, byte[] candidate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (candidate.Length > DocumentLimit) throw new InvalidDataException("README exceeds the document limit.");
            var bridge = ContainedPathResolver.ResolveExistingFile(repositoryRoot, "tools/readme/canonicalize.mjs");
            if (!bridge.IsSuccess)
                throw new InvalidDataException("The README transport bridge is missing from the checkout.");

            var relative = Path.GetRelativePath(repositoryRoot, readmePath).Replace('\\', '/');
            var requestId = Guid.NewGuid().ToString("N");
            var request = JsonSerializer.Serialize(new { path = relative, requestId, contentBase64 = Convert.ToBase64String(candidate) });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            ProcessResult response;
            try
            {
                response = await runner.RunAsync(new ProcessRequest("node", [bridge.Value!, repositoryRoot], repositoryRoot,
                    new Dictionary<string, string>(), request, TransportLimit), timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidDataException("Markdown normalization timed out; README was not replaced.", exception);
            }
            if (response.ExitCode != 0)
            {
                var diagnostic = response.StandardError[..Math.Min(response.StandardError.Length, DiagnosticLimit)]
                    .ReplaceLineEndings(" ").Trim();
                throw new InvalidDataException(diagnostic.Length == 0 ? $"README bridge exited with code {response.ExitCode}." : diagnostic);
            }
            if (response.StandardOutput.Length > TransportLimit)
                throw new InvalidDataException("README bridge response exceeds its transport limit.");

            using var document = JsonDocument.Parse(response.StandardOutput, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var output = document.RootElement;
            if (output.GetProperty("protocolVersion").GetInt32() != ProtocolVersion)
                throw new InvalidDataException("README bridge returned an unsupported protocol version.");
            if (output.GetProperty("path").GetString() != relative ||
                output.GetProperty("requestId").GetString() != requestId)
                throw new InvalidDataException("README bridge response does not match the request.");

            var encoded = output.GetProperty("contentBase64").GetString();
            if (encoded is null || encoded.Length > EncodedDocumentLimit)
                throw new InvalidDataException("Canonical README violates the bounded byte transport.");
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length > DocumentLimit || Convert.ToBase64String(bytes) != encoded)
                throw new InvalidDataException("Canonical README violates the bounded byte transport.");
            return bytes;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("README bridge response violated its JSON contract.", exception);
        }
    }
}
