using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;
using MaksymShostak.OniModPipeline.Diagnostics;
using MaksymShostak.OniModPipeline.ModBuild;
using MaksymShostak.OniModPipeline.ModInstallation;
using static MaksymShostak.OniModPipeline.RetailPlayer.MoonoPickupWorkspace;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Separate compatibility trial. Its development-build evidence cannot qualify a release candidate.</summary>
[SupportedOSPlatform("windows")]
internal static class MoonoPickupRunner
{
    internal static async Task<int> RunAsync(string game, string archive, string receipt, string mod, string companion,
        string companionSha, string fixture, string fixtureSha, string results, string stop, int seconds,
        TextWriter output, TextWriter error, CancellationToken token)
    {
        if (seconds is <= 0 or > 600 || stop is not ("warning" or "delivery" or "reload"))
            throw new InvalidDataException("Choose warning, delivery or reload and a watchdog of 1 to 600 seconds.");
        game = Path.GetFullPath(game);
        receipt = Path.GetFullPath(receipt);
        fixture = Path.GetFullPath(fixture);
        companionSha = companionSha.ToLowerInvariant();
        SmokeWorkspace.CheckPath(receipt);
        using var heldReceipt = File.OpenRead(receipt);
        var build = ModInstaller.ReadJsonFile<BuildResult>(receipt);
        if (!SmokeEvidence.SamePath(receipt, Path.Combine(build.RunRoot, "build-result.json")) ||
            build.GameReferences?.SingleOrDefault(f => Path.GetFileName(f.Path) == "Assembly-CSharp.dll") is not { } reference)
            throw new InvalidDataException("A build receipt with its original run root and game reference is required.");
        string managed = Path.Combine(game, "OxygenNotIncluded_Data", "Managed", "Assembly-CSharp.dll");
        var runtime = await VerifyAsync(managed, reference.Sha256, token);
        var original = SaveFixtureInspector.Read(fixture, fixtureSha, token);
        using var host = Process.GetCurrentProcess();
        WindowsPlayerInventory.RequireClosed(host);
        var work = new MoonoPickupWorkspace(results, game, archive, build.RunRoot, mod, companion, fixture);
        await error.WriteLineAsync("Moono trial evidence in " + work.Evidence);
        bool closed = true;
        var passed = new List<string>();
        string? failure = null;
        string? inconclusive = null;
        try
        {
            var product = await work.PrepareAsync(archive, mod, build, companion, companionSha, token);
            var player = await new ContentHasher().HashFileAsync(work.Executable, token);
            Write(Path.Combine(work.Evidence, "inputs.json"), new
            {
                schemaVersion = 1,
                build.SourceCommit,
                build.ReleaseVersion,
                build.PrimaryOutputPath,
                receiptSha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(heldReceipt, token)),
                product,
                companionSha256 = companionSha,
                original.Build,
                fixtureSha256 = original.Sha256,
                original.ColonyIdentitySha256,
                game = runtime,
                moonoArchiveSha256 = ArchiveSha,
                player,
                stop,
                seconds
            });
            using var lease = new RetailAttemptLease(Path.Combine(work.Profile, "profile.lock"));
            lease.Reconcile(null);
            work.ReservePreferences();
            string source = fixture, sourceSha = original.Sha256;
            int? savedBin = null;
            foreach (string stage in new[] { "warning", "delivery", "reload" })
            {
                token.ThrowIfCancellationRequested();
                WindowsPlayerInventory.RequireClosed(host);
                bool warning = stage == "warning";
                string attempt = Guid.NewGuid().ToString("N");
                string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                string privateDirectory = Path.Combine(work.Profile, "attempts", attempt);
                SmokeWorkspace.CheckPath(privateDirectory);
                Directory.CreateDirectory(privateDirectory);
                var evidence = Directory.CreateDirectory(Path.Combine(work.Evidence, stage)).FullName;
                string log = Path.Combine(evidence, "player.log");
                if (!warning)
                {
                    string copy = Path.Combine(privateDirectory, "colony.sav");
                    Copy(source, copy);
                    await VerifyAsync(copy, sourceSha, token);
                }
                work.SetSwitch(warning);
                await VerifyAsync(work.Product, product.Sha256, token);
                await VerifyAsync(work.Companion, companionSha, token);
                await VerifyAsync(work.Executable, player.Sha256, token);
                await VerifyAsync(managed, runtime.Sha256, token);
                await error.WriteLineAsync("Starting Moono " + stage + " trial.");
                using var pipe = new SmokePipe("OniPlayerTests.v1." + attempt);
                using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(token);
                watchdog.CancelAfter(TimeSpan.FromSeconds(seconds));
                var armed = DateTime.UtcNow;
                lease.Arm(attempt, nonce, host, armed.AddSeconds(seconds), "moono-home", "moono-pickups");
                using var process = Process.Start(Launch(work, game, log, warning)) ??
                    throw new InvalidOperationException("Moono did not start.");
                closed = false;
                JsonElement frame;
                try
                {
                    frame = await ExchangeAsync(process, work, pipe, host.SessionId, armed, attempt, nonce,
                        stage, warning ? "" : sourceSha, evidence, watchdog.Token);
                    await process.WaitForExitAsync(watchdog.Token);
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        process.CloseMainWindow();
                        if (!process.WaitForExit(10000)) process.Kill();
                        if (!process.WaitForExit(10000))
                            throw new IOException("Unable to confirm shutdown. Retained the private installation in " + work.Root);
                    }
                    closed = true;
                    lease.Clear();
                }
                Write(Path.Combine(evidence, "process.json"), new
                {
                    attempt,
                    stage,
                    process.Id,
                    process.ExitCode,
                    armed,
                    fetchByCell = warning,
                    fixtureSha256 = warning ? "" : sourceSha,
                    log = await new ContentHasher().HashFileAsync(log, token)
                });
                if (process.ExitCode != 0) throw new InvalidDataException($"Moono {stage} exited with code {process.ExitCode}.");
                var verdict = MoonoPickupEvidence.Verify(work, frame, stage, log, runtime.Sha256, product.Sha256, companionSha, savedBin);
                if (!warning)
                {
                    string copy = Path.Combine(privateDirectory, "colony.sav");
                    if (!SmokeEvidence.SamePath(SmokeEvidence.Text(frame, "loadedPath"), copy) ||
                        SmokeEvidence.Text(frame, "fixtureSha256") != sourceSha)
                        throw new InvalidDataException("The running colony did not match the authorized copy.");
                    await VerifyAsync(copy, sourceSha, token);
                }
                if (stage == "delivery")
                {
                    source = Path.Combine(privateDirectory, "checkpoint.sav");
                    sourceSha = SmokeEvidence.Text(frame, "checkpointSha256") ?? "";
                    var saved = SaveFixtureInspector.Read(source, sourceSha, token);
                    savedBin = frame.GetProperty("plan").GetProperty("binId").GetInt32();
                    if (saved.Build != 766861 || saved.ColonyIdentitySha256 != original.ColonyIdentitySha256 ||
                        !saved.Targets.Any(t => t.Prefab == "StorageLocker" && t.SavedId == savedBin && t.LowK == 250 && t.HighK == 295))
                        throw new InvalidDataException("The private checkpoint did not preserve the colony and the selected bin's limits.");
                    Write(Path.Combine(evidence, "checkpoint.json"), saved);
                }
                if (verdict.Status != "passed")
                {
                    if (verdict.Status == "inconclusive") inconclusive = verdict.Reason;
                    else failure = verdict.Reason;
                    break;
                }
                passed.Add(stage);
                if (stage == stop) break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex is OperationCanceledException ? "Moono trial cancelled or watchdog expired." : ex.Message;
        }
        finally
        {
            try
            {
                if (closed) work.Remove();
                else failure += " Player shutdown uncertain. Retained " + work.Root;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or InvalidOperationException or System.Security.SecurityException)
            {
                failure += $" Cleanup incomplete for {work.Root}. {ex.Message}";
            }
            try { await VerifyAsync(fixture, original.Sha256, CancellationToken.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failure += " Original fixture verification failed. " + ex.Message;
            }
        }
        var result = new
        {
            schemaVersion = 1,
            scenario = "moono-pickups",
            stop,
            passed,
            failure,
            inconclusive,
            work.Evidence,
            status = failure != null ? "failed" : inconclusive != null ? "inconclusive" : stop == "reload" ? "passed" : "partial"
        };
        Write(Path.Combine(work.Evidence, "result.json"), result);
        await output.WriteLineAsync(JsonSerializer.Serialize(result, RetailPlayerJson.Options));
        return failure == null && inconclusive == null ? 0 : (int)PipelineExitCode.BuildOrTestFailed;
    }

