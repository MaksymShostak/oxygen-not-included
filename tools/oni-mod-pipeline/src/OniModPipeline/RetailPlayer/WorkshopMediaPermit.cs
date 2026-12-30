using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind the private scene to the exact recovery revision. Earlier protocols are recovery-only.</summary>
internal sealed record WorkshopMediaPermit(string AttemptId, string InventorySha256, string Nonce, string FixtureSha256,
    int HostProcessId, long HostStartedMs, int SessionId, DateTime DeadlineUtc)
{
    public string State => "armed";
    public string Scenario => "workshop-media";
    internal const string FixtureId = "blueprints-delivery";
    internal const string RocketFixtureId = "proto-current";
    internal static string FixtureFor(int protocol) => protocol == 6 ? RocketFixtureId : FixtureId;
    public string Scene => MediaProtocol switch
    {
        7 => "blueprints-construction", 6 => "proto-rocket", 5 => "blueprints-haul", 4 => "blueprints-cold", _ => FixtureId
    };
    public string ProfileScope => "shared-profile-workshop-media";
    public string PlayerMode => "windowed";
    public int MediaProtocol { get; init; } = 3;

    // Recovery must recognize even expired permits whose original host no longer exists.
    internal bool IsBoundTo(string attempt, string sha) =>
        AttemptId == attempt && InventorySha256 == sha && RetailAcceptanceProof.IsHash(Nonce) &&
        RetailAcceptanceProof.IsHash(FixtureSha256) && HostProcessId > 0 && HostStartedMs > 0 && SessionId >= 0 &&
        DeadlineUtc.Kind == DateTimeKind.Utc && MediaProtocol is >= 1 and <= 7;

    internal object Identify() => new
    {
        schemaVersion = 1, kind = "media-identify", step = 1, mediaProtocol = MediaProtocol, scenario = Scenario,
        scene = Scene, profileScope = ProfileScope, playerMode = PlayerMode, attemptId = AttemptId,
        nonce = Nonce, fixtureSha256 = FixtureSha256
    };

    internal WorkshopMediaScene VerifyIdentity(JsonElement frame, SmokeRuntimeIdentity expected, int pid)
    {
        if (MediaProtocol is < 3 or > 7 || DateTime.UtcNow >= DeadlineUtc || expected.Isolated || expected.PlayerMode != PlayerMode ||
            !SmokeEvidence.IsExpectedFrame(frame, AttemptId, Nonce, "media-identity") ||
            !frame.TryGetProperty("mediaProtocol", out var protocol) || protocol.ValueKind != JsonValueKind.Number ||
            !protocol.TryGetInt32(out int version) || version != MediaProtocol ||
            !frame.TryGetProperty("step", out var step) || step.ValueKind != JsonValueKind.Number ||
            !step.TryGetInt32(out int number) || number != 2 ||
            SmokeEvidence.Text(frame, "scenario") != Scenario || SmokeEvidence.Text(frame, "scene") != Scene ||
            SmokeEvidence.Text(frame, "profileScope") != ProfileScope || SmokeEvidence.Text(frame, "playerMode") != PlayerMode ||
            SmokeEvidence.Text(frame, "fixtureSha256") != FixtureSha256 || !BatchQualification.HasSwitchObservations(frame) ||
            string.IsNullOrWhiteSpace(SmokeEvidence.Text(frame, "graphicsDevice")) || SmokeEvidence.Text(frame, "graphicsDevice") == "Null" ||
            frame.EnumerateObject().Any(field => !IdentityFields.Contains(field.Name)))
            throw new InvalidDataException("Unexpected workshop media identity reply.");

        expected.Verify(frame, pid);
        var dlc = frame.GetProperty("activeDlc").EnumerateArray().Select(d => d.GetString()!).ToArray();
        string[] required = ["EXPANSION1_ID", "DLC2_ID", "DLC3_ID", "DLC4_ID", "DLC5_ID"];
        if (frame.GetProperty("activeMods").GetArrayLength() != 2 ||
            dlc.Distinct().Count() != dlc.Length ||
            !required.ToHashSet().SetEquals(dlc.Where(d => d is not ("COSMETIC1_ID" or "COSMETIC2_ID"))) ||
            frame.GetProperty("modules").EnumerateArray().Any(module =>
                !module.TryGetProperty("local", out var local) || local.ValueKind != JsonValueKind.True ||
                !module.TryGetProperty("executing", out var executing) ||
                executing.ValueKind != (SmokeEvidence.Text(module, "id") == SmokeWorkspace.CompanionId ? JsonValueKind.True : JsonValueKind.False)))
            throw new InvalidDataException("Unexpected workshop media modules or active DLC.");
        return new(this);
    }

    private static readonly HashSet<string> IdentityFields =
    [
        "schemaVersion", "kind", "step", "mediaProtocol", "scenario", "scene", "profileScope", "playerMode", "attemptId",
        "nonce", "fixtureSha256", "processId", "privateHistoryProtocol", "gameBuild", "gameSha256", "kleiRoot", "modsRoot",
        "persistentData", "logPath", "batch", "batchSwitch", "noGraphicsSwitch", "graphicsDevice", "displayMode",
        "activeDlc", "steamCloudEnabled", "activeMods", "modules"
    ];
}

