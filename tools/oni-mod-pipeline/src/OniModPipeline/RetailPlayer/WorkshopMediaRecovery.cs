using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal enum MediaFile { Registry, Options, Preferences, PlayerLog, PreviousLog }

/// <summary>Required results from the host's other recovery checks, collected under the same lease.</summary>
internal sealed record MediaSurfaceChecks(string AttemptId, bool LocalTrees, bool UnityPreferences,
    bool SavesAndHistory, bool ProcessesAndSteam);

internal sealed partial class RetailAttemptLease
{
    /// <summary>
    /// Single-owner file custody for one media attempt. Disposal releases only the writer.
    /// No game authorization is ever published. Resumption permits restoration only.
    /// </summary>
    internal sealed class MediaRecovery : IDisposable
    {
        private sealed record Row(MediaFile Role, string Path, MediaFileStamp? Original,
            MediaFileStamp? Backup, MediaFileStamp? Temporary, bool Restored = false);
        private sealed record Inventory(string AttemptId, RetailProfilePaths Profile, Row[] Files);

        private readonly RetailAttemptLease lease;
        private readonly Action requireClosed;
        private readonly RetailProfilePaths paths;
        private readonly string root;
        private string digest = "";
        private bool canStage;
        internal string AttemptId { get; }

        private MediaRecovery(RetailProfilePaths profile, string attempt, Action check)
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
        internal static MediaRecovery Begin(RetailProfilePaths profile, Action check)
        {
            var guard = new MediaRecovery(profile, Guid.NewGuid().ToString("N"), check);
            try
            {
                guard.RequireIdleWriter();
                check();
                Directory.CreateDirectory(guard.root);
                var rows = Enum.GetValues<MediaFile>().Select(guard.Capture).ToArray();
                guard.Verify(rows, staged: false);
                guard.Publish(rows);
                guard.canStage = true;
                return guard;
            }
            catch { guard.Dispose(); throw; }
        }

        /// <summary>Reopen only the registered inventory on the original profile. Never infer changes from current bytes.</summary>
        internal static MediaRecovery Resume(RetailProfilePaths profile, string attempt, Action check)
        {
            var guard = new MediaRecovery(profile, attempt, check);
            try
            {
                check();
                guard.digest = guard.RegisteredDigest();
                _ = guard.Load();
                return guard;
            }
            catch { guard.Dispose(); throw; }
        }

        private string BackupPath(MediaFile role) => Path.Combine(root, role + ".bak");

        private void RequireIdleWriter()
        {
            using var record = lease.OpenRegistration();
            if (lease.writer.Length != 0 || (record != null && PriorAttempt(record, requireUnambiguousIdle: true) != null))
                throw new InvalidDataException("Inspect the previous profile attempt.");
        }

        private Row Capture(MediaFile role)
        {
            string path = paths.ProtectedFile(role);
            var original = MediaFileStamp.Inspect(path);
            if (original == null) return new(role, path, null, null, null);
            SmokeWorkspace.CheckPath(path);
            using var input = File.OpenRead(path);
            if (MediaFileStamp.Read(input, path) != original) throw new InvalidDataException("Baseline changed.");
            input.Position = 0;
            string backup = BackupPath(role);
            return new(role, path, original, WritePrivate(backup, input), null);
        }

        private static MediaFileStamp WritePrivate(string path, Stream source)
        {
            SmokeWorkspace.CheckPath(path);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            source.CopyTo(file);
            file.Flush(true);
            return MediaFileStamp.Read(file, path);
        }

        private object Registration(string sha) => new { schemaVersion = 2, state = "media-recovery", attemptId = AttemptId, inventorySha256 = sha };

