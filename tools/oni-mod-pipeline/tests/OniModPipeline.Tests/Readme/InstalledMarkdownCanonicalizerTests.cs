using System.Text;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Processes;
using MaksymShostak.OniModPipeline.Readme;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.Readme;
public sealed class InstalledMarkdownCanonicalizerTests
{
    [Test]
    [Arguments("not JSON")]
    [Arguments("{}")]
    [Arguments("[]")]
    public async Task Canonicalize_RejectsMalformedBridgeResponse(string output)
    {
        using var fixture = new Fixture();
        fixture.Runner.Output = output;
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    [Arguments("path")]
    [Arguments("requestId")]
    public async Task Canonicalize_RejectsResponseForAnotherDocumentOrRequest(string mismatch)
    {
        using var fixture = new Fixture();
        fixture.Runner.Mismatch = mismatch;
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await Assert.That(fixture.Runner.CheckerCalls).IsEqualTo(1);
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_PropagatesCancellationAndCleansTemporaryFile()
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        fixture.Runner.DuringChecker = cancellation.Cancel;
        await Assert.That(async () => { await fixture.Run(cancellation.Token); }).Throws<OperationCanceledException>();
        await Assert.That(fixture.Runner.CheckerCalls).IsEqualTo(1);
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_AcceptsMatchingBridgeResponse()
    {
        using var fixture = new Fixture();
        var formatted = Encoding.UTF8.GetBytes("# Formatted\n");
        fixture.Runner.ContentBase64 = Convert.ToBase64String(formatted);
        await Assert.That(await fixture.Run()).IsEquivalentTo(formatted, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(fixture.Runner.CheckerCalls).IsEqualTo(1);
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_RejectsMissingBridgeBeforeLaunchingChecker()
    {
        using var fixture = new Fixture();
        fixture.RemoveBridge();
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await Assert.That(fixture.Runner.CheckerCalls).IsEqualTo(0);
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_RejectsUnknownBridgeVersion()
    {
        using var fixture = new Fixture();
        fixture.Runner.ProtocolVersion = 2;
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    [Arguments(null)]
    [Arguments("not base64!")]
    [Arguments("Zh==")]
    public async Task Canonicalize_RejectsMissingMalformedOrNoncanonicalBase64(string? contentBase64)
    {
        using var fixture = new Fixture();
        fixture.Runner.ContentBase64 = contentBase64;
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_RejectsDecodedContentOverTheDocumentLimit()
    {
        using var fixture = new Fixture();
        fixture.Runner.ContentBase64 = Convert.ToBase64String(new byte[2_097_153]);
        await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    [Test]
    public async Task Canonicalize_ReportsBridgeDiagnosticEvenWhenFailureIncludesAValidPayload()
    {
        using var fixture = new Fixture();
        fixture.Runner.ExitCode = 1;
        fixture.Runner.StandardError = "README check failed. Reported issue quality/non-nfc-prose.\n";
        var exception = await Assert.That(async () => { await fixture.Run(); }).Throws<InvalidDataException>();
        await Assert.That(exception!.Message).Contains("quality/non-nfc-prose");
        await fixture.AssertOriginalAndNoTemporaryFiles();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TemporaryDirectory directory = new();
        internal const string Original = "# Owner\n<!-- oni-mod-pipeline:workshop-description:start -->\n## Mod\n<!-- oni-mod-pipeline:workshop-description:end -->\n";
        internal Runner Runner { get; } = new();
        private string ReadmePath => directory.GetPath("README.md");

        internal Fixture()
        {
            Directory.CreateDirectory(directory.GetPath("tools", "readme"));
            File.WriteAllText(directory.GetPath("tools", "readme", "canonicalize.mjs"), "// controlled transport boundary");
            File.WriteAllText(ReadmePath, Original);
        }

        internal void RemoveBridge() => File.Delete(directory.GetPath("tools", "readme", "canonicalize.mjs"));

        internal Task<byte[]> Run() => Run(CancellationToken.None);
        internal Task<byte[]> Run(CancellationToken token) => new InstalledMarkdownCanonicalizer(Runner)
            .CanonicalizeAsync(directory.Path, ReadmePath, Encoding.UTF8.GetBytes(Original), token);

        internal async Task AssertOriginalAndNoTemporaryFiles()
        {
            await Assert.That(File.ReadAllText(ReadmePath)).IsEqualTo(Original);
            await Assert.That(Directory.GetFiles(directory.Path)).IsEquivalentTo(new[] { ReadmePath }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        }

        public void Dispose() => directory.Dispose();
    }

    private sealed class Runner : IExternalProcessRunner
    {
        internal int ProtocolVersion { get; set; } = 1;
        internal string? ContentBase64 { get; set; } = Convert.ToBase64String(Encoding.UTF8.GetBytes(Fixture.Original));
        internal string? Mismatch { get; set; }
        internal string? Output { get; set; }
        internal int ExitCode { get; set; }
        internal string StandardError { get; set; } = "";
        internal int CheckerCalls { get; private set; }
        internal Action? DuringChecker { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken token)
        {
            CheckerCalls++;
            DuringChecker?.Invoke();
            token.ThrowIfCancellationRequested();
            if (Output is { } output)
            {
                return Task.FromResult(new ProcessResult(ExitCode, output, StandardError));
            }

            using var input = JsonDocument.Parse(request.StandardInput!);
            var value = input.RootElement;
            var response = JsonSerializer.Serialize(new
            {
                protocolVersion = ProtocolVersion,
                path = Mismatch == "path" ? "other.md" : value.GetProperty("path").GetString(),
                requestId = Mismatch == "requestId" ? "other-request" : value.GetProperty("requestId").GetString(),
                contentBase64 = ContentBase64
            });
            return Task.FromResult(new ProcessResult(ExitCode, response, StandardError));
        }
    }
}