/// <summary>Private capture facts pending independent pixel inspection and profile reconciliation.</summary>
internal sealed record WorkshopStillResult(string AttemptId, string FixtureSha256, string ProductSha256,
    string ContentDigest, string CompanionSha256, int GameBuild, string GameSha256, string[] ActiveDlc,
    long ClockFrequency, WorkshopMediaScene.Take Colony, WorkshopStillRecorder.Pair Stills);

internal sealed partial class RetailAttemptLease
{
    internal sealed partial class MediaRecovery
    {
        // The exact published permit remains necessary for retry even after local permission is spent.
        private WorkshopMediaPermit? armed;
        private readonly Lock permitGate = new();
        private CancellationTokenSource? authorization;
        private CancellationTokenSource? expiryWait;
        private bool disposing;
        private readonly List<FileStream> heldRecoveryFiles = [];
        private LocalDirectories? heldLocalDirectories;
        private DateTime armedUtc;
        private bool listening;

        /// <summary>Freeze staging and arm one authenticated rehearsal of the selected delivery fixture.</summary>
        internal WorkshopMediaPermit ArmMedia(RetailFixtureManifest.Fixture fixture, FileDigest source, DateTime deadline,
            bool coldRoom = false, bool haul = false, bool rocket = false, bool construction = false)
        {
            if (haul && !coldRoom) throw new InvalidDataException("A Dirt haul requires the cold room.");
            if (rocket && construction || (rocket || construction) && coldRoom)
                throw new InvalidDataException("Select only one Workshop scene.");
            int protocol = rocket ? 6 : construction ? 7 : haul ? 5 : coldRoom ? 4 : 3;
            lock (permitGate) return PublishPermit(fixture, source, deadline, protocol);
        }

