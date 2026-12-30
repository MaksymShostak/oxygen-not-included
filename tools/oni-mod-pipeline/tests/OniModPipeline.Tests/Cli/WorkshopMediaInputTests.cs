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
    [Arguments("rocket", "")]
    [Arguments("rocket-delivery", "proto-current")]
    [Arguments("proto-default", "blueprints-delivery")]
    public async Task InspectInputs_BindsOnlyTheSelectedFixtureAndMatchingBinaries(string trial, string error)
    {
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        using var temp = new TemporaryDirectory();
        var (arguments, save, dll, game, policy) = await PrepareSourcesAsync(temp, candidate, provenance, trial);
        var saveHash = Hash(save);
        var companionHash = Hash(dll);
        await Assert.That(Directory.Exists(candidate.Layout.RecordedAcceptanceDirectory)).IsFalse();
        string[] scene = trial is "rocket" or "rocket-delivery" ? ["--rocket"] : [];
        var result = await InvokeWithoutProfileAsync(["capture-workshop-media", "inspect-inputs", .. arguments, .. scene]);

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
        await Assert.That(facts.GetProperty("fixtureId").GetString()).IsEqualTo(trial == "rocket" ? "proto-current" : "blueprints-delivery");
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
        if (trial is "rocket" or "proto-default")
            await File.WriteAllBytesAsync(save, SaveFixtureInspectorTests.Save("distinct", 764961, 8641761, 8214294));
        else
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

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Reconcile_OnlyChangedLogonRequiresSignOutConfirmation(bool changed)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = new RootCommand();
        root.Subcommands.Add(WorkshopMediaCommand.Create(() => throw new InvalidDataException(changed
            ? RetailAttemptLease.MediaRecovery.LogonChanged : "Inspect protected files: Steam session")));
        string id = Guid.NewGuid().ToString("N");
        var result = await DiagnoseCommandTests.InvokeAsync(root,
            ["capture-workshop-media", "reconcile-blueprints", "--shared-profile-workshop-media",
             "--confirm-no-pending-steam-launch-and-recorder-finished", "--reconcile-attempt", id]);

        await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.EnvironmentUnavailable);
        await Assert.That(result.StandardError.Contains("--confirm-prior-logon-ended", StringComparison.Ordinal)).IsEqualTo(changed);
        if (!changed) return;
        await Assert.That(result.StandardError).Contains("signed out");
        await Assert.That(result.StandardError).Contains("Disconnecting is insufficient");
        await Assert.That(result.StandardError).Contains($"--reconcile-attempt {id} " +
            "--confirm-no-pending-steam-launch-and-recorder-finished --confirm-prior-logon-ended");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Reconcile_PreferenceConflictMatchesRetryMode(bool preserveCounter)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = new RootCommand();
        root.Subcommands.Add(WorkshopMediaCommand.Create(() =>
            throw new InvalidDataException("Inspect protected files: Preferences")));
        string[] counter = preserveCounter ? ["--accept-current-next-unique-id", "123456"] : [];
        var result = await DiagnoseCommandTests.InvokeAsync(root,
            ["capture-workshop-media", "reconcile-blueprints", "--shared-profile-workshop-media",
             "--confirm-no-pending-steam-launch-and-recorder-finished", "--reconcile-attempt", Guid.NewGuid().ToString("N"),
             "--confirm-1080p-session-changes", "--confirm-prior-logon-ended", .. counter]);

        await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.EnvironmentUnavailable);
        await Assert.That(result.StandardError).Contains("--confirm-prior-logon-ended");
        await Assert.That(result.StandardError.Contains("manually restore the original bytes", StringComparison.Ordinal)).IsEqualTo(!preserveCounter);
        if (preserveCounter)
        {
            await Assert.That(result.StandardError).Contains("Do not write Preferences");
            await Assert.That(result.StandardError).Contains("--accept-current-next-unique-id 123456 --confirm-1080p-session-changes");
        }
        else await Assert.That(result.StandardError.Contains("--accept-current-next-unique-id", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    [Arguments("no-consent", "--shared-profile-workshop-media")]
    [Arguments("no-confirmation", "--confirm-no-pending-steam-launch-and-recorder-finished")]
    [Arguments("bad-id", "exact registered attempt ID")]
    [Arguments("mixed", "--capture")]
    [Arguments("zero-counter", "--accept-current-next-unique-id")]
    [Arguments("unconfirmed-counter", "--confirm-1080p-session-changes")]
    public async Task Reconcile_RefusesInvalidControlsBeforeResolvingProfile(string trial, string refusal)
    {
        var calls = 0;
        var root = new RootCommand();
        root.Subcommands.Add(WorkshopMediaCommand.Create(() =>
        {
            calls++;
            throw new InvalidOperationException("Unexpected profile lookup.");
        }));
        string[] consent = trial == "no-consent" ? [] : ["--shared-profile-workshop-media"];
        string[] confirmation = trial == "no-confirmation" ? [] : ["--confirm-no-pending-steam-launch-and-recorder-finished"];
        string[] capture = trial switch
        {
            "mixed" => ["--capture"],
            "no-confirmation" => ["--confirm-prior-logon-ended"],
            "zero-counter" => ["--accept-current-next-unique-id", "0", "--confirm-1080p-session-changes"],
            "unconfirmed-counter" => ["--accept-current-next-unique-id", "100"],
            _ => []
        };
        var result = await DiagnoseCommandTests.InvokeAsync(root,
            ["capture-workshop-media", "reconcile-blueprints", .. consent, .. confirmation,
             "--reconcile-attempt", trial == "bad-id" ? "invalid" : Guid.NewGuid().ToString("N"), .. capture]);

        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(result.ExitCode).IsEqualTo((int)PipelineExitCode.InvalidInput);
        await Assert.That(result.StandardError).Contains(refusal);
    }

    [Test]
    [Arguments("valid", "")]
    [Arguments("no-consent", "--shared-profile-workshop-media")]
    [Arguments("capture-no-consent", "--shared-profile-workshop-media")]
    [Arguments("proof-without-capture", "--proof-of-concept requires --capture")]
    [Arguments("proof-capture", "game build supported by the media companion")]
    [Arguments("cold-without-proof", "--cold-room requires --capture and --proof-of-concept")]
    [Arguments("cold-capture", "game build supported by the media companion")]
    [Arguments("haul-without-room", "--haul requires --cold-room, --proof-of-concept and --capture")]
    [Arguments("haul-without-proof", "--haul requires --cold-room, --proof-of-concept and --capture")]
    [Arguments("haul-without-capture", "--haul requires --cold-room, --proof-of-concept and --capture")]
    [Arguments("haul-capture", "game build supported by the media companion")]
    [Arguments("film-no-consent", "--shared-profile-workshop-media")]
    [Arguments("film-without-capture", "--film requires --haul")]
    [Arguments("film-without-proof", "--film requires --haul")]
    [Arguments("film-without-room", "--film requires --haul")]
    [Arguments("film-without-haul", "--film requires --haul")]
    [Arguments("film-capture", "game build supported by the media companion")]
    [Arguments("film-native", "--film requires --windowed-1080p")]
    [Arguments("rocket-capture", "game build supported by the media companion")]
    [Arguments("rocket-native", "--rocket requires --windowed-1080p")]
    [Arguments("construction-capture", "game build supported by the media companion")]
    [Arguments("construction-missing-directory", "Construction options directory missing or inaccessible")]
    [Arguments("rocket-without-proof", "each require --capture and --proof-of-concept")]
    [Arguments("construction-without-proof", "each require --capture and --proof-of-concept")]
    [Arguments("rocket-without-capture", "each require --capture and --proof-of-concept")]
    [Arguments("construction-without-capture", "each require --capture and --proof-of-concept")]
    [Arguments("both-subjects", "Choose only one")]
    [Arguments("rocket-cold", "Choose only one")]
    [Arguments("construction-haul", "Choose only one")]
    [Arguments("unsupported-runtime", "game build supported by the media companion")]
    [Arguments("prior", "receipt")]
    [Arguments("unsafe", "destination")]
    [Arguments("alias", "canonical")]
    [Arguments("inactive", "Steam")]
    [Arguments("pointer", "active save")]
    [Arguments("absent-pointer", "")]
    [Arguments("prior-pointer", "active save")]
    [Arguments("alias-pointer", "active save")]
    [Arguments("device-pointer", "active save")]
    [Arguments("short-pointer", "active save")]
    [Arguments("neighbor-pointer", "")]
    [Arguments("tilde-neighbor-pointer", "")]
    [Arguments("tilde-sibling-pointer", "")]
    [Arguments("tilde-prefix-neighbor-pointer", "")]
    [Arguments("tilde-prefix-pointer", "active save")]
    [Arguments("relative-tilde-pointer", "active save")]
    [Arguments("return-to-attempts-pointer", "active save")]
    [Arguments("relative-pointer", "")]
    [Arguments("desktop-timeout", "desktop")]
    [Arguments("changed-session", "desktop")]
    [Arguments("recorder", "FFmpeg")]
    [Arguments("cloud-without-link", "cloud store")]
    [Arguments("linked-fixture", "QA source")]
    [Arguments("replaced-fixture", "QA source")]
    [Arguments("attempt-fixture", "QA source")]
    [Arguments("attempt-neighbor", "")]
    [Arguments("attempt-file", "attempt storage")]
    [Arguments("dangling-attempts", "attempt storage")]
    [Arguments("redirected-fixture", "attempt storage")]
    [Arguments("redirected-pointer", "attempt storage")]
    [Arguments("late-redirect", "attempt storage")]
    [Arguments("wrong-prior-digest", "receipt")]
    public async Task Rehearsal_OnlyPlansAgainstTheVerifiedPriorPair(string trial, string refusal)
    {
        if (!OperatingSystem.IsWindows()) Skip.Test("The planning inventory uses Windows identities.");
        await using var candidate = await CandidateFixture.CreateMixedAsync();
        var provenance = await candidate.ReadJsonAsync<BuildProvenance>(candidate.Layout.BuildProvenancePath);
        using var temp = new TemporaryDirectory();
        using var output = new TemporaryDirectory();
        var inputs = await PrepareSourcesAsync(temp, candidate, provenance, trial is "rocket-capture" or "rocket-native" ? "rocket" : "valid");
        string local = trial is "tilde-prefix-neighbor-pointer" or "tilde-prefix-pointer" ? "Local~1" : "Local";
        var paths = new RetailProfilePaths(temp.Path, temp.GetPath("Documents"), temp.GetPath(local));
        if (trial == "construction-capture")
            Directory.CreateDirectory(Path.GetDirectoryName(paths.ProtectedFile(MediaFile.Options))!);
        using var external = new TemporaryDirectory();
        string alternate = external.GetPath("alternate.sav");
        if (trial == "linked-fixture")
            await Assert.That(CreateHardLink(alternate, inputs.Save, IntPtr.Zero)).IsTrue();
        if (trial == "replaced-fixture") File.Copy(inputs.Save, alternate);
        string attempts = Path.Combine(paths.LeaseRoot, "attempts");
        string physical = Path.Combine(paths.LeaseRoot, "physical");
        string pending = Path.Combine(paths.LeaseRoot, "pending");
        string physicalSave = Path.Combine(physical, "colony.sav");
        if (trial == "attempt-file")
        {
            Directory.CreateDirectory(paths.LeaseRoot);
            await File.WriteAllBytesAsync(attempts, []);
        }
        bool junction = trial is "redirected-fixture" or "redirected-pointer" or "late-redirect" or "dangling-attempts";
        if (junction)
        {
            Directory.CreateDirectory(physical);
            await TestDirectoryLink.CreateAsync(paths.LeaseRoot, trial == "late-redirect" ? "pending" : "attempts", "physical");
            if (trial == "dangling-attempts") Directory.Delete(physical);
            else File.Copy(inputs.Save, physicalSave);
            if (trial == "redirected-fixture")
                inputs.Arguments[Array.IndexOf(inputs.Arguments, "--fixture") + 1] = physicalSave;
        }
        if (trial == "attempt-neighbor") Directory.CreateDirectory(attempts);
        if (trial is "attempt-fixture" or "attempt-neighbor")
        {
            string directory = Directory.CreateDirectory(Path.Combine(paths.LeaseRoot,
                trial == "attempt-fixture" ? "attempts" : "attempts-old", Guid.NewGuid().ToString("N"))).FullName;
            string copy = Path.Combine(directory, "colony.sav");
            File.Copy(inputs.Save, copy);
            inputs.Arguments[Array.IndexOf(inputs.Arguments, "--fixture") + 1] = copy;
        }
        var system = new GameInstallationCandidateSource(HostOperatingSystem.Windows, temp.Path, paths.Documents, [temp.Path]);
        await File.WriteAllBytesAsync(temp.GetPath("steam.exe"), []);
        await File.WriteAllTextAsync(temp.GetPath("steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{temp.Path.Replace('\\', '/').TrimEnd('/')}\" \"apps\" {{ \"457140\" \"123\" }} }} }}");
        await File.WriteAllTextAsync(temp.GetPath("steamapps", "appmanifest_457140.acf"),
            "\"AppState\" { \"appid\" \"457140\" \"installdir\" \"OxygenNotIncluded\" }");
        Directory.CreateDirectory(paths.ProductDirectory);
        var content = candidate.Layout.WorkshopContentDirectory;
        foreach (var file in Directory.EnumerateFiles(content, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(paths.ProductDirectory, Path.GetRelativePath(content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var installer = new ModInstallationOperations();
        await installer.WriteJsonCreateNewAsync(Path.Combine(paths.ProductDirectory, ModInstaller.OwnershipMarkerFileName),
            new OwnershipMarker(1, SmokeWorkspace.ProductId, "DeliveryTemperatureLimit", provenance.ReleaseContentDigest), CancellationToken.None);
        await installer.WriteJsonCreateNewAsync(candidate.Layout.InstallationReceiptPath,
            new InstallationReceipt(1, SmokeWorkspace.ProductId, candidate.Layout.Version, provenance.ReleaseContentDigest,
                InstallTarget.Local, paths.ProductDirectory, DateTimeOffset.UtcNow, trial != "prior"), CancellationToken.None);
        string previous = Directory.CreateDirectory(temp.GetPath("previous")).FullName;
        Directory.CreateDirectory(paths.CompanionDirectory);
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(inputs.Dll)!))
        {
            var old = Path.Combine(previous, Path.GetFileName(file));
            File.Copy(file, old);
            if (Path.GetFileName(old) == "mod.yaml") await File.AppendAllTextAsync(old, "\n");
            File.Copy(old, Path.Combine(paths.CompanionDirectory, Path.GetFileName(file)));
        }
        await File.WriteAllTextAsync(paths.ProtectedFile(MediaFile.Registry), """
            {"version":1,"mod_load_in_progress":false,"mods":[
             {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"enabledForDlc":[""],"staticID":"MaksymShostak.DeliveryTemperatureLimit","status":1},
             {"label":{"distribution_platform":0,"id":"OniPlayerTests"},"enabledForDlc":[],"staticID":"MaksymShostak.OniPlayerTests","status":1},
             {"label":{"distribution_platform":1,"id":"another"},"enabledForDlc":["EXPANSION1_ID"],"staticID":"another","status":1}]}
            """);
        var saves = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files")).FullName;
        var save = Path.Combine(saves, "personal.sav");
        await File.WriteAllTextAsync(save, "untouched");
        // A deleted attempt is still an unsafe baseline. Never create the selected target.
        string oldId = Guid.NewGuid().ToString("N");
        string oldSave = Path.Combine(paths.LeaseRoot, "attempts", oldId, "colony.sav");
        string selected = trial switch
        {
            "pointer" => "invalid.txt",
            "prior-pointer" or "tilde-prefix-pointer" => oldSave,
            "redirected-pointer" or "late-redirect" => physicalSave,
            "alias-pointer" => Path.Combine(paths.LeaseRoot, "other", "..", "ATTEMPTS.", ".", oldId, "colony.sav").Replace('\\', '/'),
            "device-pointer" => @"\\?\" + oldSave,
            "short-pointer" => Path.Combine(paths.LeaseRoot, "ATTEMP~1", oldId, "colony.sav"),
            "neighbor-pointer" or "tilde-prefix-neighbor-pointer" => Path.Combine(paths.LeaseRoot, "attempts-old", oldId, "colony.sav"),
            "tilde-neighbor-pointer" => Path.Combine(paths.LeaseRoot, "attempts-old", "Campaign~Winter", "colony.sav"),
            "tilde-sibling-pointer" => Path.Combine(paths.LeaseRoot, "Campaign~Winter", "colony.sav"),
            "relative-tilde-pointer" => Path.Combine("Campaign~Winter", "colony.sav"),
            "return-to-attempts-pointer" => Path.Combine(paths.LeaseRoot, "attempts-old", "Campaign~Winter",
                "..", "..", "attempts", oldId, "colony.sav"),
            "relative-pointer" => "personal.sav",
            _ => save
        };
        await File.WriteAllTextAsync(paths.ProtectedFile(MediaFile.Preferences),
            $"strings:\n  {(trial == "absent-pointer" ? "Unknown" : "SaveFilenameKey/")}: '{selected}'\nints: {{}}\nfloats: {{}}\n");
        int profiles = 0, desktops = 0;
        string recorder = Directory.CreateDirectory(temp.GetPath("recorder")).FullName;
        if (trial == "recorder")
        {
            await File.WriteAllTextAsync(Path.Combine(recorder, "ffmpeg.exe"), "not approved");
            await File.WriteAllTextAsync(Path.Combine(recorder, "ffprobe.exe"), "not approved");
        }
        var root = new RootCommand();
        root.Subcommands.Add(WorkshopMediaCommand.Create(() =>
        {
            profiles++;
            if (trial == "capture-no-consent") throw new InvalidOperationException("Unexpected profile lookup.");
            return new(paths, system, _ => trial != "inactive");
        }, new WorkshopRehearsalHost(() =>
        {
            if (trial == "desktop-timeout") throw new OperationCanceledException("personal.sav");
            if (++desktops > 1 && trial == "changed-session") throw new InvalidOperationException();
            if (desktops == 2 && trial == "late-redirect") Directory.Move(pending, attempts);
            if (desktops == 2 && trial == "replaced-fixture")
                File.Replace(alternate, inputs.Save, external.GetPath("original.sav"));
        }, closed => new(closed, () => []), path =>
        {
            if (trial == "recorder") WorkshopStillRecorder.RequireTools(path);
            if (path != recorder) throw new InvalidDataException();
        })));
        string[] consent = trial switch
        {
            "no-consent" => [],
            "capture-no-consent" => ["--capture"],
            "proof-without-capture" => ["--shared-profile-workshop-media", "--proof-of-concept"],
            "proof-capture" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept"],
            "cold-without-proof" => ["--shared-profile-workshop-media", "--capture", "--cold-room"],
            "cold-capture" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--cold-room"],
            "haul-without-room" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--haul"],
            "haul-without-proof" => ["--shared-profile-workshop-media", "--capture", "--cold-room", "--haul"],
            "haul-without-capture" => ["--shared-profile-workshop-media", "--proof-of-concept", "--cold-room", "--haul"],
            "haul-capture" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--cold-room", "--haul"],
            "film-no-consent" => ["--capture", "--proof-of-concept", "--cold-room", "--haul", "--film", "--windowed-1080p"],
            "film-without-capture" => ["--shared-profile-workshop-media", "--proof-of-concept", "--cold-room", "--haul", "--film"],
            "film-without-proof" => ["--shared-profile-workshop-media", "--capture", "--cold-room", "--haul", "--film"],
            "film-without-room" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--haul", "--film"],
            "film-without-haul" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--cold-room", "--film"],
            "film-capture" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--cold-room", "--haul", "--film", "--windowed-1080p"],
            "film-native" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--cold-room", "--haul", "--film"],
            "rocket-capture" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--rocket", "--windowed-1080p"],
            "rocket-native" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--rocket"],
            "construction-capture" or "construction-missing-directory" =>
                ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--construction"],
            "rocket-without-proof" => ["--shared-profile-workshop-media", "--capture", "--rocket"],
            "construction-without-proof" => ["--shared-profile-workshop-media", "--capture", "--construction"],
            "rocket-without-capture" => ["--shared-profile-workshop-media", "--proof-of-concept", "--rocket"],
            "construction-without-capture" => ["--shared-profile-workshop-media", "--proof-of-concept", "--construction"],
            "both-subjects" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--rocket", "--construction"],
            "rocket-cold" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--rocket", "--cold-room"],
            "construction-haul" => ["--shared-profile-workshop-media", "--capture", "--proof-of-concept", "--construction", "--cold-room", "--haul"],
            "unsupported-runtime" => ["--shared-profile-workshop-media", "--capture"],
            _ => ["--shared-profile-workshop-media"]
        };
        string destination = trial == "unsafe" ? Path.Combine(saves, "new") : output.GetPath("new");
        string[] cloud = trial == "cloud-without-link" ? ["--cloud-save-store", Directory.CreateDirectory(temp.GetPath("cloud")).FullName] : [];
        // Snapshot physical entries without traversing the synthetic junction, which may be dangling.
        string[] Snapshot() => Directory.EnumerateFileSystemEntries(temp.Path, "*",
                new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
            .Order().Select(path => Directory.Exists(path) ? path : path + Hash(path)).ToArray();
        string? linkTarget = junction ? new DirectoryInfo(trial == "late-redirect" ? pending : attempts).LinkTarget : null;
        var before = Snapshot();
        var result = await DiagnoseCommandTests.InvokeAsync(root,
            ["capture-workshop-media", "rehearse-blueprints", .. inputs.Arguments, .. consent, .. cloud,
            "--prior-candidate", candidate.Root, "--prior-candidate-digest", trial == "wrong-prior-digest" ? new string('0', 64) : provenance.ReleaseContentDigest,
            "--prior-companion-directory", previous, "--prior-companion-sha256", Hash(inputs.Dll),
            "--recorder-directory", trial == "alias" ? Path.Combine(recorder, ".") : recorder, "--results-directory", destination]);
        if (trial == "late-redirect") await Assert.That(result.StandardOutput).Contains("Scanning");
        else if (refusal == "attempt storage") await Assert.That(desktops).IsEqualTo(0);
        if (junction) await Assert.That(new DirectoryInfo(attempts).LinkTarget).IsEqualTo(linkTarget);
        await Assert.That(before.SequenceEqual(Snapshot())).IsTrue();
        await Assert.That(Directory.EnumerateFileSystemEntries(output.Path).Any()).IsFalse();
        await Assert.That(profiles).IsEqualTo(trial is "no-consent" or "capture-no-consent" or "proof-without-capture"
            or "cold-without-proof" or "haul-without-room" or "haul-without-proof" or "haul-without-capture" or "alias"
            or "film-no-consent" or "film-without-capture" or "film-without-proof" or "film-without-room" or "film-without-haul"
            or "rocket-without-proof" or "construction-without-proof" or "rocket-without-capture" or "construction-without-capture"
            or "film-native" or "rocket-native" or "both-subjects" or "rocket-cold" or "construction-haul" ? 0 : 1);
        await Assert.That((result.StandardOutput + result.StandardError).Contains("personal.sav", StringComparison.Ordinal)).IsFalse();
        await Assert.That((result.StandardOutput + result.StandardError).Contains(oldId, StringComparison.OrdinalIgnoreCase)).IsFalse();
        await Assert.That((result.StandardOutput + result.StandardError).Contains("Campaign~Winter", StringComparison.OrdinalIgnoreCase)).IsFalse();
        if (refusal == "active save") await Assert.That(result.StandardOutput.Contains("Scanning", StringComparison.Ordinal)).IsFalse();
        using var released = File.Open(save, FileMode.Open, FileAccess.Read, FileShare.None);
        if (refusal.Length > 0)
        {
            var expected = trial == "desktop-timeout" ? PipelineExitCode.EnvironmentUnavailable : PipelineExitCode.InvalidInput;
            await Assert.That(result.ExitCode).IsEqualTo((int)expected);
            await Assert.That(result.StandardError).Contains(refusal);
            if (trial is "changed-session" or "replaced-fixture") await Assert.That(result.StandardOutput).Contains("Scanning");
            if (trial == "replaced-fixture") await Assert.That(File.Exists(external.GetPath("original.sav"))).IsTrue();
            return;
        }
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
        await Assert.That(result.StandardOutput).Contains("Read-only");
        await Assert.That(result.StandardOutput).Contains(Path.Combine(paths.CompanionDirectory, "mod.yaml"));
        await Assert.That(result.StandardOutput).Contains("EXPANSION1_ID");
        await Assert.That(result.StandardOutput).Contains("with --construction temporarily");
        await Assert.That(result.StandardOutput).Contains("UnderConstructionLimit=true");
        await Assert.That(result.StandardOutput).Contains("MinConstructionTemperature=223");
        await Assert.That(result.StandardOutput).Contains("MaxConstructionTemperature=318");
        await Assert.That(result.StandardOutput).Contains("Restore the original options bytes or absence");
        await Assert.That(result.StandardOutput).Contains("Snapshot only. No lease acquired");
        await Assert.That(result.StandardOutput).Contains("Save and history SHA-256");
        await Assert.That(result.StandardOutput).Contains(destination);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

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
