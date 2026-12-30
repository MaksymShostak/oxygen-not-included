using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal enum MediaFile { Registry, Options, Preferences, PlayerLog, PreviousLog }

/// <summary>Required results from the host's other recovery checks, collected under the same lease.</summary>
internal sealed record MediaSurfaceChecks(string AttemptId, bool LocalTrees, bool UnityPreferences,
    bool SavesAndHistory, bool ProcessesAndSteam);

internal sealed partial class RetailAttemptLease
{
    /// <summary>
    /// Single-owner file custody for one media attempt. Disposal revokes authorization and leaves recovery registered.
    /// Only the initial owner can explicitly arm a media handshake. Resumption permits restoration only.
    /// </summary>
    internal sealed partial class MediaRecovery : IDisposable
    {
        // Only Applied grants a single restoration attempt. Interrupted transitions can confirm
        // the baseline but cannot attribute even identical temporary bytes to this attempt.
        private enum Phase { Baseline, PendingStage, Applied, Restoring, Restored }
        private sealed record Row(MediaFile Role, string Path, MediaFileStamp? Original,
            MediaFileStamp? Backup, MediaFileStamp? Temporary, Phase State = Phase.Baseline);
        private sealed record Inventory(string AttemptId, RetailProfilePaths Profile, Row[] Files,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LocalPair? Local = null,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Preparing = null,
            [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RehearsalBinding? Rehearsal = null);

        private readonly RetailAttemptLease lease;
        private readonly Action requireClosed;
        private readonly RetailProfilePaths paths;
        private readonly string root;
        private string digest = "";
        private bool canStage;
        private bool resumedAttempt;
        private MediaFileStamp? restoredRegistry;
        private int? requestedCounter;
        private MediaFileStamp? acceptedPreferences;
        internal string AttemptId { get; }

        private MediaRecovery(RetailProfilePaths profile, string attempt, Action check, CancellationToken token = default)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            if (!Guid.TryParseExact(attempt, "N", out var guid) || guid.ToString("N") != attempt)
                throw new InvalidDataException("Invalid media attempt.");
            paths = profile;
            AttemptId = attempt;
            requireClosed = check;
            root = Path.Combine(profile.LeaseRoot, "attempts", attempt, "media");
            SmokeWorkspace.CheckPath(root);
            requireClosed();
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(profile.LeaseRoot);
            lease = new RetailAttemptLease(Path.Combine(profile.LeaseRoot, "profile.lock"));
        }

        private static void CheckPlayer()
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            using var host = Process.GetCurrentProcess();
            WindowsPlayerInventory.RequireClosed(host);
        }

        internal static MediaRecovery Begin() => Begin(RetailProfilePaths.Current(), CheckPlayer);
        internal static MediaRecovery Resume(string attempt) => Resume(RetailProfilePaths.Current(), attempt, CheckPlayer);

        /// <summary>Disposable profile seam. Verify every backup before publishing the obligation.</summary>
        internal static MediaRecovery Begin(RetailProfilePaths profile, Action check) => Begin(profile, check, null);

        internal static MediaRecovery BeginRehearsal(RetailProfilePaths profile, Action check, CancellationToken token = default) =>
            Begin(profile, check, true, token);

        private static MediaRecovery Begin(RetailProfilePaths profile, Action check, bool? preparing, CancellationToken token = default)
        {
            var guard = new MediaRecovery(profile, Guid.NewGuid().ToString("N"), check, token);
            try
            {
                guard.RequireIdleWriter();
                check();
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(guard.root);
                var rows = new Inventory(guard.AttemptId, profile,
                    Enum.GetValues<MediaFile>().Select(role => guard.Capture(role, token)).ToArray(), Preparing: preparing);
                guard.Verify(rows, staged: false);
                token.ThrowIfCancellationRequested();
                guard.Publish(rows);
                guard.canStage = preparing == null;
                guard.canPrepare = preparing == true;
                return guard;
            }
            catch { guard.lease.Dispose(); throw; }
        }

