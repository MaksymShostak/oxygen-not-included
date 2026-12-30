using MaksymShostak.OniModPipeline.ReleaseCandidates;
using Microsoft.Win32.SafeHandles;
using DirectoryStamp = MaksymShostak.OniModPipeline.RetailPlayer.WorkshopMediaLocalPair.DirectoryStamp;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

internal sealed partial class RetailAttemptLease
{
    internal sealed partial class MediaRecovery
    {
        private sealed record LocalRow(MediaLocalRole Role, string RelativePath, MediaFileStamp Original,
            MediaFileStamp Selected, MediaFileStamp? Backup, Phase State = Phase.Baseline);

        private sealed record LocalPair(MediaLocalSources Prior, MediaFileStamp Receipt,
            DirectoryStamp[] Directories, LocalRow[] Leaves)
        {
            internal string ReceiptPath() => CandidateLayout.FromCandidateDirectory(Prior.CandidateDirectory).InstallationReceiptPath;
        }

        private string Destination(LocalRow row) => WorkshopMediaLocalPair.Resolve(paths, row.Role, row.RelativePath);
        private string LocalBackup(int index) => Path.Combine(root, $"Local-{index:D6}.bak");

        // Validate journal structure without touching live trees. A disappeared directory must not
        // prevent the other installation or the ordinary profile files from being recovered.
        private void ValidateLocal(LocalPair pair)
        {
            var candidate = CandidateLayout.FromCandidateDirectory(pair.Prior.CandidateDirectory);
            if (candidate.CandidateDirectory != pair.Prior.CandidateDirectory || candidate.StaticId != SmokeWorkspace.ProductId ||
                pair.Leaves.Length == 0 || pair.Leaves[^1].Role != MediaLocalRole.OwnershipMarker ||
                !pair.Leaves.Any(row => row.Role == MediaLocalRole.Product) ||
                pair.Leaves.Count(row => row.Role == MediaLocalRole.Companion) != 3)
                throw new InvalidDataException("Incomplete Local inventory.");

            HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> directories = new(StringComparer.Ordinal);
            foreach (var row in pair.Leaves)
            {
                string path = Destination(row);
                if (!files.Add(path) || row.Original.Identity != row.Selected.Identity ||
                    (row.Backup == null) != (row.Original == row.Selected) ||
                    (row.Backup != null && row.Backup.Sha256 != row.Original.Sha256) ||
                    !Enum.IsDefined(row.State) || (row.Backup == null && row.State != Phase.Baseline))
                    throw new InvalidDataException("Invalid Local file binding.");
                string parent = Path.GetDirectoryName(path)!;
                while (directories.Add(parent) && parent != paths.ProductDirectory && parent != paths.CompanionDirectory)
                    parent = Path.GetDirectoryName(parent) ?? throw new InvalidDataException("Unexpected Local parent.");
            }
            if (directories.Count != pair.Directories.Length || !directories.SetEquals(pair.Directories.Select(item => item.Path)))
                throw new InvalidDataException("Unexpected Local directory bindings.");
        }

        private void RequireLocalTree(LocalPair pair) =>
            WorkshopMediaLocalPair.RequireTree(paths, pair.Directories, pair.Leaves.Select(Destination));

        private void VerifyLocal(LocalPair pair, bool staged)
        {
            RequireLocalTree(pair);
            if (MediaFileStamp.Inspect(pair.ReceiptPath()) != pair.Receipt)
                throw new InvalidDataException("Local installation receipt changed.");
            for (int i = 0; i < pair.Leaves.Length; i++)
            {
                var row = pair.Leaves[i];
                if ((staged && row.Backup != null && row.State != Phase.Applied) ||
                    (!staged && row.State is not (Phase.Baseline or Phase.Restored)) ||
                    MediaFileStamp.Inspect(LocalBackup(i)) != row.Backup ||
                    MediaFileStamp.Inspect(Destination(row)) != (staged ? row.Selected : row.Original))
                    throw new InvalidDataException($"Local file or backup changed: {row.RelativePath}.");
            }
        }

        private sealed class LocalDirectories : IDisposable
        {
            private readonly List<SafeFileHandle> held = [];

            internal LocalDirectories(IEnumerable<DirectoryStamp> directories)
            {
                try
                {
                    foreach (var directory in directories)
                    {
                        SmokeWorkspace.CheckPath(directory.Path);
                        var handle = WorkshopDirectoryHandle.Open(directory.Path);
                        held.Add(handle);
                        WorkshopDirectoryHandle.RequireSame(handle, directory.Path);
                        if (MediaFileStamp.RequireObjectIdentity(handle, directory.Path) != directory.Identity)
                            throw new InvalidDataException("Local directory replaced.");
                    }
                }
                catch { Dispose(); throw; }
            }

            public void Dispose()
            {
                foreach (var handle in held) handle.Dispose();
            }
        }

