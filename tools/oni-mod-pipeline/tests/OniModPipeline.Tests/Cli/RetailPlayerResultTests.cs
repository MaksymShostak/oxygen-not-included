using System.Text.Json;
using MaksymShostak.OniModPipeline.Cli;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.Cli;

public sealed class RetailPlayerResultTests
{
    [Test]
    [Arguments("complete", 0)]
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
    public async Task InspectResult_ReadsOnlyTheSpecifiedExternalAttempt(string trial, int code)
    {
        using var temp = new TemporaryDirectory();
        string candidate = new('c', 64), fixture = new('f', 64), game = new('a', 64);
        string attempt = "11111111111111111111111111111111";
        var folder = Directory.CreateDirectory(temp.GetPath(candidate, trial == "wrong-folder" ? new string('2', 32) : attempt));
        var path = Path.Combine(folder.FullName, "result.json");
        string contents = trial == "truncated" ? "{" : JsonSerializer.Serialize(new
        {
            schemaVersion = trial == "unknown-version" ? 2 : 1, scenario = "smoke", attemptId = attempt,
            runId = new string('3', 32), profileScope = "shared-profile-smoke", launchMode = "unattended", playerMode = "windowed",
            candidateDigest = candidate, fixtureSha256 = fixture,
            candidateRunId = trial == "missing-candidate-run" ? null : "20261130T123456.1234567Z-abcdef0123456789",
            candidateBuildReferenceSha256 = trial is "compatibility" or "wrong-build-reference" ? new string('e', 64) : game,
            runtimeSelection = trial == "missing-selection" ? null : trial == "compatibility" ? "explicit-compatibility" : "candidate-reference",
            launchProvider = trial == "wrong-launch-provider" ? "operator" : "steam",
            observedDisplayMode = trial == "fullscreen" ? "FullScreenWindow" : "Windowed", buildProvenanceSha256 = new string('9', 64),
            terminalAcknowledged = trial != "no-ack", operatorRecoveryRequired = trial == "unresolved-player",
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
        if (trial == "duplicate-outcome")
            contents = contents.Replace("\"status\":\"passed\"", "\"status\":\"failed\",\"status\":\"passed\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, contents);
        var result = await DiagnoseCommandTests.InvokeAsync(CliApplication.CreateRootCommand(),
            ["test-in-game", "inspect-result", "--result", path, "--candidate-digest", candidate,
             "--fixture-sha256", trial == "wrong-fixture" ? new string('0', 64) : fixture,
             "--launch-mode", trial == "operator-mode" ? "operator-started" : "unattended",
             "--profile-scope", "shared-profile-smoke"]);
        await Assert.That(result.ExitCode).IsEqualTo(code).Because(result.StandardError);
        if (code != 2) await Assert.That(result.StandardOutput).Contains(trial == "inconclusive" ? "inconclusive" : "passed");
        else await Assert.That(result.StandardOutput).IsEqualTo("");
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(contents);
        await Assert.That(Directory.GetFiles(folder.FullName).Length).IsEqualTo(1);
    }
}
