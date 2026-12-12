using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.EnvironmentDiscovery;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Runs the windowed smoke on one explicitly selected profile and publishes one external verdict.</summary>
[SupportedOSPlatform("windows")]
internal static class RetailSmokeRunner
{
    internal static async Task<int> RunAsync(RetailPlayerInputs inputs, string game, string? runtimeSha, string companion,
        string companionSha, string results, bool shared, string? provision, string launch, int seconds, string? confirmedAttempt, TextWriter output,
        TextWriter error, CancellationToken cancellation, string scenario = "smoke", StorageBinSelection? selection = null, ConstructionSelection? construction = null,
        SaveReloadSelection? persistence = null, string? windowedBaseline = null, bool noGraphics = false)
    {
        if (launch is not ("unattended" or "operator-started") || seconds <= 0 || seconds > uint.MaxValue / 1000)
            throw new ArgumentException("Specify a supported launch mode and a positive watchdog within the platform timer range.");
        string run = Guid.NewGuid().ToString("N"), attempt = Guid.NewGuid().ToString("N");
        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        string playerMode = BatchQualification.SelectMode(windowedBaseline, noGraphics, shared, launch, scenario);
        var control = windowedBaseline == null ? null : BatchQualification.Read(windowedBaseline, inputs.Candidate.ContentDigest, inputs.Fixture.Sha256, scenario);
        bool ui = scenario == SideScreenEvidence.Scenario;
        if (scenario is not ("smoke" or StorageBinFixtureEvidence.Scenario or StorageBinDelivery.Scenario or StorageTileDelivery.Scenario or StorageBinFallback.Scenario or ConstructionDelivery.Scenario or SideScreenEvidence.Scenario or SaveReloadEvidence.Scenario or SupportDialogEvidence.Scenario) ||
            (scenario == SaveReloadEvidence.Scenario) != (persistence != null) ||
            (scenario == ConstructionDelivery.Scenario) != (construction != null) ||
            (scenario is StorageBinDelivery.Scenario or StorageTileDelivery.Scenario or StorageBinFallback.Scenario or SideScreenEvidence.Scenario) != (selection != null) ||
            (scenario == StorageTileDelivery.Scenario) != (selection?.IsStorageTile == true) ||
            (scenario == StorageBinFallback.Scenario) != (selection?.AddFallback == true))
            throw new ArgumentException("The retail scenario and its authorized fixture effects do not agree.");
        var workspace = new SmokeWorkspace(inputs, game, runtimeSha, companion, results, attempt, shared, provision, scenario);
        (StorageBinPlan Plan, string InventoryAttempt)? selected = selection == null ? null :
            await selection.ReadAsync(inputs, workspace, companionSha, cancellation).ConfigureAwait(false);
        var plan = selected?.Plan;
        JsonElement? planJson = plan == null ? null : JsonSerializer.SerializeToElement(plan, RetailPlayerJson.Options);
        control?.MatchInputs(workspace.GameHash, workspace.ProductHash, companionSha, planJson);
        (ConstructionPlan Plan, string InventoryAttempt)? build = construction == null ? null :
            await construction.ReadAsync(inputs, workspace, companionSha, cancellation).ConfigureAwait(false);
        JsonElement? constructionPlan = build == null ? null : JsonSerializer.SerializeToElement(build.Value.Plan, RetailPlayerJson.Options);
        var saved = persistence?.Read(inputs, cancellation);
        JsonElement? savePlan = saved == null ? null : JsonSerializer.SerializeToElement(saved, RetailPlayerJson.Options);
        RetailStartup.Verify(game, workspace.KleiRoot);
        using var self = Process.GetCurrentProcess();
        string logPath = launch == "operator-started"
            ? Path.Combine(workspace.PersistentData, "Player.log") : Path.Combine(workspace.PrivateDirectory, "Player.log");
        SmokeWorkspace.CheckPath(logPath);
        var installedSources = GameInstallationCandidateSource.CreateDefault();
        RetailLaunch.Select(workspace.PlayerExecutable, logPath, installedSources, playerMode).CheckRunningClient(self.SessionId);
        using var pipe = new SmokePipe("OniPlayerTests.v1." + attempt);
        string profileRoot = Path.GetDirectoryName(Path.GetDirectoryName(workspace.PrivateDirectory))!;
        SmokeWorkspace.CheckPath(profileRoot);
        Directory.CreateDirectory(profileRoot);
        string lockPath = Path.Combine(profileRoot, "profile.lock");
        SmokeWorkspace.CheckPath(lockPath);
        using var lease = new RetailAttemptLease(lockPath);
        WindowsPlayerInventory.RequireClosed(self);
        lease.Reconcile(confirmedAttempt);

        await workspace.PrepareAsync(companionSha, cancellation).ConfigureAwait(false);
        if (persistence != null) await workspace.StageSentinelAsync(persistence.SentinelPath, persistence.SentinelHash, cancellation);
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        watchdog.CancelAfter(TimeSpan.FromSeconds(seconds));
        var token = watchdog.Token;
        var clock = Stopwatch.StartNew();
        var armed = DateTime.UtcNow;
        Process? peer = null;
        DateTime? peerStartedUtc = null;
        JsonElement? identity = null, ticks = null, binInventory = null, bounded = null, relaxed = null;
        JsonElement? constructionRow = null;
        JsonElement? uiRow = null, uiResults = null;
        JsonElement? supportRow = null, supportResults = null;
        SupportDialogEvidence.FileFacts[]? supportFiles = null;
        JsonElement? logReview = null;
        JsonElement? saveRow = null, disk = null, saveResults = null;
        string expectedTerminal = workspace.FixtureCopy;
        var phase = "startup";
        var provider = launch == "operator-started" ? "operator" : "unstarted";
        var verdict = new SmokeVerdict("inconclusive", "The smoke did not complete.");
        SmokeVerdict? deliveryControls = null, scenarioVerdict = null;
        int? exitCode = null;
        bool? workingCopyVerified = null, observersDetached = null, fixtureIdentityMatched = null;
        bool observedLogMarkers = false;
        bool? protectedHistory = null;
        Process? acknowledgedPeer = null;
        bool launchRequested = false, requiresRecovery = false;
        try
        {
            // Provisioning may take time. Check the same native startup choices again immediately before launch.
            RetailStartup.Verify(game, workspace.KleiRoot);
            WindowsPlayerInventory.RequireClosed(self);
            var launchPlan = RetailLaunch.Select(workspace.PlayerExecutable, logPath, installedSources, playerMode);
            launchPlan.CheckRunningClient(self.SessionId);
            lease.Arm(attempt, nonce, self, armed.AddSeconds(seconds), workspace.Scope, scenario, planJson, constructionPlan, savePlan, playerMode);
            if (launch == "unattended")
            {
                provider = "steam";
                using var launched = Process.Start(launchPlan.Start) ?? throw new InvalidOperationException("The launch request did not start.");
                launchRequested = true;
            }
            else
            {
                await error.WriteLineAsync("The QA runner is ready. Open the windowed retail player in this session.");
                await error.FlushAsync();
                launchRequested = true;
            }
            peer = await pipe.AcceptPlayerAsync(workspace.PlayerExecutable, self.SessionId, armed, token);
            peerStartedUtc = peer.StartTime.ToUniversalTime();
            phase = "identity";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "identify", attemptId = attempt, nonce,
                hostProcessId = self.Id, deadlineUtc = armed.AddSeconds(seconds), profileScope = workspace.Scope, scenario, playerMode }, token);
            identity = await pipe.ReceiveAsync(attempt, nonce, "identity", token);
            await WritePrivateRecordAsync(workspace.PrivateDirectory, "identity.json", identity.Value, token);
            var expected = new SmokeRuntimeIdentity(workspace.GameHash, workspace.KleiRoot, workspace.PersistentData,
                logPath, workspace.Scope == "isolated", workspace.ProductDirectory, workspace.ProductHash,
                workspace.CompanionDirectory, workspace.CompanionHash, playerMode, saved != null);
            expected.Verify(identity.Value, peer.Id);
            if (saved?.ProducerBuildMismatch(identity.Value.GetProperty("gameBuild").GetInt32()) is { } mismatch)
                throw new InvalidDataException(mismatch);
            control?.MatchPlayer(identity.Value);
            if (control != null && !control.IsDifferentProcess(peer.Id, peerStartedUtc.Value))
                throw new InvalidDataException("The selected batch player is the windowed control process.");

