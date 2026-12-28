using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.RetailPlayer;

namespace MaksymShostak.OniModPipeline.Cli;

/// <summary>Opt-in commands for qualification in a licensed retail player.</summary>
internal static class RetailPlayerCommand
{
    internal static Command Create()
    {
        var command = new Command("test-in-game", "Qualify a specific mod candidate in the retail player.");
        var inspect = new Command("inspect-inputs", "Verify the candidate inventory and QA save without starting the game.");
        var inputs = new InputOptions(inspect);
        var fixturePolicy = new Option<string?>("--release-fixture-manifest") { Description = "Require the fixture and the specified manifest to match the indexed release acceptance policy before any player starts." };
        inspect.Options.Add(fixturePolicy);
        inspect.SetAction(async (result, token) =>
        {
            try
            {
                var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
                string? approvedDigest = null;
                if (result.GetValue(fixturePolicy) is { } policyPath)
                {
                    var candidate = RetailAcceptanceCandidate.From(verified.Candidate);
                    await RetailAcceptanceEvidence.ReadApprovedFixtureManifestAsync(policyPath, candidate, token, verified.Fixture).ConfigureAwait(false);
                    approvedDigest = candidate.FixtureManifestSha256;
                }
                var layout = verified.Candidate.Layout;
                var receipt = JsonSerializer.SerializeToNode(new
                {
                    schemaVersion = 1,
                    staticId = layout.StaticId,
                    version = layout.Version,
                    candidateRunId = layout.RunId,
                    candidateDigest = verified.Candidate.ContentDigest,
                    buildProvenanceSha256 = verified.Candidate.PreparedProvenanceSha256,
                    fixtureSha256 = verified.Fixture.Sha256,
                    fixtureBytes = verified.Fixture.ByteLength, retailFixtureManifestSha256 = approvedDigest
                })!.AsObject();
                if (approvedDigest is not null)
                {
                    receipt["saveReloadTargets"] = new JsonObject
                    {
                        ["binId"] = ReleaseSaveReloadTargets.BinId,
                        ["tileId"] = ReleaseSaveReloadTargets.TileId
                    };
                }
                result.InvocationConfiguration.Output.WriteLine(receipt.ToJsonString());
                return (int)PipelineExitCode.Success;
            }
            catch (Exception error) when (IsInputError(error))
            {
                result.InvocationConfiguration.Error.WriteLine(error.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        command.Subcommands.Add(inspect);
        command.Subcommands.Add(CreateInspectSave());
        command.Subcommands.Add(CreateInspectListing());
        command.Subcommands.Add(CreateMoonoPickups());
        command.Subcommands.Add(CreatePlayerCommand("smoke"));
        command.Subcommands.Add(CreatePlayerCommand(StorageBinFixtureEvidence.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(StorageBinDelivery.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(StorageTileDelivery.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(StorageBinFallback.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(ConstructionDelivery.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(SideScreenEvidence.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(SaveReloadEvidence.Scenario));
        command.Subcommands.Add(CreatePlayerCommand(SupportDialogEvidence.Scenario));
        command.Subcommands.Add(CreateConstructionComparison());
        command.Subcommands.Add(CreateInspectResultCommand());
        command.Subcommands.Add(CreateLogReview());
        command.Subcommands.Add(CreateLogSetReview());
        command.Subcommands.Add(CreateReleaseQualification());
        return command;
    }

    private static Command CreateMoonoPickups()
    {
        var command = new Command("moono-pickups", "Check Moono's pickup conflict and recovery in a disposable Windows player home.");
        var game = new Option<string>("--game-directory") { Required = true };
        var archive = new Option<string>("--moono-archive") { Required = true, Description = "Official Moono v2026.12.09.02 Windows ZIP." };
        var build = new Option<string>("--build-result") { Required = true, Description = "Development build-result.json for the selected DLL." };
        var mod = new Option<string>("--mod") { Required = true, Description = "Supercooled mod directory containing manifests and translations." };
        var companion = new Option<string>("--companion-directory") { Required = true };
        var companionSha = new Option<string>("--companion-sha256") { Required = true };
        var fixture = new Option<string>("--fixture") { Required = true, Description = "Original QA save to copy." };
        var fixtureSha = new Option<string>("--fixture-sha256") { Required = true };
        var results = new Option<string>("--results-directory") { Required = true, Description = "External, private parent directory for trial evidence." };
        var stop = new Option<string>("--stop-after") { DefaultValueFactory = _ => "reload", Description = "Last stage to run (warning, delivery or reload)." };
        var timeout = new Option<int>("--timeout-seconds") { DefaultValueFactory = _ => 360, Description = "Per-process watchdog, up to 600 seconds." };
        foreach (Option option in new Option[] { game, archive, build, mod, companion, companionSha, fixture, fixtureSha, results, stop, timeout })
            command.Options.Add(option);
        command.SetAction(async (args, token) =>
        {
            if (!OperatingSystem.IsWindows())
            {
                args.InvocationConfiguration.Error.WriteLine("The Moono pickup trial requires Windows.");
                return (int)PipelineExitCode.EnvironmentUnavailable;
            }
            try
            {
                return await MoonoPickupRunner.RunAsync(args.GetValue(game)!, args.GetValue(archive)!, args.GetValue(build)!,
                    args.GetValue(mod)!, args.GetValue(companion)!, args.GetValue(companionSha)!, args.GetValue(fixture)!,
                    args.GetValue(fixtureSha)!, args.GetValue(results)!, args.GetValue(stop)!, args.GetValue(timeout),
                    args.InvocationConfiguration.Output, args.InvocationConfiguration.Error, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsInputError(ex) || ex is InvalidOperationException or KeyNotFoundException or FormatException
                or System.ComponentModel.Win32Exception or BadImageFormatException)
            {
                args.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    private static Command CreateReleaseQualification()
    {
        var command = new Command("qualify-release", "Replay the six contributing players and save a private external qualification bundle.");
        var candidate = new Option<string>("--candidate") { Required = true };
        var digest = new Option<string>("--candidate-digest") { Required = true };
        var fixtures = new Option<string>("--fixture-manifest") { Required = true, Description = "Candidate-approved retail fixture manifest." };
        var results = new Option<string[]>("--result") { Required = true, AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.OneOrMore };
        var logs = new Option<string[]>("--log") { Required = true, AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.OneOrMore };
        var output = new Option<string>("--private-output") { Required = true, Description = "New private directory outside the candidate, including the original six logs." };
        foreach (Option option in new Option[] { candidate, digest, fixtures, results, logs, output }) command.Options.Add(option);
        command.SetAction(async (args, token) =>
        {
            try
            {
                var proof = await RetailAcceptanceEvidence.CaptureAsync(args.GetValue(candidate)!, args.GetValue(digest)!,
                    args.GetValue(fixtures)!, args.GetValue(results)!, args.GetValue(logs)!, args.GetValue(output)!, token).ConfigureAwait(false);
                args.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new { proof.Candidate, proof.EvidenceSha256,
                    proof.CheckIds, manifest = Path.Combine(Path.GetFullPath(args.GetValue(output)!), RetailAcceptanceEvidence.ManifestName) }, RetailPlayerJson.Options));
                return (int)PipelineExitCode.Success;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
            {
                args.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    private static Command CreateLogSetReview()
    {
        var command = new Command("review-log-set", "Verify individual gameplay process logs for a single candidate and list uncovered cases.");
        var digest = new Option<string>("--candidate-digest") { Required = true };
        var results = new Option<string[]>("--result") { Required = true, AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.OneOrMore };
        var logs = new Option<string[]>("--log") { Required = true, AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.OneOrMore };
        command.Options.Add(digest); command.Options.Add(results); command.Options.Add(logs);
        command.SetAction(async (args, token) =>
        {
            try
            {
                var report = await GameplayLogSet.ReadAsync(args.GetValue(digest)!, args.GetValue(results)!, args.GetValue(logs)!, token).ConfigureAwait(false);
                args.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(report, RetailPlayerJson.Options));
                return report.Status == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                args.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    private static Command CreateLogReview()
    {
        var command = new Command("review-log", "Review one exact player's log, returning marker positions and diagnostic categories only.");
        var resultFile = new Option<string>("--result") { Required = true };
        var log = new Option<string>("--log") { Required = true };
        var digest = new Option<string>("--candidate-digest") { Required = true };
        var fixture = new Option<string>("--fixture-sha256") { Required = true };
        var launch = new Option<string>("--launch-mode") { Required = true };
        var scope = new Option<string>("--profile-scope") { Required = true };
        var scenario = new Option<string>("--scenario") { Required = true };
        var playerMode = new Option<string>("--player-mode") { DefaultValueFactory = _ => "windowed" };
        var baseline = new Option<string?>("--windowed-baseline");
        var forRelease = new Option<bool>("--for-release") { Description = "Check the approved release-specific Unity shutdown exception against local Windows evidence." };
        foreach (Option item in new Option[] { resultFile, log, digest, fixture, launch, scope, scenario, playerMode, baseline, forRelease }) command.Options.Add(item);
        command.SetAction(async (args, token) =>
        {
            try
            {
                var record = SmokeResultReader.Read(args.GetValue(resultFile)!, args.GetValue(digest)!, args.GetValue(fixture)!,
                    args.GetValue(launch)!, args.GetValue(scope)!, args.GetValue(scenario)!, args.GetValue(playerMode)!, args.GetValue(baseline));
                string attempt = record.GetProperty("attemptId").GetString()!;
                var content = await SessionLogReview.ReadAsync(args.GetValue(log)!, attempt, args.GetValue(scenario)!, token).ConfigureAwait(false);
                var shutdown = args.GetValue(forRelease) ? UnityShutdownFault.Observe(record) : null;
                var result = SessionLogReview.VerifyBinding(record, content, shutdown);
                var report = JsonSerializer.SerializeToNode(new
                {
                    schemaVersion = 1,
                    attemptId = attempt,
                    candidateDigest = args.GetValue(digest),
                    status = result.Status,
                    reason = result.Reason,
                    content
                }, RetailPlayerJson.Options)!;
                if (shutdown != null && result.Status == "passed")
                    report["shutdownException"] = JsonSerializer.SerializeToNode(new
                    {
                        issue = UnityShutdownFault.Issue,
                        eventRecordId = shutdown.EventRecordId,
                        gameExitCode = record.GetProperty("gameExitCode"),
                        scenarioStatus = record.GetProperty("scenarioVerdict")
                            .Deserialize<SmokeVerdict>(RetailPlayerJson.Options)!.Status
                    });
                args.InvocationConfiguration.Output.WriteLine(report.ToJsonString(RetailPlayerJson.Options));
                return result.Status == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                args.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    private static Command CreateInspectResultCommand()
    {
        var inspect = new Command("inspect-result", "Read back a specific external smoke record and its recorded outcome.");
        var file = new Option<string>("--result") { Required = true, Description = "Exact external result.json path." };
        var candidate = new Option<string>("--candidate-digest") { Required = true };
        var fixture = new Option<string>("--fixture-sha256") { Required = true };
        var launch = new Option<string>("--launch-mode") { Required = true };
        var scope = new Option<string>("--profile-scope") { Required = true, Description = "Expected isolated or case-specific shared profile scope." };
        var scenario = new Option<string>("--scenario") { DefaultValueFactory = _ => "smoke", Description = "Expected retail scenario." };
        var reassess = new Option<bool>("--reassess") { Description = "Replay complete UI, construction, support or save observations and report the original verdict alongside the current assessment." };
        var privateSupport = new Option<bool>("--private-support-files") { Description = "Also inspect the original support JSON and receipts in this account's private attempt directory during support reassessment." };
        var playerMode = new Option<string>("--player-mode") { DefaultValueFactory = _ => "windowed", Description = "windowed, batch or batch-nographics." };
        var baseline = new Option<string?>("--windowed-baseline") { Description = "Exact windowed result for an isolated batch comparison." };
        foreach (Option option in new Option[] { file, candidate, fixture, launch, scope, scenario, reassess, privateSupport, playerMode, baseline }) inspect.Options.Add(option);
        inspect.SetAction(result =>
        {
            try
            {
                if (result.GetValue(privateSupport) && (!result.GetValue(reassess) || result.GetValue(scenario) != SupportDialogEvidence.Scenario))
                    throw new InvalidDataException("Private support files apply only to a support-report reassessment.");
                var record = SmokeResultReader.Read(result.GetValue(file)!, result.GetValue(candidate)!,
                    result.GetValue(fixture)!, result.GetValue(launch)!, result.GetValue(scope)!, result.GetValue(scenario)!, result.GetValue(playerMode)!, result.GetValue(baseline));
                if (result.GetValue(reassess))
                {
                    if (SmokeEvidence.Text(record, "phase") != "complete") throw new InvalidDataException("Only a reconciled gameplay record can be reassessed.");
                    object? controls;
                    SaveReloadEvidence.Reassessment? saveControls;
                    SmokeVerdict outcome;
                    int version;
                    if (result.GetValue(scenario) == SideScreenEvidence.Scenario)
                    {
                        var plan = record.GetProperty("binPlan").Deserialize<StorageBinPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing UI fixture.");
                        bool firstObservation = !record.TryGetProperty("sideScreenEvaluationVersion", out var originalVersion) || originalVersion.GetInt32() == 1;
                        var uiControls = SideScreenEvidence.Evaluate(plan, record.GetProperty("sideScreen"), record.GetProperty("lastWorld").GetInt32(),
                            record.GetProperty("lastTime").GetDouble(), replayFirstObservation: firstObservation);
                        controls = uiControls;
                        outcome = RetailTerminalEvidence.Read(record).Evaluate(uiControls.Combined);
                        version = SideScreenEvidence.CurrentEvaluationVersion;
                    }
                    else if (result.GetValue(scenario) == ConstructionDelivery.Scenario) { controls = null; outcome = ConstructionDelivery.Reassess(record); version = ConstructionDelivery.ReassessmentVersion(record); }
                    else if (result.GetValue(scenario) == SaveReloadEvidence.Scenario)
                    {
                        saveControls = SaveReloadEvidence.Reassess(record); controls = saveControls;
                        outcome = RetailTerminalEvidence.Read(record).Evaluate(saveControls.Gameplay.Combined);
                        var savedPlan = record.GetProperty("savePlan").Deserialize<SaveReloadPlan>(RetailPlayerJson.Options) ?? throw new InvalidDataException("Missing save roles.");
                        version = SaveReloadEvidence.EvaluationVersion(savedPlan);
                    }
                    else if (result.GetValue(scenario) == SupportDialogEvidence.Scenario)
                    {
                        string? directory = result.GetValue(privateSupport) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "MaksymShostak", "OniPlayerTests", "attempts", record.GetProperty("attemptId").GetString()!) : null;
                        var supportControls = SupportDialogEvidence.Reassess(record, directory);
                        controls = supportControls;
                        outcome = RetailTerminalEvidence.Read(record).Evaluate(supportControls.Combined);
                        version = SupportDialogEvidence.CurrentEvaluationVersion;
                    }
                    else throw new InvalidDataException("Select a side-screen, construction, support or save scenario for offline reassessment.");
                    result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new { schemaVersion = 1, evaluationVersion = version,
                        attemptId = record.GetProperty("attemptId"), candidateDigest = result.GetValue(candidate), fixtureSha256 = result.GetValue(fixture),
                        recordedStatus = SmokeEvidence.Text(record, "recordedStatus") ?? SmokeEvidence.Text(record, "status"),
                        recordedReason = SmokeEvidence.Text(record, "recordedReason") ?? SmokeEvidence.Text(record, "reason"),
                        status = outcome.Status, reason = outcome.Reason, controls }, RetailPlayerJson.Options));
                    return outcome.Status == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
                }
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(record));
                return SmokeEvidence.Text(record, "status") == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                result.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return inspect;
    }

    private static Command CreateInspectListing()
    {
        var command = new Command("inspect-listing", "Verify the immutable Workshop listing, preview and external ExactReleaseCandidate row without changing readiness.");
        var candidate = new Option<string>("--candidate") { Required = true };
        var digest = new Option<string>("--candidate-digest") { Required = true };
        var trx = new Option<string>("--exact-candidate-trx") { Required = true };
        var hash = new Option<string>("--trx-sha256") { Required = true };
        foreach (Option option in new Option[] { candidate, digest, trx, hash }) command.Options.Add(option);
        command.SetAction(async (result, token) =>
        {
            try
            {
                var proof = await WorkshopQualification.ReadAsync(result.GetValue(candidate)!, result.GetValue(digest)!, result.GetValue(trx)!, result.GetValue(hash)!, token).ConfigureAwait(false);
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(proof, RetailPlayerJson.Options));
                return 0;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is System.Xml.XmlException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                result.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    private static Command CreateInspectSave()
    {
        var command = new Command("inspect-save-fixture", "Read producer-stored bin and tile identities and temperature bounds without loading the game.");
        var file = new Option<string>("--fixture") { Required = true };
        var hash = new Option<string>("--fixture-sha256") { Required = true };
        command.Options.Add(file); command.Options.Add(hash);
        command.SetAction((result, token) =>
        {
            try
            {
                var facts = SaveFixtureInspector.Read(result.GetValue(file)!, result.GetValue(hash)!, token);
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(facts, RetailPlayerJson.Options));
                return Task.FromResult(0);
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                result.InvocationConfiguration.Error.WriteLine(ex.Message);
                return Task.FromResult((int)PipelineExitCode.InvalidInput);
            }
        });
        return command;
    }

    private static Command CreatePlayerCommand(string scenario)
    {
        bool inventory = scenario == StorageBinFixtureEvidence.Scenario;
        bool fallback = scenario == StorageBinFallback.Scenario;
        bool tile = scenario == StorageTileDelivery.Scenario;
        bool construction = scenario == ConstructionDelivery.Scenario;
        bool ui = scenario == SideScreenEvidence.Scenario;
        bool save = scenario == SaveReloadEvidence.Scenario;
        bool trial = scenario == StorageBinDelivery.Scenario || fallback || tile;
        bool support = scenario == SupportDialogEvidence.Scenario;
        var smoke = support ? new Command("support-report", "Exercise the Options report dialog with private files, synthetic log streams and a captured issue-form URL.")
            : save ? new Command("save-reload", "Compare producer-stored limits, write a private native checkpoint and reacquire both targets after visiting another colony.")
            : ui ? new Command("side-screen", "Exercise the live bin temperature editor, camera routing and post-clear delivery in one private colony.")
            : construction ? new Command("construction", "Observe a Duplicant supplying a Ceramic Insulated Tile blueprint under one effective startup option.")
            : fallback ? new Command("storage-bin-fallback", "Place one temporary receiver and observe native sweep fallback and Copy Settings.")
            : tile ? new Command("storage-tile", "Observe cold delivery, hot refusal and reversal on one ordinary Storage Tile.")
            : trial ? new Command("storage-bin", "Observe a Duplicant's ceramic deliveries before and after relaxing a bin's limits.")
            : inventory ? new Command("inspect-bin-fixture", "Inspect the native bins, loose ceramic and Duplicants in a named QA colony.")
            : new Command("smoke", "Load one QA copy in the windowed retail player and observe advancing simulation.");
        var inputs = new InputOptions(smoke);
        var game = new Option<string>("--game-directory") { Required = true, Description = "Licensed Windows ONI installation." };
        var runtimeSha = new Option<string?>("--runtime-assembly-sha256") { Description = "Independent Assembly-CSharp.dll SHA-256 for a separate compatibility trial. Defaults to the candidate build reference." };
        var companion = new Option<string>("--companion-directory") { Required = true, Description = "QA bundle containing the compiled DLL and both mod YAML files." };
        var companionSha = new Option<string>("--companion-sha256") { Required = true, Description = "Independent SHA-256 of the trusted QA companion build." };
        var results = new Option<string>("--results-directory") { Required = true, Description = "External QA results root." };
        var shared = new Option<bool>(support ? "--shared-profile-support" : save ? "--shared-profile-save-reload" : ui ? "--shared-profile-ui" : construction ? "--shared-profile-construction" : tile ? "--shared-profile-storage-tile" : fallback ? "--shared-profile-storage-bin-fallback" : inventory || trial ? "--shared-profile-storage-bin" : "--shared-profile-smoke")
            { Description = "Opt in to this specific case on the current player's profile." };
        var isolated = new Option<string?>("--isolated-profile") { Description = "Operator-provisioned disposable Windows profile record." };
        var mode = new Option<string>("--launch-mode") { DefaultValueFactory = _ => "unattended", Description = "unattended or operator-started." };
        var timeout = new Option<int>("--timeout-seconds") { Required = true, Description = "Wall-clock watchdog for this trial." };
        var recovery = new Option<string?>("--reconcile-attempt") { Description = "Prior attempt ID after confirming its launch has ended." };
        foreach (Option option in new Option[] { game, runtimeSha, companion, companionSha, results, shared, isolated, mode, timeout, recovery }) smoke.Options.Add(option);
        bool batchEligible = scenario is "smoke" or StorageBinDelivery.Scenario;
        var baseline = new Option<string?>("--windowed-baseline") { Description = "Try isolated batch mode against this passing windowed result for the identical fixture and gameplay controls." };
        var noGraphics = new Option<bool>("--no-graphics") { Description = "Also require Unity's null graphics device during the isolated batch experiment." };
        if (batchEligible) { smoke.Options.Add(baseline); smoke.Options.Add(noGraphics); }
        var basis = new Option<string>("--inventory-result") { Required = true, Description = "Previously verified inventory for this fixture and game." };
        var cell = new Option<int>(construction ? "--site-cell" : tile ? "--tile-cell" : "--bin-cell") { Required = true };
        var placeTile = new Option<bool>("--place-if-missing") { Description = "Permit placing one tile at the measured free cell if the source inventory observed no tiles." };
        var coldControlKg = new Option<float?>("--cold-control-kg") { Description = "Reduce only the measured cold ceramic pile to this mass in the working copy before the tile trial." };
        if (tile)
        {
            smoke.Options.Add(placeTile);
            smoke.Options.Add(coldControlKg);
        }
        var low = new Option<int>("--minimum-kelvin") { Required = true };
        var high = new Option<int>("--below-kelvin") { Required = true };
        var seconds = new Option<int>("--phase-seconds") { Required = true, Description = "Maximum simulation seconds per trial phase." };
        var ceramic = new Option<bool>("--enable-ceramic-in-copy") { Description = tile ? "Permit selecting Ceramic through the tile's normal single-material control." :
            "Allow adding only Ceramic to the selected bin's ordinary material filter in the working copy." };
        var intermediate = new Option<bool>("--sweep-intermediate-pile") { Description = "Mark a measured third ceramic pile for the original bin, with the copied bin as the incompatible first destination." };
        if (fallback) smoke.Options.Add(intermediate);
        if (trial)
            foreach (Option option in new Option[] { basis, cell, low, high, seconds, ceramic }) smoke.Options.Add(option);
        if (ui) foreach (Option option in new Option[] { basis, cell, seconds, ceramic }) smoke.Options.Add(option);
        var comparison = new Option<string>("--comparison-id") { Required = true, Description = "One 32-digit GUID shared by both fresh construction arms." };
        var arm = new Option<string>("--arm") { Required = true, Description = "Expected process startup option: enabled or disabled." };
        if (construction)
            foreach (Option option in new Option[] { basis, cell, seconds, comparison, arm }) smoke.Options.Add(option);
        var fixtureKind = new Option<string>("--fixture-kind") { Required = true, Description = "legacy or current, checked against the producer build." };
        var binId = new Option<int>("--bin-id") { Required = true, Description = "Serialized ID of the bin with known bounds." };
        var tileId = new Option<int?>("--tile-id") { Description = "Optional producer-marked rocket tile; otherwise choose a verified interior tile from this save." };
        var sentinel = new Option<string>("--intervening-save") { Required = true };
        var sentinelHash = new Option<string>("--intervening-sha256") { Required = true };
        var savedNotice = new Option<bool>("--acknowledge-saved-mod-notice") { Description = "Allow only the verified original informational OK for saved mod differences during this round trip." };
        var board = new Option<bool>("--prepare-rocket-supply") { Description = "Prepare the specified restored tile and bin in this private copy using existing materials and one ordinary Duplicant boarding order. Requires --tile-id." };
        var verifyFilter = new Option<bool>("--verify-reloaded-filter") { Description = "Require product-attributed out-of-range refusal and in-range Duplicant supply at both restored storage targets. Requires --prepare-rocket-supply and --tile-id." };
        var preparePiles = new Option<bool>("--prepare-refusal-piles") { Description = "Allow a small unreserved same-material split to be warmed in the private trial copy when a natural refusal control is missing. Enables --verify-reloaded-filter." };
        var stagePiles = new Option<bool>("--stage-refusal-piles") { Description = "Allow two new 5 kg controls per restored target to be temperature-set, positioned for ordinary fetching, and guarded against merging until native pickup, storage or cleanup in the private trial." };
        var holdTemperature = new Option<bool>("--hold-refusal-temperature") { Description = "Allow bounded temperature readback and adjustment of the private excluded parcel while it remains loose, guarded and unreserved on its verified floor." };
        if (save)
        {
            foreach (Option option in new Option[] { fixtureKind, binId, tileId, sentinel, sentinelHash, seconds, savedNotice, board, verifyFilter, preparePiles, stagePiles, holdTemperature })
                smoke.Options.Add(option);
            smoke.Validators.Add(result =>
            {
                if (result.GetValue(stagePiles) && (!result.GetValue(preparePiles) || !result.GetValue(board) || result.GetValue(tileId) == null))
                    result.AddError("--stage-refusal-piles requires --prepare-refusal-piles, --prepare-rocket-supply and an explicit --tile-id.");
                if (result.GetValue(holdTemperature) && !result.GetValue(stagePiles))
                    result.AddError("--hold-refusal-temperature requires --stage-refusal-piles.");
            });
        }
        smoke.SetAction(async (result, token) =>
        {
            if (!OperatingSystem.IsWindows())
            {
                result.InvocationConfiguration.Error.WriteLine("The retail smoke requires Windows.");
                return (int)PipelineExitCode.EnvironmentUnavailable;
            }
            try
            {
                var verified = await inputs.ReadAsync(result, token).ConfigureAwait(false);
                var selection = trial || ui ? new StorageBinSelection(result.GetValue(basis)!, result.GetValue(cell), ui ? 0 : result.GetValue(low),
                    ui ? 303 : result.GetValue(high), result.GetValue(seconds), result.GetValue(ceramic), fallback, fallback && result.GetValue(intermediate),
                    tile, tile && result.GetValue(placeTile), tile ? result.GetValue(coldControlKg) : null) : null;
                var build = construction ? new ConstructionSelection(result.GetValue(comparison)!, result.GetValue(arm) switch {
                    "enabled" => true, "disabled" => false, _ => throw new InvalidDataException("Choose the enabled or disabled startup arm.") },
                    result.GetValue(basis)!, result.GetValue(cell), result.GetValue(seconds)) : null;
                var persistence = save ? new SaveReloadSelection(result.GetValue(fixtureKind)!, result.GetValue(binId), result.GetValue(tileId),
                    result.GetValue(sentinel)!, result.GetValue(sentinelHash)!, result.GetValue(seconds), result.GetValue(savedNotice), result.GetValue(board),
                    result.GetValue(verifyFilter) || result.GetValue(preparePiles), result.GetValue(preparePiles), result.GetValue(stagePiles),
                    result.GetValue(holdTemperature)) : null;
                return await RetailSmokeRunner.RunAsync(verified, result.GetValue(game)!, result.GetValue(runtimeSha), result.GetValue(companion)!,
                    result.GetValue(companionSha)!, result.GetValue(results)!, result.GetValue(shared), result.GetValue(isolated),
                    result.GetValue(mode)!, result.GetValue(timeout), result.GetValue(recovery), result.InvocationConfiguration.Output,
                    result.InvocationConfiguration.Error, token, scenario, selection, build, persistence,
                    batchEligible ? result.GetValue(baseline) : null, batchEligible && result.GetValue(noGraphics)).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsInputError(ex) || ex is InvalidOperationException or KeyNotFoundException)
            {
                result.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return smoke;
    }

    internal static bool IsInputError(Exception error) => error is IOException or InvalidDataException
        or ArgumentException or UnauthorizedAccessException or NotSupportedException or JsonException;

    private static Command CreateConstructionComparison()
    {
        var command = new Command("compare-construction", "Recheck the enabled and disabled construction results and their shared controls.");
        var on = new Option<string>("--enabled-result") { Required = true };
        var off = new Option<string>("--disabled-result") { Required = true };
        var candidate = new Option<string>("--candidate-digest") { Required = true };
        var fixture = new Option<string>("--fixture-sha256") { Required = true };
        var launch = new Option<string>("--launch-mode") { Required = true };
        var scope = new Option<string>("--profile-scope") { Required = true };
        foreach (Option item in new Option[] { on, off, candidate, fixture, launch, scope }) command.Options.Add(item);
        command.SetAction(result =>
        {
            try
            {
                JsonElement Read(Option<string> path) => SmokeResultReader.Read(result.GetValue(path)!, result.GetValue(candidate)!, result.GetValue(fixture)!,
                    result.GetValue(launch)!, result.GetValue(scope)!, ConstructionDelivery.Scenario);
                var enabled = Read(on); var disabled = Read(off);
                var onResult = ConstructionDelivery.Reassess(enabled); var offResult = ConstructionDelivery.Reassess(disabled);
                var verdict = ConstructionDelivery.Compare(enabled, disabled, onResult, offResult);
                result.InvocationConfiguration.Output.WriteLine(JsonSerializer.Serialize(new { schemaVersion = 1,
                    comparisonId = enabled.GetProperty("constructionPlan").GetProperty("comparisonId"), candidateDigest = result.GetValue(candidate),
                    fixtureSha256 = result.GetValue(fixture), enabledAttempt = enabled.GetProperty("attemptId"), disabledAttempt = disabled.GetProperty("attemptId"),
                    evaluationVersion = Math.Max(ConstructionDelivery.ReassessmentVersion(enabled), ConstructionDelivery.ReassessmentVersion(disabled)), enabledRecorded = enabled.GetProperty("status"),
                    disabledRecorded = disabled.GetProperty("status"), enabledReassessed = onResult.Status, disabledReassessed = offResult.Status,
                    status = verdict.Status, reason = verdict.Reason }));
                return verdict.Status == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
            }
            catch (Exception ex) when (IsInputError(ex) || ex is KeyNotFoundException or InvalidOperationException or FormatException)
            {
                result.InvocationConfiguration.Error.WriteLine(ex.Message);
                return (int)PipelineExitCode.InvalidInput;
            }
        });
        return command;
    }

    /// <summary>Bind the same explicit candidate and save identities for QA and media inspection.</summary>
    internal sealed class InputOptions
    {
        private readonly Option<string> candidate = new("--candidate") { Required = true, Description = "Exact release candidate directory." };
        private readonly Option<string> candidateDigest = new("--candidate-digest") { Required = true, Description = "Expected release-content SHA-256." };
        private readonly Option<string> fixture = new("--fixture") { Required = true, Description = "Named disposable QA colony save." };
        private readonly Option<string> fixtureHash = new("--fixture-sha256") { Required = true, Description = "SHA-256 from the fixture's producer." };

        internal InputOptions(Command command)
        {
            command.Options.Add(candidate);
            command.Options.Add(candidateDigest);
            command.Options.Add(fixture);
            command.Options.Add(fixtureHash);
        }

        internal (string Candidate, string Fixture) Paths(ParseResult result) =>
            (result.GetValue(candidate)!, result.GetValue(fixture)!);

        internal Task<RetailPlayerInputs> ReadAsync(ParseResult result, CancellationToken token) =>
            RetailPlayerInputs.ReadAsync(result.GetValue(candidate)!, result.GetValue(candidateDigest)!,
                result.GetValue(fixture)!, result.GetValue(fixtureHash)!, token);
    }
}