        private WorkshopMediaPermit PublishPermit(RetailFixtureManifest.Fixture fixture, FileDigest source, DateTime deadline, int protocol)
        {
            if ((!canStage && requirePrepared == null) || armed != null) throw new InvalidOperationException("Only a fresh media owner can arm once.");
            if (fixture.Id != WorkshopMediaPermit.FixtureFor(protocol) || !RetailAcceptanceProof.IsHash(fixture.Sha256) ||
                fixture.Sha256 != source.Sha256 || fixture.Bytes <= 0 || fixture.Bytes != source.ByteLength ||
                deadline.Kind != DateTimeKind.Utc || deadline <= DateTime.UtcNow)
                throw new InvalidDataException("Expected the verified delivery fixture and a future UTC deadline.");
            using var host = Process.GetCurrentProcess();
            var permit = new WorkshopMediaPermit(AttemptId, digest, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
                source.Sha256, host.Id, new DateTimeOffset(host.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(), host.SessionId, deadline)
                { MediaProtocol = protocol };
            var rows = Load();
            Verify(rows, staged: true);
            RequireSelected(rows, fixture, source, protocol);
            canStage = false;
            var recheck = requirePrepared;
            requirePrepared = null;
            try
            {
                // The player may write profile files. Local modules, receipt and recovery evidence stay pinned.
                heldRecoveryFiles.Add(OpenInventory(digest));
                heldLocalDirectories = PinLocal(rows.Local, heldRecoveryFiles, staged: true);
                foreach (var row in rows.Files)
                    if (row.Backup != null) heldRecoveryFiles.Add(OpenVerifiedBackup(row));
                lease.PublishRecord(Registration(digest, permit), () =>
                {
                    requireClosed();
                    Verify(RequireRecoveryFiles(), staged: true);
                    recheck?.Invoke();
                    armedUtc = DateTime.UtcNow;
                    if (armedUtc >= deadline) throw new InvalidDataException("Media permit expired before publication.");
                });
                armed = permit;
                RequireRecoveryFiles();
                authorization = new();
                return permit;
            }
            catch
            {
                RevokeMedia();
                throw;
            }
        }

        /// <summary>Recheck the current registration, pinned locations and unpinnable absences at each authorization boundary.</summary>
        private Inventory RequireRecoveryFiles()
        {
            if (heldRecoveryFiles.Count == 0) throw new InvalidDataException("Media recovery files were released.");
            RequireBoundPath(lease.writer);
            foreach (var file in heldRecoveryFiles) RequireBoundPath(file);
            var rows = Load();
            if (rows.Rehearsal != null) RequireSavePins(rows.Rehearsal);
            if (rows.Local != null) RequireLocalTree(rows.Local);
            foreach (var row in rows.Files)
                if (row.Backup == null) RequireAbsent(BackupPath(row.Role));
            return rows;
        }

        /// <summary>Remove authorization even while a player is open. Leave all recovery data registered.</summary>
        internal void RevokeMedia()
        {
            lock (permitGate)
            {
                if (!lease.writer.CanWrite) return;
                var previous = authorization;
                authorization = null;
                try
                {
                    previous?.Cancel();
                    if (armed != null)
                    {
                        lease.PublishRecord(Registration(digest), () =>
                        {
                            if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
                        });
                        armed = null;
                    }
                }
                catch
                {
                    // The armed record may still authorize a player. Keep the writer and pins rooted
                    // even if Dispose throws and its caller drops the last reference to this owner.
                    if (armed != null && heldRecoveryFiles.Count != 0 && expiryWait == null)
                    {
                        expiryWait = new();
                        _ = ReleaseAtExpiryAsync(armed.DeadlineUtc, expiryWait.Token);
                    }
                    throw;
                }
                finally { previous?.Dispose(); }
                expiryWait?.Cancel();
                expiryWait?.Dispose();
                expiryWait = null;
                ReleaseRecoveryFiles();
                if (disposing)
                {
                    ReleaseSaves();
                    lease.Dispose();
                }
            }
        }

        private void ReleaseRecoveryFiles()
        {
            foreach (var file in heldRecoveryFiles) file.Dispose();
            heldRecoveryFiles.Clear();
            heldLocalDirectories?.Dispose();
            heldLocalDirectories = null;
        }

        /// <summary>After a failed revoke, end custody at the peer's UTC cutoff without changing recovery evidence.</summary>
        private async Task ReleaseAtExpiryAsync(DateTime deadline, CancellationToken retry)
        {
            while (true)
            {
                TimeSpan remaining;
                lock (permitGate)
                {
                    if (retry.IsCancellationRequested) return;
                    remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        ReleaseRecoveryFiles();
                        ReleaseSaves();
                        lease.Dispose();
                        expiryWait!.Dispose();
                        expiryWait = null;
                        return;
                    }
                }
                // Recheck wall time after waking, including after clock adjustments.
                await Task.Delay((int)Math.Clamp(remaining.TotalMilliseconds, 1, 60000), retry).ConfigureAwait(false);
            }
        }

        private T WithPermit<T>(WorkshopMediaPermit permit, CancellationToken allowed, Func<T> start)
        {
            lock (permitGate)
            {
                allowed.ThrowIfCancellationRequested();
                if (authorization == null || armed != permit || DateTime.UtcNow >= permit.DeadlineUtc)
                    throw new InvalidDataException("Media authorization ended.");
                RequireRecoveryFiles();
                allowed.ThrowIfCancellationRequested();
                if (DateTime.UtcNow >= permit.DeadlineUtc) throw new InvalidDataException("Media permit expired.");
                return start();
            }
        }

        internal sealed class CaptureCommands(MediaRecovery owner, WorkshopMediaPermit permit,
            WorkshopPermitLifetime lifetime, WorkshopCaptureLifetime capture, WorkshopMediaChild.Custody custody, Action requireCurrent,
            Action requirePlayerAndSaves, Func<object, CancellationToken, Task> send)
        {
            internal WorkshopCaptureLifetime Capture => capture;
            internal WorkshopMediaChild.Custody Custody => custody;
            internal WorkshopMotionRecorder? Motion { get; set; }

            // Serialize only the synchronous commitment. A started peer must always reach its drain,
            // even if revocation wins immediately after the gate opens.
            private T RecorderEffect<T>(Func<T> commit) => owner.WithPermit(permit, lifetime.Work, () =>
            {
                requirePlayerAndSaves();
                capture.Check();
                requireCurrent();
                capture.Check();
                Motion?.RequireRecording();
                return commit();
            });

            internal FileStream ReserveOutput(string path) => RecorderEffect(() => WorkshopStillRecorder.Reserve(path));

            internal void StartRecorder(Func<bool> start)
            {
                if (!RecorderEffect(start)) throw new InvalidOperationException("Workshop recorder did not start.");
            }

            internal Task Dispatch(Func<Action, object> command, int step = 3) => owner.WithPermit(permit, lifetime.Work, () =>
            {
                requirePlayerAndSaves();
                capture.Check();
                requireCurrent();
                // Keep the idle phase through the last check. From send entry the write is indeterminate.
                var message = command(() =>
                {
                    capture.Check();
                    Motion?.Mark(step);
                });
                return send(message, capture.Token);
            });

            internal T Settle<T>(Func<T> accept) => owner.WithPermit(permit, lifetime.Exit, () =>
            {
                // A complete reply advances the peer's quit step even if capture was cancelled in flight.
                var result = accept();
                capture.Check();
                requireCurrent();
                capture.Check();
                return result;
            });
        }

