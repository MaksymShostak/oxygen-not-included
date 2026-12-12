using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class UnityShutdownFaultTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 12, 17, 7, 14, TimeSpan.Zero);

    [Test]
    [Arguments("matching", true)]
    [Arguments("wrong-pid", false)]
    [Arguments("reused-pid", false)]
    [Arguments("late-event", false)]
    [Arguments("different-module", false)]
    [Arguments("different-version", false)]
    [Arguments("different-offset", false)]
    [Arguments("different-exception", false)]
    [Arguments("different-candidate", false)]
    [Arguments("different-companion", false)]
    [Arguments("different-build", false)]
    [Arguments("incomplete", false)]
    [Arguments("missing-quit", false)]
    [Arguments("copy-changed", false)]
    [Arguments("cleanup-failed", false)]
    [Arguments("recovery", false)]
    [Arguments("other-exit", false)]
    [Arguments("inconclusive-gameplay", false)]
    [Arguments("failed-gameplay", false)]
    [Arguments("no-event", false)]
    [Arguments("dirty-log", false)]
    [Arguments("wrong-log", false)]
    [Arguments("missing-history", false)]
    [Arguments("isolated-inventory", true)]
    [Arguments("isolated-save-no-history", false)]
    [Arguments("shared-inventory-no-history", false)]
    [Arguments("wrong-engine", false)]
    [Arguments("batch", false)]
    public async Task OnlyTheObservedPostQuitFaultCanQualify(string example, bool eligible)
    {
        const string attempt = "b9ac8ccd404849ddbb4949418e6e3cce";
        bool inventory = example is "isolated-inventory" or "shared-inventory-no-history";
        bool isolated = example is "isolated-inventory" or "isolated-save-no-history";
        string scenario = inventory ? StorageBinFixtureEvidence.Scenario : SaveReloadEvidence.Scenario;
        const string game = "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5";
        using var root = new TemporaryDirectory();
        string path = root.GetPath("Player.log");
        var lines = new List<string>
        {
            "Initialize engine version: 6000.3.17f1 (cf0352b38e81)",
            "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
            "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]",
            "[ONI Player Tests] loading " + attempt,
            "[ONI Player Tests] observed ticks " + attempt,
            "[ONI Player Tests] wrote native checkpoint " + attempt,
            "[ONI Player Tests] observed save round trip " + attempt,
            "[ONI Player Tests] quitting verified fixture " + attempt
        };
        if (inventory)
        {
            lines.RemoveAt(5);
            lines[5] = "[ONI Player Tests] observed storage inventory " + attempt;
        }
        if (example == "wrong-engine") lines[0] = "Initialize engine version: 6000.3.21f1";
        if (example == "dirty-log") lines.Add("[ERROR] DeliveryTemperatureLimit.Exception: fault");
        await File.WriteAllLinesAsync(path, lines);
        var capture = await SessionLogReview.ReadAsync(path, attempt, scenario, CancellationToken.None);
        if (example == "wrong-log") await File.AppendAllTextAsync(path, "Later log activity\n");
        var log = await SessionLogReview.ReadAsync(path, attempt, scenario, CancellationToken.None);
        var observation = example switch
        {
            "inconclusive-gameplay" => "inconclusive",
            "failed-gameplay" => "failed",
            _ => "passed"
        };
        var record = JsonSerializer.SerializeToElement(new
        {
            attemptId = attempt,
            scenario,
            phase = example == "incomplete" ? "shutdown" : "complete",
            candidateRunId = "20261212T152221.4252400Z-3dca4efdb554971d",
            candidateDigest = example == "different-candidate" ? new string('a', 64) : "00feab1a4dc335b39f74469e8ae075ee47b86f1429d3f04c00f96e83a179d448",
            buildProvenanceSha256 = "5746b3b6507aeea5cf616fe41c990a42e949e102a0cbd93c2a86e97e5c4b3d22",
            expectedProductSha256 = "db63ef40e5e19ca52610bde9124304ad7dc148afc840755d06cf2590fc338983",
            expectedCompanionSha256 = example == "different-companion" ? game : "93417a007501b0138c2952dcb60009746cb7e88d920c2993330c0537a043d9ab",
            observedGameSha256 = game,
            expectedGameSha256 = game,
            candidateBuildReferenceSha256 = game,
            gameBuild = example == "different-build" ? 764961 : 766861,
            terminalEvidenceVersion = 2,
            processId = 123,
            processStartedUtc = Started,
            armedUtc = Started.AddSeconds(-4),
            elapsedSeconds = 120,
            launchMode = "unattended",
            profileScope = isolated ? "isolated" : inventory ? "shared-profile-storage-bin" : "shared-profile-save-reload",
            playerMode = example == "batch" ? "batch" : "windowed",
            terminalAcknowledged = example != "missing-quit",
            observersDetached = example != "cleanup-failed",
            workingCopyVerified = example != "copy-changed",
            operatorRecoveryRequired = example == "recovery",
            fixtureIdentityMatched = true,
            firstFrame = 2,
            lastFrame = 6,
            observedLogMarkers = true,
            privateHistoryProtocol = isolated || inventory ? (int?)null : 1,
            privateHistoryThroughQuit = isolated || inventory ? (bool?)null : example != "missing-history",
            gameExitCode = example == "other-exit" ? 1 : -1073741819,
            scenarioVerdict = new SmokeVerdict(observation, "Scenario result"),
            status = "failed",
            reason = "The identified player exited with an error.",
            sessionLog = capture
        }, RetailPlayerJson.Options);
        var fault = new UnityShutdownFault(100, Guid.NewGuid(), 123, Started, Started.AddSeconds(115),
            "UnityPlayer.dll", "6000.3.17.850", "6a16aa52", "c0000005", "0000000000b1b0a1");
        UnityShutdownFault? observed = example switch
        {
            "no-event" => null,
            "wrong-pid" => fault with { ProcessId = 124 },
            "reused-pid" => fault with { ProcessStartedUtc = Started.AddTicks(1) },
            "late-event" => fault with { OccurredUtc = Started.AddMinutes(6) },
            "different-module" => fault with { ModuleName = "another.dll" },
            "different-version" => fault with { ModuleVersion = "6000.3.21.123" },
            "different-offset" => fault with { FaultingOffset = "0000000000803f08" },
            "different-exception" => fault with { ExceptionCode = "c000041d" },
            _ => fault
        };

        var bound = SessionLogReview.VerifyBinding(record, log, observed);
        await Assert.That(bound.Status == "passed").IsEqualTo(eligible);
        await Assert.That(SessionLogReview.VerifyBinding(record, log).Status).IsNotEqualTo("passed");
        await Assert.That(record.GetProperty("gameExitCode").GetInt32()).IsNotEqualTo(0);
        await Assert.That(RetailTerminalEvidence.Read(record).HasCompleteCustody).IsFalse();
    }
}
