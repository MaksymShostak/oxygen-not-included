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
        TextWriter error, CancellationToken cancellation)
    {
        if (launch is not ("unattended" or "operator-started") || seconds <= 0 || seconds > uint.MaxValue / 1000)
            throw new ArgumentException("Specify a supported launch mode and a positive watchdog within the platform timer range.");
        string run = Guid.NewGuid().ToString("N"), attempt = Guid.NewGuid().ToString("N");
        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var workspace = new SmokeWorkspace(inputs, game, runtimeSha, companion, results, attempt, shared, provision);
        RetailStartup.Verify(game, workspace.KleiRoot);
        using var self = Process.GetCurrentProcess();
        string logPath = launch == "operator-started"
            ? Path.Combine(workspace.PersistentData, "Player.log") : Path.Combine(workspace.PrivateDirectory, "Player.log");
        SmokeWorkspace.CheckPath(logPath);
        var installedSources = GameInstallationCandidateSource.CreateDefault();
        RetailLaunch.Select(workspace.PlayerExecutable, logPath, installedSources).CheckRunningClient(self.SessionId);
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
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        watchdog.CancelAfter(TimeSpan.FromSeconds(seconds));
        var token = watchdog.Token;
        var clock = Stopwatch.StartNew();
        var armed = DateTime.UtcNow;
        Process? started = null, peer = null;
        DateTime? peerStartedUtc = null;
        JsonElement? identity = null, ticks = null;
        var phase = "startup";
        var provider = launch == "operator-started" ? "operator" : "unstarted";
        var verdict = new SmokeVerdict("inconclusive", "The smoke did not complete.");
        bool observedLogMarkers = false;
        bool fixtureAuthorized = false;
        bool conflictingColony = false;
        bool launchRequested = false, acknowledged = false, requiresRecovery = false;
        try
        {
            // Provisioning may take time. Check the same native startup choices again immediately before launch.
            RetailStartup.Verify(game, workspace.KleiRoot);
            WindowsPlayerInventory.RequireClosed(self);
            var launchPlan = RetailLaunch.Select(workspace.PlayerExecutable, logPath, installedSources);
            launchPlan.CheckRunningClient(self.SessionId);
            lease.Arm(attempt, nonce, self, armed.AddSeconds(seconds), workspace.Scope);
            if (launch == "unattended")
            {
                provider = launchPlan.ThroughSteam ? "steam" : "player";
                var launched = Process.Start(launchPlan.Start) ?? throw new InvalidOperationException("The launch request did not start.");
                launchRequested = true;
                // Steam's client or short-lived forwarding process is never the owned player.
                if (launchPlan.ThroughSteam) launched.Dispose();
                else started = launched;
            }
            else
            {
                await error.WriteLineAsync("The QA runner is ready. Open the windowed retail player in this session.");
                await error.FlushAsync();
                launchRequested = true;
            }
            var connect = pipe.AcceptPlayerAsync(workspace.PlayerExecutable, self.SessionId, armed, token);
            if (started != null)
            {
                var exit = started.WaitForExitAsync(token);
                if (await Task.WhenAny(connect, exit) == exit && !connect.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();
                    await exit;
                    watchdog.Cancel();
                    try { using var late = await connect; } catch (OperationCanceledException) { }
                    throw new InvalidOperationException("The directly started player exited before the companion connected.");
                }
            }
            peer = await connect.ConfigureAwait(false);
            peerStartedUtc = peer.StartTime.ToUniversalTime();
            if (started != null && started.Id != peer.Id)
                throw new InvalidDataException("The unattended attempt connected to a different process.");
            phase = "identity";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "identify", attemptId = attempt, nonce,
                hostProcessId = self.Id, deadlineUtc = armed.AddSeconds(seconds), profileScope = workspace.Scope }, token);
            identity = await pipe.ReceiveAsync(attempt, nonce, "identity", token);
            await WritePrivateRecordAsync(workspace.PrivateDirectory, "identity.json", identity.Value, token);
            var expected = new SmokeRuntimeIdentity(workspace.GameHash, workspace.KleiRoot, workspace.PersistentData,
                logPath, workspace.Scope == "isolated", workspace.ProductDirectory, workspace.ProductHash,
                workspace.CompanionDirectory, workspace.CompanionHash);
            expected.Verify(identity.Value, peer.Id);
            fixtureAuthorized = true;
            phase = "fixture-load-and-ticks";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "load-fixture", attemptId = attempt, nonce,
                fixtureSha256 = inputs.Fixture.Sha256 }, token);
            ticks = await pipe.ReceiveAsync(attempt, nonce, "ticks", token);
            await WritePrivateRecordAsync(workspace.PrivateDirectory, "ticks.json", ticks.Value, token);
            verdict = SmokeEvidence.EvaluateTicks(ticks.Value, workspace.FixtureCopy, inputs.Fixture.Sha256);
            conflictingColony = !SmokeEvidence.SamePath(SmokeEvidence.Text(ticks.Value, "loadedPath"), workspace.FixtureCopy);
            phase = "shutdown";
            await pipe.SendAsync(new { schemaVersion = 1, kind = "quit", attemptId = attempt, nonce }, token);
            var terminal = await pipe.ReceiveAsync(attempt, nonce, "quitting-fixture", token);
            if (!SmokeEvidence.SamePath(SmokeEvidence.Text(terminal, "loadedPath"), workspace.FixtureCopy) ||
                terminal.GetProperty("world").GetInt32() != ticks.Value.GetProperty("lastWorld").GetInt32())
                throw new InvalidDataException("The companion did not confirm the same fixture and world at shutdown.");
            acknowledged = true;
            await peer.WaitForExitAsync(token);
            if (peer.ExitCode != 0) verdict = new("failed", "The identified player exited with an error.");
            phase = "reconcile";
            await workspace.VerifyProductAsync(token);
            await workspace.VerifyCompanionAsync(token);
            await workspace.VerifyGameAsync(token);
            var rechecked = await RetailPlayerInputs.ReadAsync(inputs.Candidate.Layout.CandidateDirectory,
                inputs.Candidate.ContentDigest, inputs.Fixture.Path, inputs.Fixture.Sha256, token);
            if (rechecked.Candidate.PreparedProvenanceSha256 != inputs.Candidate.PreparedProvenanceSha256)
                throw new InvalidDataException("The indexed build provenance changed during this attempt.");
            var working = await new ContentHasher().HashFileAsync(workspace.FixtureCopy, token);
            if (working.Sha256 != rechecked.Fixture.Sha256) verdict = new("failed", "The working save changed during the smoke.");
            observedLogMarkers = await HasRunMarkersAsync(logPath, attempt, token);
            if (!observedLogMarkers && verdict.Status == "passed")
                verdict = new("inconclusive", "The player's log does not contain both smoke markers in order.");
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
            // Steam and unrelated operator-started processes never inherit the directly launched player's authority.
            await RecoverPlayerAsync(shared, conflictingColony, started, peer, fixtureAuthorized,
                owned => StopIsolatedPlayerAsync(owned, error));
            if ((peer ?? started) is { HasExited: false } live)
                await error.WriteLineAsync($"Player {live.Id} is still open. End this QA session before retrying.");
            requiresRecovery = launchRequested && (peer == null || !peer.HasExited || started is { HasExited: false });
            if (requiresRecovery)
            {
                lease.RequireRecovery(attempt);
                await error.WriteLineAsync($"The launch has not been reconciled. Confirm ONI is closed, then use --reconcile-attempt {attempt} to retry.");
            }
            else lease.Clear();
        }

        using (started)
        using (peer)
        {
            var final = new
            {
                schemaVersion = 1, runId = run, attemptId = attempt, scenario = "smoke", profileScope = workspace.Scope,
                launchMode = launch, launchProvider = provider, playerMode = "windowed", candidateRunId = inputs.Candidate.Layout.RunId,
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
                observedDisplayMode = Field(identity, "displayMode"), firstTime = Field(ticks, "firstTime"), lastTime = Field(ticks, "lastTime"),
                firstWorld = Field(ticks, "firstWorld"), lastWorld = Field(ticks, "lastWorld"), observedLogMarkers,
                terminalAcknowledged = acknowledged, operatorRecoveryRequired = requiresRecovery,
                status = verdict.Status, reason = verdict.Reason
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

    /// <summary>Recover only an owned isolated process. A shared player's active colony is unknown after EOF.</summary>
    internal static Task RecoverPlayerAsync(bool shared, bool conflictingColony, Process? started, Process? peer,
        bool fixtureAuthorized, Func<Process, Task> stop)
    {
        var owned = started ?? (fixtureAuthorized ? peer : null);
        return !shared && !conflictingColony && owned is { HasExited: false } ? stop(owned) : Task.CompletedTask;
    }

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


    private static async Task<bool> HasRunMarkersAsync(string path, string attempt, CancellationToken token)
    {
        SmokeWorkspace.CheckPath(path);
        bool loading = false;
        await foreach (var line in File.ReadLinesAsync(path, token))
        {
            if (line.Contains("[ONI Player Tests] loading " + attempt, StringComparison.Ordinal)) loading = true;
            if (line.Contains("[ONI Player Tests] observed ticks " + attempt, StringComparison.Ordinal)) return loading;
        }
        return false;
    }
}