        /// <summary>Reopen only the registered inventory on the original profile. Never infer changes from current bytes.</summary>
        internal static MediaRecovery Resume(RetailProfilePaths profile, string attempt, Action check,
            string? restoredRegistrySha256 = null, int? acceptCurrentNextUniqueId = null)
        {
            var guard = new MediaRecovery(profile, attempt, check);
            try
            {
                check();
                guard.digest = guard.RegisteredDigest(resuming: true);
                var rows = guard.Load();
                if (restoredRegistrySha256 != null)
                {
                    if (guard.armed != null || rows.Rehearsal == null ||
                        rows.Files[(int)MediaFile.Registry].Original is not { } original ||
                        restoredRegistrySha256.Length != 64 || !restoredRegistrySha256.All(char.IsAsciiHexDigit))
                        throw new InvalidDataException("Expected a disarmed rehearsal and restored registry digest.");
                    guard.restoredRegistry = original with { Sha256 = restoredRegistrySha256.ToUpperInvariant() };
                }
                if (acceptCurrentNextUniqueId is int counter)
                {
                    var row = rows.Files[(int)MediaFile.Preferences];
                    if (guard.armed != null || rows.Rehearsal is not { Windowed1080p: true } binding ||
                        row.State is not (Phase.Applied or Phase.Restoring or Phase.Restored) ||
                        row.Original == null || row.Backup == null || row.Temporary == null ||
                        row.Temporary.Sha256 != binding.PreferencesDigest)
                        throw new InvalidDataException("Expected a disarmed 1080p rehearsal with staged preferences.");
                    guard.requestedCounter = counter;
                }
                guard.RevokeMedia();
                guard.resumedAttempt = true;
                return guard;
            }
            // A failed import must never republish an unverified registration during disposal.
            catch { guard.lease.Dispose(); throw; }
        }

        private string BackupPath(MediaFile role) => Path.Combine(root, role + ".bak");

        private void RequireIdleWriter()
        {
            using var record = lease.OpenRegistration();
            RequireMediaIdle(lease.writer, record);
        }

        private Row Capture(MediaFile role, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string path = paths.ProtectedFile(role);
            var original = MediaFileStamp.Inspect(path);
            if (original == null) return new(role, path, null, null, null);
            SmokeWorkspace.CheckPath(path);
            using var input = File.OpenRead(path);
            if (MediaFileStamp.Read(input, path) != original) throw new InvalidDataException("Baseline changed.");
            input.Position = 0;
            string backup = BackupPath(role);
            return new(role, path, original, WritePrivate(backup, input, token: token), null);
        }

        private static MediaFileStamp WritePrivate(string path, Stream source, Action? beforeCreate = null,
            CancellationToken token = default)
        {
            SmokeWorkspace.CheckPath(path);
            beforeCreate?.Invoke();
            token.ThrowIfCancellationRequested();
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            source.CopyTo(file);
            file.Flush(true);
            return MediaFileStamp.Read(file, path);
        }

        private object Registration(string sha, WorkshopMediaPermit? permit = null) => permit == null
            ? new { schemaVersion = 2, state = "media-recovery", attemptId = AttemptId, inventorySha256 = sha }
            : new { schemaVersion = 2, state = "media-recovery", attemptId = AttemptId, inventorySha256 = sha,
                mediaPermit = JsonSerializer.SerializeToElement(permit, RetailPlayerJson.Options) };

