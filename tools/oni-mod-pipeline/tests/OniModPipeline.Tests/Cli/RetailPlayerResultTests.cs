using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class RetailPlayerResultTests
{
    [Test]
    [Arguments("complete", 0)]
    [Arguments("absent-exit", 4)]
    [Arguments("absent-copy", 4)]
    [Arguments("absent-cleanup", 4)]
    [Arguments("failed-exit", 4)]
    [Arguments("changed-copy", 4)]
    [Arguments("failed-cleanup", 4)]
    [Arguments("attributed-fault", 4)]
    [Arguments("operator-mode", 2)]
    [Arguments("wrong-fixture", 2)]
    [Arguments("wrong-folder", 2)]
    [Arguments("unknown-version", 2)]
    [Arguments("no-progress", 2)]
    [Arguments("missing-log", 2)]
    [Arguments("truncated", 2)]
    [Arguments("duplicate-outcome", 2)]
    [Arguments("missing-selection", 2)]
    [Arguments("wrong-build-reference", 2)]
    [Arguments("wrong-launch-provider", 2)]
    [Arguments("missing-dlc", 2)]
    [Arguments("missing-product", 2)]
    [Arguments("missing-candidate-run", 2)]
    [Arguments("fullscreen", 2)]
    [Arguments("no-ack", 2)]
    [Arguments("unresolved-player", 2)]
    [Arguments("compatibility", 0)]
    [Arguments("inconclusive", 4)]
    [Arguments("current-complete", 0)]
    [Arguments("current-missing-version", 2)]
    [Arguments("current-missing-frame", 2)]
    [Arguments("current-reversed-frame", 2)]
    [Arguments("current-contradictory-fixture", 2)]
    [Arguments("current-failed-fixture", 4)]
    [Arguments("current-unadvanced", 4)]
    [Arguments("current-absent-cleanup", 4)]
    [Arguments("current-mixed-log", 4)]
    [Arguments("current-attributed-fault", 4)]
    [Arguments("current-short-log", 2)]
    [Arguments("current-unbound-fault", 4)]
    [Arguments("current-inventory-tick-only", 4)]
    public async Task InspectResult_ReadsOnlyTheSpecifiedExternalAttempt(string trial, int code)
    {
        using var temp = new TemporaryDirectory();
        string candidate = new('c', 64), fixture = new('f', 64), game = new('a', 64);
        string attempt = "11111111111111111111111111111111";
        bool inventory = trial == "current-inventory-tick-only";
        string scenario = inventory ? "storage-bin-fixture" : "smoke";
        string scope = inventory ? "shared-profile-storage-bin" : "shared-profile-smoke";
        var folder = Directory.CreateDirectory(temp.GetPath(candidate, trial == "wrong-folder" ? new string('2', 32) : attempt));
        var path = Path.Combine(folder.FullName, "result.json");
        string contents = trial == "truncated" ? "{" : JsonSerializer.Serialize(new
        {
            schemaVersion = trial == "unknown-version" ? 2 : 1, scenario, attemptId = attempt,
            runId = new string('3', 32), profileScope = scope, launchMode = "unattended", playerMode = "windowed",
            candidateDigest = candidate, fixtureSha256 = fixture,
            candidateRunId = trial == "missing-candidate-run" ? null : "20261130T123456.1234567Z-abcdef0123456789",
            candidateBuildReferenceSha256 = trial is "compatibility" or "wrong-build-reference" ? new string('e', 64) : game,
            runtimeSelection = trial == "missing-selection" ? null : trial == "compatibility" ? "explicit-compatibility" : "candidate-reference",
            launchProvider = trial == "wrong-launch-provider" ? "operator" : "steam",
            observedDisplayMode = trial == "fullscreen" ? "FullScreenWindow" : "Windowed", buildProvenanceSha256 = new string('9', 64),
            terminalAcknowledged = trial != "no-ack", operatorRecoveryRequired = trial == "unresolved-player",
            gameExitCode = trial == "failed-exit" ? 1 : 0, workingCopyVerified = trial != "changed-copy", observersDetached = trial != "failed-cleanup",
            activeDlc = trial == "missing-dlc" ? null : new[] { "EXPANSION1_ID" },
            activeMods = trial == "missing-product" ? new[] { "MaksymShostak.OniPlayerTests" }
                : ["MaksymShostak.DeliveryTemperatureLimit", "MaksymShostak.OniPlayerTests"],
            armedUtc = "2026-11-30T12:00:00Z", processStartedUtc = "2026-11-30T12:00:01Z", elapsedSeconds = 12, watchdogSeconds = 60,
            expectedProductSha256 = new string('d', 64), expectedCompanionSha256 = new string('b', 64),
            expectedGameSha256 = game, observedGameSha256 = game, gameBuild = 764961, processId = 101,
            firstTime = 3, lastTime = trial == "no-progress" ? 3 : 4,
            firstWorld = 1, lastWorld = 1, observedLogMarkers = trial != "missing-log",
            phase = trial == "inconclusive" ? "fixture-load-and-ticks" : "complete",
            status = trial == "inconclusive" ? "inconclusive" : "passed", reason = "Fixture observation."
        });
        if (trial.StartsWith("absent-", StringComparison.Ordinal) || trial == "attributed-fault")
        {
            var json = JsonNode.Parse(contents)!.AsObject();
            if (trial == "attributed-fault")
                json["sessionLog"] = JsonSerializer.SerializeToNode(new { status = "failed", sha256 = new string('a',64), mixedAttempts = false,
                    bytes = 500, lines = 9, initializationLine = 2, loadingLine = 5, ticksLine = 7, diagnosisCount = 1 });
            else json.Remove(trial switch { "absent-exit" => "gameExitCode", "absent-copy" => "workingCopyVerified", _ => "observersDetached" });
            contents = json.ToJsonString();
        }
        bool current = trial.StartsWith("current-", StringComparison.Ordinal);
        string? currentStatus = null;
        if (current)
        {
            var json = JsonNode.Parse(contents)!.AsObject();
            if (trial != "current-missing-version") json["terminalEvidenceVersion"] = 2;
            json["privateHistoryProtocol"] = 1;
            json["privateHistoryThroughQuit"] = true;
            json["fixtureIdentityMatched"] = trial is not ("current-failed-fixture" or "current-contradictory-fixture");
            json["firstFrame"] = 101;
            if (trial != "current-missing-frame") json["lastFrame"] = trial == "current-reversed-frame" ? 100 : 102;
            if (trial == "current-unadvanced") json["lastTime"] = 3;
            if (inventory) json["lastWorld"] = 2;
            if (trial == "current-absent-cleanup") json["observersDetached"] = null;
            bool mixed = trial == "current-mixed-log";
            bool boundFault = trial == "current-attributed-fault";
            bool unboundFault = trial == "current-unbound-fault";
            json["observedLogMarkers"] = !mixed && !unboundFault;
            json["sessionLog"] = JsonSerializer.SerializeToNode(new
            {
                status = boundFault || unboundFault ? "failed" : mixed ? "inconclusive" : "passed",
                sha256 = new string('7', 64), bytes = unboundFault ? 0 : 500,
                lines = trial == "current-short-log" ? 6 : 9, mixedAttempts = mixed,
                initializationLine = 2, loadingLine = 5, ticksLine = 7, diagnosisCount = boundFault || unboundFault ? 1 : 0,
            });
            (string tickStatus, string tickReason) = trial switch
            {
                "current-failed-fixture" => ("failed", "The loaded colony did not match the verified working copy."),
                "current-unadvanced" or "current-inventory-tick-only" => ("inconclusive", "The samples do not establish advancing simulation in the same world."),
                _ => ("passed", "Two native simulation ticks advanced in the selected colony."),
            };
            json["scenarioVerdict"] = JsonSerializer.SerializeToNode(new { status = tickStatus, reason = tickReason });
            (string finalStatus, string finalReason) = trial switch
            {
                "current-absent-cleanup" => ("inconclusive", "The player lacks complete shutdown, working-copy or observer evidence."),
                "current-mixed-log" => ("inconclusive", "The player's log does not contain both smoke markers in order."),
                "current-attributed-fault" => ("failed", "The bound player log contains an attributed runtime failure."),
                "current-unbound-fault" => ("inconclusive", "The reported log failure lacks a matching process interval."),
                _ => (tickStatus, tickReason),
            };
            json["status"] = finalStatus;
            currentStatus = finalStatus;
            json["reason"] = finalReason;
            contents = json.ToJsonString();
        }
        if (trial == "duplicate-outcome")
            contents = contents.Replace("\"status\":\"passed\"", "\"status\":\"failed\",\"status\":\"passed\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, contents);
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            ["test-in-game", "inspect-result", "--result", path, "--candidate-digest", candidate,
             "--fixture-sha256", trial == "wrong-fixture" ? new string('0', 64) : fixture,
             "--launch-mode", trial == "operator-mode" ? "operator-started" : "unattended",
             "--profile-scope", scope, "--scenario", scenario]);
        await Assert.That(result.ExitCode).IsEqualTo(code).Because(result.StandardError);
        if (code != 2)
        {
            var actual = JsonSerializer.Deserialize<JsonElement>(result.StandardOutput);
            string expected = currentStatus ?? (trial.StartsWith("absent-", StringComparison.Ordinal) || trial == "inconclusive"
                ? "inconclusive" : code == 0 ? "passed" : "failed");
            await Assert.That(actual.GetProperty("status").GetString()).IsEqualTo(expected);
            if (code == 4 && trial != "inconclusive" && !current) await Assert.That(actual.GetProperty("recordedStatus").GetString()).IsEqualTo("passed");
        }
        else await Assert.That(result.StandardOutput).IsEqualTo("");
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(contents);
        await Assert.That(Directory.GetFiles(folder.FullName).Length).IsEqualTo(1);
    }

    [Test]
    [Arguments(SupportDialogEvidence.Scenario, false, null, 0)]
    [Arguments(SupportDialogEvidence.Scenario, true, null, 2)]
    [Arguments(SupportDialogEvidence.Scenario, true, 1, 2)]
    [Arguments(SupportDialogEvidence.Scenario, true, 99, 2)]
    [Arguments(SupportDialogEvidence.Scenario, true, 2, 0)]
    [Arguments(SideScreenEvidence.Scenario, false, null, 4)]
    [Arguments(SideScreenEvidence.Scenario, true, null, 2)]
    [Arguments(SideScreenEvidence.Scenario, true, 2, 2)]
    [Arguments(SideScreenEvidence.Scenario, true, 3, 4)]
    [Arguments(SaveReloadEvidence.Scenario, false, null, 4)]
    [Arguments(SaveReloadEvidence.Scenario, true, null, 2)]
    [Arguments(SaveReloadEvidence.Scenario, true, 2, 2)]
    [Arguments(SaveReloadEvidence.Scenario, true, 3, 4)]
    [Arguments(StorageBinFallback.Scenario, false, null, 4)]
    [Arguments(StorageBinFallback.Scenario, true, null, 2)]
    [Arguments(StorageBinFallback.Scenario, true, 0, 2)]
    [Arguments(StorageBinFallback.Scenario, true, 1, 4)]
    [Arguments(StorageTileDelivery.Scenario, true, 2, 2)]
    [Arguments(StorageTileDelivery.Scenario, true, 3, 4)]
    [Arguments(ConstructionDelivery.Scenario, true, 1, 2)]
    [Arguments(ConstructionDelivery.Scenario, true, 2, 4)]
    [Arguments(ConstructionDelivery.Scenario, true, 3, 4)]
    [Arguments(ConstructionDelivery.Scenario, true, 4, 4)]
    public async Task InspectResult_KeepsHistoricalScenarioEvidenceOutOfCurrentClaims(string scenario, bool current, int? version, int exitCode)
    {
        using var temp = new TemporaryDirectory();
        string candidate = new('c', 64), fixture = new('f', 64), game = new('a', 64);
        string attempt = Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(temp.GetPath(candidate, attempt)).FullName;
        var path = Path.Combine(folder, "result.json");
        var record = CompleteRecord(scenario, attempt, candidate, fixture, game);
        int evaluation = version is null or 99 ? 1 : version.Value;
        if (current)
        {
            record["terminalEvidenceVersion"] = RetailTerminalEvidence.CurrentVersion;
            record["fixtureIdentityMatched"] = true;
            record["firstFrame"] = 101;
            record["lastFrame"] = 102;
        }
        var bin = new StorageBinPlan(1, 40, 301, 11, 298, 12, 299, 0, 303, 45, true);
        SmokeVerdict verdict;
        switch (scenario)
        {
            case SupportDialogEvidence.Scenario:
                var (observations, files) = SupportCases(evaluation);
                var support = SupportDialogEvidence.Evaluate(observations, files, 764961, evaluation);
                if (version.HasValue) record["supportEvaluationVersion"] = version.Value;
                record["supportReport"] = Wire(observations);
                record["supportFiles"] = Wire(files);
                record["supportResults"] = Wire(support);
                verdict = support.Combined;
                break;
            case SideScreenEvidence.Scenario:
                var sideScreen = JsonSerializer.SerializeToElement(new { issue = "UI fixture unavailable." });
                var ui = SideScreenEvidence.Evaluate(bin, sideScreen, 1, 4, evaluation);
                if (version.HasValue) record["sideScreenEvaluationVersion"] = version.Value;
                record["binPlan"] = Wire(bin);
                record["sideScreen"] = Wire(sideScreen);
                record["sideScreenResults"] = Wire(ui);
                verdict = ui.Combined;
                break;
            case SaveReloadEvidence.Scenario:
                var plan = new SaveReloadPlan("current", 764961, fixture, game, new string('8', 64), new string('5', 64),
                    new SavedRole(40, 10, 11, true, 0, 303), [new SavedRole(41, 12, 13, true, 283, 323)], null, 45);
                var save = JsonSerializer.SerializeToElement(new { issue = "Fixture unavailable." });
                var persisted = SaveReloadEvidence.Evaluate(plan, save, null, 764961, evaluation);
                if (version.HasValue) record["saveEvaluationVersion"] = version.Value;
                if (current) { record["privateHistoryProtocol"] = 1; record["privateHistoryThroughQuit"] = true; }
                record["savePlan"] = Wire(plan);
                record["saveReload"] = Wire(save);
                record["checkpoint"] = null;
                record["saveResults"] = Wire(persisted);
                verdict = persisted.Combined;
                break;
            case ConstructionDelivery.Scenario:
                var constructionPlan = new ConstructionPlan(Guid.NewGuid().ToString("N"), true, 1, 301, 11, 298, 12, 299, 13, 300, 45);
                var runtime = new { enabled = true, lowK = ConstructionPlan.Minimum, highK = ConstructionPlan.Maximum };
                var startup = JsonSerializer.SerializeToElement(new { runtime, saved = runtime, currentSchema = true });
                var construction = JsonSerializer.SerializeToElement(new { ready = false, reason = "The site is unavailable." });
                if (version.HasValue) record["constructionEvaluationVersion"] = version.Value;
                record["constructionPlan"] = Wire(constructionPlan);
                record["constructionStartup"] = Wire(startup);
                record["construction"] = Wire(construction);
                verdict = ConstructionDelivery.Evaluate(constructionPlan, startup, construction, 1, 4, evaluation);
                record["deliveryStatus"] = verdict.Status;
                record["deliveryReason"] = verdict.Reason;
                break;
            default:
                bool tile = scenario == StorageTileDelivery.Scenario;
                bin = bin with { AddFallback = !tile, IsStorageTile = tile, FallbackEvidenceVersion = tile ? 0 : version ?? 0,
                    TileEvidenceVersion = tile ? version ?? 0 : 0 };
                var bounded = JsonSerializer.SerializeToElement(new { ready = false, reason = "Fixture unavailable." });
                record["binPlan"] = Wire(bin);
                record["bounded"] = Wire(bounded);
                record["relaxed"] = null;
                verdict = StorageBinDelivery.Evaluate(bin, bounded, null, 1, 4);
                record["deliveryStatus"] = verdict.Status;
                record["deliveryReason"] = verdict.Reason;
                break;
        }
        if (current) record["scenarioVerdict"] = Wire(verdict);
        record["status"] = verdict.Status;
        record["reason"] = verdict.Reason;
        var contents = record.ToJsonString();
        await File.WriteAllTextAsync(path, contents);

        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            ["test-in-game", "inspect-result", "--result", path, "--candidate-digest", candidate,
             "--fixture-sha256", fixture, "--launch-mode", "unattended", "--profile-scope", "isolated", "--scenario", scenario]);

        await Assert.That(result.ExitCode).IsEqualTo(exitCode).Because(result.StandardError);
        if (exitCode == 2) await Assert.That(result.StandardError).Contains("evidence version");
        else await Assert.That(JsonSerializer.Deserialize<JsonElement>(result.StandardOutput).GetProperty("status").GetString()).IsEqualTo(verdict.Status);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(contents);
    }

    [Test]
    [Arguments("original-pass", false, 4)]
    [Arguments("original-pass", true, 4)]
    [Arguments("original-failure", false, 4)]
    [Arguments("original-failure", true, 4)]
    [Arguments("only-first-frame", false, 2)]
    [Arguments("only-support-version", false, 2)]
    [Arguments("current", false, 0)]
    [Arguments("current", true, 0)]
    public async Task InspectResult_BindsOriginalV2SupportToItsRetainedMeasurements(string shape, bool reassess, int exitCode)
    {
        using var temp = new TemporaryDirectory();
        const string scenario = SupportDialogEvidence.Scenario;
        string candidate = new('c', 64), fixture = new('f', 64), game = new('a', 64);
        string attempt = Guid.NewGuid().ToString("N");
        var path = Path.Combine(Directory.CreateDirectory(temp.GetPath(candidate, attempt)).FullName, "result.json");
        var record = CompleteRecord(scenario, attempt, candidate, fixture, game);
        bool current = shape == "current", failed = shape == "original-failure";
        int evaluation = current ? SupportDialogEvidence.CurrentEvaluationVersion : 1;
        var (observations, files) = SupportCases(evaluation);
        var support = SupportDialogEvidence.Evaluate(observations, files, 764961, evaluation);
        record["terminalEvidenceVersion"] = 2;
        record["scenarioVerdict"] = JsonSerializer.SerializeToNode(support.Combined);
        record["supportReport"] = Wire(observations);
        record["supportResults"] = Wire(support);
        // The anonymous result writer used the default serializer for file facts and Wire for supportResults.
        record["supportFiles"] = current ? JsonSerializer.SerializeToNode(files) : JsonSerializer.SerializeToNode(files.Select(f => new
        {
            f.Stage, f.Id, f.Kind, f.Bytes, f.Sha256, f.LogState, f.Truncated, f.Marker, f.Redacted,
            f.OriginalLogBytes, f.IncludedLogBytes, f.SummaryMatches, f.UrlMatches, f.UrlCharacters,
        }));
        if (current || shape == "only-first-frame") record["firstFrame"] = 101;
        if (current || shape == "only-support-version") record["supportEvaluationVersion"] = evaluation;
        if (current) { record["lastFrame"] = 102; record["fixtureIdentityMatched"] = true; }
        if (failed) record["gameExitCode"] = 1;
        string recordedStatus = failed ? "failed" : support.Combined.Status;
        string recordedReason = failed ? "The identified player exited with an error." : support.Combined.Reason;
        record["status"] = recordedStatus;
        record["reason"] = recordedReason;
        var bytes = record.ToJsonString();
        await File.WriteAllTextAsync(path, bytes);

        string[] args = ["test-in-game", "inspect-result", "--result", path, "--candidate-digest", candidate,
            "--fixture-sha256", fixture, "--launch-mode", "unattended", "--profile-scope", "isolated", "--scenario", scenario];
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(), reassess ? [.. args, "--reassess"] : args);

        await Assert.That(result.ExitCode).IsEqualTo(exitCode).Because(result.StandardError);
        if (exitCode == 2) await Assert.That(result.StandardError).Contains("retained tick evidence");
        else
        {
            var view = JsonSerializer.Deserialize<JsonElement>(result.StandardOutput);
            await Assert.That(SmokeEvidence.Text(view, "status")).IsEqualTo(current ? "passed" : failed ? "failed" : "inconclusive");
            if (!current)
            {
                await Assert.That(SmokeEvidence.Text(view, "recordedStatus")).IsEqualTo(recordedStatus);
                await Assert.That(SmokeEvidence.Text(view, "recordedReason")).IsEqualTo(recordedReason);
                await Assert.That(SmokeEvidence.Text(view, "reason")).IsEqualTo(failed ? recordedReason : RetailTerminalEvidence.MissingHistoricalTicks);
                if (!reassess) await Assert.That(SmokeEvidence.Text(view, "assessmentLimitation")).IsEqualTo(RetailTerminalEvidence.MissingHistoricalTicks);
            }
        }
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(bytes);
    }

    [Test]
    [Arguments("tick-pass")]
    [Arguments("tick-failure")]
    [Arguments("inventory-unavailable")]
    [Arguments("batch-baseline")]
    public async Task InspectResult_DoesNotQualifyOriginalV2TicksOrReuseThemAsAControl(string trial)
    {
        using var temp = new TemporaryDirectory();
        bool inventory = trial == "inventory-unavailable", batch = trial == "batch-baseline";
        string scenario = inventory ? StorageBinFixtureEvidence.Scenario : "smoke";
        string candidate = new('c', 64), fixture = new('f', 64), game = new('a', 64);
        string attempt = Guid.NewGuid().ToString("N");
        var path = Path.Combine(Directory.CreateDirectory(temp.GetPath(candidate, attempt)).FullName, "result.json");
        var record = CompleteRecord(scenario, attempt, candidate, fixture, game);
        record["terminalEvidenceVersion"] = 2;
        var verdict = trial == "tick-failure" ? new SmokeVerdict("failed", "The loaded colony did not match the verified working copy.")
            : new SmokeVerdict("passed", "Two native simulation ticks advanced in the selected colony.");
        if (inventory)
        {
            var facts = JsonSerializer.SerializeToElement(new { world = 1, time = 5, liveDuplicants = 1, bins = 0, eligibleBins = 0,
                looseCeramicStacks = 0, looseCeramicKg = 0 });
            record["storageBinFixture"] = Wire(facts);
            verdict = StorageBinFixtureEvidence.Evaluate(facts, 1, 4);
            await Assert.That(verdict.Status).IsEqualTo("unavailable");
        }
        record["scenarioVerdict"] = JsonSerializer.SerializeToNode(verdict);
        record["status"] = verdict.Status;
        record["reason"] = verdict.Reason;
        record["sessionLog"] = Wire(new { status = "passed", sha256 = new string('7', 64), bytes = 500, lines = 9,
            mixedAttempts = false, initializationLine = 1, prefabsLine = 2, loadingLine = 3, activityLine = 4,
            ticksLine = 5, completionLine = 5, quitLine = 6, diagnostics = Array.Empty<string>(), diagnosisCount = 0 });
        var bytes = record.ToJsonString();
        await File.WriteAllTextAsync(path, bytes);
        string selected = path;
        if (batch)
        {
            string secondAttempt = Guid.NewGuid().ToString("N");
            selected = Path.Combine(Directory.CreateDirectory(temp.GetPath(candidate, secondAttempt)).FullName, "result.json");
            record["attemptId"] = secondAttempt;
            record["playerMode"] = "batch";
            await File.WriteAllTextAsync(selected, record.ToJsonString());
        }
        string[] args = ["test-in-game", "inspect-result", "--result", selected, "--candidate-digest", candidate,
            "--fixture-sha256", fixture, "--launch-mode", "unattended", "--profile-scope", "isolated", "--scenario", scenario];
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            batch ? [.. args, "--player-mode", "batch", "--windowed-baseline", path] : args);

        await Assert.That(result.ExitCode).IsEqualTo(batch ? 2 : 4).Because(result.StandardError);
        if (batch) await Assert.That(result.StandardError).Contains("selected windowed run lacks verified gameplay");
        else
        {
            var view = JsonSerializer.Deserialize<JsonElement>(result.StandardOutput);
            await Assert.That(SmokeEvidence.Text(view, "status")).IsEqualTo(trial == "tick-failure" ? "failed" : "inconclusive");
            await Assert.That(SmokeEvidence.Text(view, "recordedStatus")).IsEqualTo(verdict.Status);
            await Assert.That(SmokeEvidence.Text(view, "recordedReason")).IsEqualTo(verdict.Reason);
        }
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(bytes);
    }

    private static JsonNode Wire(object value) => JsonSerializer.SerializeToNode(value, RetailPlayerJson.Options)!;

    private static JsonObject CompleteRecord(string scenario, string attempt, string candidate, string fixture, string game) =>
        Wire(new
        {
            schemaVersion = 1, scenario, attemptId = attempt, runId = Guid.NewGuid().ToString("N"),
            profileScope = "isolated", launchMode = "unattended", launchProvider = "steam", playerMode = "windowed",
            candidateDigest = candidate, fixtureSha256 = fixture, candidateRunId = "20261130T123456.1234567Z-abcdef0123456789",
            candidateBuildReferenceSha256 = game, runtimeSelection = "candidate-reference", buildProvenanceSha256 = new string('9', 64),
            observedDisplayMode = "Windowed", terminalAcknowledged = true, operatorRecoveryRequired = false,
            gameExitCode = 0, workingCopyVerified = true, observersDetached = true, steamCloudEnabled = false,
            activeDlc = new[] { "EXPANSION1_ID" }, activeMods = new[] { SmokeWorkspace.ProductId, SmokeWorkspace.CompanionId },
            armedUtc = "2026-11-30T12:00:00Z", processStartedUtc = "2026-11-30T12:00:01Z", elapsedSeconds = 12, watchdogSeconds = 60,
            expectedProductSha256 = new string('d', 64), expectedCompanionSha256 = new string('b', 64),
            expectedGameSha256 = game, observedGameSha256 = game, gameBuild = 764961, processId = 101,
            firstTime = 3, lastTime = 4, firstWorld = 1, lastWorld = 1, observedLogMarkers = true, phase = "complete",
            inventoryAttemptId = Guid.NewGuid().ToString("N"),
            sessionLog = new { status = "passed", sha256 = new string('7', 64), bytes = 500, lines = 9, mixedAttempts = false, loadingLine = 5, ticksLine = 7 },
        }).AsObject();

    private static (JsonElement Observations, List<SupportDialogEvidence.FileFacts> Files) SupportCases(int version)
    {
        string[] stages = version == 1 ? ["standard", "available", "missing", "shortened", "failed"] :
            ["standard", "available", "missing", "shortened", "capped", "failed"];
        var rows = new List<object>();
        var files = new List<SupportDialogEvidence.FileFacts>();
        foreach (string stage in stages)
        {
            bool include = stage != "standard", link = stage is "available" or "capped" or "failed";
            bool published = stage != "failed", log = stage is "available" or "shortened" or "capped";
            int callbacks = published && link ? 1 : 0;
            string hash = new('a', 64);
            var row = Wire(new { stage, include, requestedLink = link, startFrame = 1, endFrame = 2,
                logOpens = include ? 1 : 0, writerCalls = 1, handoffRequests = callbacks, browserCallbacks = callbacks,
                captureVerified = true, statusActive = true, statusMatches = true, detailsActive = true, detailsMatch = true,
                priorReportRetained = !published }).AsObject();
            if (published)
            {
                row["fileSha256"] = hash;
                files.Add(new(stage, Guid.NewGuid().ToString("N"), include ? "extended-player-log" : "standard", 300, hash,
                    log ? "available" : include ? "unavailable" : "not-included", stage == "shortened", log, log,
                    stage == "shortened" ? 9 : log ? 5 : 0, log ? 5 : 0, true, true, callbacks == 1 ? 1100 : 0,
                    version == 1 ? null : 764961, version == 1 ? null : 764961, version == 1 ? null : stage == "capped"));
            }
            rows.Add(row);
        }
        return (JsonSerializer.SerializeToElement(new { cases = rows, complete = true, handoffVerified = true, defaultInclude = false }), files);
    }
}
