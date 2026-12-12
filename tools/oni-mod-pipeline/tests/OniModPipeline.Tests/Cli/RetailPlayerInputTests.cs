using System.Text.Json;
using System.Security.Cryptography;
using MaksymShostak.OniModPipeline.Tests.RetailPlayer;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class RetailPlayerInputTests
{
    // Published SHA-256 vector for the three bytes "abc"; the input check verifies
    // byte identity only. Native save compatibility requires a separate player run.
    private const string FixtureHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [Test]
    [Arguments("match", 0)]
    [Arguments("different-manifest", 2)]
    [Arguments("unlisted-save", 2)]
    public async Task InspectInputs_ChecksReleaseFixturePolicyBeforeGameLaunch(string input, int code)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        using var temp = new TemporaryDirectory();
        string fixture = temp.GetPath("colony.sav"), manifest = temp.GetPath("manifest.json");
        await File.WriteAllTextAsync(fixture, input == "unlisted-save" ? "another source" : "delivery source");
        await File.WriteAllTextAsync(manifest, RetailAcceptanceEvidenceTests.TestFixtureManifest + (input == "different-manifest" ? "\n" : ""));
        string sha = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(fixture)));
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), ["test-in-game", "inspect-inputs",
            "--candidate", candidate.Root, "--candidate-digest", provenance.ReleaseContentDigest,
            "--fixture", fixture, "--fixture-sha256", sha, "--release-fixture-manifest", manifest]);
        await Assert.That(result.ExitCode).IsEqualTo(code).Because(result.StandardError);
        if (code == 0)
        {
            using var receipt = JsonDocument.Parse(result.StandardOutput);
            await Assert.That(receipt.RootElement.GetProperty("retailFixtureManifestSha256").GetString())
                .IsEqualTo(RetailAcceptanceEvidenceTests.TestFixtureManifestSha256);
            var targets = receipt.RootElement.GetProperty("saveReloadTargets");
            await Assert.That(targets.GetProperty("binId").GetInt32()).IsEqualTo(8641761);
            await Assert.That(targets.GetProperty("tileId").GetInt32()).IsEqualTo(8214294);
        }
    }

    [Test]
    public async Task InspectInputs_RefusesLinkedFixtureAncestorsBeforeOpeningTheCandidate()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(directory.GetPath("private"));
        var link = await TestDirectoryLink.CreateAsync(directory.Path, "linked", "private");
        try
        {
            var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
                ["test-in-game", "inspect-inputs", "--candidate", directory.GetPath("absent-candidate"),
                 "--candidate-digest", FixtureHash, "--fixture", Path.Combine(link, "never-opened.sav"), "--fixture-sha256", FixtureHash]);
            await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
            await Assert.That(result.StandardError).Contains("Linked paths");
            await Assert.That(Directory.GetFileSystemEntries(directory.GetPath("private"))).IsEmpty();
        }
        finally { Directory.Delete(link); }
    }

    [Test]
    public async Task InspectInputs_RejectsLinkedEvidenceEvenWhenItContainsTheOriginalBytes()
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        using var directory = new TemporaryDirectory();
        var fixture = directory.GetPath("current.sav");
        await File.WriteAllBytesAsync(fixture, "abc"u8.ToArray());
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        Directory.Move(candidate.Layout.ReleaseEvidenceDirectory, Path.Combine(candidate.Root, "evidence-original"));
        var link = await TestDirectoryLink.CreateAsync(candidate.Root, "release-evidence", "evidence-original");
        try
        {
            var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
                ["test-in-game", "inspect-inputs", "--candidate", candidate.Root,
                 "--candidate-digest", provenance.ReleaseContentDigest, "--fixture", fixture, "--fixture-sha256", FixtureHash]);
            await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
            await Assert.That(result.StandardError).Contains("release evidence");
            await Assert.That(result.StandardError).Contains("non-linked directory");
            await Assert.That(File.Exists(candidate.Layout.InstallationReceiptPath)).IsFalse();
        }
        finally { Directory.Delete(link); }
    }

    [Test]
    [Arguments("valid")]
    [Arguments("wrong-fixture")]
    [Arguments("wrong-candidate")]
    [Arguments("changed-listing")]
    [Arguments("changed-provenance")]
    public async Task InspectInputs_BindsBothInputsWithoutInstallingOrRunning(string trial)
    {
        await using var candidate = await CandidateFixture.CreateAwaitingAsync();
        using var directory = new TemporaryDirectory();
        string fixture = directory.GetPath("current.sav");
        await File.WriteAllBytesAsync(fixture, "abc"u8.ToArray());
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        var digest = provenance.ReleaseContentDigest;
        if (trial == "changed-listing")
            await File.AppendAllTextAsync(candidate.Layout.DescriptionPath, "changed");
        if (trial == "changed-provenance")
            await candidate.WriteJsonAsync(candidate.Layout.BuildProvenancePath, provenance with { GameReferences = [] });
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            ["test-in-game", "inspect-inputs", "--candidate", candidate.Root,
             "--candidate-digest", trial == "wrong-candidate" ? new string('0', 64) : digest,
             "--fixture", fixture, "--fixture-sha256", trial == "wrong-fixture" ? new string('0', 64) : FixtureHash]);

        if (trial == "valid")
        {
            await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
            using var json = JsonDocument.Parse(result.StandardOutput);
            var input = json.RootElement;
            await Assert.That(input.GetProperty("candidateDigest").GetString()).IsEqualTo(digest);
            await Assert.That(input.GetProperty("candidateRunId").GetString()).IsEqualTo(candidate.Layout.RunId);
            await Assert.That(input.GetProperty("fixtureSha256").GetString()).IsEqualTo(FixtureHash);
            await Assert.That(input.GetProperty("fixtureBytes").GetInt64()).IsEqualTo(3L);
            await Assert.That(input.TryGetProperty("verdict", out _)).IsFalse();
            await Assert.That(input.TryGetProperty("saveReloadTargets", out _)).IsFalse();
        }
        else
        {
            await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
            string reason = trial switch
            {
                "wrong-fixture" => "Fixture SHA-256",
                "wrong-candidate" => "Candidate digest",
                "changed-provenance" => "provenance",
                _ => "release-content-manifest.json"
            };
            await Assert.That(result.StandardError).Contains(reason);
            await Assert.That(result.StandardOutput).IsEqualTo(string.Empty);
        }
        await Assert.That(File.Exists(candidate.Layout.InstallationReceiptPath)).IsFalse();
        await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(fixture)).IsEqualTo("abc");
    }
}
