using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.Cli;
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
}