        internal Task<T> WithRevocationAsync<T>(Func<WorkshopMediaChild.Custody, Task<T>> work)
        {
            var custody = new WorkshopMediaChild.Custody();
            return custody.WithCleanupAsync(() => work(custody), () =>
            {
                RevokeMedia();
                return ValueTask.CompletedTask;
            });
        }

        private bool launchPending;
        private bool authenticatedPeerExited;
        private bool recorderPending;

        internal static void ReportUnresolvedChildren(Exception failure, TextWriter progress, ref bool pending)
        {
            IEnumerable<Exception> failures = failure is AggregateException group ? group.Flatten().InnerExceptions : [failure];
            foreach (var child in failures.OfType<WorkshopMediaChild.UnresolvedException>())
            {
                // Automatic reconciliation can replace the original exception. Preserve the identity first.
                pending = true;
                progress.WriteLine(child.Message);
                progress.Flush();
            }
        }

        internal async Task<WorkshopStillResult> RunPlayerAsync(WorkshopMediaInputs inputs, WorkshopMediaProfile profile,
            WorkshopMediaOutput output, TextWriter progress, CancellationToken token, bool proofOfConcept = false,
            WorkshopMotionRecorder.Pin? movie = null)
        {
            var context = RehearsalContext ?? throw new InvalidOperationException("Prepare the rehearsal before launch.");
            try
            {
                return await RehearseMediaAsync(inputs, context.Recorder, context.Destination, token, Launch, progress,
                    output, proofOfConcept, movie).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                ReportUnresolvedChildren(failure, progress, ref recorderPending);
                throw;
            }

            void Launch(CancellationToken work)
            {
                if (output.DirectoryPath != context.Destination)
                    throw new InvalidOperationException("A prepared rehearsal and its reserved output are required.");
                Verify(Load(), staged: true);
                output.RequireCurrent();
                WorkshopStillRecorder.RequireDestination(context.Recorder, context.Destination);
                RetailStartup.Verify(Path.GetDirectoryName(context.Player)!, paths.KleiRoot);
                RequireAbsent(RehearsalLogPath);
                RequireSession(profile, context.Player, context.Steam, context.Session);
                var start = RetailLaunch.Select(context.Player, RehearsalLogPath, profile.Installations, "windowed").Start;
                if (start.FileName != context.Steam) throw new InvalidDataException("Steam launch owner changed.");
                if (context.Windowed1080p)
                {
                    start.ArgumentList.Add("-screen-width");
                    start.ArgumentList.Add("1920");
                    start.ArgumentList.Add("-screen-height");
                    start.ArgumentList.Add("1080");
                }
                work.ThrowIfCancellationRequested();
                if (DateTime.UtcNow >= armed!.DeadlineUtc) throw new InvalidDataException("Media permit expired.");
                // Steam can forward the request and immediately exit. Only the authenticated player settles it.
                launchPending = true;
                using var launcher = Process.Start(start) ?? throw new InvalidOperationException("Steam launch failed.");
            }
        }

        internal Task<WorkshopStillResult> RehearseMediaAsync(WorkshopMediaInputs inputs,
            string recorderDirectory, string attemptDirectory, CancellationToken token) =>
            RehearseMediaAsync(inputs, recorderDirectory, attemptDirectory, token, null, TextWriter.Null, null);