    private static ProcessStartInfo Launch(MoonoPickupWorkspace work, string game, string log, bool warning)
    {
        var start = new ProcessStartInfo(work.Executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(work.Executable)!
        };
        foreach (var arg in new[] { "--game", game, "--run-home", work.Home, "--launcher", "off", "--no-forward",
                     "--splash", "none", "-screen-fullscreen", "0", "-screen-width", "1440", "-screen-height", "900",
                     "--max-frame-rate", "40", "--log", log, "--frames", "7200" })
            start.ArgumentList.Add(arg);
        if (warning)
            foreach (int frame in new[] { 1200, 1800 })
            {
                start.ArgumentList.Add("--capture");
                start.ArgumentList.Add(frame + ":" + Path.Combine(Path.GetDirectoryName(log)!, $"warning-{frame}.png"));
            }
        return start;
    }

    private static async Task<JsonElement> ExchangeAsync(Process player, MoonoPickupWorkspace work, SmokePipe pipe,
        int session, DateTime armed, string attempt, string nonce, string stage, string fixtureSha256, string evidence, CancellationToken token)
    {
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task<JsonElement> ReceiveAsync()
        {
            using var peer = await pipe.AcceptPlayerAsync(work.Executable, session, armed, connected.Token);
            if (peer.Id != player.Id) throw new InvalidDataException("The QA peer is not this attempt's Moono process.");
            await pipe.SendAsync(new { schemaVersion = 1, kind = "moono-start", attemptId = attempt, nonce, stage, fixtureSha256 }, connected.Token);
            return await pipe.ReceiveAsync(attempt, nonce, "moono-result", connected.Token);
        }
        var report = ReceiveAsync();
        if (await Task.WhenAny(report, player.WaitForExitAsync(token)) != report) await connected.CancelAsync();
        try
        {
            var frame = await report;
            try { await pipe.SendAsync(new { schemaVersion = 1, kind = "moono-quit", attemptId = attempt, nonce }, token); }
            finally { Write(Path.Combine(evidence, "report.json"), frame); }
            return frame;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && player.HasExited)
        {
            throw new InvalidDataException($"Moono exited before the {stage} report. Inspect the player log.");
        }
    }
}
