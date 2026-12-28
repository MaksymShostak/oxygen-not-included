using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using MaksymShostak.OniModPipeline.ContentIntegrity;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Bind the private scene to the exact recovery revision. Protocol one can only be revoked on recovery.</summary>
internal sealed record WorkshopMediaPermit(string AttemptId, string InventorySha256, string Nonce, string FixtureSha256,
    int HostProcessId, long HostStartedMs, int SessionId, DateTime DeadlineUtc)
{
    public string State => "armed";
    public string Scenario => "workshop-media";
    public string Scene => "blueprints-delivery";
    public string ProfileScope => "shared-profile-workshop-media";
    public string PlayerMode => "windowed";
    public int MediaProtocol { get; init; } = 2;

    // Recovery must recognize even expired permits whose original host no longer exists.
    internal bool IsBoundTo(string attempt, string sha) =>
        AttemptId == attempt && InventorySha256 == sha && RetailAcceptanceProof.IsHash(Nonce) &&
        RetailAcceptanceProof.IsHash(FixtureSha256) && HostProcessId > 0 && HostStartedMs > 0 && SessionId >= 0 &&
        DeadlineUtc.Kind == DateTimeKind.Utc && MediaProtocol is 1 or 2;

    internal object Identify() => new
    {
        schemaVersion = 1, kind = "media-identify", step = 1, mediaProtocol = MediaProtocol, scenario = Scenario,
        scene = Scene, profileScope = ProfileScope, playerMode = PlayerMode, attemptId = AttemptId,
        nonce = Nonce, fixtureSha256 = FixtureSha256
    };

    internal WorkshopMediaScene VerifyIdentity(JsonElement frame, SmokeRuntimeIdentity expected, int pid)
    {
        if (MediaProtocol != 2 || DateTime.UtcNow >= DeadlineUtc || expected.Isolated || expected.PlayerMode != PlayerMode ||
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
        private DateTime armedUtc;
        private bool listening;

        /// <summary>Freeze staging and arm one authenticated rehearsal of the selected delivery fixture.</summary>
        internal WorkshopMediaPermit ArmMedia(RetailFixtureManifest.Fixture fixture, FileDigest source, DateTime deadline)
        {
            lock (permitGate) return PublishPermit(fixture, source, deadline);
        }

        private WorkshopMediaPermit PublishPermit(RetailFixtureManifest.Fixture fixture, FileDigest source, DateTime deadline)
        {
            if (!canStage || armed != null) throw new InvalidOperationException("Only a fresh media owner can arm once.");
            if (fixture.Id != "blueprints-delivery" || !RetailAcceptanceProof.IsHash(fixture.Sha256) ||
                fixture.Sha256 != source.Sha256 || fixture.Bytes <= 0 || fixture.Bytes != source.ByteLength ||
                deadline.Kind != DateTimeKind.Utc || deadline <= DateTime.UtcNow)
                throw new InvalidDataException("Expected the verified delivery fixture and a future UTC deadline.");
            using var host = Process.GetCurrentProcess();
            var permit = new WorkshopMediaPermit(AttemptId, digest, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
                source.Sha256, host.Id, new DateTimeOffset(host.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(), host.SessionId, deadline);
            var rows = Load();
            Verify(rows, staged: true);
            canStage = false;
            try
            {
                // The player can write the profile. Only its recovery revision and backups stay immutable.
                heldRecoveryFiles.Add(OpenInventory(digest));
                foreach (var row in rows)
                    if (row.Backup != null) heldRecoveryFiles.Add(OpenVerifiedBackup(row));
                lease.PublishRecord(Registration(digest, permit), () =>
                {
                    requireClosed();
                    Verify(RequireRecoveryFiles(), staged: true);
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
        private Row[] RequireRecoveryFiles()
        {
            if (heldRecoveryFiles.Count == 0) throw new InvalidDataException("Media recovery files were released.");
            RequireBoundPath(lease.writer);
            foreach (var file in heldRecoveryFiles) RequireBoundPath(file);
            var rows = Load();
            foreach (var row in rows)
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
                if (disposing) lease.Dispose();
            }
        }

        private void ReleaseRecoveryFiles()
        {
            foreach (var file in heldRecoveryFiles) file.Dispose();
            heldRecoveryFiles.Clear();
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

        /// <summary>Listen before launch. Pin both saves through peer exit. Never remove even a partial copy.</summary>
        internal async Task RehearseMediaAsync(WorkshopMediaInputs inputs, CancellationToken token)
        {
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
            try
            {
                token.ThrowIfCancellationRequested();
                var remaining = permit.DeadlineUtc - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero || inputs.Delivery.Id != permit.Scene ||
                    inputs.Delivery.Sha256 != permit.FixtureSha256 || inputs.Sources.Fixture.Sha256 != permit.FixtureSha256 ||
                    inputs.Delivery.Bytes != inputs.Sources.Fixture.ByteLength)
                    throw new InvalidDataException("Expired or mismatched media permit.");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, revoked);
                timeout.CancelAfter(remaining);
                timeout.Token.ThrowIfCancellationRequested();
                // Serialize the start of each effect with revocation. In-flight pipe I/O also observes cancellation.
                T Authorized<T>(Func<T> start)
                {
                    lock (permitGate)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        if (authorization == null || armed != permit || DateTime.UtcNow >= permit.DeadlineUtc)
                            throw new InvalidDataException("Media authorization ended.");
                        RequireRecoveryFiles();
                        timeout.Token.ThrowIfCancellationRequested();
                        return start();
                    }
                }
                var fixture = inputs.Sources.Fixture;
                SmokeWorkspace.CheckPath(fixture.Path);
                using var source = File.OpenRead(fixture.Path);
                var original = MediaFileStamp.Read(source, fixture.Path);
                if (source.Length != fixture.ByteLength || original.Sha256.ToLowerInvariant() != permit.FixtureSha256)
                    throw new InvalidDataException("The selected source changed before rehearsal.");
                string copyPath = Path.Combine(paths.LeaseRoot, "attempts", AttemptId, "colony.sav");
                string outcomePath = Path.Combine(root, "scene-outcome");
                if (MediaFileStamp.Inspect(outcomePath) != null)
                    throw new InvalidDataException("A fresh media outcome file is required.");
                source.Position = 0;
                var created = Authorized(() => WritePrivate(copyPath, source, () =>
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow >= permit.DeadlineUtc)
                        throw new InvalidDataException("Media authorization ended before save creation.");
                }));
                using var copy = File.OpenRead(copyPath);
                if (created.Sha256 != original.Sha256 || created.Identity == original.Identity ||
                    MediaFileStamp.Read(copy, copyPath) != created)
                    throw new InvalidDataException("Unexpected private media copy.");
                using var pipe = Authorized(() => new SmokePipe("OniPlayerTests.v1." + AttemptId));
                using var player = await Authorized(() =>
                    pipe.AcceptPlayerAsync(inputs.Player, permit.SessionId, armedUtc, timeout.Token)).ConfigureAwait(false);
                await Authorized(() =>
                {
                    if (player.HasExited) throw new InvalidDataException("Player exited before identification.");
                    return pipe.SendAsync(permit.Identify(), timeout.Token);
                }).ConfigureAwait(false);
                Task<JsonElement> Receive(string kind) => Authorized(() =>
                    pipe.ReceiveAsync(AttemptId, permit.Nonce, kind, timeout.Token));
                var frame = await Receive("media-identity").ConfigureAwait(false);
                var product = inputs.Sources.Candidate;
                await SmokeWorkspace.VerifyTreeAsync(paths.ProductDirectory, product.RuntimeFiles,
                    SmokeWorkspace.ProductMarker(product), timeout.Token).ConfigureAwait(false);
                await SmokeWorkspace.VerifyTreeAsync(paths.CompanionDirectory, inputs.CompanionFiles, null, timeout.Token).ConfigureAwait(false);
                var expected = new SmokeRuntimeIdentity(inputs.Candidate.BuildReferenceSha256, paths.KleiRoot, paths.PersistentData,
                    Path.Combine(root, "Player.log"), false, paths.ProductDirectory, inputs.Candidate.ProductSha256,
                    paths.CompanionDirectory, inputs.CompanionSha256);
                var scene = Authorized(() => permit.VerifyIdentity(frame, expected, player.Id));
                Task SendCommand(Func<object> command) => Authorized(() =>
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (player.HasExited || DateTime.UtcNow >= permit.DeadlineUtc ||
                        MediaFileStamp.RequireIdentity(source, fixture.Path) != original.Identity ||
                        MediaFileStamp.RequireIdentity(copy, copyPath) != created.Identity)
                        throw new InvalidDataException("Media authorization ended.");
                    return pipe.SendAsync(command(), timeout.Token);
                });
                await SendCommand(scene.Load).ConfigureAwait(false);
                var held = await Receive("media-held").ConfigureAwait(false);
                await SendCommand(() =>
                {
                    scene.AcceptHeld(held);
                    return scene.Quit();
                }).ConfigureAwait(false);
                var detached = await Receive("media-detached").ConfigureAwait(false);
                await Authorized(() =>
                {
                    scene.AcceptDetached(detached);
                    return player.WaitForExitAsync(timeout.Token);
                }).ConfigureAwait(false);
                Authorized(() =>
                {
                    scene.VerifyExit(player.ExitCode, MediaFileStamp.Inspect(outcomePath)?.Sha256);
                    if (MediaFileStamp.Read(source, fixture.Path) != original || MediaFileStamp.Read(copy, copyPath) != created)
                        throw new InvalidDataException("Media save identity changed before exit.");
                    return true;
                });
            }
            finally { RevokeMedia(); }
        }
    }
}