        /// <summary>Listen before launch. Pin both saves through peer exit. Never remove even a partial copy.</summary>
        private async Task<WorkshopStillResult> RehearseMediaAsync(WorkshopMediaInputs inputs,
            string recorderDirectory, string attemptDirectory, CancellationToken token, Action<CancellationToken>? launch,
            TextWriter progress, WorkshopMediaOutput? output, bool proofOfConcept = false, WorkshopMotionRecorder.Pin? movie = null)
        {
            void Report(string message)
            {
                progress.WriteLine(message);
                progress.Flush();
            }

            WorkshopMediaPermit permit;
            CancellationToken revoked;
            lock (permitGate)
            {
                if (authorization == null || armed == null) throw new InvalidOperationException("No armed media permit.");
                if (listening) throw new InvalidOperationException("Media identity already requested.");
                listening = true;
                permit = armed;
                revoked = authorization.Token;
            }
            return await WithRevocationAsync(RehearseAsync).ConfigureAwait(false);

            async Task<WorkshopStillResult> RehearseAsync(WorkshopMediaChild.Custody custody)
            {
                token.ThrowIfCancellationRequested();
                long started = Stopwatch.GetTimestamp();
                var remaining = permit.DeadlineUtc - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || permit.MediaProtocol >= 4 && !proofOfConcept ||
                    movie != null && permit.MediaProtocol != 5 ||
                    inputs.Delivery.Id != WorkshopMediaPermit.FixtureFor(permit.MediaProtocol) ||
                    inputs.Delivery.Sha256 != permit.FixtureSha256 || inputs.Sources.Fixture.Sha256 != permit.FixtureSha256 ||
                    inputs.Delivery.Bytes != inputs.Sources.Fixture.ByteLength)
                    throw new InvalidDataException("Expired or mismatched media permit.");
                using var lifetime = new WorkshopPermitLifetime(token, revoked, remaining);
                lifetime.Work.ThrowIfCancellationRequested();
                // Serialize the start of each effect with revocation. In-flight pipe I/O also observes cancellation.
                T Authorized<T>(Func<T> start, bool exiting = false) =>
                    WithPermit(permit, exiting ? lifetime.Exit : lifetime.Work, start);
                var fixture = inputs.Sources.Fixture;
                SmokeWorkspace.CheckPath(fixture.Path);
                using var source = File.OpenRead(fixture.Path);
                var original = MediaFileStamp.Read(source, fixture.Path);
                if (source.Length != fixture.ByteLength || original.Sha256.ToLowerInvariant() != permit.FixtureSha256)
                    throw new InvalidDataException("The selected source changed before rehearsal.");
                string copyPath = CopyPath;
                var binding = Authorized(() => Load().Rehearsal);
                if (binding != null && (binding.Original != original || binding.Source != fixture ||
                    binding.Fixture != inputs.Delivery || binding.Candidate != inputs.Candidate ||
                    binding.CandidateDirectory != inputs.Sources.Candidate.Layout.CandidateDirectory ||
                    binding.CompanionBundle != inputs.CompanionBundle || binding.CompanionSha256 != inputs.CompanionSha256 ||
                    binding.Player != inputs.Player || binding.Log != RehearsalLogPath || binding.Session != permit.SessionId ||
                    binding.Recorder != recorderDirectory || binding.Destination != attemptDirectory))
                    throw new InvalidDataException("Rehearsal inputs do not match this attempt.");
                string outcomePath = Path.Combine(root, "scene-outcome");
                if (MediaFileStamp.Inspect(outcomePath) != null)
                    throw new InvalidDataException("A fresh media outcome file is required.");
                source.Position = 0;
                var created = binding?.Copy ?? Authorized(() => WritePrivate(copyPath, source, () =>
                {
                    lifetime.Work.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow >= permit.DeadlineUtc)
                        throw new InvalidDataException("Media authorization ended before save creation.");
                }));
                using var copy = File.OpenRead(copyPath);
                if (created.Sha256 != original.Sha256 || created.Identity == original.Identity ||
                    MediaFileStamp.Read(copy, copyPath) != created)
                    throw new InvalidDataException("Unexpected private media copy.");
                using var pipe = Authorized(() => new SmokePipe("OniPlayerTests.v1." + AttemptId));
                if (launch != null)
                {
                    Report("Starting windowed ONI through Steam.");
                    Authorized(() => { launch(lifetime.Work); return true; });
                }
                Report("Waiting for ONI authentication.");
                using var player = await Authorized(() =>
                    pipe.AcceptPlayerAsync(inputs.Player, permit.SessionId, armedUtc, lifetime.Work)).ConfigureAwait(false);
                await Authorized(() =>
                {
                    if (player.HasExited) throw new InvalidDataException("Player exited before identification.");
                    return pipe.SendAsync(permit.Identify(), lifetime.Work);
                }).ConfigureAwait(false);
                Task<JsonElement> Receive(string kind, CancellationToken cancellation) => Authorized(() =>
                    pipe.ReceiveAsync(AttemptId, permit.Nonce, kind, cancellation));
                var frame = await Receive("media-identity", lifetime.Work).ConfigureAwait(false);
                var product = inputs.Sources.Candidate;
                await SmokeWorkspace.VerifyTreeAsync(paths.ProductDirectory, product.RuntimeFiles,
                    SmokeWorkspace.ProductMarker(product), lifetime.Work).ConfigureAwait(false);
                await SmokeWorkspace.VerifyTreeAsync(paths.CompanionDirectory, inputs.CompanionFiles, null, lifetime.Work).ConfigureAwait(false);
                var expected = new SmokeRuntimeIdentity(inputs.Candidate.BuildReferenceSha256, paths.KleiRoot, paths.PersistentData,
                    Path.Combine(root, "Player.log"), false, paths.ProductDirectory, inputs.Candidate.ProductSha256,
                    paths.CompanionDirectory, inputs.CompanionSha256);
                var scene = Authorized(() => permit.VerifyIdentity(frame, expected, player.Id));
                DateTimeOffset playerStarted = player.StartTime.ToUniversalTime();
                Report($"Authenticated ONI process {player.Id}.");
                void RequirePlayerAndSaves()
                {
                    if (player.HasExited || DateTime.UtcNow >= permit.DeadlineUtc ||
                        MediaFileStamp.RequireIdentity(source, fixture.Path) != original.Identity ||
                        MediaFileStamp.RequireIdentity(copy, copyPath) != created.Identity)
                        throw new InvalidDataException("Media authorization ended.");
                }
                async Task<WorkshopMediaScene.Take?> QuitAsync(bool captured)
                {
                    Report("Requesting ONI exit.");
                    DateTimeOffset requested = default;
                    await Authorized(() =>
                    {
                        RequirePlayerAndSaves();
                        var message = scene.Quit();
                        lifetime.Exit.ThrowIfCancellationRequested();
                        if (DateTime.UtcNow >= permit.DeadlineUtc) throw new InvalidDataException("Media permit expired.");
                        requested = DateTimeOffset.UtcNow;
                        return pipe.SendAsync(message, lifetime.Exit);
                    }, exiting: true).ConfigureAwait(false);
                    var detached = await Authorized(() => pipe.ReceiveAsync(AttemptId, permit.Nonce,
                        "media-detached", lifetime.Exit), exiting: true).ConfigureAwait(false);
                    await Authorized(() =>
                    {
                        scene.AcceptDetached(detached);
                        return player.WaitForExitAsync(lifetime.Exit);
                    }, exiting: true).ConfigureAwait(false);
                    var exited = DateTimeOffset.UtcNow;
                    authenticatedPeerExited = true;
                    launchPending = false;
                    Report($"ONI exited with code {player.ExitCode}.");
                    var quit = captured && player.ExitCode == UnityShutdownFault.AccessViolation
                        ? new WorkshopMediaScene.MediaQuit(player.Id, playerStarted, frame.GetProperty("gameBuild").GetInt32(),
                            inputs.Candidate.BuildReferenceSha256, requested, exited) : null;
                    var fault = quit == null ? null : UnityShutdownFault.ObserveMedia(quit);
                    return Authorized(() =>
                    {
                        var take = scene.VerifyExit(player.ExitCode, MediaFileStamp.Inspect(outcomePath)?.Sha256, quit, fault);
                        if (MediaFileStamp.Read(source, fixture.Path) != original || MediaFileStamp.Read(copy, copyPath) != created)
                            throw new InvalidDataException("Media save identity changed before exit.");
                        return take;
                    }, exiting: true);
                }

