using System.Text.Json;
using System.Text.Json.Nodes;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.ModInstallation;
using MaksymShostak.OniModPipeline.ReleaseCandidates;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;
using MaksymShostak.OniModPipeline.Tests.ReleaseCandidates;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class StorageBinFixtureEvidenceTests
{
    [Test]
    [Arguments("ready", "passed")]
    [Arguments("no-worker", "unavailable")]
    [Arguments("two-bins", "unavailable")]
    [Arguments("one-stack", "unavailable")]
    [Arguments("same-range", "unavailable")]
    [Arguments("wrong-world", "failed")]
    [Arguments("disallowed-ceramic", "failed")]
    [Arguments("wrong-definition", "failed")]
    [Arguments("invalid-source", "failed")]
    [Arguments("pre-play", "failed")]
    public async Task Evaluate_RequiresIndependentNativeFixtureRoles(string trial, string status)
    {
        var facts = JsonSerializer.SerializeToElement(new { world = 0, time = trial == "pre-play" ? 1 : 11, liveDuplicants = trial == "no-worker" ? 0 : 2,
            bins = trial == "two-bins" ? 2 : 1, looseCeramicKg = 60,
            eligibleBins = trial == "two-bins" ? 2 : 1,
            eligibleBin = new { world = 0, id = 22, cell = 30, definition = trial == "wrong-definition" ? "StorageLockerSmart" : "StorageLocker",
                acceptsCeramic = trial != "disallowed-ceramic", hasLimit = true, freeKg = 500 },
            looseCeramicStacks = trial == "one-stack" ? 1 : 2,
            coldest = new { id = trial == "invalid-source" ? -1 : 291, cell = 28, kg = 58, kelvin = 295.2 },
            hottest = new { id = 312, cell = 29, kg = 2, kelvin = trial == "same-range" ? 295.8 : 335.4 } });
        await Assert.That(StorageBinFixtureEvidence.Evaluate(facts, trial == "wrong-world" ? 1 : 0, 10).Status).IsEqualTo(status);
    }

    [Test]
    [Arguments("historical-reconciled", true)]
    [Arguments("current-reconciled", true)]
    [Arguments("historical-missing-cleanup", false)]
    [Arguments("historical-missing-markers", false)]
    public async Task ReadVerified_RequiresCompleteCustodyEvenWhenTheMeasuredInventoryIsUnavailable(string trial, bool reusable)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("The inventory reuse check binds Windows profile paths.");
            return;
        }
        using var temp = new TemporaryDirectory();
        await using var example = await CandidateFixture.CreateAwaitingAsync();
        string game = new('a', 64), candidate = new('b', 64), product = new('c', 64), fixture = new('d', 64);
        var provenance = (await example.ReadJsonAsync<BuildProvenance>(example.Layout.BuildProvenancePath)) with
        {
            ManagedDirectoryName = "DeliveryTemperatureLimit",
            GameReferences = [new("references/Assembly-CSharp.dll", 3, game)]
        };
        var layout = CandidateLayout.Create(temp.GetPath("artifacts"), SmokeWorkspace.ProductId, "1.0", example.Layout.RunId);
        var source = new ModInstaller.CandidateInstallSource(layout, provenance, candidate,
            [new("DeliveryTemperatureLimit.dll", 3, product, null)]);
        var inputs = new RetailPlayerInputs(source, new FileDigest(temp.GetPath("colony.sav"), 3, fixture));
        var workspace = new SmokeWorkspace(inputs, temp.GetPath("game"), null, temp.GetPath("bundle"), temp.GetPath("results"),
            Guid.NewGuid().ToString("N"), true, null, StorageBinDelivery.Scenario);
        var facts = JsonSerializer.SerializeToElement(new
        {
            world = 1, time = 4, liveDuplicants = 2, bins = 0, eligibleBins = 0, looseCeramicStacks = 0, looseCeramicKg = 0,
        });
        var verdict = StorageBinFixtureEvidence.Evaluate(facts, 1, 4);
        string attempt = Guid.NewGuid().ToString("N");
        string folder = Directory.CreateDirectory(temp.GetPath(candidate, attempt)).FullName;
        string result = Path.Combine(folder, "result.json");
        var record = JsonSerializer.SerializeToNode(new
        {
            schemaVersion = 1, scenario = StorageBinFixtureEvidence.Scenario, attemptId = attempt, runId = Guid.NewGuid().ToString("N"),
            candidateDigest = candidate, fixtureSha256 = fixture, candidateRunId = layout.RunId,
            profileScope = "shared-profile-storage-bin", launchMode = "unattended", launchProvider = "steam", playerMode = "windowed",
            candidateBuildReferenceSha256 = game, runtimeSelection = "candidate-reference", buildProvenanceSha256 = new string('e', 64),
            status = verdict.Status, reason = verdict.Reason, phase = "complete", storageBinFixture = facts,
            activeDlc = Array.Empty<string>(), activeMods = new[] { SmokeWorkspace.ProductId, SmokeWorkspace.CompanionId },
            observedDisplayMode = "Windowed", firstWorld = 1, lastWorld = 1, firstTime = 3, lastTime = 4,
            observedLogMarkers = trial != "historical-missing-markers", terminalAcknowledged = true, operatorRecoveryRequired = false,
            gameExitCode = 0, workingCopyVerified = true, observersDetached = trial == "historical-missing-cleanup" ? (bool?)null : true,
            expectedGameSha256 = game, observedGameSha256 = game, expectedProductSha256 = product, expectedCompanionSha256 = new string('f', 64),
            processId = 100, gameBuild = 764961, armedUtc = DateTimeOffset.UnixEpoch, processStartedUtc = DateTimeOffset.UnixEpoch.AddSeconds(1),
            watchdogSeconds = 60, elapsedSeconds = 10,
        })!.AsObject();
        if (trial == "current-reconciled")
        {
            string companion = new('f', 64);
            var selected = inputs with { Candidate = source with { PreparedProvenanceSha256 = new string('e', 64) } };
            var observation = JsonSerializer.SerializeToElement(record);
            await Assert.That(StorageBinFixtureEvidence.MatchesSelection(observation, selected, companion)).IsTrue();
            await Assert.That(StorageBinFixtureEvidence.MatchesSelection(observation, selected, game)).IsFalse();
            await Assert.That(StorageBinFixtureEvidence.MatchesSelection(observation, inputs, companion)).IsFalse();
            var changed = selected with { Candidate = selected.Candidate with { PreparedProvenanceSha256 = game } };
            await Assert.That(StorageBinFixtureEvidence.MatchesSelection(observation, changed, companion)).IsFalse();
            var another = CandidateLayout.Create(temp.GetPath("artifacts"), SmokeWorkspace.ProductId, "1.0", "20261212T100000.0000000Z-0123456789abcdef");
            changed = selected with { Candidate = selected.Candidate with { Layout = another } };
            await Assert.That(StorageBinFixtureEvidence.MatchesSelection(observation, changed, companion)).IsFalse();
            record["terminalEvidenceVersion"] = RetailTerminalEvidence.CurrentVersion;
            record["scenarioVerdict"] = JsonSerializer.SerializeToNode(verdict, RetailPlayerJson.Options);
            record["fixtureIdentityMatched"] = true;
            record["firstFrame"] = 101;
            record["lastFrame"] = 102;
            record["privateHistoryProtocol"] = 1;
            record["privateHistoryThroughQuit"] = true;
            record["sessionLog"] = JsonSerializer.SerializeToNode(new
            {
                status = "passed", sha256 = new string('a', 64), bytes = 500, lines = 9, mixedAttempts = false, loadingLine = 5, ticksLine = 7,
            });
        }
        await File.WriteAllTextAsync(result, record.ToJsonString());

        if (reusable)
        {
            var verified = await StorageBinFixtureEvidence.ReadVerifiedAsync(result, inputs, workspace, game, CancellationToken.None);
            await Assert.That(verified.GetProperty("status").GetString()).IsEqualTo("unavailable");
        }
        else
            await Assert.That(() => StorageBinFixtureEvidence.ReadVerifiedAsync(result, inputs, workspace, game, CancellationToken.None)).Throws<InvalidDataException>();
    }
}