        private string RegisteredDigest()
        {
            ObjectDisposedException.ThrowIf(!lease.writer.CanWrite, this);
            using var file = lease.OpenRegistration();
            if (file == null || file.Length is <= 0 or > 4096 || lease.writer.Length != 0)
                throw new InvalidDataException("Missing or ambiguous media obligation.");
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            using var record = JsonDocument.Parse(bytes);
            if (!record.RootElement.TryGetProperty("inventorySha256", out var property) ||
                property.GetString() is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit) ||
                !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Registration(sha))))
                throw new InvalidDataException("Media obligation does not match this attempt.");
            return sha;
        }

        // Immutable revisions allow a crash on either side of the atomic registration rename.
        private void Publish(Row[] rows)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Inventory(AttemptId, paths, rows));
            string next = MediaFileStamp.Hash(bytes);
            string path = Path.Combine(root, next + ".json");
            // An interrupted publication may already have flushed this precise revision.
            if (MediaFileStamp.Inspect(path) == null) WritePrivate(path, new MemoryStream(bytes));
            _ = ReadInventory(next);
            requireClosed();
            if (digest.Length == 0) RequireIdleWriter();
            else if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
            lease.PublishRecord(Registration(next));
            digest = next;
            _ = Load();
        }

        private Row[] Load()
        {
            if (RegisteredDigest() != digest) throw new InvalidDataException("Media obligation changed.");
            return ReadInventory(digest);
        }

        private Row[] ReadInventory(string sha)
        {
            string path = Path.Combine(root, sha + ".json");
            SmokeWorkspace.CheckPath(path);
            byte[] bytes = File.ReadAllBytes(path);
            if (MediaFileStamp.Hash(bytes) != sha) throw new InvalidDataException("Media inventory changed.");
            var inventory = JsonSerializer.Deserialize<Inventory>(bytes);
            var roles = Enum.GetValues<MediaFile>();
            if (inventory?.AttemptId != AttemptId || inventory.Profile != paths || inventory.Files.Length != roles.Length ||
                !bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(inventory)))
                throw new InvalidDataException("Unexpected media inventory.");
            foreach (var role in roles)
            {
                var row = inventory.Files[(int)role];
                if (row.Role != role || row.Path != paths.ProtectedFile(role) ||
                    (row.Original == null) != (row.Backup == null) || row.Original?.Sha256 != row.Backup?.Sha256 ||
                    (row.Original != null && row.Temporary != null && row.Original.Identity != row.Temporary.Identity))
                    throw new InvalidDataException("Unexpected media file binding.");
            }
            return inventory.Files;
        }

        private void Verify(Row[] rows, bool staged)
        {
            foreach (var row in rows)
            {
                if (MediaFileStamp.Inspect(BackupPath(row.Role)) != row.Backup ||
                    MediaFileStamp.Inspect(row.Path) != (staged ? row.Temporary ?? row.Original : row.Original))
                    throw new InvalidDataException($"Protected file or backup changed: {row.Role}.");
            }
        }

        /// <summary>Apply a single approved byte transition per role. Null means initial absence, never removal.</summary>
        internal void Stage(MediaFile role, byte[]? before, byte[] after)
        {
            var rows = Load();
            if (!canStage || !Enum.IsDefined(role)) throw new InvalidOperationException();
            var row = rows[(int)role];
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
                expected = WritePrivate(prepared, source);
                if (expected.Sha256 != sha) throw new InvalidDataException();
            }
            else expected = row.Original with { Sha256 = sha };

            rows[(int)role] = row with { Temporary = expected };
            Publish(rows);
            requireClosed();
            _ = Load();
            rows[(int)role] = row;
            Verify(rows, staged: true);
            requireClosed();
            _ = Load();
            if (row.Original == null) MediaFileStamp.MoveOrRemoveCreation(prepared, expected, row.Path);
            else MediaFileStamp.ReplaceContents(row.Path, row.Original, source, expected);
            Verify(Load(), staged: true);
        }

        /// <summary>Restore independent rows even on conflict. A failed check always leaves recovery registered.</summary>
        internal void Reconcile(Func<string, MediaSurfaceChecks> checkOtherSurfaces)
        {
            canStage = false;
            var rows = Load();
            List<MediaFile> conflicts = [];
            foreach (var row in rows)
            {
                requireClosed();
                _ = Load();
                try { Restore(row); }
                catch (Exception problem) when (problem is InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception)
                {
                    conflicts.Add(row.Role);
                    continue;
                }
                // Once restored, even a later edit to identical trial bytes belongs to someone else.
                if (row.Temporary != null && !row.Restored)
                {
                    rows[(int)row.Role] = row with { Restored = true };
                    Publish(rows);
                }
            }
            if (conflicts.Count != 0) throw new InvalidDataException("Inspect protected files: " + string.Join(", ", conflicts));
            requireClosed();
            if (checkOtherSurfaces(AttemptId) != new MediaSurfaceChecks(AttemptId, true, true, true, true))
                throw new InvalidDataException("Other profile recovery checks remain outstanding.");
            requireClosed();
            Verify(Load(), staged: false);
            requireClosed();
            _ = Load();
            lease.PublishRecord(new { schemaVersion = 1, state = "idle" });
        }

        private void Restore(Row row)
        {
            string backup = BackupPath(row.Role);
            if (MediaFileStamp.Inspect(backup) != row.Backup) throw new InvalidDataException();
            var current = MediaFileStamp.Inspect(row.Path);
            if (current == row.Original) return;
            if (row.Restored || row.Temporary == null || current != row.Temporary) throw new InvalidDataException();
            if (row.Original == null)
            {
                MediaFileStamp.MoveOrRemoveCreation(row.Path, row.Temporary);
                return;
            }
            SmokeWorkspace.CheckPath(backup);
            using var source = File.OpenRead(backup);
            if (MediaFileStamp.Read(source, backup) != row.Backup) throw new InvalidDataException();
            MediaFileStamp.ReplaceContents(row.Path, row.Temporary, source, row.Original);
        }

        public void Dispose() => lease.Dispose();
    }
}