                WorkshopStillRecorder.RequireDestination(recorderDirectory, attemptDirectory);
                foreach (string protectedRoot in new[] { paths.KleiRoot, paths.PersistentData, paths.LeaseRoot,
                    product.Layout.CandidateDirectory, inputs.CompanionBundle, Path.GetDirectoryName(inputs.Player)! })
                    if (SmokeWorkspace.Within(attemptDirectory, protectedRoot) || SmokeWorkspace.Within(protectedRoot, attemptDirectory))
                        throw new InvalidDataException("Workshop output overlaps a protected location.");

                async Task LoadAsync(CaptureCommands commands)
                {
                    Report("Loading the private colony copy.");
                    await commands.Dispatch(scene.Load).ConfigureAwait(false);
                    var held = await Receive("media-held", commands.Capture.Token).ConfigureAwait(false);
                    commands.Settle(() => { scene.AcceptHeld(held); return scene; });
                }

                async Task LoadProofAsync()
                {
                    // The authenticated Process owns this handle through exit. Loading can replace
                    // transient windows, but must never replace the peer or leave the active desktop.
                    string? loss = null;
                    WorkshopCaptureLifetime? guard = null;
                    try
                    {
                        var handle = player.SafeHandle;
                        var peer = new WorkshopWindowLifetime.Peer((uint)player.Id,
                            player.StartTime.ToUniversalTime().ToFileTimeUtc(), (uint)permit.SessionId);
                        bool Connected()
                        {
                            try
                            {
                                if (WorkshopMediaWindow.ReadPeer(handle, peer.ProcessId) != peer)
                                    throw new InvalidDataException("Player identity changed during load.");
                            }
                            catch { Interlocked.CompareExchange(ref loss, "player-identity", null); return false; }
                            try { WorkshopDesktop.RequireVisible(permit.SessionId); }
                            catch { Interlocked.CompareExchange(ref loss, "desktop-visibility", null); return false; }
                            if (pipe.IsPeerConnected()) return true;
                            Interlocked.CompareExchange(ref loss, "peer-disconnected", null);
                            return false;
                        }
                        guard = new WorkshopCaptureLifetime(lifetime.Work, default, Connected,
                            permit.DeadlineUtc, remaining - Stopwatch.GetElapsedTime(started));
                        void RequireCurrent()
                        {
                            RequirePlayerAndSaves();
                            output!.RequireCurrent();
                        }
                        await LoadAsync(new(this, permit, lifetime, guard, custody, RequireCurrent,
                            RequirePlayerAndSaves, pipe.SendAsync)).ConfigureAwait(false);
                        // Let the held scene settle before the sole window binding, within the load budget.
                        await Task.Delay(TimeSpan.FromSeconds(2), guard.Token).ConfigureAwait(false);
                        Authorized(() =>
                        {
                            guard.Check();
                            RequireCurrent();
                            guard.Check();
                            return true;
                        });
                    }
                    catch (Exception error)
                    {
                        try
                        {
                            var reason = Volatile.Read(ref loss) ?? (token.IsCancellationRequested ? "caller-cancelled" :
                                revoked.IsCancellationRequested ? "permit-revoked" :
                                guard?.Token.IsCancellationRequested == true || error is TimeoutException ? "load-timeout" : "load");
                            Report($"Workshop load failed ({reason}, {error.GetType().Name}).");
                        }
                        catch { /* Preserve the original failure. */ }
                        throw;
                    }
                    finally
                    {
                        if (guard != null) await guard.DisposeAsync().ConfigureAwait(false);
                    }
                    // A final observer tick racing settlement can still have refused the load.
                    if (loss != null) throw new InvalidDataException($"Workshop load failed ({loss}).");
                }

