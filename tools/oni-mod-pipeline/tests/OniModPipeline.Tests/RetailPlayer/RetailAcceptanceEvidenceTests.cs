using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Cli;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class RetailAcceptanceEvidenceTests
{
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private sealed record FixtureFile(string Id, string FileName, int ProducerBuild, byte[] Content)
    {
        internal string Sha256 => Convert.ToHexStringLower(SHA256.HashData(Content));
    }

    private static readonly FixtureFile[] FixtureFiles =
    [
        new("blueprints-delivery", "blueprints-delivery.sav", 764961, "delivery source"u8.ToArray()),
        new("blueprints-intervening", "blueprints-intervening.sav", 744825, "intervening source"u8.ToArray()),
        new("proto-current", "Proto-current.sav", 764961, SaveFixtureInspectorTests.Save("distinct", 764961, 8641761, 8214294)),
        new("proto-legacy", "proto-legacy.sav", 679336, SaveFixtureInspectorTests.Save("legacy-36", 679336, 8641761, 8214294))
    ];

    private static string SaveHash(string kind) => FixtureFiles.Single(item => item.Id == "proto-" + kind).Sha256;

    internal static readonly string TestFixtureManifest = JsonSerializer.Serialize(new
    {
        fixtures = FixtureFiles.Select(item => new
        {
            id = item.Id, file = item.FileName, sha256 = item.Sha256, producerBuild = item.ProducerBuild, bytes = item.Content.Length
        })
    });
    internal static string TestFixtureManifestSha256 => Hash(TestFixtureManifest);

    internal static string WriteReleaseInputs(string worktreeRoot)
    {
        var directory = Directory.CreateDirectory(Path.Combine(worktreeRoot, "tests", "fixtures", "retail-player"));
        foreach (var item in FixtureFiles)
            File.WriteAllBytes(Path.Combine(directory.FullName, item.FileName), item.Content);
        string manifest = Path.Combine(directory.FullName, "manifest.json");
        File.WriteAllText(manifest, TestFixtureManifest);
        var catalog = Directory.CreateDirectory(Path.Combine(worktreeRoot, "tools", "ci"));
        string digest = new('a', 64);
        File.WriteAllText(Path.Combine(catalog.FullName, "oni-references.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            manifestSha256 = digest,
            package = new { owner = "example", id = "MaksymShostak.ONI.GameReferences", version = "764961.0.0", byteLength = 1, sha256 = digest }
        }));
        return manifest;
    }

    // Test-only compact observations for recorder serialization and verifier tests; no retail process is claimed.
    internal static RetailAcceptanceProof ValidProof(RetailAcceptanceCandidate candidate)
    {
        var player = new RetailRunIdentity(764961, Hash("runtime"), Hash("qa"), Hash("dlc"), Hash("mods"));
        var runs = RetailAcceptanceProof.Roles.Select((role, i) =>
        {
            bool save = role.StartsWith("save-", StringComparison.Ordinal);
            string kind = role == "save-current" ? "current" : "legacy";
            var restored = save ? new RetailRestoredColony(kind == "current" ? 764961 : 679336,
                Hash("Proto"), Hash("intervening source"), Hash("Blueprints"), Hash("checkpoint " + role), 2,
                new(32, 0, 40, 245, 315), new(44, 9, 88, 283, 323)) : null;
            var log = new RetailLogProof(Hash("log " + role), 1024, 25, new(2, 4, 6, 8, role == "side-screen" ? 8 : 10, 14, 17));
            return new RetailAcceptanceRun(role, Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), 101 + i,
                DateTimeOffset.UnixEpoch.AddDays(1), save ? SaveHash(kind) : Hash("delivery source"), Hash("result " + role), player, log,
                role.StartsWith("construction-", StringComparison.Ordinal) ? new string('a',32) : null, restored);
        });
        return RetailAcceptanceProof.Create(candidate, TestFixtureManifest, runs, Hash("synthetic private bundle"));
    }

    private static RetailAcceptanceCandidate Candidate() => new("20261201T120000.0000000Z-0123456789abcdef",
        Hash("candidate"), Hash("product"), Hash("compile reference"), Hash("provenance"), TestFixtureManifestSha256);

    [Test]
    public async Task ShutdownReceiptIsSealedAndCannotMoveToAnotherRunOrPackage()
    {
        var source = ValidProof(Candidate());
        string manifest = TestFixtureManifest.Replace("764961", "766861", StringComparison.Ordinal);
        var candidate = new RetailAcceptanceCandidate("20261212T152221.4252400Z-3dca4efdb554971d",
            "00feab1a4dc335b39f74469e8ae075ee47b86f1429d3f04c00f96e83a179d448",
            "db63ef40e5e19ca52610bde9124304ad7dc148afc840755d06cf2590fc338983",
            "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5",
            "5746b3b6507aeea5cf616fe41c990a42e949e102a0cbd93c2a86e97e5c4b3d22", Hash(manifest));
        var runs = source.Runs.Select(r => r with
        {
            Player = r.Player with
            {
                GameBuild = 766861,
                GameSha256 = candidate.BuildReferenceSha256,
                CompanionSha256 = "93417a007501b0138c2952dcb60009746cb7e88d920c2993330c0537a043d9ab"
            },
            Save = r.Role == "save-current" ? r.Save! with { SourceBuild = 766861 } : r.Save
        }).ToArray();
        var fault = new UnityShutdownFault(55, new Guid("ace477a1-7ede-4ab1-9243-d0fbca8ca710"), runs[0].ProcessId, runs[0].StartedUtc,
            runs[0].StartedUtc.AddMinutes(2), "UnityPlayer.dll", "6000.3.17.850", "6a16aa52", "c0000005", "0000000000b1b0a1");
        runs[0] = runs[0] with { ShutdownFault = fault };
        var proof = RetailAcceptanceProof.Create(candidate, manifest, runs, source.BundleManifestSha256);
        var roundTrip = JsonSerializer.SerializeToElement(proof, RetailPlayerJson.Options).Deserialize<RetailAcceptanceProof>(RetailPlayerJson.Options)!;
        roundTrip.Validate(candidate);
        await Assert.That(roundTrip.Runs[0].ShutdownFault).IsEqualTo(fault);
        const string captured = "1fb3eed5975b44f2bbeebc38314d25b17b8c6846307bee80a1b63de3304b55c9";
        await Assert.That(RetailAcceptanceProof.ReportDigest(fault)).IsEqualTo(captured);
        RetailAcceptanceEvidence.VerifyReportDigest(captured, roundTrip.Runs[0].ShutdownFault);
        var replacement = fault with { ReportId = Guid.NewGuid(), EventRecordId = fault.EventRecordId + 1 };
        var replaced = RetailAcceptanceProof.Create(candidate, manifest, runs.Select((r, i) =>
            i == 0 ? r with { ShutdownFault = replacement } : r), source.BundleManifestSha256);
        await Assert.That(() => RetailAcceptanceEvidence.VerifyReportDigest(captured, replaced.Runs[0].ShutdownFault)).Throws<InvalidDataException>();
        await Assert.That(() => RetailAcceptanceEvidence.VerifyReportDigest(captured, null)).Throws<InvalidDataException>();
        await Assert.That(() => RetailAcceptanceEvidence.VerifyReportDigest(null, fault)).Throws<InvalidDataException>();
        roundTrip.Runs[0] = roundTrip.Runs[0] with { ShutdownFault = null };
        await Assert.That(() => roundTrip.Validate(candidate)).Throws<InvalidDataException>();
        await Assert.That(() => RetailAcceptanceProof.Create(candidate with { ContentDigest = Hash("new") }, manifest,
            runs, source.BundleManifestSha256)).Throws<InvalidDataException>();
        runs[1] = runs[1] with { ShutdownFault = fault };
        await Assert.That(() => RetailAcceptanceProof.Create(candidate, manifest, runs, source.BundleManifestSha256)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task VersionOneProof_PreservesTheBaselineDigestWithDifferentDisplayFormatting()
    {
        string manifest = $$"""
            {
              "label": "Café <test>",
              "fixtures": [
                {"id":"blueprints-delivery","sha256":"{{Hash("delivery source")}}","producerBuild":764961,"bytes":15},
                {"id":"blueprints-intervening","sha256":"{{Hash("intervening source")}}","producerBuild":744825,"bytes":18},
                {"id":"proto-current","sha256":"{{Hash("current source")}}","producerBuild":764961,"bytes":14},
                {"id":"proto-legacy","sha256":"{{Hash("legacy source")}}","producerBuild":679336,"bytes":13}
              ]
            }
            """.ReplaceLineEndings("\n");
        var candidate = Candidate() with { FixtureManifestSha256 = Hash(manifest) };
        var examples = ValidProof(Candidate());
        var started = new DateTimeOffset(2026, 12, 1, 10, 15, 30, TimeSpan.FromHours(2));
        var runs = examples.Runs.Select((run, i) => run with
        {
            AttemptId = (i + 1).ToString("x32", System.Globalization.CultureInfo.InvariantCulture),
            RunId = (i + 20).ToString("x32", System.Globalization.CultureInfo.InvariantCulture),
            ProcessId = 101 + i,
            FixtureSha256 = run.Role switch
            {
                "save-current" => Hash("current source"),
                "save-legacy" => Hash("legacy source"),
                _ => run.FixtureSha256
            },
            StartedUtc = started
        }).ToArray();

        var proof = RetailAcceptanceProof.Create(candidate, manifest, runs.Reverse(), examples.BundleManifestSha256);
        // SHA-256 of the fixed compact UTF-8 envelope for the ff5b2148 contract.
        const string baseline = "476a9b03e2fca59bbf63b7ee1747fabd4fb7f5e15d2ae1ef318f095cc954b6ba";
        await Assert.That(proof.EvidenceSha256).IsEqualTo(baseline);
        var display = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        string presented = JsonSerializer.Serialize(proof, display);
        await Assert.That(presented).Contains("\n");
        var reread = JsonSerializer.Deserialize<RetailAcceptanceProof>(presented, display)!;
        reread.Validate(candidate);
        await Assert.That(reread.EvidenceSha256).IsEqualTo(baseline);
    }

    [Test]
    [Arguments("round-trip")]
    [Arguments("different-run")]
    [Arguments("different-log")]
    [Arguments("different-role-order")]
    [Arguments("unsupported-schema")]
    [Arguments("reused-process")]
    [Arguments("ordinary-tile")]
    [Arguments("different-fixture")]
    [Arguments("different-loadout")]
    [Arguments("missing-quit")]
    public async Task EmbeddedProof_RechecksTheFrozenInputsAndSixProcessRoles(string trial)
    {
        var candidate = Candidate();
        var original = ValidProof(candidate);
        var proof = JsonSerializer.Deserialize<RetailAcceptanceProof>(JsonSerializer.Serialize(original, RetailPlayerJson.Options), RetailPlayerJson.Options)!;
        if (trial == "round-trip")
        {
            proof.Validate(candidate);
            await Assert.That(proof.CheckIds.Count).IsEqualTo(7);
            return;
        }
        if (trial == "different-run") candidate = candidate with { RunId = "20261201T130000.0000000Z-0123456789abcdef" };
        if (trial == "different-role-order") Array.Reverse(proof.Runs);
        if (trial == "unsupported-schema") proof = proof with { SchemaVersion = 2 };
        var run = proof.Runs[0];
        proof.Runs[0] = trial switch
        {
            "different-log" => run with { Log = run.Log with { Sha256 = Hash("replacement") } },
            "reused-process" => run with { ProcessId = proof.Runs[1].ProcessId, StartedUtc = proof.Runs[1].StartedUtc },
            "ordinary-tile" => run with { Role = "tile" },
            "different-fixture" => run with { FixtureSha256 = Hash("another save") },
            "different-loadout" => run with { Player = run.Player with { OrderedModsSha256 = Hash("other loadout") } },
            "missing-quit" => run with { Log = run.Log with { Markers = run.Log.Markers with { Quit = 0 } } },
            _ => run
        };
        await Assert.That(() => proof.Validate(candidate)).Throws<InvalidDataException>();
    }

    [Test]
    public async Task OpenedManifest_RejectsReplacedOrIncompleteInput()
    {
        using var root = new TemporaryDirectory();
        string path = root.GetPath(RetailAcceptanceEvidence.ManifestName);
        await File.WriteAllTextAsync(path, "{}");
        var selected = RetailAcceptanceEvidence.Read(path);
        await Assert.That(async () => await selected.VerifyAsync(Candidate(), CancellationToken.None)).Throws<InvalidDataException>();
        await File.WriteAllTextAsync(path, "{ }");
        var changed = await Assert.That(async () => await selected.VerifyAsync(Candidate(), CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(changed!.Message).Contains("changed");
    }

    [Test]
    [Arguments("complete")]
    [Arguments("v2-direct-construction")]
    [Arguments("v3-mixed-construction")]
    [Arguments("v3-subset-inconclusive")]
    [Arguments("v4-subset-construction")]
    [Arguments("v2-with-mixed-construction")]
    [Arguments("different-run")]
    [Arguments("wrong-provenance")]
    [Arguments("stale-fixture")]
    [Arguments("different-loadout")]
    [Arguments("reused-process")]
    [Arguments("no-tile-refusal")]
    [Arguments("old-save-evaluation")]
    [Arguments("staged-saves")]
    [Arguments("guarded-saves")]
    [Arguments("held-mixed-saves")]
    [Arguments("held-retained-direct")]
    [Arguments("held-retained-inconclusive")]
    [Arguments("held-false-lineage")]
    [Arguments("guarded-save-missing-refusal")]
    [Arguments("staged-donor-before-refusal")]
    [Arguments("overlapping-ui")]
    [Arguments("changed-log")]
    [Arguments("bound-log-failure")]
    [Arguments("changed-fixture-policy")]
    [Arguments("missing-role")]
    [Arguments("output-in-candidate")]
    public async Task QualifyRelease_ReplaysTheSixOriginalProcessesAndLogs(string trial)
    {
        await using var release = await CandidateFixture.CreateMixedAsync();
        using var root = new TemporaryDirectory();
        var (candidate, output, outcome) = await InvokeSyntheticBuilderAsync(release, root.Path, trial);
        if (trial is not ("complete" or "v2-direct-construction" or "v3-mixed-construction" or "v4-subset-construction" or "staged-saves" or "guarded-saves" or "held-mixed-saves" or "held-retained-direct"))
        {
            await Assert.That(outcome.ExitCode).IsNotEqualTo(0);
            if (trial == "v3-subset-inconclusive") await Assert.That(outcome.StandardError).Contains("recorded a passing verdict");
            if (trial == "held-retained-inconclusive") await Assert.That(outcome.StandardError).Contains("recorded a passing verdict");
            await Assert.That(Directory.Exists(output)).IsFalse();
            return;
        }
        await Assert.That(outcome.ExitCode).IsEqualTo(0).Because(outcome.StandardError);
        await Assert.That(outcome.StandardOutput).DoesNotContain("private diagnostic detail");
        var evidence = RetailAcceptanceEvidence.Read(output);
        var proof = await evidence.VerifyAsync(candidate, CancellationToken.None);
        await Assert.That(proof.CheckIds.Count).IsEqualTo(7);
        await Assert.That(proof.Runs.Select(r => r.Role).Distinct().Count()).IsEqualTo(6);
        await Assert.That(File.Exists(release.Layout.AcceptanceTestResultsPath)).IsFalse();
        // A private member can move with the complete bundle; editing any captured file invalidates its replay.
        string relocated = root.GetPath("relocated");
        Directory.Move(output, relocated);
        string manifest = Path.Combine(relocated, RetailAcceptanceEvidence.ManifestName);
        evidence = RetailAcceptanceEvidence.Read(manifest);
        await Assert.That((await evidence.VerifyAsync(candidate, CancellationToken.None)).EvidenceSha256).IsEqualTo(proof.EvidenceSha256);
        await File.AppendAllTextAsync(manifest, "\n");
        await Assert.That(async () => await evidence.VerifyAsync(candidate, CancellationToken.None)).Throws<InvalidDataException>();
        evidence = RetailAcceptanceEvidence.Read(manifest);
        await Assert.That((await evidence.VerifyAsync(candidate, CancellationToken.None)).EvidenceSha256).IsNotEqualTo(proof.EvidenceSha256);
        await File.AppendAllTextAsync(Path.Combine(relocated, candidate.ContentDigest, proof.Runs[0].AttemptId, "result.json"), " ");
        await Assert.That(async () => await evidence.VerifyAsync(candidate, CancellationToken.None)).Throws<InvalidDataException>();
    }

    internal static async Task<string> CaptureSyntheticBundleAsync(CandidateFixture candidate, string externalRoot)
    {
        var (_, output, outcome) = await InvokeSyntheticBuilderAsync(candidate, externalRoot, "complete");
        await Assert.That(outcome.ExitCode).IsEqualTo(0).Because(outcome.StandardError);
        return output;
    }

    private static async Task<(RetailAcceptanceCandidate Candidate, string Output, CommandInvocation Outcome)> InvokeSyntheticBuilderAsync(
        CandidateFixture release, string externalRoot, string trial)
    {
        Directory.CreateDirectory(externalRoot);
        var source = await ModInstaller.ReadCandidateSourceAsync(release.Root, new ContentHasher(), CancellationToken.None, requireIndexedProvenance: true);
        var candidate = RetailAcceptanceCandidate.From(source);
        string policy = Path.Combine(externalRoot, "fixtures.json");
        await File.WriteAllTextAsync(policy, TestFixtureManifest);
        var results = new List<string>();
        var logs = new List<string>();
        int i = 0;
        foreach (string role in RetailAcceptanceProof.Roles)
        {
            string attempt = Guid.NewGuid().ToString("N");
            string folder = Directory.CreateDirectory(Path.Combine(externalRoot, "source", candidate.ContentDigest, attempt)).FullName;
            string resultPath = Path.Combine(folder, "result.json"), logPath = Path.Combine(folder, "Player.log");
            await WriteSyntheticRun(candidate, role, attempt, ++i, resultPath, logPath, trial);
            results.Add(resultPath);
            logs.Add(logPath);
        }
        if (trial == "changed-log") await File.AppendAllTextAsync(logs[0], "later diagnostic\n");
        if (trial == "changed-fixture-policy") await File.AppendAllTextAsync(policy, "\n");
        if (trial == "missing-role") { results.RemoveAt(5); logs.RemoveAt(5); }
        string output = trial == "output-in-candidate" ? Path.Combine(release.Root, "private") : Path.Combine(externalRoot, "private");
        var args = new List<string> { "test-in-game", "qualify-release", "--candidate", release.Root, "--candidate-digest", candidate.ContentDigest,
            "--fixture-manifest", policy, "--private-output", output, "--result" };
        args.AddRange(results); args.Add("--log"); args.AddRange(logs);
        var outcome = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), args.ToArray());
        return (candidate, output, outcome);
    }

    private static async Task WriteSyntheticRun(RetailAcceptanceCandidate candidate, string role, string attempt, int i,
        string resultPath, string logPath, string trial)
    {
        const int gameBuild = 764961;
        string fixtureSha = Hash(trial == "stale-fixture" && i == 1 ? "another source" : "delivery source");
        string scenario;
        string progress;
        string completion;
        var fields = new Dictionary<string, object?>();
        SmokeVerdict verdict;
        if (role == "bin")
        {
            scenario = StorageBinDelivery.Scenario; progress = "bounded storage-bin trial "; completion = "observed BinRelaxed ";
            var sample = StorageBinDeliveryTests.CreateDeliveryCase("complete");
            verdict = StorageBinDelivery.Evaluate(sample.Plan, sample.Bounded, sample.Relaxed, 0, 2);
            fields["binPlan"] = sample.Plan; fields["bounded"] = sample.Bounded; fields["relaxed"] = sample.Relaxed;
            fields["deliveryStatus"] = verdict.Status; fields["deliveryReason"] = verdict.Reason;
        }
        else if (role.StartsWith("construction-", StringComparison.Ordinal))
        {
            scenario = ConstructionDelivery.Scenario; progress = "observing construction "; completion = "observed construction ";
            var sample = ConstructionDeliveryTests.CreateConstructionCase(role == "construction-enabled", "native");
            var observed = sample.Observations;
            bool subsetMass = trial is "v3-subset-inconclusive" or "v4-subset-construction";
            if (trial is "v3-mixed-construction" or "v2-with-mixed-construction" || subsetMass)
            {
                var row = JsonNode.Parse(observed.GetRawText())!.AsObject();
                var transfer = row["transfers"]![0]!.AsObject();
                transfer["source"] = -1;
                transfer["possibleSources"] = sample.Plan.Enabled ? new JsonArray(sample.Plan.ColdId, sample.Plan.MiddleId) :
                    subsetMass ? new JsonArray(sample.Plan.MiddleId, sample.Plan.HotId) : new JsonArray(sample.Plan.ColdId, sample.Plan.MiddleId, sample.Plan.HotId);
                int delivered = sample.Plan.Enabled ? 180 : subsetMass ? 200 : 400;
                transfer["kg"] = delivered;
                transfer["afterKg"] = delivered;
                observed = JsonSerializer.SerializeToElement(row);
            }
            int evaluation = trial is "v3-mixed-construction" or "v3-subset-inconclusive"
                ? ConstructionDelivery.MixedSourceEvaluationVersion : ConstructionDelivery.CurrentEvaluationVersion;
            verdict = ConstructionDelivery.Evaluate(sample.Plan, sample.Settings, observed, 0, 2, evaluation);
            fields["constructionPlan"] = sample.Plan; fields["constructionStartup"] = sample.Settings; fields["construction"] = observed;
            fields["constructionEvaluationVersion"] = trial is "v2-direct-construction" or "v2-with-mixed-construction"
                ? ConstructionDelivery.DirectSourceEvaluationVersion : evaluation;
            fields["deliveryStatus"] = verdict.Status; fields["deliveryReason"] = verdict.Reason;
        }
        else if (role == "side-screen")
        {
            scenario = SideScreenEvidence.Scenario; progress = ""; completion = "observed side screen ";
            var sample = SideScreenEvidenceTests.CreateSideScreenCase(trial == "overlapping-ui" ? "historical-overlap" : "complete");
            var ui = SideScreenEvidence.Evaluate(sample.Plan, sample.Observations, 0, 2);
            verdict = ui.Combined; fields["binPlan"] = sample.Plan; fields["sideScreen"] = sample.Observations;
            fields["sideScreenResults"] = ui; fields["sideScreenEvaluationVersion"] = SideScreenEvidence.CurrentEvaluationVersion;
        }
        else
        {
            scenario = SaveReloadEvidence.Scenario; progress = "wrote native checkpoint "; completion = "observed save round trip ";
            string kind = role == "save-current" ? "current" : "legacy";
            fixtureSha = SaveHash(kind);
            string sentinel = Hash("intervening source");
            var sample = trial switch
            {
                "held-mixed-saves" or "held-retained-direct" or "held-retained-inconclusive" or "held-false-lineage" => StagedMixedSupplyTests.CreateHeldCase(kind, fixtureSha, sentinel),
                "guarded-saves" or "guarded-save-missing-refusal" => SaveReloadEvidenceTests.CreateGuardedPersistenceCase(kind, fixtureSha, sentinel),
                "staged-saves" or "staged-donor-before-refusal" => SaveReloadEvidenceTests.CreateStagedPersistenceCase(kind, fixtureSha, sentinel),
                _ => SaveReloadEvidenceTests.CreatePersistenceCase("filter-controls-" + kind, fixtureSha, sentinel)
            };
            var facts = sample.Facts;
            if (trial == "held-retained-direct")
            {
                var historical = JsonNode.Parse(facts.GetRawText())!.AsObject();
                var supply = historical["supply"]!;
                var direct = supply["transfers"]![1]!.AsObject();
                direct.Remove("possibleSources"); direct.Remove("lineageAbsorbSequence");
                direct["source"] = historical["boarding"]!["tileSource"]!["source"]!.DeepClone(); direct["kg"] = 5; direct["afterKg"] = 5;
                supply["stagedTakes"] = new JsonArray(); supply["stagedAbsorbs"] = new JsonArray();
                facts = JsonSerializer.SerializeToElement(historical);
            }
            if (trial == "held-false-lineage" && kind == "legacy")
            {
                var invalid = JsonNode.Parse(facts.GetRawText())!.AsObject();
                invalid["supply"]!["stagedAbsorbs"]![0]!["donorPossibleSources"] = new JsonArray(90000);
                facts = JsonSerializer.SerializeToElement(invalid);
            }
            if (trial == "guarded-save-missing-refusal" && kind == "legacy")
            {
                var invalid = JsonNode.Parse(facts.GetRawText())!.AsObject();
                invalid["supply"]!["filterDecisions"]![1]!["parcelGuarded"] = false;
                facts = JsonSerializer.SerializeToElement(invalid);
            }
            if (trial == "staged-donor-before-refusal" && kind == "legacy")
            {
                var invalid = JsonNode.Parse(facts.GetRawText())!.AsObject();
                var positive = invalid["supply"]!["transfers"]![1]!;
                positive["source"] = invalid["boarding"]!["tileSource"]!["preparation"]!["source"]!.DeepClone();
                positive["time"] = 27;
                facts = JsonSerializer.SerializeToElement(invalid);
            }
            if (trial == "no-tile-refusal" && kind == "legacy")
            {
                var altered = JsonNode.Parse(facts.GetRawText())!.AsObject();
                altered["supply"]!["filterDecisions"]!.AsArray().RemoveAt(1);
                facts = JsonSerializer.SerializeToElement(altered);
            }
            var plan = trial == "old-save-evaluation" && kind == "legacy" ? sample.Plan with { VerifyReloadedFilter = false } : sample.Plan;
            int version = trial is "held-retained-inconclusive" or "held-retained-direct" ? SaveReloadEvidence.HeldFilterEvaluationVersion : SaveReloadEvidence.EvaluationVersion(plan);
            var save = SaveReloadEvidence.Evaluate(plan, facts, sample.Checkpoint, gameBuild, version);
            verdict = save.Combined; fields["savePlan"] = plan; fields["saveReload"] = facts;
            fields["checkpoint"] = sample.Checkpoint; fields["saveEvaluationVersion"] = version; fields["saveResults"] = save;
        }
        var lines = new List<string> { "Initialize engine version: synthetic", "private diagnostic detail", "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
            "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]", "[ONI Player Tests] loading " + attempt, "[ONI Player Tests] observed ticks " + attempt };
        if (progress.Length > 0) lines.Add("[ONI Player Tests] " + progress + attempt);
        if (trial == "bound-log-failure" && role == "side-screen") lines.Add("Delivery Temperature Limit [DTL-UI-DISABLED]");
        lines.Add("[ONI Player Tests] " + completion + attempt); lines.Add("[ONI Player Tests] quitting verified fixture " + attempt);
        await File.WriteAllLinesAsync(logPath, lines);
        var log = await SessionLogReview.ReadAsync(logPath, attempt, scenario, CancellationToken.None);
        var record = JsonSerializer.SerializeToNode(new { schemaVersion = 1, attemptId = attempt, runId = Guid.NewGuid().ToString("N"),
            scenario, candidateRunId = trial == "different-run" && i == 2 ? "20261201T130000.0000000Z-0123456789abcdef" : candidate.RunId,
            candidateDigest = candidate.ContentDigest, buildProvenanceSha256 = trial == "wrong-provenance" && i == 2 ? Hash("other provenance") : candidate.ProvenanceSha256,
            expectedProductSha256 = candidate.ProductSha256, candidateBuildReferenceSha256 = candidate.BuildReferenceSha256, fixtureSha256 = fixtureSha,
            expectedCompanionSha256 = Hash("qa"), observedGameSha256 = Hash("runtime"), expectedGameSha256 = Hash("runtime"), gameBuild,
            activeMods = new[] { SmokeWorkspace.ProductId, SmokeWorkspace.CompanionId },
            activeDlc = new[] { trial == "different-loadout" && i == 2 ? "different" : "DLC" }, steamCloudEnabled = false,
            runtimeSelection = "explicit-compatibility", launchMode = "unattended", launchProvider = "steam", playerMode = "windowed", profileScope = "isolated",
            observedBatch = false, batchSwitch = false, noGraphicsSwitch = false, observedDisplayMode = "Windowed", watchdogSeconds = 120, elapsedSeconds = 30,
            processId = trial == "reused-process" && i == 2 ? 101 : 100 + i, armedUtc = DateTimeOffset.UnixEpoch, processStartedUtc = DateTimeOffset.UnixEpoch.AddDays(1),
            terminalEvidenceVersion = RetailTerminalEvidence.CurrentVersion, fixtureIdentityMatched = true, firstFrame = 1, lastFrame = 2,
            firstTime = 1.0, lastTime = 2.0, firstWorld = 0, lastWorld = 0, phase = "complete", terminalAcknowledged = true, operatorRecoveryRequired = false,
            gameExitCode = 0, workingCopyVerified = true, observersDetached = true, privateHistoryProtocol = 1, privateHistoryThroughQuit = true,
            observedLogMarkers = true, inventoryAttemptId = new string('b',32), sessionLog = log, scenarioVerdict = verdict, verdict.Status, verdict.Reason
        }, RetailPlayerJson.Options)!.AsObject();
        foreach (var (key, value) in fields) record[key] = JsonSerializer.SerializeToNode(value, RetailPlayerJson.Options);
        await File.WriteAllTextAsync(resultPath, record.ToJsonString());
    }
}
