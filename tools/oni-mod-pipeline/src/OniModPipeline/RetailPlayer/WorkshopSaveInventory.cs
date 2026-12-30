using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>
/// Read-only Windows save guard. The owner holds the account lease, checks for closed writers,
/// persists the digest privately before staging and verifies again after the last writer exits.
/// Dispose only after reconciliation or a failed attempt. Never use these roots for staging.
/// </summary>
internal sealed class WorkshopSaveInventory : IDisposable
{
    private static readonly string[] Roots = ["save_files", "cloud_save_files", "RetiredColonies", "Timelapses"];
    private readonly RetailProfilePaths paths;
    private readonly string? cloudTarget;
    private readonly List<IDisposable> held = [];
    private readonly Dictionary<string, string> pinnedHashes = new(StringComparer.Ordinal);
    private bool disposed;

    /// <summary>Repeat the namespace pass before staging. Reuse bytes only for saves held against writes since capture.</summary>
    internal void RequireHeld(RetailProfilePaths profile, string? approvedCloudTarget, string digest,
        CancellationToken token = default)
    {
        RequireBinding(profile, approvedCloudTarget, digest);
        if (Scan(false, token, reusePinned: true) != digest) throw Conflict();
    }

    internal void RequireBinding(RetailProfilePaths profile, string? approvedCloudTarget, string digest)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (profile != paths || approvedCloudTarget != cloudTarget || digest != BaselineSha256) throw Conflict();
    }

    internal string BaselineSha256 { get; private set; } = "";

    private WorkshopSaveInventory(RetailProfilePaths paths, string? approvedCloudTarget)
    {
        this.paths = paths;
        cloudTarget = approvedCloudTarget;
    }

    /// <summary>
    /// Acquire read-only save handles. Pass the independently approved absolute physical NTFS path
    /// for an existing cloud symlink, never a target discovered from the link itself. Null permits
    /// only an absent or ordinary cloud root. Recovery and Unity logs must remain outside
    /// the inventory, even when resuming with a previously valid digest.
    /// </summary>
    internal static WorkshopSaveInventory Capture(RetailProfilePaths paths, string? approvedCloudTarget, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var inventory = new WorkshopSaveInventory(paths, approvedCloudTarget);
        try
        {
            inventory.BaselineSha256 = inventory.Scan(true, token);
            return inventory;
        }
        catch
        {
            inventory.Dispose();
            throw;
        }
    }

    /// <summary>Reacquire protection only if the caller's original private digest still matches.</summary>
    internal static WorkshopSaveInventory Resume(RetailProfilePaths paths, string? approvedCloudTarget,
        string baselineSha256, CancellationToken token)
    {
        var inventory = Capture(paths, approvedCloudTarget, token);
        if (inventory.BaselineSha256 == baselineSha256) return inventory;
        inventory.Dispose();
        throw Conflict();
    }

    /// <summary>Reopen and rehash every current file. A mismatch never replaces the baseline.</summary>
    internal void Verify(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Scan(false, token) != BaselineSha256) throw Conflict();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Release(held);
    }

    private static void Release(List<IDisposable> handles)
    {
        for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
        handles.Clear();
    }

    private static InvalidDataException Conflict() =>
        new("Save or history inventory could not be verified. Preserve the private recovery record.");

    private string Scan(bool acquire, CancellationToken token, bool reusePinned = false)
    {
        var temporary = new List<IDisposable>();
        try
        {
            token.ThrowIfCancellationRequested();
            if (cloudTarget != null)
                foreach (string root in new[] { paths.KleiRoot, paths.LeaseRoot, paths.PersistentData })
                {
                    SmokeWorkspace.CheckPath(root);
                    if (SmokeWorkspace.Within(cloudTarget, root) || SmokeWorkspace.Within(root, cloudTarget))
                        throw Conflict();
                }
            return new ScanSession(paths.KleiRoot, cloudTarget, acquire ? held : temporary, temporary, token,
                acquire || reusePinned ? pinnedHashes : null).Read();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Security.SecurityException
            or System.ComponentModel.Win32Exception or CryptographicException or InvalidOperationException)
        {
            // Path-bearing platform errors must not reach host diagnostics.
            throw Conflict();
        }
        finally { Release(temporary); }
    }

    private sealed class ScanSession(string klei, string? cloudTarget, List<IDisposable> protection,
        List<IDisposable> temporary, CancellationToken token, Dictionary<string, string>? pinned)
    {
        private readonly SortedDictionary<string, string> rows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> directories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> chains = new(StringComparer.Ordinal);
        private readonly List<string> absent = [];
        private readonly byte[] buffer = new byte[128 * 1024];

        internal string Read()
        {
            try
            {
                BindChain(klei);
                foreach (string role in Roots)
                {
                    token.ThrowIfCancellationRequested();
                    string path = Path.Combine(klei, role);
                    if (role == "cloud_save_files" && cloudTarget != null)
                    {
                        BindCloud(path, cloudTarget);
                        Walk(role, cloudTarget);
                    }
                    else if (IsAbsent(path))
                    {
                        absent.Add(path);
                        rows.Add(role, "absent");
                    }
                    else Walk(role, path);
                }

                // Recheck the namespace after the potentially long hash pass. Every observed file
                // stays pinned for this pass. Only saves and directories stay pinned between passes.
                foreach (var (path, names) in directories)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Names(path).SequenceEqual(names, StringComparer.Ordinal)) throw Conflict();
                }
                foreach (string path in absent)
                    if (!IsAbsent(path)) throw Conflict();
                foreach (var (path, identity) in chains)
                    if (PinDirectory(path, false, temporary) != identity) throw Conflict();
                if (cloudTarget != null)
                    CheckMapping(Path.Combine(klei, "cloud_save_files"), cloudTarget);

                // Length-prefixed strict UTF-8 keeps names distinct even with punctuation and
                // case-only differences. Only metadata and digests enter this private buffer.
                using var record = new MemoryStream();
                using var writer = new BinaryWriter(record, new UTF8Encoding(false, true), true);
                writer.Write("workshop-save-inventory-v1");
                foreach (var (name, value) in rows)
                {
                    writer.Write(name);
                    writer.Write(value);
                }
                writer.Flush();
                token.ThrowIfCancellationRequested();
                return MediaFileStamp.Hash(record.GetBuffer().AsSpan(0, checked((int)record.Length)));
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }

        private void BindChain(string path)
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.AsSpan(2).Contains(':') ||
                path != Path.GetFullPath(path) || Path.EndsInDirectorySeparator(path)) throw Conflict();
            string root = Path.GetPathRoot(path)!;
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed || drive.DriveFormat != "NTFS") throw Conflict();
            var parents = new Stack<string>();
            for (string? part = path; part != null; part = Path.GetDirectoryName(part))
                parents.Push(part);
            foreach (string part in parents)
            {
                if (chains.ContainsKey(part)) continue;
                string id = PinDirectory(part, false, protection);
                chains.Add(part, id);
                rows.Add("chain:" + part, id);
            }
            SmokeWorkspace.CheckPath(path);
        }

        private void BindCloud(string link, string target)
        {
            // No general link resolution. The caller supplies the physical directory independently.
            string identity = PinDirectory(link, true, protection);
            rows.Add("link:" + link, identity);
            BindChain(target);
            CheckMapping(link, target);
        }

        private void CheckMapping(string link, string target)
        {
            if (PinDirectory(link, true, temporary) != rows["link:" + link] ||
                new DirectoryInfo(link).LinkTarget != target ||
                PinDirectory(link, false, temporary, target) != chains[target]) throw Conflict();
        }

        private static bool IsAbsent(string path)
        {
            try { _ = File.GetAttributes(path); return false; }
            catch (FileNotFoundException) { return true; }
        }

        private string[] Names(string directory)
        {
            var names = new List<string>();
            foreach (string child in Directory.EnumerateFileSystemEntries(directory))
            {
                token.ThrowIfCancellationRequested();
                names.Add(child);
            }
            names.Sort(StringComparer.Ordinal);
            return names.ToArray();
        }

        private void Walk(string role, string root)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out string? path))
            {
                token.ThrowIfCancellationRequested();
                string id = PinDirectory(path, false, protection);
                rows.Add(path == root ? role : Path.Combine(role, Path.GetRelativePath(root, path)), "directory:" + id);
                string[] entries = Names(path);
                directories.Add(path, entries);
                foreach (string child in entries)
                {
                    token.ThrowIfCancellationRequested();
                    var attributes = File.GetAttributes(child);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) throw Conflict();
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(child);
                    else rows.Add(Path.Combine(role, Path.GetRelativePath(root, child)), ReadFile(child));
                }
            }
        }

        private string ReadFile(string path)
        {
            var handle = Open(path, directory: false, follow: false);
            bool save = path.EndsWith(".sav", StringComparison.OrdinalIgnoreCase);
            var lifetime = save ? protection : temporary;
            lifetime.Add(handle);
            var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1);
            lifetime.Add(stream);
            string id = MediaFileStamp.RequireIdentity(stream, path);
            long length = stream.Length;
            string key = FormattableString.Invariant($"file:{id}:{length}:");
            if (save && pinned != null && pinned.TryGetValue(key, out string? digest)) return key + digest;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = stream.Read(buffer);
                if (count == 0) break;
                hash.AppendData(buffer, 0, count);
            }
            if (stream.Position != length || stream.Length != length || MediaFileStamp.RequireIdentity(stream, path) != id)
                throw Conflict();
            string sha = Convert.ToHexString(hash.GetHashAndReset());
            if (save && pinned != null && !ReferenceEquals(temporary, protection)) pinned.Add(key, sha);
            return key + sha;
        }
    }

    // FILE_FLAG_OPEN_REPARSE_POINT prevents following a swapped final component. All ancestors
    // are pinned top-down before inspecting children. Only a proven cloud mapping is followed.
    private static SafeFileHandle Open(string path, bool directory, bool follow, bool symlink = false)
    {
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000, openExisting = 3;
        uint flags = (directory ? backupSemantics : 0) | (follow ? 0 : openReparsePoint);
        var handle = directory && !follow
            ? (symlink ? WorkshopDirectoryHandle.OpenLink(path) : WorkshopDirectoryHandle.Open(path))
            : CreateFile(@"\\?\" + path, 0x80000000, directory ? FileShare.ReadWrite : FileShare.Read,
                IntPtr.Zero, openExisting, flags, IntPtr.Zero);
        if (handle.IsInvalid || !GetTag(handle, 9, out AttributeTag info, 8) ||
            info.Attributes.HasFlag(FileAttributes.Directory) != directory ||
            info.Attributes.HasFlag(FileAttributes.ReparsePoint) != symlink ||
            (symlink && info.Tag != 0xA000000C))
        {
            handle.Dispose();
            throw Conflict();
        }
        return handle;
    }

    private static string PinDirectory(string path, bool symlink, List<IDisposable> lifetime, string? mapped = null)
    {
        var handle = Open(path, directory: true, follow: mapped != null, symlink: symlink);
        lifetime.Add(handle);
        return MediaFileStamp.RequireObjectIdentity(handle, mapped ?? path);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { internal FileAttributes Attributes; internal uint Tag; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
    private static extern bool GetTag(SafeFileHandle file, int kind, out AttributeTag tag, uint size);
}