                async Task<WorkshopStillRecorder.Pair> ObserveAsync(WorkshopMediaWindow window)
                {
                    var capture = new WorkshopCaptureLifetime(lifetime.Work, window.Lost,
                        pipe.IsPeerConnected, permit.DeadlineUtc, remaining - Stopwatch.GetElapsedTime(started));
                    return await custody.WithCleanupAsync(async () =>
                    {
                        try { return await RecordAsync(window, capture).ConfigureAwait(false); }
                        catch (Exception error)
                        {
                            // Sample before teardown cancels the observers and recovery can replace the error.
                            try
                            {
                                var reason = window.LossReason ?? (token.IsCancellationRequested ? "caller-cancelled" :
                                    revoked.IsCancellationRequested ? "permit-revoked" : !pipe.IsPeerConnected() ?
                                    "peer-disconnected" : capture.Token.IsCancellationRequested ? "capture-timeout" : "capture");
                                Report($"Workshop capture failed ({reason}, {error.GetType().Name}).");
                                if (error is WorkshopMotionRecorder.SpaceException space) Report(space.Message);
                            }
                            catch { /* Diagnostics must never replace the capture failure. */ }
                            throw;
                        }
                    }, capture.DisposeAsync).ConfigureAwait(false);
                }

                async Task<WorkshopStillRecorder.Pair> RecordAsync(WorkshopMediaWindow window, WorkshopCaptureLifetime capture)
                {
                    void RequireCurrent()
                    {
                        window.RequireCurrent();
                        output?.RequireCurrent();
                    }

                    var commands = new CaptureCommands(this, permit, lifetime, capture, custody, RequireCurrent,
                        RequirePlayerAndSaves, pipe.SendAsync);
                    if (!proofOfConcept) await LoadAsync(commands).ConfigureAwait(false);

                    async Task<WorkshopBinEvidence> ViewAsync(Func<Action, object> command, int step)
                    {
                        await commands.Dispatch(command, step).ConfigureAwait(false);
                        var view = await Receive("media-view", capture.Token).ConfigureAwait(false);
                        var result = commands.Settle(() => scene.AcceptView(view, window.Width, window.Height));
                        commands.Motion?.Mark(view.GetProperty("step").GetInt32());
                        return result;
                    }

                    async Task AdvanceHaulAsync(int step)
                    {
                        await commands.Dispatch(scene.AdvanceHaul, step).ConfigureAwait(false);
                        var reply = await Receive("media-haul-view", capture.Token).ConfigureAwait(false);
                        var sample = commands.Settle(() => scene.AcceptHaul(reply));
                        commands.Motion?.Mark(sample.Step);
                    }

                    async Task HoldDeliveryAsync()
                    {
                        await ViewAsync(scene.Confirm, 11).ConfigureAwait(false);
                        Report("Waiting for cold Dirt delivery and native hot Dirt refusal.");
                        await AdvanceHaulAsync(13).ConfigureAwait(false);
                        Report("Capturing the paused hot Dirt hover.");
                    }

                    async Task ClearAsync()
                    {
                        Report("Clearing the upper limit and waiting for hot Dirt delivery.");
                        await AdvanceHaulAsync(17).ConfigureAwait(false);
                    }

                    async Task ConfirmDeliveryAsync()
                    {
                        await AdvanceHaulAsync(15).ConfigureAwait(false);
                        if (movie != null) await ClearAsync().ConfigureAwait(false);
                    }

                    bool haul = permit.MediaProtocol == 5;
                    if (proofOfConcept) Report(permit.MediaProtocol switch
                    {
                        6 => "Capturing the paused rocket cabin.",
                        7 => "Capturing the paused construction material picker.",
                        _ => "Capturing the paused colony before opening the bin."
                    });
                    var result = await WorkshopStillRecorder.CaptureAsync(window, recorderDirectory, attemptDirectory,
                        proofOfConcept, async () =>
                        {
                            if (proofOfConcept) Report("Verified the private colony still. Preparing the controls.");
                            var before = await ViewAsync(scene.Prepare, 5).ConfigureAwait(false);
                            Report("Capturing the before still.");
                            return before;
                        }, async () =>
                        {
                            // The recorder has flushed, reopened and decoded before.png and still pins it.
                            await ViewAsync(scene.Confirm, 7).ConfigureAwait(false);
                            await ViewAsync(scene.Prepare, 9).ConfigureAwait(false);
                            Report("Capturing the after still.");
                        }, commands, haul ? HoldDeliveryAsync : null, haul ? ConfirmDeliveryAsync : null, movie).ConfigureAwait(false);
                    if (!haul) await ViewAsync(scene.Confirm, 11).ConfigureAwait(false);
                    else if (movie == null) await ClearAsync().ConfigureAwait(false);
                    RequireCurrent();
                    capture.Check();
                    return result;
                }