        private LocalDirectories? PinLocal(LocalPair? pair, List<FileStream> held, bool staged)
        {
            if (pair == null) return null;
            var directories = new LocalDirectories(pair.Directories);
            try
            {
                held.Add(OpenVerified(pair.ReceiptPath(), pair.Receipt));
                for (int i = 0; i < pair.Leaves.Length; i++)
                {
                    var row = pair.Leaves[i];
                    held.Add(OpenVerified(Destination(row), staged ? row.Selected : row.Original));
                    if (row.Backup != null) held.Add(OpenVerified(LocalBackup(i), row.Backup));
                }
                VerifyLocal(pair, staged);
                return directories;
            }
            catch { directories.Dispose(); throw; }
        }

        /// <summary>Bind the complete occupied pair before staging any profile file. Never create a Local leaf.</summary>
        internal void StageLocalPair(WorkshopMediaLocalPair plan, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            var inventory = Load();
            if (!canStage || inventory.Local != null || inventory.Files.Any(row => row.State != Phase.Baseline))
                throw new InvalidOperationException("Local custody must precede profile staging.");
            requireClosed();
            Verify(inventory, staged: false);
            plan.RequireOriginal(token);
            using var directories = new LocalDirectories(plan.Directories);
            using var receipt = OpenVerified(plan.ReceiptPath, plan.Receipt);
            var leaves = new LocalRow[plan.Leaves.Length];
            List<FileStream> held = [];
            try
            {
                for (int i = 0; i < leaves.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var leaf = plan.Leaves[i];
                    var row = new LocalRow(leaf.Role, leaf.RelativePath, leaf.Original, leaf.Selected, null);
                    if (Destination(row) != leaf.Path) throw new InvalidDataException("Unexpected Local profile.");
                    if (leaf.Original != leaf.Selected)
                    {
                        using var source = OpenVerified(leaf.Path, leaf.Original);
                        source.Position = 0;
                        var backup = WritePrivate(LocalBackup(i), source, token: token);
                        if (backup.Sha256 != leaf.Original.Sha256) throw new InvalidDataException("Incomplete Local backup.");
                        held.Add(OpenVerified(LocalBackup(i), backup));
                        row = row with { Backup = backup };
                    }
                    else held.Add(OpenVerified(leaf.Path, leaf.Original));
                    leaves[i] = row;
                }
                var pair = new LocalPair(plan.Prior, plan.Receipt, [.. plan.Directories], leaves);
                ValidateLocal(pair);
                VerifyLocal(pair, staged: false);
                Verify(inventory, staged: false);
                token.ThrowIfCancellationRequested();
                Publish(inventory with { Local = pair });

                // The verified plan lists the ownership marker last. Each granted write is acknowledged
                // while the existing file is still held exclusively.
                for (int i = 0; i < leaves.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var row = leaves[i];
                    if (row.Backup == null) continue;
                    using var bytes = new MemoryStream(plan.Leaves[i].ReadSelectedBytes());
                    token.ThrowIfCancellationRequested();
                    CheckpointLocal(Load(), i, Phase.PendingStage);
                    requireClosed();
                    var pending = Load();
                    RequireLocalTree(pair);
                    foreach (var file in held) RequireBoundPath(file);
                    RequireBoundPath(receipt);
                    Verify(inventory, staged: false);
                    token.ThrowIfCancellationRequested();
                    MediaFileStamp.ReplaceContents(Destination(row), row.Original, bytes, row.Selected,
                        () => CheckpointLocal(pending, i, Phase.Applied));
                    token.ThrowIfCancellationRequested();
                    held.Add(OpenVerified(Destination(row), row.Selected));
                }
                Verify(Load(), staged: true);
            }
            finally
            {
                foreach (var file in held) file.Dispose();
            }
        }

        private void CheckpointLocal(Inventory inventory, int index, Phase state)
        {
            var pair = inventory.Local!;
            LocalRow[] revision = [.. pair.Leaves];
            revision[index] = revision[index] with { State = state };
            Publish(inventory with { Local = pair with { Leaves = revision } });
        }

        private void RestoreLocal(List<string> conflicts)
        {
            if (Load().Local is not { } pair) return;
            for (int i = 0; i < pair.Leaves.Length; i++)
            {
                requireClosed();
                var inventory = Load();
                var row = inventory.Local!.Leaves[i];
                try
                {
                    if (row.State == Phase.Applied)
                        CheckpointLocal(inventory, i, Phase.Restoring);
                    void Restored() => CheckpointLocal(inventory, i, Phase.Restored);
                    string path = Destination(row);
                    using var directories = new LocalDirectories(pair.Directories.Where(directory =>
                        path.StartsWith(directory.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
                    using var backup = row.Backup == null ? null : OpenVerified(LocalBackup(i), row.Backup);
                    var current = MediaFileStamp.Inspect(path);
                    if (current == row.Original)
                    {
                        if (row.State is not (Phase.Baseline or Phase.Restored)) Restored();
                    }
                    else if (row.State == Phase.Applied && current == row.Selected && backup != null)
                        MediaFileStamp.ReplaceContents(path, row.Selected, backup, row.Original, Restored);
                    else throw new InvalidDataException("Unexpected Local contents.");
                }
                catch (Exception problem) when (IsConflict(problem))
                {
                    conflicts.Add($"{row.Role}/{row.RelativePath}");
                }
            }
            VerifyLocal(Load().Local!, staged: false);
        }
    }
}