            phase = "fixture-load-and-ticks";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "load-fixture", attemptId = attempt, nonce,
                fixtureSha256 = inputs.Fixture.Sha256 }, token);
            ticks = await pipe.ReceiveAsync(attempt, nonce, "ticks", token);
            await WritePrivateRecordAsync(workspace.PrivateDirectory, "ticks.json", ticks.Value, token);
            verdict = SmokeEvidence.EvaluateTicks(ticks.Value, workspace.FixtureCopy, inputs.Fixture.Sha256, out bool matchedFixture);
            fixtureIdentityMatched = matchedFixture;

            if (verdict.Status == "passed" && scenario == StorageBinFixtureEvidence.Scenario)
            {
                phase = "storage-bin-inventory";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "inspect-bin-fixture", attemptId = attempt, nonce }, token);
                var inventory = await pipe.ReceiveAsync(attempt, nonce, "bin-fixture", token);
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "bin-fixture.json", inventory, token);
                binInventory = inventory.GetProperty("facts").Clone();
                verdict = StorageBinFixtureEvidence.Evaluate(binInventory.Value, ticks.Value.GetProperty("firstWorld").GetInt32(),
                    ticks.Value.GetProperty("lastTime").GetDouble());
            }
            if (verdict.Status == "passed" && ui && plan != null)
            {
                phase = "side-screen";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "start-side-screen", attemptId = attempt, nonce, plan = planJson }, token);
                var result = await pipe.ReceiveAsync(attempt, nonce, "side-screen-observed", token);
                uiRow = result.GetProperty("observations").Clone();
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "side-screen.json", uiRow.Value, token);
                var assessment = SideScreenEvidence.Evaluate(plan, uiRow.Value, ticks.Value.GetProperty("lastWorld").GetInt32(), ticks.Value.GetProperty("lastTime").GetDouble());
                uiResults = JsonSerializer.SerializeToElement(assessment, RetailPlayerJson.Options);
                verdict = assessment.Combined;
            }
            if (verdict.Status == "passed" && !ui && plan != null)
            {
                phase = "bounded-storage-bin";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "start-bin", attemptId = attempt, nonce, plan = planJson }, token);
                var first = await pipe.ReceiveAsync(attempt, nonce, "bin-bounded", token);
                bounded = first.GetProperty("observations").Clone();
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "bin-bounded.json", bounded.Value, token);
                verdict = StorageBinDelivery.Evaluate(plan, bounded.Value, null, ticks.Value.GetProperty("lastWorld").GetInt32(), ticks.Value.GetProperty("lastTime").GetDouble());
                if (bounded.Value.GetProperty("ready").GetBoolean() && verdict.Status != "failed")
                {
                    phase = "relaxed-storage-bin";
                    await pipe.SendAsync(new { schemaVersion = 1, kind = "relax-bin", attemptId = attempt, nonce }, token);
                    var second = await pipe.ReceiveAsync(attempt, nonce, "bin-relaxed", token);
                    bounded = second.GetProperty("finalBounded").Clone();
                    await WritePrivateRecordAsync(workspace.PrivateDirectory, "bin-final-bounded.json", bounded.Value, token);
                    relaxed = second.GetProperty("observations").Clone();
                    await WritePrivateRecordAsync(workspace.PrivateDirectory, "bin-relaxed.json", relaxed.Value, token);
                    verdict = StorageBinDelivery.Evaluate(plan, bounded.Value, relaxed, ticks.Value.GetProperty("lastWorld").GetInt32(), ticks.Value.GetProperty("lastTime").GetDouble());
                }
                deliveryControls = verdict;
            }
            if (verdict.Status == "passed" && build.HasValue)
            {
                phase = "construction-supply";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "start-construction", attemptId = attempt, nonce, plan = constructionPlan }, token);
                var result = await pipe.ReceiveAsync(attempt, nonce, "construction-observed", token);
                constructionRow = result.GetProperty("observations").Clone();
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "construction.json", constructionRow.Value, token);
                deliveryControls = verdict = ConstructionDelivery.Evaluate(build.Value.Plan, identity.Value.GetProperty("constructionStartup"), constructionRow.Value,
                    ticks.Value.GetProperty("lastWorld").GetInt32(), ticks.Value.GetProperty("lastTime").GetDouble());
            }
            if (verdict.Status == "passed" && scenario == SupportDialogEvidence.Scenario)
            {
                phase = "support-report";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "start-support", attemptId = attempt, nonce }, token);
                var response = await pipe.ReceiveAsync(attempt, nonce, "support-observed", token);
                supportRow = response.GetProperty("observations").Clone();
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "support-observed.json", supportRow.Value, token);
            }
            if (verdict.Status == "passed" && saved != null)
            {
                phase = "native-save-and-reload";
                await pipe.SendAsync(new { schemaVersion = 1, kind = "start-save-reload", attemptId = attempt, nonce, plan = savePlan }, token);
                var response = await pipe.ReceiveAsync(attempt, nonce, "save-observed", token);
                saveRow = response.GetProperty("observations").Clone();
                await WritePrivateRecordAsync(workspace.PrivateDirectory, "save-reload.json", saveRow.Value, token);
                expectedTerminal = SmokeEvidence.Text(saveRow.Value, "lastStage") switch {
                    "source" => workspace.FixtureCopy, "sentinel" => Path.Combine(workspace.PrivateDirectory, "sentinel.sav"),
                    "checkpoint" => Path.Combine(workspace.PrivateDirectory, "checkpoint.sav"), _ => throw new InvalidDataException("Unknown terminal save stage.") };
                if (saveRow.Value.TryGetProperty("checkpointSha256", out _))
                    disk = SaveReloadEvidence.Checkpoint(saved, Path.Combine(workspace.PrivateDirectory, "checkpoint.sav"), saveRow.Value, token);
                var examined = SaveReloadEvidence.Evaluate(saved, saveRow.Value, disk, identity.Value.GetProperty("gameBuild").GetInt32(), SaveReloadEvidence.EvaluationVersion(saved));
                saveResults = JsonSerializer.SerializeToElement(examined, RetailPlayerJson.Options);
                verdict = examined.Combined;
            }
            phase = "shutdown";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "quit", attemptId = attempt, nonce }, token);
            var terminal = await pipe.ReceiveAsync(attempt, nonce, "quitting-fixture", token);
            acknowledgedPeer = ConfirmTeardown(peer, terminal, expectedTerminal,
                saveRow?.GetProperty("terminalWorld").GetInt32() ?? ticks.Value.GetProperty("lastWorld").GetInt32());
            if (expected.RequiresPrivateHistory)
            {
                protectedHistory = terminal.TryGetProperty("privateHistoryThroughQuit", out var protectedUntilQuit) && protectedUntilQuit.GetBoolean();
                if (protectedHistory != true) throw new InvalidDataException("Private colony history was not protected through the terminal acknowledgement.");
            }
            observersDetached = terminal.TryGetProperty("observersDetached", out var cleanup) && cleanup.ValueKind is JsonValueKind.True or JsonValueKind.False ? cleanup.GetBoolean() : null;
            await peer.WaitForExitAsync(token);
            exitCode = peer.ExitCode;
            phase = "reconcile";
            await workspace.VerifyProductAsync(token);
            await workspace.VerifyCompanionAsync(token);
            await workspace.VerifyGameAsync(token);
            var rechecked = await RetailPlayerInputs.ReadAsync(inputs.Candidate.Layout.CandidateDirectory,
                inputs.Candidate.ContentDigest, inputs.Fixture.Path, inputs.Fixture.Sha256, token);
            if (rechecked.Candidate.PreparedProvenanceSha256 != inputs.Candidate.PreparedProvenanceSha256)
                throw new InvalidDataException("The indexed build provenance changed during this attempt.");
            var working = await new ContentHasher().HashFileAsync(workspace.FixtureCopy, token);
            workingCopyVerified = working.Sha256 == rechecked.Fixture.Sha256;
            if (persistence != null && saved != null)
            {
                var hasher = new ContentHasher();
                string originalOther = (await hasher.HashFileAsync(Path.GetFullPath(persistence.SentinelPath), token)).Sha256;
                string stagedOther = (await hasher.HashFileAsync(Path.Combine(workspace.PrivateDirectory, "sentinel.sav"), token)).Sha256;
                workingCopyVerified &= originalOther == saved.SentinelHash && stagedOther == saved.SentinelHash;
                if (disk.HasValue) workingCopyVerified &= (await hasher.HashFileAsync(Path.Combine(workspace.PrivateDirectory, "checkpoint.sav"), token)).Sha256 == SmokeEvidence.Text(disk.Value, "sha256");
            }
            if (supportRow.HasValue)
            {
                supportFiles = SupportDialogEvidence.Inspect(workspace.PrivateDirectory, attempt, supportRow.Value);
                var assessment = SupportDialogEvidence.Evaluate(supportRow.Value, supportFiles,
                    identity!.Value.GetProperty("gameBuild").GetInt32(), SupportDialogEvidence.CurrentEvaluationVersion);
                supportResults = JsonSerializer.SerializeToElement(assessment, RetailPlayerJson.Options);
                verdict = assessment.Combined;
            }
            var log = await SessionLogReview.ReadAsync(logPath, attempt, scenario, token);
            logReview = JsonSerializer.SerializeToElement(log, RetailPlayerJson.Options);
            observedLogMarkers = log.HasTickPair && (control == null || (BatchQualification.CompleteLog(logReview.Value, scenario) &&
                !string.Equals(control.LogSha256, log.Sha256, StringComparison.OrdinalIgnoreCase)));
            scenarioVerdict = verdict;
            verdict = new RetailTerminalEvidence(exitCode, workingCopyVerified, observersDetached, acknowledgedPeer != null,
                false, observedLogMarkers, logReview).Evaluate(verdict);
            phase = "complete";
        }
        catch (OperationCanceledException)
        {
            verdict = cancellation.IsCancellationRequested ? new("cancelled", "Operator cancelled the attempt.")
                : new("inconclusive", "The watchdog expired before the attempt completed.");
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException
            or UnauthorizedAccessException or JsonException or KeyNotFoundException or Win32Exception or ArgumentException
            or FormatException or OverflowException)
        {
            await error.WriteLineAsync(ex.Message);
            verdict = ex is InvalidDataException ? new("failed", "An input, runtime identity or observation failed reconciliation.")
                : new("inconclusive", "The player or its evidence became unavailable.");
        }
        finally
        {
            // Neither Steam nor an unrelated player inherits lifecycle authority from a launch request.
            await RecoverPlayerAsync(shared, acknowledgedPeer, owned => StopIsolatedPlayerAsync(owned, error));
            if (peer is { HasExited: false } live)
                await error.WriteLineAsync($"Player {live.Id} is still open. End this QA session before retrying.");
            requiresRecovery = launchRequested && (peer == null || !peer.HasExited);
            if (requiresRecovery)
            {
                lease.RequireRecovery(attempt);
                await error.WriteLineAsync($"The launch has not been reconciled. Confirm ONI is closed, then use --reconcile-attempt {attempt} to retry.");
            }
            else lease.Clear();
        }

        using (peer)
        {
            var final = new
            {
                schemaVersion = 1, terminalEvidenceVersion = RetailTerminalEvidence.CurrentVersion, scenarioVerdict,
                runId = run, attemptId = attempt, scenario, profileScope = workspace.Scope,
                launchMode = launch, launchProvider = provider, playerMode, windowedControl = control, candidateRunId = inputs.Candidate.Layout.RunId,
                candidateDigest = inputs.Candidate.ContentDigest, fixtureSha256 = inputs.Fixture.Sha256,
                buildProvenanceSha256 = inputs.Candidate.PreparedProvenanceSha256,
                expectedProductSha256 = workspace.ProductHash, expectedCompanionSha256 = workspace.CompanionHash,
                candidateBuildReferenceSha256 = workspace.BuildReferenceHash,
                runtimeSelection = runtimeSha == null ? "candidate-reference" : "explicit-compatibility",
                expectedGameSha256 = workspace.GameHash, observedGameSha256 = Field(identity, "gameSha256"),
                processId = peer?.Id, armedUtc = armed, processStartedUtc = peerStartedUtc,
                elapsedSeconds = clock.Elapsed.TotalSeconds, watchdogSeconds = seconds, phase,
                gameBuild = Field(identity, "gameBuild"), activeDlc = Field(identity, "activeDlc"),
                activeMods = Field(identity, "activeMods"), steamCloudEnabled = Field(identity, "steamCloudEnabled"),
                observedDisplayMode = Field(identity, "displayMode"), observedBatch = Field(identity, "batch"), graphicsDevice = Field(identity, "graphicsDevice"),
                batchSwitch = Field(identity, "batchSwitch"), noGraphicsSwitch = Field(identity, "noGraphicsSwitch"),
                fixtureIdentityMatched, firstFrame = FrameNumber(ticks, "firstFrame"), lastFrame = FrameNumber(ticks, "lastFrame"),
                firstTime = Field(ticks, "firstTime"), lastTime = Field(ticks, "lastTime"),
                firstWorld = Field(ticks, "firstWorld"), lastWorld = Field(ticks, "lastWorld"), observedLogMarkers,
                terminalAcknowledged = acknowledgedPeer != null, operatorRecoveryRequired = requiresRecovery,
                gameExitCode = exitCode, workingCopyVerified, observersDetached, deliveryStatus = deliveryControls?.Status, deliveryReason = deliveryControls?.Reason,
                storageBinFixture = binInventory, inventoryAttemptId = selected?.InventoryAttempt ?? build?.InventoryAttempt,
                constructionPlan, constructionStartup = Field(identity, "constructionStartup"), construction = constructionRow,
                constructionEvaluationVersion = build.HasValue ? ConstructionDelivery.CurrentEvaluationVersion : (int?)null,
                sideScreen = uiRow, sideScreenResults = uiResults, sideScreenEvaluationVersion = ui ? SideScreenEvidence.CurrentEvaluationVersion : (int?)null,
                sessionLog = logReview, supportReport = supportRow, supportFiles, supportResults,
                supportEvaluationVersion = scenario == SupportDialogEvidence.Scenario ? SupportDialogEvidence.CurrentEvaluationVersion : (int?)null,
                savePlan, saveReload = saveRow, checkpoint = disk, saveResults, privateHistoryThroughQuit = protectedHistory,
                privateHistoryProtocol = Field(identity, "privateHistoryProtocol"),
                saveEvaluationVersion = saved != null ? SaveReloadEvidence.EvaluationVersion(saved) : (int?)null,
                binPlan = planJson, bounded, relaxed, status = verdict.Status, reason = verdict.Reason
            };
            string target = Path.Combine(workspace.ResultDirectory, "result.json");
            string temporary = Path.Combine(workspace.ResultDirectory, "result.partial");
            SmokeWorkspace.CheckPath(target);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(file, final);
            File.Move(temporary, target, overwrite: false);
            await output.WriteLineAsync($"{verdict.Status}: {verdict.Reason}{Environment.NewLine}{target}");
        }
        return verdict.Status == "passed" ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
    }

    private static JsonElement? Field(JsonElement? record, string key) =>
        record is { } node && node.TryGetProperty(key, out var field) ? field : null;

    private static int? FrameNumber(JsonElement? ticks, string key) =>
        Field(ticks, key) is { ValueKind: JsonValueKind.Number } frame && frame.TryGetInt32(out int value) ? value : null;

    // The authenticated pipe has already checked the attempt and nonce. Keep the actual peer handle only after native teardown.
    internal static Process ConfirmTeardown(Process peer, JsonElement terminal, string expectedPath, int expectedWorld)
    {
        if (SmokeEvidence.Text(terminal, "kind") != "quitting-fixture" || !SmokeEvidence.SamePath(SmokeEvidence.Text(terminal, "loadedPath"), expectedPath) ||
            terminal.GetProperty("world").GetInt32() != expectedWorld)
            throw new InvalidDataException("The companion did not confirm the same fixture and world at shutdown.");
        return peer;
    }

    internal static Task RecoverPlayerAsync(bool shared, Process? acknowledgedPeer, Func<Process, Task> stop) =>
        !shared && acknowledgedPeer is { HasExited: false } ? stop(acknowledgedPeer) : Task.CompletedTask;

    private static async Task StopIsolatedPlayerAsync(Process owned, TextWriter error)
    {
        try
        {
            owned.CloseMainWindow();
            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await owned.WaitForExitAsync(grace.Token); }
            catch (OperationCanceledException)
            {
                // Kill only the verified game process in the disposable account. Steam can have other consumers.
                owned.Kill();
                using var exit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await owned.WaitForExitAsync(exit.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or Win32Exception)
        {
            await error.WriteLineAsync("Automatic shutdown could not confirm exit. Check the QA player before retrying.");
        }
    }

    private static async Task WritePrivateRecordAsync(string directory, string name, JsonElement value, CancellationToken token)
    {
        string path = Path.Combine(directory, name);
        SmokeWorkspace.CheckPath(path);
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(stream, value, cancellationToken: token);
    }


}