                WorkshopStillRecorder.Pair pair;
                try
                {
                    if (proofOfConcept) await LoadProofAsync().ConfigureAwait(false);
                    var window = WorkshopMediaWindow.BindingDiagnostic.Bind(diagnostic => Authorized(() =>
                        new WorkshopMediaWindow(player, proofOfConcept, diagnostic)), proofOfConcept ? Report : null);
                    pair = await custody.WithCleanupAsync(() => ObserveAsync(window), () =>
                    {
                        window.Dispose();
                        return ValueTask.CompletedTask;
                    }).ConfigureAwait(false);
                }
                catch (Exception captureFailure) when (scene.CanQuit && !lifetime.Exit.IsCancellationRequested &&
                    !player.HasExited && pipe.IsPeerConnected())
                {
                    // A recorder failure never awards a take. The still-owned paused peer can nevertheless exit.
                    try { await QuitAsync(captured: false).ConfigureAwait(false); }
                    catch (Exception quitFailure) { throw new AggregateException(captureFailure, quitFailure); }
                    throw;
                }
                var colony = await QuitAsync(captured: true).ConfigureAwait(false) ??
                    throw new InvalidDataException("Incomplete workshop capture.");
                return Authorized(() =>
                {
                    movie?.RequireCurrent(pair.Movie);
                    foreach (var still in new WorkshopStillRecorder.IStill?[] { pair.Before, pair.After, pair.Scene, pair.Delivery })
                        if (still != null && MediaFileStamp.Inspect(Path.Combine(attemptDirectory, still.Name)) != still.Stamp)
                            throw new InvalidDataException("Workshop output changed before exit.");
                    lifetime.Work.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow >= permit.DeadlineUtc) throw new InvalidDataException("Media permit expired.");
                    return new WorkshopStillResult(AttemptId, permit.FixtureSha256, inputs.Candidate.ProductSha256,
                        inputs.Candidate.ContentDigest, inputs.CompanionSha256, frame.GetProperty("gameBuild").GetInt32(),
                        inputs.Candidate.BuildReferenceSha256, frame.GetProperty("activeDlc").EnumerateArray()
                            .Select(d => d.GetString()!).ToArray(), Stopwatch.Frequency, colony, pair);
                });
            }
        }
    }
}
