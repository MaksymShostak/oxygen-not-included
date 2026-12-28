using System.CommandLine;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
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
        var (arguments, save, dll, game, policy) = await PrepareSourcesAsync(temp, candidate, provenance, trial);
        var saveHash = Hash(save);
        var companionHash = Hash(dll);
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        var result = await InvokeWithoutProfileAsync(["capture-workshop-media", "inspect-inputs", .. arguments]);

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

    private static async Task<(string[] Arguments, string Save, string Dll, string Game, string Policy)> PrepareSourcesAsync(
        TemporaryDirectory temp, CandidateFixture candidate, BuildProvenance provenance, string trial)
    {
        var save = temp.GetPath("blueprints-delivery.sav");
        var policy = temp.GetPath("manifest.json");
        // The intervening save is approved for another role, even with its own correct digest.
        await File.WriteAllTextAsync(save, trial == "intervening" ? "intervening source" : "delivery source");
        await File.WriteAllTextAsync(policy, RetailAcceptanceEvidenceTests.TestFixtureManifest + (trial == "manifest" ? "\n" : ""));
        var gameRoot = temp.GetPath("steamapps", "common", "OxygenNotIncluded");
        var managed = Directory.CreateDirectory(Path.Combine(gameRoot, "OxygenNotIncluded_Data", "Managed"));
        var game = Path.Combine(managed.FullName, "Assembly-CSharp.dll");
        await File.WriteAllTextAsync(game, trial == "game" ? "different build" : "game assembly");
        if (trial != "player") await File.WriteAllTextAsync(Path.Combine(gameRoot, "OxygenNotIncluded.exe"), "unused");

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
        return (["--candidate", candidate.Root, "--candidate-digest", trial == "candidate" ? wrong : provenance.ReleaseContentDigest,
             "--fixture", save, "--fixture-sha256", trial == "fixture" ? wrong : saveHash,
             "--release-fixture-manifest", policy, "--game-directory", gameRoot,
             "--companion-directory", bundle, "--companion-sha256", trial == "companion" ? wrong : companionHash],
             save, dll, game, policy);
    }

    [Test]
    [Arguments("absent", "")]
    [Arguments("exact", "")]
    [Arguments("product", "conflict")]
    [Arguments("companion-tree", "conflict")]
    [Arguments("busy", "lease")]
    [Arguments("recovery", "attempt")]
    [Arguments("legacy", "attempt")]
    [Arguments("legacy-idle", "")]
    [Arguments("legacy-ambiguous", "attempt")]
    [Arguments("legacy-malformed", "attempt")]
    [Arguments("malformed", "attempt")]
    [Arguments("ambiguous", "attempt")]
    [Arguments("loading", "mods.json")]
    [Arguments("resume", "resume")]
    [Arguments("running", "player")]
    [Arguments("unregistered", "Steam")]
    [Arguments("companion", "inspect-inputs")]
    [Arguments("no-opt-in", "--shared-profile-workshop-media")]
    public async Task InspectProfile_ReportsOnlyTheOptedInSnapshotWithoutChangingIt(string trial, string refusal)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        using var temp = new TemporaryDirectory();
        var inputs = await PrepareSourcesAsync(temp, candidate, provenance, trial);
        var paths = new RetailProfilePaths(temp.Path, temp.GetPath("Documents"), temp.GetPath("Local"));
        var system = new GameInstallationCandidateSource(HostOperatingSystem.Windows, temp.Path, paths.Documents, [temp.Path]);
        if (trial != "unregistered") await File.WriteAllBytesAsync(temp.GetPath("steam.exe"), []);
        await File.WriteAllTextAsync(temp.GetPath("steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{temp.Path.Replace('\\', '/').TrimEnd('/')}\" \"apps\" {{ \"457140\" \"123\" }} }} }}");
        await File.WriteAllTextAsync(temp.GetPath("steamapps", "appmanifest_457140.acf"),
            "\"AppState\" { \"appid\" \"457140\" \"installdir\" \"OxygenNotIncluded\" }");
        var lease = Path.Combine(paths.LeaseRoot, "profile.lock");
        if (trial != "absent")
        {
            Directory.CreateDirectory(paths.LeaseRoot);
            var recovery = """{"schemaVersion":1,"state":"recovery","attemptId":"0123456789abcdef0123456789abcdef","nonce":"private-value"}""";
            const string idle = """{"schemaVersion":1,"state":"idle"}""";
            await File.WriteAllTextAsync(lease, trial switch
            {
                "legacy" => recovery,
                "legacy-idle" => idle,
                "legacy-ambiguous" => """{"schemaVersion":1,"state":"idle","nonce":"private-value"}""",
                "legacy-malformed" => "{",
                _ => ""
            });
            if (trial is not ("legacy" or "legacy-idle"))
                await File.WriteAllTextAsync(Path.Combine(paths.LeaseRoot, "active-attempt.json"),
                    trial switch
                    {
                        "recovery" => recovery,
                        "ambiguous" => """{"schemaVersion":1,"state":"armed","state":"idle"}""",
                        "malformed" => "{",
                        _ => idle
                    });
            Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "mods"));
            await File.WriteAllTextAsync(Path.Combine(paths.KleiRoot, "mods", "mods.json"), $$"""
                {"version":1,"mod_load_in_progress":{{(trial == "loading" ? "true" : "false")}},"mods":[
                 {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"enabledForDlc":["EXPANSION1_ID"],"staticID":"MaksymShostak.DeliveryTemperatureLimit","status":1},
                 {"label":{"distribution_platform":1,"id":"private-value"},"enabledForDlc":["EXPANSION1_ID"],"status":1},
                 {"label":{"distribution_platform":1,"id":"other"},"enabledForDlc":[""],"status":1}]}
                """);
        }
        if (trial == "resume")
            await File.WriteAllTextAsync(Path.Combine(paths.KleiRoot, "kplayerprefs.yaml"), "strings:\n  AutoResumeSaveFile: private-value.sav");
        if (trial is "exact" or "product" or "companion-tree")
        {
            Directory.CreateDirectory(paths.ProductDirectory);
            var content = candidate.Layout.WorkshopContentDirectory;
            foreach (var file in Directory.EnumerateFiles(content, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(paths.ProductDirectory, Path.GetRelativePath(content, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            await candidate.WriteJsonAsync(Path.Combine(paths.ProductDirectory, ModInstaller.OwnershipMarkerFileName),
                new OwnershipMarker(1, SmokeWorkspace.ProductId, "DeliveryTemperatureLimit", provenance.ReleaseContentDigest));
            Directory.CreateDirectory(paths.CompanionDirectory);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(inputs.Dll)!))
                File.Copy(file, Path.Combine(paths.CompanionDirectory, Path.GetFileName(file)));
            if (trial == "product") await File.AppendAllTextAsync(Path.Combine(paths.ProductDirectory, "DeliveryTemperatureLimit.dll"), "changed");
            if (trial == "companion-tree") await File.AppendAllTextAsync(Path.Combine(paths.CompanionDirectory, "mod.yaml"), "changed");
        }

        var calls = 0;
        var root = new RootCommand();
        root.Subcommands.Add(WorkshopMediaCommand.Create(() =>
        {
            calls++;
            return new WorkshopMediaProfile(paths, system, _ => trial != "running" ? true :
                throw new InvalidOperationException("An ONI player is open."));
        }));
        string[] consent = trial == "no-opt-in" ? [] : ["--shared-profile-workshop-media"];
        string[] Snapshot() => Directory.EnumerateFileSystemEntries(temp.Path, "*", SearchOption.AllDirectories)
            .Order().Select(path => Directory.Exists(path) ? path : path + Hash(path)).ToArray();
        var before = Snapshot();
        CommandInvocation result;
        using (var held = trial == "busy" ? File.Open(lease, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
            result = await DiagnoseCommandTests.InvokeAsync(root,
                ["capture-workshop-media", "inspect-profile", .. inputs.Arguments, .. consent]);
        await Assert.That(before.SequenceEqual(Snapshot())).IsTrue();
        await Assert.That((result.StandardError + result.StandardOutput).Contains("private-value", StringComparison.Ordinal)).IsFalse();
        await Assert.That(calls).IsEqualTo(trial is "no-opt-in" or "companion" ? 0 : 1);
        if (refusal.Length > 0)
        {
            await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
            await Assert.That(result.StandardError).Contains(refusal);
            if (trial is "product" or "companion-tree")
            {
                await Assert.That(result.StandardOutput).Contains(trial == "product" ? "Local product conflict" : "Local product exact");
                await Assert.That(result.StandardOutput).Contains(trial == "product" ? "Local companion exact" : "Local companion conflict");
            }
            return;
        }
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
        string expectedTree = trial == "exact" ? "exact" : "absent";
        await Assert.That(result.StandardOutput).Contains($"Local product {expectedTree}");
        await Assert.That(result.StandardOutput).Contains($"Local companion {expectedTree}");
        await Assert.That(result.StandardOutput).Contains(Path.Combine(paths.PersistentData, "Player-prev.log"));
        if (trial == "exact")
            await Assert.That(result.StandardOutput).Contains("EXPANSION1_ID registrations (Local product 1, Local companion 0, other 1)");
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
