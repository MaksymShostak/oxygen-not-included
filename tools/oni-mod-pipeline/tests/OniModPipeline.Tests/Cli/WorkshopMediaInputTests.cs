using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;
using MaksymShostak.OniModPipeline.Tests.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

/// <summary>Exercise the rehearsal's source selection without a real player or profile.</summary>
public sealed class WorkshopMediaInputTests
{
    [Test]
    public async Task InspectInputs_HelpDoesNotRequireAProfile()
    {
        var result = await InvokeWithoutProfileAsync(["capture-workshop-media", "inspect-inputs", "--help"]);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput).Contains("--companion-sha256");
    }

    [Test]
    [Arguments("intervening", "blueprints-delivery")]
    [Arguments("candidate", "Candidate digest")]
    [Arguments("fixture", "Fixture SHA-256")]
    [Arguments("manifest", "fixture manifest")]
    [Arguments("player", "player unavailable")]
    [Arguments("game", "game assembly")]
    [Arguments("metadata", "companion bundle")]
    [Arguments("invalid-image", "companion DLL")]
    [Arguments("assembly-name", "companion DLL")]
    [Arguments("companion", "companion DLL")]
    [Arguments("valid", "")]
    public async Task InspectInputs_BindsOnlyTheDeliverySceneAndMatchingBinaries(string trial, string error)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        using var temp = new TemporaryDirectory();
        var save = temp.GetPath("blueprints-delivery.sav");
        var policy = temp.GetPath("manifest.json");
        // The intervening save is approved for another role, even with its own correct digest.
        await File.WriteAllTextAsync(save, trial == "intervening" ? "intervening source" : "delivery source");
        await File.WriteAllTextAsync(policy, RetailAcceptanceEvidenceTests.TestFixtureManifest + (trial == "manifest" ? "\n" : ""));
        var managed = Directory.CreateDirectory(temp.GetPath("OxygenNotIncluded_Data", "Managed"));
        var game = Path.Combine(managed.FullName, "Assembly-CSharp.dll");
        await File.WriteAllTextAsync(game, trial == "game" ? "different build" : "game assembly");
        if (trial != "player") await File.WriteAllTextAsync(temp.GetPath("OxygenNotIncluded.exe"), "unused");

        var bundle = Directory.CreateDirectory(temp.GetPath("companion")).FullName;
        await File.WriteAllTextAsync(Path.Combine(bundle, "mod.yaml"),
            "title: QA\ndescription: Rehearsal\nstaticID: MaksymShostak.OniPlayerTests\n");
        await File.WriteAllTextAsync(Path.Combine(bundle, "mod_info.yaml"),
            "supportedContent: ALL\nminimumSupportedBuild: 764025\nversion: 1.0.0\nAPIVersion: " + (trial == "metadata" ? "1" : "2"));
        var dll = Path.Combine(bundle, "OniPlayerTests.dll");
        var assembly = new PersistedAssemblyBuilder(
            new AssemblyName(trial == "assembly-name" ? "Different" : "OniPlayerTests"), typeof(object).Assembly);
        assembly.DefineDynamicModule("OniPlayerTests");
        assembly.Save(dll);
        if (trial == "invalid-image") await File.WriteAllTextAsync(dll, "unreadable image");

        var wrong = new string('0', 64);
        var saveHash = Hash(save);
        var companionHash = Hash(dll);
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        var result = await InvokeWithoutProfileAsync(
            ["capture-workshop-media", "inspect-inputs",
             "--candidate", candidate.Root, "--candidate-digest", trial == "candidate" ? wrong : provenance.ReleaseContentDigest,
             "--fixture", save, "--fixture-sha256", trial == "fixture" ? wrong : saveHash,
             "--release-fixture-manifest", policy, "--game-directory", temp.Path,
             "--companion-directory", bundle, "--companion-sha256", trial == "companion" ? wrong : companionHash]);

        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        await Assert.That(File.Exists(candidate.Layout.InstallationReceiptPath)).IsFalse();
        await Assert.That(File.Exists(candidate.Layout.AcceptanceTestResultsPath)).IsFalse();
        await Assert.That(Hash(save)).IsEqualTo(saveHash);
        await Assert.That(Hash(dll)).IsEqualTo(companionHash);
        if (error.Length != 0)
        {
            await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
            await Assert.That(result.StandardError).Contains(error);
            await Assert.That(result.StandardOutput).IsEqualTo(string.Empty);
            return;
        }

        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
        using var json = JsonDocument.Parse(result.StandardOutput);
        var facts = json.RootElement;
        // Restrict the entire output to input identities, excluding local paths and verdicts.
        await Assert.That(facts.EnumerateObject().Count()).IsEqualTo(8);
        await Assert.That(facts.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
        await Assert.That(facts.GetProperty("kind").GetString()).IsEqualTo("workshop-media-inputs");
        await Assert.That(facts.GetProperty("candidateDigest").GetString()).IsEqualTo(provenance.ReleaseContentDigest);
        await Assert.That(facts.GetProperty("fixtureId").GetString()).IsEqualTo("blueprints-delivery");
        await Assert.That(facts.GetProperty("fixtureSha256").GetString()).IsEqualTo(saveHash);
        await Assert.That(facts.GetProperty("retailFixtureManifestSha256").GetString()).IsEqualTo(Hash(policy));
        await Assert.That(facts.GetProperty("gameAssemblySha256").GetString()).IsEqualTo(Hash(game));
        await Assert.That(facts.GetProperty("companionSha256").GetString()).IsEqualTo(companionHash);
    }

    private static async Task<CommandInvocation> InvokeWithoutProfileAsync(string[] arguments)
    {
        var calls = 0;
        var services = CliApplication.CreateDefaultServices(() =>
        {
            calls++;
            throw new InvalidOperationException("The current profile is unavailable.");
        });
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(services), arguments);
        await Assert.That(calls).IsEqualTo(0);
        return result;
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