        private string RegisteredDigest(bool resuming = false)
        {
            ObjectDisposedException.ThrowIf(!lease.writer.CanWrite, this);
            using var file = lease.OpenRegistration();
            RequireIdleLegacyLease(lease.writer);
            if (file == null || file.Length is <= 0 or > 4096)
                throw new InvalidDataException("Missing or ambiguous media obligation.");
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            using var record = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            // Only crash recovery can import a previously armed permit. It must revoke it before returning.
            if (resuming && record.RootElement.TryGetProperty("mediaPermit", out var nested))
                armed = nested.Deserialize<WorkshopMediaPermit>(RetailPlayerJson.Options);
            if (!record.RootElement.TryGetProperty("inventorySha256", out var property) ||
                property.GetString() is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit) ||
                (armed != null && !armed.IsBoundTo(AttemptId, sha)) ||
                !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Registration(sha, armed))))
                throw new InvalidDataException("Media obligation does not match this attempt.");
            return sha;
        }

        /// <summary>Publish only a complete revision. Keep interrupted writes as private evidence off the retry path.</summary>
        internal static void PublishInventory(string path, string sha, Stream source)
        {
            if (MediaFileStamp.Inspect(path) is { } existing)
            {
                // A previous publication may have stopped between the inventory and registration renames.
                if (existing.Sha256 != sha) throw new InvalidDataException("Media inventory changed.");
                return;
            }

            string temporary = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
            var prepared = WritePrivate(temporary, source);
            if (prepared.Sha256 != sha) throw new InvalidDataException("Incomplete media inventory.");
            MediaFileStamp.MoveOrRemoveCreation(temporary, prepared, static () => { }, path);
        }

        // Immutable revisions allow a crash on either side of the atomic registration rename.
        private void Publish(Inventory rows)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(rows);
            string next = MediaFileStamp.Hash(bytes);
            string path = Path.Combine(root, next + ".json");
            using var source = new MemoryStream(bytes);
            PublishInventory(path, next, source);
            _ = ReadInventory(next);
            requireClosed();
            if (digest.Length == 0) RequireIdleWriter();
            else if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
            lease.PublishRecord(Registration(next));
            digest = next;
            _ = Load();
        }

        private Inventory Load()
        {
            if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
            return ReadInventory(digest);
        }

        private FileStream OpenInventory(string sha)
        {
            string path = Path.Combine(root, sha + ".json");
            SmokeWorkspace.CheckPath(path);
            return File.OpenRead(path);
        }

        private Inventory ReadInventory(string sha)
        {
            using var file = OpenInventory(sha);
            if (MediaFileStamp.Read(file, file.Name).Sha256 != sha) throw new InvalidDataException("Media inventory changed.");
            file.Position = 0;
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            var inventory = JsonSerializer.Deserialize<Inventory>(bytes);
            var roles = Enum.GetValues<MediaFile>();
            if (inventory?.AttemptId != AttemptId || inventory.Profile != paths || inventory.Files.Length != roles.Length ||
                !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(inventory)))
                throw new InvalidDataException("Unexpected media inventory.");
            foreach (var role in roles)
            {
                var row = inventory.Files[(int)role];
                if (row.Role != role || row.Path != paths.ProtectedFile(role) ||
                    !Enum.IsDefined(row.State) || (row.State == Phase.Baseline) != (row.Temporary == null) ||
                    (row.Original == null) != (row.Backup == null) || row.Original?.Sha256 != row.Backup?.Sha256 ||
                    (row.Original != null && row.Temporary != null && row.Original.Identity != row.Temporary.Identity))
                    throw new InvalidDataException("Unexpected media file binding.");
            }
            if (inventory.Preparing != null && (inventory.Preparing != true || inventory.Rehearsal != null ||
                inventory.Local != null || inventory.Files.Any(row => row.State != Phase.Baseline)))
                throw new InvalidDataException("Unexpected rehearsal baseline.");
            if (inventory.Local != null) ValidateLocal(inventory.Local);
            return inventory;
        }

        private void Verify(Inventory rows, bool staged)
        {
            if (rows.Local != null) VerifyLocal(rows.Local, staged);
            foreach (var row in rows.Files)
            {
                if ((staged && row.State is not (Phase.Baseline or Phase.Applied)) ||
                    MediaFileStamp.Inspect(BackupPath(row.Role)) != row.Backup ||
                    MediaFileStamp.Inspect(row.Path) != (staged ? row.Temporary ?? row.Original : row.Original))
                    throw new InvalidDataException($"Protected file or backup changed: {row.Role}.");
            }
        }

        /// <summary>
        /// Apply a single approved byte transition per role. Null means initial absence, never removal.
        /// Creation requires an existing parent directory because recovery owns only the file.
        /// </summary>
        internal void Stage(MediaFile role, byte[]? before, byte[] after, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var rows = Load();
            if (!canStage || !Enum.IsDefined(role)) throw new InvalidOperationException();
            var row = rows.Files[(int)role];
            if (row.Temporary != null || row.Original?.Sha256 != (before == null ? null : MediaFileStamp.Hash(before)))
                throw new InvalidDataException("Expected baseline does not match.");
            requireClosed();
            Verify(rows, staged: true);
            byte[] replacement = after.ToArray();
            using var source = new MemoryStream(replacement);
            string sha = MediaFileStamp.Hash(replacement);
            string prepared = Path.Combine(root, role + ".new");
            MediaFileStamp expected;
            if (row.Original == null)
            {
                if (!Directory.Exists(Path.GetDirectoryName(row.Path)))
                    throw new DirectoryNotFoundException($"Cannot stage {role}. Verify that its parent directory exists and is accessible before staging.");
                expected = WritePrivate(prepared, source, token: token);
                if (expected.Sha256 != sha) throw new InvalidDataException();
            }
            else expected = row.Original with { Sha256 = sha };

            var pending = row with { Temporary = expected, State = Phase.PendingStage };
            token.ThrowIfCancellationRequested();
            Checkpoint(rows, pending);
            requireClosed();
            _ = Load();
            Verify(rows, staged: true);
            requireClosed();
            _ = Load();
            void Applied() => Checkpoint(rows, pending with { State = Phase.Applied });
            if (row.Original == null)
            {
                token.ThrowIfCancellationRequested();
                MediaFileStamp.MoveOrRemoveCreation(prepared, expected, Applied, row.Path);
            }
            else
            {
                using var backup = OpenVerifiedBackup(row);
                token.ThrowIfCancellationRequested();
                MediaFileStamp.ReplaceContents(row.Path, row.Original, source, expected, Applied);
            }
            token.ThrowIfCancellationRequested();
            Verify(Load(), staged: true);
        }

        private void Checkpoint(Inventory rows, Row next)
        {
            Row[] revision = [.. rows.Files];
            revision[(int)next.Role] = next;
            Publish(rows with { Files = revision });
        }

        /// <summary>Deny writes and deletion from validation until the caller finishes its transition.</summary>
        private FileStream OpenVerifiedBackup(Row row) => OpenVerified(BackupPath(row.Role), row.Backup!);

        private static FileStream OpenVerified(string path, MediaFileStamp expected)
        {
            SmokeWorkspace.CheckPath(path);
            var file = File.OpenRead(path);
            try
            {
                if (MediaFileStamp.Read(file, path) != expected) throw new InvalidDataException("Protected file or backup changed.");
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        /// <summary>Restore independent rows even on conflict. A failed check always leaves recovery registered.</summary>
        internal void Reconcile(Func<string, MediaSurfaceChecks> checkOtherSurfaces)
        {
            if (armed != null) throw new InvalidOperationException("Revoke the media permit before recovery.");
            var inventory = Load();
            if (inventory.Rehearsal != null || inventory.Preparing != null)
                throw new InvalidOperationException("Use bound rehearsal recovery.");
            var conflicts = RestoreRows();
            RequireNoConflicts(conflicts);
            requireClosed();
            if (checkOtherSurfaces(AttemptId) != new MediaSurfaceChecks(AttemptId, true, true, true, true))
                throw new InvalidDataException("Other profile recovery checks remain outstanding.");
            requireClosed();
            PublishIdle(Load());
        }

        private List<string> RestoreRows(bool allowWindowExit = false)
        {
            canStage = false;
            List<string> conflicts = [];
            foreach (var role in Enum.GetValues<MediaFile>())
            {
                requireClosed();
                // A failed row can still have committed its Restoring checkpoint.
                var rows = Load();
                try { Restore(rows, rows.Files[(int)role], allowWindowExit); }
                catch (Exception problem) when (IsConflict(problem))
                {
                    conflicts.Add(role.ToString());
                }
            }
            try { RestoreLocal(conflicts); }
            catch (Exception problem) when (IsConflict(problem)) { conflicts.Add("Local pair"); }
            return conflicts;
        }

        private static void RequireNoConflicts(List<string> conflicts)
        {
            if (conflicts.Count != 0) throw new InvalidDataException("Inspect protected files: " + string.Join(", ", conflicts));
        }

        private static bool IsConflict(Exception problem) =>
            problem is InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception;

        /// <summary>Keep verified bytes immutable through the switch. Absence can only be checked at the boundary.</summary>
        private void PublishIdle(Inventory rows, Action? checkRehearsal = null)
        {
            List<FileStream> held = [];
            List<string> absent = [];
            try
            {
                using var directories = PinLocal(rows.Local, held, staged: false);
                foreach (var row in rows.Files)
                {
                    Protect(BackupPath(row.Role), row.Backup);
                    Protect(row.Path, RestoreTarget(row));
                }
                requireClosed();
                ObjectDisposedException.ThrowIf(!lease.writer.CanWrite, this);
                RequireBoundPath(lease.writer);
                // Keep the revision revalidated by Load immutable while the idle record is flushed.
                held.Add(OpenInventory(digest));
                _ = Load();
                lease.PublishRecord(new { schemaVersion = 1, state = "idle" }, () =>
                {
                    // A change to a parent directory must not detach the writer or a verified file from its path.
                    foreach (var file in held) RequireBoundPath(file);
                    RequireBoundPath(lease.writer);
                    if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
                    if (rows.Local != null) VerifyLocal(rows.Local, staged: false);
                    foreach (string path in absent) RequireAbsent(path);
                    checkRehearsal?.Invoke();
                });
            }
            finally
            {
                foreach (var file in held) file.Dispose();
            }

            void Protect(string path, MediaFileStamp? expected)
            {
                if (expected != null) held.Add(OpenVerified(path, expected));
                else
                {
                    RequireAbsent(path);
                    absent.Add(path);
                }
            }
        }

        private static void RequireAbsent(string path)
        {
            if (MediaFileStamp.Inspect(path) != null) throw new InvalidDataException("Unexpected protected file or backup.");
        }

        private static void RequireBoundPath(FileStream file)
        {
            SmokeWorkspace.CheckPath(file.Name);
            _ = MediaFileStamp.RequireIdentity(file, file.Name);
        }

        private MediaFileStamp? RestoreTarget(Row row) => row.Role switch
        {
            MediaFile.Registry => restoredRegistry ?? row.Original,
            MediaFile.Preferences when requestedCounter != null => acceptedPreferences ?? throw new InvalidDataException(),
            _ => row.Original
        };

        private void Restore(Inventory rows, Row row, bool allowWindowExit)
        {
            if (row.Role == MediaFile.Preferences && requestedCounter is int counter)
            {
                // Verify before spending the row. This lease may never write these preferences.
                if (!allowWindowExit || row.Original == null) throw new InvalidDataException();
                using var backup = OpenVerifiedBackup(row);
                backup.Position = 0;
                byte[] baseline = new byte[backup.Length];
                backup.ReadExactly(baseline);
                var selected = WorkshopProfileDeltas.PlanPrivateSave(baseline, paths, AttemptId);
                if (MediaFileStamp.Hash(WorkshopProfileDeltas.PlanWindowed1080p(selected)) != rows.Rehearsal?.PreferencesDigest)
                    throw new InvalidDataException("Unexpected staged preferences.");
                var expected = row.Original with { Sha256 = WorkshopProfileDeltas.CounterDigest(baseline, counter) };
                using var accepted = OpenVerified(row.Path, expected);
                acceptedPreferences = expected;
                if (row.State != Phase.Restored) Restored();
                return;
            }
            // Defer a changed windowed preference row until the operator can confirm ownership.
            // The ordinary post-checkpoint checks still apply to unchanged staged bytes.
            if (!allowWindowExit && row.Role == MediaFile.Preferences && row.State == Phase.Applied &&
                rows.Rehearsal is { Windowed1080p: true })
            {
                var observed = MediaFileStamp.Inspect(row.Path);
                if (observed != row.Temporary && observed != row.Original) throw new InvalidDataException();
            }

            // Consume permission before observing the target. A later retry cannot reclaim an
            // intervening edit, even if it matches the previously applied bytes and identity.
            if (row.State == Phase.Applied)
                Checkpoint(rows, row with { State = Phase.Restoring });
            void Restored() => Checkpoint(rows, row with { State = Phase.Restored });
            using var source = row.Original == null ? null : OpenVerifiedBackup(row);
            if (source == null && MediaFileStamp.Inspect(BackupPath(row.Role)) != null) throw new InvalidDataException();
            if (row.Role == MediaFile.Registry && restoredRegistry != null)
            {
                // Verification only. Never fall through to replacing even a still-staged registry.
                using var merged = OpenVerified(row.Path, restoredRegistry);
                WorkshopProfileDeltas.RequireRestoredChoices(source!, merged);
                if (row.State is not (Phase.Baseline or Phase.Restored)) Restored();
                return;
            }
            var current = MediaFileStamp.Inspect(row.Path);
            if (current == row.Original)
            {
                if (row.State is not (Phase.Baseline or Phase.Restored)) Restored();
                return;
            }
            if (row.State != Phase.Applied || row.Temporary == null || current == null)
                throw new InvalidDataException();
            if (current != row.Temporary)
            {
                if (!allowWindowExit || row.Role != MediaFile.Preferences || rows.Rehearsal is not { Windowed1080p: true } binding ||
                    row.Original == null || current.Identity != row.Original.Identity ||
                    row.Temporary.Sha256 != binding.PreferencesDigest)
                    throw new InvalidDataException();
                RequireWindowExit(row.Path, source!, current, binding);
            }
            if (row.Original == null) MediaFileStamp.MoveOrRemoveCreation(row.Path, row.Temporary, Restored);
            else MediaFileStamp.ReplaceContents(row.Path, current, source!, row.Original, Restored);
        }

        public void Dispose()
        {
            lock (permitGate)
            {
                disposing = true;
                RevokeMedia();
            }
        }
    }
}
