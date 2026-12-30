using System.Text.Json;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using Recovery = MaksymShostak.OniModPipeline.RetailPlayer.RetailAttemptLease.MediaRecovery;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed partial class WorkshopMediaLocalPairTests
{
    [Test]
    public async Task ReusedSessionNumberRequiresANewLogonAndExplicitConfirmation()
    {
        await Assert.That(Recovery.RecoverySession(2, 2, true, false, () => [2], 100, 100)).IsEqualTo(2);
        await Assert.That(() => Recovery.RecoverySession(2, 2, true, true, () => [2], 100, 100)).Throws<InvalidOperationException>();
        await Assert.That(() => Recovery.RecoverySession(2, 2, true, false, () => [2], 100, 200)).Throws<InvalidDataException>();
        await Assert.That(() => Recovery.RecoverySession(2, 2, true, true, () => [2], 100, 0)).Throws<InvalidDataException>();
        await Assert.That(() => Recovery.RecoverySession(2, 2, true, true, () => [1], 100, 200)).Throws<InvalidDataException>();
        await Assert.That(Recovery.RecoverySession(2, 2, true, true, () => [2], 100, 200)).IsEqualTo(2);
        await Assert.That(() => Recovery.RecoverySession(2, 3, true, true, () => [2, 3], 100, 200)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task ChangedSessionRequiresConfirmedResumeAndAnAbsentPriorLogon()
    {
        await Assert.That(Recovery.RecoverySession(2, 2, true, false, () => throw new InvalidOperationException())).IsEqualTo(2);
        await Assert.That(() => Recovery.RecoverySession(2, 3, true, false, () => throw new InvalidOperationException()))
            .Throws<InvalidDataException>();
        await Assert.That(() => Recovery.RecoverySession(2, 3, false, true, () => [3])).Throws<InvalidOperationException>();
        await Assert.That(() => Recovery.RecoverySession(2, 2, true, true, () => [2])).Throws<InvalidOperationException>();
        // A disconnected session is still listed. An incomplete snapshot cannot establish the current session.
        await Assert.That(() => Recovery.RecoverySession(2, 3, true, true, () => [2, 3])).Throws<InvalidDataException>();
        await Assert.That(() => Recovery.RecoverySession(2, 3, true, true, () => [1])).Throws<InvalidDataException>();
        await Assert.That(Recovery.RecoverySession(2, 3, true, true, () => [1, 3])).IsEqualTo(3);
    }

    [Test]
    [Arguments("absent")]
    [Arguments("construction-absent")]
    [Arguments("construction-present")]
    [Arguments("construction-legacy")]
    [Arguments("construction-missing-directory")]
    [Arguments("cancel-rescan")]
    [Arguments("cancel-local")]
    [Arguments("cancel-registry")]
    [Arguments("cancel-arm")]
    [Arguments("windowed-exit")]
    [Arguments("refresh-interrupted")]
    [Arguments("counter")]
    [Arguments("counter-wrong")]
    [Arguments("counter-backup")]
    [Arguments("counter-pointer")]
    [Arguments("counter-drift")]
    [Arguments("counter-replaced")]
    [Arguments("restart")]
    [Arguments("reused-session")]
    [Arguments("merged")]
    [Arguments("wrong-hash")]
    [Arguments("lost-choice")]
    [Arguments("interrupted")]
    [Arguments("occupied")]
    [Arguments("stale-source")]
    [Arguments("stale-registry")]
    [Arguments("stale-game")]
    [Arguments("stale-product")]
    [Arguments("stale-companion")]
    [Arguments("save-before-arm")]
    [Arguments("history-before-idle")]
    [Arguments("history")]
    [Arguments("display")]
    [Arguments("session")]
    [Arguments("steam")]
    [Arguments("source")]
    [Arguments("copy")]
    [Arguments("multiple")]
    public Task RehearsalBindsTheOriginalsBeforeChangingTheProfile(string scenario) =>
        ExercisePair("upgrade", "prepare-" + scenario);

    private static async Task ExercisePreparation(RetailProfilePaths paths, WorkshopMediaInputs inputs,
        WorkshopMediaLocalPair pair, string scenario)
    {
        using var output = new TemporaryDirectory();
        string home = paths.Profile;
        string steam = Path.Combine(home, "steam.exe");
        string apps = Path.Combine(home, "steamapps");
        string game = Directory.CreateDirectory(Path.Combine(apps, "common", "OxygenNotIncluded")).FullName;
        string player = Path.Combine(game, "OxygenNotIncluded.exe");
        string managed = Directory.CreateDirectory(Path.Combine(game, "OxygenNotIncluded_Data", "Managed")).FullName;
        File.WriteAllText(player, "unused");
        File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "game assembly");
        File.WriteAllText(steam, "unused");
        File.WriteAllText(Path.Combine(apps, "libraryfolders.vdf"),
            $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{home.Replace('\\', '/')}\" \"apps\" {{ \"457140\" \"123\" }} }} }}");
        File.WriteAllText(Path.Combine(apps, "appmanifest_457140.acf"),
            "\"AppState\" { \"appid\" \"457140\" \"installdir\" \"OxygenNotIncluded\" }");
        bool running = true, changed = false, addHistory = false;
        using var preparation = new CancellationTokenSource();
        bool preparing = false;
        int reads = 0;
        var profile = new WorkshopMediaProfile(paths, new(HostOperatingSystem.Windows, home, paths.Documents, [home]),
            path =>
            {
                if (preparing && scenario == "cancel-rescan") preparation.Cancel();
                return path == steam && running;
            }) { LogonTime = _ => 100 };
        const string numerator = "Screenmanager Native RefreshRate Numerator_h4243137005";
        const string denominator = "Screenmanager Native RefreshRate Denominator_h3121420550";
        WorkshopMediaDisplay.Value[] Fraction(int n, int d) =>
            [new(numerator, 4, BitConverter.GetBytes(n)), new(denominator, 4, BitConverter.GetBytes(d))];
        var refresh = Fraction(60, 1);
        int writes = 0;
        WorkshopMediaDisplay Display(Action closed) => new(closed, () =>
        {
            reads++;
            if (addHistory) Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "Timelapses"));
            if (scenario == "refresh-interrupted") return refresh;
            return changed ? [new("Screenmanager Test", 4, [1, 0, 0, 0])] : [];
        }, (_, original) =>
        {
            refresh[Array.FindIndex(refresh, value => value.Name == original.Name)] = original;
            if (++writes == 1) throw new IOException();
        });
        var host = new WorkshopRehearsalHost(() => { }, Display, _ => { });
        string registry = paths.ProtectedFile(MediaFile.Registry);
        string prefs = paths.ProtectedFile(MediaFile.Preferences);
        string options = paths.ProtectedFile(MediaFile.Options);
        bool construction = scenario.StartsWith("construction-", StringComparison.Ordinal);
        if (construction && scenario != "construction-missing-directory")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(options)!);
            if (scenario == "construction-present")
                File.WriteAllText(options, """
                    {"SchemaVersion":1, "TemperatureUnit":"kelvin", "CheckTemperatureForStatusItems":false,
                     "UnderConstructionLimit":false, "MinConstructionTemperature":100, "MaxConstructionTemperature":200,
                     "Other":{"keep":"value"}}
                    """);
            if (scenario == "construction-legacy") File.WriteAllText(options, """{"MinConstructionTemperature":-50}""");
        }
        File.WriteAllText(registry, """
            {"version":1,"mod_load_in_progress":false,"mods":[
             {"label":{"distribution_platform":0,"id":"DeliveryTemperatureLimit"},"enabledForDlc":[""],"staticID":"MaksymShostak.DeliveryTemperatureLimit","status":1},
             {"label":{"distribution_platform":0,"id":"OniPlayerTests"},"enabledForDlc":[],"staticID":"MaksymShostak.OniPlayerTests","status":1}]}
            """);
        bool counter = scenario.StartsWith("counter", StringComparison.Ordinal);
        bool windowed = scenario is "windowed-exit" or "refresh-interrupted" || counter;
        File.WriteAllText(prefs, windowed
            ? "strings:\n  SaveFilenameKey/: personal.sav\nints:\n  FullScreen: 0\n  ResolutionWidth: 800\n" +
              "  ResolutionHeight: 600\n  SESSION_ID: 9\n  RefreshRateNumerator: 60\n" +
              (counter ? "  NextUniqueID: 99\n" : "") + "floats: {}\n"
            : $"strings:\n  {(scenario == "absent" ? "Other" : "SaveFilenameKey/")}: 'personal.sav'\nints: {{}}\nfloats: {{}}\n");
        string originalPreferences = File.ReadAllText(prefs);
        string source = Path.Combine(home, "qa.sav");
        File.WriteAllText(source, "delivery source");
        string manifest = Path.Combine(home, "manifest.json");
        File.WriteAllText(manifest, RetailAcceptanceEvidenceTests.TestFixtureManifest);
        var policy = await RetailFixtureManifest.ReadAsync(manifest, inputs.Candidate.FixtureManifestSha256, default);
        string sha = MediaFileStamp.Inspect(source)!.Sha256.ToLowerInvariant();
        inputs = inputs with { Player = player, Sources = new(inputs.Sources.Candidate, new(source, new FileInfo(source).Length, sha)),
            Delivery = policy.Fixtures["blueprints-delivery"] };
        var selection = new WorkshopRehearsalSelection(pair.Prior, Directory.CreateDirectory(Path.Combine(home, "tools")).FullName,
            output.GetPath("fresh"), null, manifest);
        var plan = await WorkshopRehearsalPlan.InspectAsync(profile, host, inputs, selection, TextWriter.Null, _ => { }, default);
        var display = Display(() => { });
        string registration = Path.Combine(paths.LeaseRoot, "active-attempt.json");
        string id, copy;
        bool interrupt = scenario == "interrupted";
        void Check()
        {
            if ((!interrupt && scenario is not ("cancel-local" or "cancel-registry")) ||
                preparation.IsCancellationRequested || !File.Exists(registration)) return;
            using var record = JsonDocument.Parse(File.ReadAllBytes(registration));
            string attempt = record.RootElement.GetProperty("attemptId").GetString()!;
            string revision = record.RootElement.GetProperty("inventorySha256").GetString()!;
            using var journal = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(paths.LeaseRoot, "attempts", attempt,
                "media", revision + ".json")));
            int registryState = journal.RootElement.GetProperty("Files")[0].GetProperty("State").GetInt32();
            if (scenario == "cancel-local" && journal.RootElement.TryGetProperty("Local", out var local) &&
                local.GetProperty("Leaves").EnumerateArray().Any(leaf => leaf.GetProperty("State").GetInt32() == 2))
                preparation.Cancel();
            if (scenario == "cancel-registry" && registryState == 1) preparation.Cancel();
            if (interrupt && registryState == 2)
            {
                interrupt = false;
                throw new OperationCanceledException();
            }
        }
        if (scenario == "stale-source") Replace(source);
        if (scenario == "stale-registry") Replace(registry);
        if (scenario == "stale-game") File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "updated game");
        if (scenario == "stale-product")
            File.AppendAllText(Path.Combine(inputs.Sources.Candidate.Layout.WorkshopContentDirectory, "mod.yaml"), "\n");
        if (scenario == "stale-companion") File.AppendAllText(Path.Combine(inputs.CompanionBundle, "mod.yaml"), "\n");
        using (var owner = Recovery.BeginRehearsal(paths, Check))
        using (var saves = WorkshopSaveInventory.Capture(paths, null, default))
        {
            id = owner.AttemptId;
            copy = Path.Combine(paths.LeaseRoot, "attempts", id, "colony.sav");
            if (scenario == "occupied") File.WriteAllText(copy, "save");
            string remedy = "";
            void Prepare()
            {
                preparing = true;
                owner.PrepareRehearsal(plan, profile, display, saves, windowed, construction, message => remedy = message,
                    preparation.Token);
            }
            void Arm() => owner.ArmMedia(inputs.Delivery, inputs.Sources.Fixture, DateTime.UtcNow.AddMinutes(2), construction: construction);
            if (scenario == "construction-missing-directory")
            {
                string parent = Path.GetDirectoryName(options)!;
                await Assert.That(Prepare).Throws<DirectoryNotFoundException>();
                await Assert.That(remedy).Contains(parent);
                await Assert.That(Directory.Exists(parent)).IsFalse();
                await Assert.That(File.Exists(copy)).IsFalse();
                await Assert.That(Arm).Throws<InvalidOperationException>();
                pair.RequireOriginal();
                owner.ReconcileRehearsal(profile, display, saves);
                return;
            }
            if (scenario.StartsWith("cancel-", StringComparison.Ordinal))
            {
                if (scenario == "cancel-arm")
                {
                    Prepare();
                    preparation.Cancel();
                    await Assert.That(Arm).Throws<OperationCanceledException>();
                }
                else
                {
                    await Assert.That(Prepare).Throws<OperationCanceledException>();
                    await Assert.That(File.Exists(copy)).IsEqualTo(scenario != "cancel-rescan");
                    await Assert.That(File.ReadAllBytes(registry).SequenceEqual(plan.Activation.Before)).IsTrue();
                    await Assert.That(File.ReadAllText(prefs)).IsEqualTo(originalPreferences);
                    if (scenario == "cancel-local")
                    {
                        await Assert.That(pair.Changes.Length > 1).IsTrue();
                        await Assert.That(MediaFileStamp.Inspect(pair.Changes[0].Path)).IsEqualTo(pair.Changes[0].Selected);
                        foreach (var leaf in pair.Changes.Skip(1))
                            await Assert.That(MediaFileStamp.Inspect(leaf.Path)).IsEqualTo(leaf.Original);
                    }
                    await Assert.That(Arm).Throws<InvalidOperationException>();
                }
                owner.RevokeMedia();
                owner.ReconcileRehearsal(profile, display, saves);
                pair.RequireOriginal();
                await Assert.That(File.ReadAllBytes(registry).SequenceEqual(plan.Activation.Before)).IsTrue();
                await Assert.That(File.ReadAllText(prefs)).IsEqualTo(originalPreferences);
                return;
            }
            if (scenario is "construction-legacy" or "occupied" or "stale-source" or "stale-registry" or "stale-game" or "stale-product" or "stale-companion")
            {
                if (scenario == "occupied") await Assert.That(Prepare).Throws<IOException>();
                else await Assert.That(Prepare).Throws<InvalidDataException>();
                await Assert.That(File.Exists(copy)).IsEqualTo(scenario == "occupied");
                await Assert.That(Arm).Throws<InvalidOperationException>();
                owner.ReconcileRehearsal(profile, display, saves);
                await Assert.That(MediaFileStamp.Inspect(options)).IsEqualTo(plan.Files[MediaFile.Options]);
                pair.RequireOriginal();
                return;
            }
            if (interrupt)
            {
                await Assert.That(Prepare).Throws<OperationCanceledException>();
                await Assert.That(Arm).Throws<InvalidOperationException>();
            }
            else
            {
                Prepare();
                pair.RequireSelected();
                await Assert.That(File.ReadAllBytes(registry).SequenceEqual(plan.Activation.After)).IsTrue();
                await Assert.That(File.ReadAllText(prefs)).Contains(copy);
                using var record = JsonDocument.Parse(File.ReadAllBytes(registration));
                string revision = record.RootElement.GetProperty("inventorySha256").GetString()!;
                using var journal = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(copy)!, "media", revision + ".json")));
                var binding = journal.RootElement.GetProperty("Rehearsal");
                await Assert.That(binding.GetProperty("LogonTime").GetInt64()).IsEqualTo(100L);
                using var snapshot = JsonDocument.Parse(binding.GetProperty("DisplayBytes").GetBytesFromBase64());
                await Assert.That(snapshot.RootElement.GetProperty("AttemptId").GetString()).IsEqualTo(id);
                await Assert.That(binding.GetProperty("SaveDigest").GetString()).IsEqualTo(plan.SaveDigest);
                if (construction || scenario == "absent")
                {
                    void WrongScene() => owner.ArmMedia(inputs.Delivery, inputs.Sources.Fixture,
                        DateTime.UtcNow.AddMinutes(2), construction: !construction);
                    await Assert.That(WrongScene).Throws<InvalidDataException>();
                }
                if (construction)
                {
                    var bytes = File.ReadAllBytes(options);
                    await Assert.That(binding.GetProperty("ConstructionOptionsDigest").GetString()).IsEqualTo(MediaFileStamp.Hash(bytes));
                    using var stagedOptions = JsonDocument.Parse(bytes);
                    var values = stagedOptions.RootElement;
                    await Assert.That(values.GetProperty("SchemaVersion").GetInt32()).IsEqualTo(1);
                    await Assert.That(values.GetProperty("TemperatureUnit").GetString()).IsEqualTo("kelvin");
                    await Assert.That(values.GetProperty("UnderConstructionLimit").GetBoolean()).IsTrue();
                    await Assert.That(values.GetProperty("MinConstructionTemperature").GetInt32()).IsEqualTo(223);
                    await Assert.That(values.GetProperty("MaxConstructionTemperature").GetInt32()).IsEqualTo(318);
                    if (scenario == "construction-present")
                    {
                        await Assert.That(values.GetProperty("CheckTemperatureForStatusItems").GetBoolean()).IsFalse();
                        await Assert.That(values.GetProperty("Other").GetProperty("keep").GetString()).IsEqualTo("value");
                    }
                }
                else await Assert.That(binding.TryGetProperty("ConstructionOptionsDigest", out _)).IsFalse();
                if (scenario == "save-before-arm")
                {
                    string folder = Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "save_files")).FullName;
                    File.WriteAllText(Path.Combine(folder, "new.sav"), "new save");
                    await Assert.That(Arm).Throws<InvalidDataException>();
                }
                else Arm();
                if (scenario == "restart")
                {
                    var before = MediaFileStamp.Inspect(copy);
                    using var cancellation = new CancellationTokenSource();
                    var waiting = owner.RehearseMediaAsync(inputs, selection.Recorder, selection.Destination, cancellation.Token);
                    cancellation.Cancel();
                    await Assert.That(async () => { await waiting; }).Throws<OperationCanceledException>();
                    await Assert.That(MediaFileStamp.Inspect(copy)).IsEqualTo(before);
                }
                else owner.RevokeMedia();
                if (windowed)
                {
                    string staged = File.ReadAllText(prefs);
                    await Assert.That(staged).Contains("ResolutionWidth: 1920");
                    await Assert.That(staged).Contains("ResolutionHeight: 1080");
                    File.WriteAllText(prefs, staged.Replace("SESSION_ID: 9", "SESSION_ID: 10", StringComparison.Ordinal)
                        .Replace("RefreshRateNumerator: 60", "RefreshRateNumerator: 32", StringComparison.Ordinal));
                }
            }
            foreach (string file in new[] { source, copy })
                await Assert.That(() => { using var writer = File.OpenWrite(file); }).Throws<IOException>();
            if (scenario == "absent") owner.ReconcileRehearsal(profile, display, saves);
        }
        if (scenario != "absent")
        {
            if (scenario is "merged" or "wrong-hash" or "lost-choice")
            {
                using (var strict = Recovery.Resume(paths, id, static () => { }))
                {
                    File.WriteAllText(registry, "unrecognized player rewrite");
                    await Assert.That(() => strict.ReconcileRehearsal(profile, display)).Throws<InvalidDataException>();
                }
                string merged = System.Text.Encoding.UTF8.GetString(plan.Activation.Before).Replace("\"mods\":[", """
                    "mods":[{"label":{"distribution_platform":1,"id":"42"},"status":1,"staticID":"New","enabledForDlc":[]},
                    """, StringComparison.Ordinal);
                if (scenario == "lost-choice") merged = merged.Replace("[\"\"]", "[]", StringComparison.Ordinal);
                File.WriteAllText(registry, merged);
                var target = MediaFileStamp.Inspect(registry)!;
                using var recovery = Recovery.Resume(paths, id, static () => { },
                    scenario == "wrong-hash" ? new string('0', 64) : target.Sha256);
                void Recover() => recovery.ReconcileRehearsal(profile, display);
                if (scenario == "merged") Recover();
                else await Assert.That(Recover).Throws<InvalidDataException>();
                await Assert.That(File.ReadAllText(registration)).Contains(scenario == "merged" ? "idle" : "media-recovery");
                await Assert.That(MediaFileStamp.Inspect(registry)).IsEqualTo(target);
                pair.RequireOriginal();
                return;
            }
            if (scenario is "source" or "copy") Replace(scenario == "source" ? source : copy);
            if (scenario is "history" or "multiple") Directory.CreateDirectory(Path.Combine(paths.KleiRoot, "Timelapses"));
            if (scenario == "multiple") File.WriteAllText(registry, "unrelated");
            if (scenario == "steam") File.Move(steam, steam + ".old");
            changed = scenario is "display" or "multiple";
            running = scenario != "session";
            if (scenario == "counter-backup")
            {
                // Block the first recovery while the registry and local pair still need restoration.
                File.WriteAllText(prefs, originalPreferences.Replace("NextUniqueID: 99", "NextUniqueID: 100", StringComparison.Ordinal));
                using var locked = File.Open(Path.Combine(Path.GetDirectoryName(copy)!, "media", "Preferences.bak"),
                    FileMode.Open, FileAccess.Read, FileShare.None);
                var target = MediaFileStamp.Inspect(prefs);
                int priorReads = reads;
                using var recovery = Recovery.Resume(paths, id, static () => { }, acceptCurrentNextUniqueId: 100);
                void Recover() => recovery.ReconcileRehearsal(profile, display, confirm1080pSessionChanges: true);
                await Assert.That(Recover).Throws<InvalidDataException>();
                await Assert.That(File.ReadAllText(registration)).Contains("media-recovery");
                await Assert.That(MediaFileStamp.Inspect(prefs)).IsEqualTo(target);
                await Assert.That(MediaFileStamp.Inspect(registry)).IsEqualTo(plan.Files[MediaFile.Registry]);
                await Assert.That(reads > priorReads).IsTrue();
                pair.RequireOriginal();
                return;
            }
            if (windowed)
            {
                var unconfirmed = MediaFileStamp.Inspect(prefs);
                using var strict = Recovery.Resume(paths, id, static () => { });
                await Assert.That(() => strict.ReconcileRehearsal(profile, display)).Throws<InvalidDataException>();
                await Assert.That(MediaFileStamp.Inspect(prefs)).IsEqualTo(unconfirmed);
                await Assert.That(File.ReadAllText(registration)).Contains("media-recovery");
            }
            if (counter)
            {
                string current = originalPreferences.Replace("NextUniqueID: 99", "NextUniqueID: 100", StringComparison.Ordinal);
                if (scenario == "counter-pointer") current = current.Replace("personal.sav", "other.sav", StringComparison.Ordinal);
                if (scenario == "counter-drift") current = current.Replace("SESSION_ID: 9", "SESSION_ID: 10", StringComparison.Ordinal);
                File.WriteAllText(prefs, current);
                if (scenario == "counter-replaced") Replace(prefs);
                var target = MediaFileStamp.Inspect(prefs);
                string priorRegistration = File.ReadAllText(registration);
                using var recovery = Recovery.Resume(paths, id, static () => { }, acceptCurrentNextUniqueId: scenario == "counter-wrong" ? 101 : 100);
                void Recover() => recovery.ReconcileRehearsal(profile, display, confirm1080pSessionChanges: true);
                if (scenario == "counter")
                {
                    Recover();
                    await Assert.That(File.ReadAllText(registration)).Contains("idle");
                }
                else
                {
                    await Assert.That(Recover).Throws<InvalidDataException>();
                    await Assert.That(File.ReadAllText(registration)).IsEqualTo(priorRegistration);
                }
                await Assert.That(MediaFileStamp.Inspect(prefs)).IsEqualTo(target);
                await Assert.That(File.ReadAllText(Path.Combine(Path.GetDirectoryName(copy)!, "media", "Preferences.bak"))).IsEqualTo(originalPreferences);
                pair.RequireOriginal();
                return;
            }
            if (scenario == "refresh-interrupted")
            {
                refresh = Fraction(532717282, 8888000);
                using (var interrupted = Recovery.Resume(paths, id, static () => { }))
                    await Assert.That(() => interrupted.ReconcileRehearsal(profile, display, confirm1080pSessionChanges: true))
                        .Throws<InvalidDataException>();
                using (var unconfirmed = Recovery.Resume(paths, id, static () => { }))
                    await Assert.That(() => unconfirmed.ReconcileRehearsal(profile, display)).Throws<InvalidDataException>();
                await Assert.That(writes).IsEqualTo(1);
                await Assert.That(File.ReadAllText(registration)).Contains("media-recovery");
            }
            using var resumed = Recovery.Resume(paths, id, static () => { });
            await Assert.That(() => resumed.Reconcile(key => new(key, true, true, true, true))).Throws<InvalidOperationException>();
            if (scenario == "reused-session")
            {
                var newLogon = profile with { LogonTime = _ => 200 };
                string journal = File.ReadAllText(registration);
                await Assert.That(() => resumed.ReconcileRehearsal(newLogon, display)).Throws<InvalidDataException>();
                await Assert.That(File.ReadAllText(registration)).IsEqualTo(journal);
                await Assert.That(File.ReadAllText(prefs)).Contains(copy);
                await Assert.That(File.ReadAllBytes(registry).SequenceEqual(plan.Activation.After)).IsTrue();
                pair.RequireSelected();
                return;
            }
            int before = reads;
            // The first recovery display read follows the initial save inventory check.
            addHistory = scenario == "history-before-idle";
            void Finish() => resumed.ReconcileRehearsal(profile, display, confirm1080pSessionChanges: windowed);
            if (construction || scenario is "restart" or "interrupted" or "windowed-exit" or "refresh-interrupted") Finish();
            else
            {
                await Assert.That(Finish).Throws<InvalidDataException>();
                await Assert.That(File.ReadAllText(registration)).Contains("media-recovery");
                if (scenario == "multiple") await Assert.That(reads > before).IsTrue();
            }
        }
        pair.RequireOriginal();
        await Assert.That(MediaFileStamp.Inspect(prefs)).IsEqualTo(plan.Files[MediaFile.Preferences]);
        await Assert.That(MediaFileStamp.Inspect(options)).IsEqualTo(plan.Files[MediaFile.Options]);
        if (scenario == "multiple") await Assert.That(File.ReadAllText(registry)).IsEqualTo("unrelated");
        else await Assert.That(MediaFileStamp.Inspect(registry)).IsEqualTo(plan.Files[MediaFile.Registry]);
        if (scenario == "refresh-interrupted") await Assert.That(writes).IsEqualTo(2);
        if (construction || scenario is "restart" or "absent" or "interrupted" or "windowed-exit" or "refresh-interrupted")
            await Assert.That(File.ReadAllText(registration)).Contains("idle");
        await Assert.That(File.ReadAllText(copy)).IsEqualTo("delivery source");
        await Assert.That(File.ReadAllText(source)).IsEqualTo("delivery source");

        static void Replace(string path)
        {
            File.Move(path, path + ".original");
            File.Copy(path + ".original", path);
        }
    }
}
