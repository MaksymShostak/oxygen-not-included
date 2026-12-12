using System.Text.Json;
using MaksymShostak.OniModPipeline.RetailPlayer;
using MaksymShostak.OniModPipeline.Tests.Fixtures;

namespace MaksymShostak.OniModPipeline.Tests.RetailPlayer;

public sealed class GameplayLogSetTests
{
    [Test]
    [Arguments("complete", "passed")]
    [Arguments("different-processes-old-logs", "inconclusive")]
    [Arguments("missing-UI", "unavailable")]
    [Arguments("bound-error", "failed")]
    [Arguments("same-process", "rejected")]
    [Arguments("copied-log", "rejected")]
    [Arguments("different-build", "rejected")]
    [Arguments("different-comparison", "rejected")]
    [Arguments("extra-unpaired-arm", "rejected")]
    public async Task Set_DistinguishesProcessAndRoleCoverage(string trial, string expected)
    {
        string[] roles = ["bin", "tile", "construction-enabled", "construction-disabled", "side-screen", "save-reload"];
        var rows = roles.Select((r,i) => new GameplayLogSet.Row(r,r,Guid.NewGuid().ToString("N"), i + 10, DateTimeOffset.UnixEpoch, "fixture", "product",
            "companion","runtime",764961,"unattended","isolated","passed","captured-at-exit","passed","log" + i,1000,20,0,[],"passed","checked", new string('a',32))).ToList();
        if (trial == "different-processes-old-logs") rows[0] = rows[0] with { Binding = "inspected-after-run", Status = "inconclusive" };
        if (trial == "missing-UI") rows.RemoveAt(4);
        if (trial == "bound-error") rows[1] = rows[1] with { Status = "failed" };
        if (trial == "same-process") rows[1] = rows[1] with { Pid = rows[0].Pid };
        if (trial == "copied-log") rows[1] = rows[1] with { LogSha256 = rows[0].LogSha256 };
        if (trial == "different-build") rows[1] = rows[1] with { Build = 1 };
        if (trial == "different-comparison") rows[2] = rows[2] with { ConstructionComparison = new string('b', 32) };
        if (trial == "extra-unpaired-arm")
            rows.Add(rows[2] with { ConstructionComparison = new string('b',32), Pid = 32, AttemptId = Guid.NewGuid().ToString("N"), LogSha256 = "additional" });
        if (expected == "rejected")
            await Assert.That(() => GameplayLogSet.Assemble("candidate", rows)).Throws<InvalidDataException>();
        else
            await Assert.That(GameplayLogSet.Assemble("candidate", rows).Status).IsEqualTo(expected);
    }

    [Test]
    public async Task Read_PublishesOnlyBoundedLocationsAndKeepsEachLogBindingVerdict()
    {
        using var temp = new TemporaryDirectory();
        string candidate = new('a', 64);
        const string privateText = "private-exception-message";
        const string privatePath = @"C:\Private\Player.log";
        const string scenario = SideScreenEvidence.Scenario;
        var results = new List<string>();
        var logs = new List<string>();
        foreach (string trial in new[] { "historical", "fatal", "clean" })
        {
            string attempt = Guid.NewGuid().ToString("N");
            string directory = Directory.CreateDirectory(temp.GetPath(candidate, attempt)).FullName;
            string logPath = Path.Combine(directory, "Player.log");
            var logLines = new List<string>
            {
                "Initialize engine version: 6000",
                "Delivery Temperature Limit [DTL-SUPPORT-REPORTER-INITIALIZED]",
                "Delivery Temperature Limit [DTL-PREFAB-CONFIGURATION-COMPLETE]",
                "[ONI Player Tests] loading " + attempt,
                "[ONI Player Tests] observed ticks " + attempt,
            };
            if (trial == "historical")
                logLines.AddRange(Enumerable.Repeat($"InvalidOperationException: {privateText} {privatePath}", 30));
            if (trial == "fatal")
                logLines.Add($"[FATAL] {privateText} {privatePath}");
            logLines.Add("[ONI Player Tests] observed side screen " + attempt);
            logLines.Add("[ONI Player Tests] quitting verified fixture " + attempt);
            await File.WriteAllLinesAsync(logPath, logLines);
            var capture = trial == "historical" ? null : await SessionLogReview.ReadAsync(logPath, attempt, scenario, default);
            string resultPath = Path.Combine(directory, "result.json");
            await File.WriteAllTextAsync(resultPath, JsonSerializer.Serialize(new
            {
                schemaVersion = 1, scenario, attemptId = attempt, runId = Guid.NewGuid().ToString("N"),
                candidateDigest = candidate, fixtureSha256 = new string('b', 64),
                launchMode = "unattended", profileScope = "isolated", playerMode = "windowed",
                status = trial == "fatal" ? "failed" : "inconclusive", reason = "Gameplay fixture record.",
                phase = "complete", terminalAcknowledged = true, gameExitCode = 0, workingCopyVerified = true, observersDetached = true,
                processId = results.Count + 10, processStartedUtc = DateTimeOffset.UnixEpoch, gameBuild = 764961,
                expectedProductSha256 = new string('c', 64), expectedCompanionSha256 = new string('d', 64),
                expectedGameSha256 = new string('e', 64), sessionLog = capture,
            }, RetailPlayerJson.Options));
            results.Add(resultPath);
            logs.Add(logPath);
        }

        var report = await GameplayLogSet.ReadAsync(candidate, results.ToArray(), logs.ToArray(), default);
        await Assert.That(report.SchemaVersion).IsEqualTo(2);
        await Assert.That(report.Status).IsEqualTo("failed");
        var historical = report.Processes[0];
        await Assert.That(historical.Binding).IsEqualTo("inspected-after-run");
        await Assert.That(historical.Status).IsEqualTo("inconclusive");
        await Assert.That(historical.Diagnostics).IsEqualTo(30);
        await Assert.That(historical.DiagnosticLocations.SequenceEqual(
            Enumerable.Range(6, 24).Select(line => new SessionLogReview.Diagnostic(line, "requires-disposition")))).IsTrue();
        await Assert.That(historical.MarkerLines).IsEqualTo(new GameplayLogSet.Markers(2, 3, 4, 5, 5, 36, 37));
        var fatal = report.Processes[1];
        await Assert.That(fatal.Binding).IsEqualTo("captured-at-exit");
        await Assert.That(fatal.Status).IsEqualTo("failed");
        await Assert.That(fatal.Diagnostics).IsEqualTo(1);
        await Assert.That(fatal.DiagnosticLocations.Single()).IsEqualTo(new SessionLogReview.Diagnostic(6, "fatal-player-diagnostic"));
        var clean = report.Processes[2];
        await Assert.That(clean.Binding).IsEqualTo("captured-at-exit");
        await Assert.That(clean.Status).IsEqualTo("passed");
        await Assert.That(clean.Diagnostics).IsEqualTo(0);

        var json = JsonSerializer.SerializeToElement(report, RetailPlayerJson.Options);
        var processes = json.GetProperty("processes");
        var location = processes[1].GetProperty("diagnosticLocations")[0];
        await Assert.That(location.EnumerateObject().Select(field => field.Name).Order().SequenceEqual(new[] { "kind", "line" })).IsTrue();
        await Assert.That(processes[2].GetProperty("diagnosticLocations").GetArrayLength()).IsEqualTo(0);
        await Assert.That(json.GetRawText()).DoesNotContain(privateText);
        await Assert.That(json.GetRawText()).DoesNotContain(JsonSerializer.Serialize(privatePath).Trim('"'));
    }
}
