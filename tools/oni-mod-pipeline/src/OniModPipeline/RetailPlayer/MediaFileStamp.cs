using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Windows file identity and byte digest. A copy with identical bytes is still a different file.</summary>
internal sealed record MediaFileStamp(string Identity, string Sha256)
{
    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static MediaFileStamp? Inspect(string path)
    {
        SmokeWorkspace.CheckPath(path);
        try
        {
            using var stream = File.OpenRead(path);
            return Read(stream, path);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    /// <summary>Check the actual handle, including redirection and hard links, before reading or modifying bytes.</summary>
    internal static MediaFileStamp Read(FileStream file, string path)
    {
        string identity = RequireIdentity(file, path);
        file.Position = 0;
        return new(identity, Convert.ToHexString(SHA256.HashData(file)));
    }

    /// <summary>Recheck location and links without rehashing bytes held against writes.</summary>
    internal static string RequireIdentity(FileStream file, string path)
    {
        var handle = file.SafeFileHandle;
        string identity = RequireObjectIdentity(handle, path);
        if (!GetStandardInfo(handle, 1, out StandardInfo info, 24))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (info.Links != 1 || info.DeletePending != 0 || info.Directory != 0)
            throw new InvalidDataException("A single ordinary file is required.");
        return identity;
    }

    /// <summary>Bind the resolved DOS location and volume-scoped object ID. Callers also check type and link policy.</summary>
    internal static string RequireObjectIdentity(SafeFileHandle handle, string path)
    {
        // The only acceptable result is this DOS path plus its extended-length prefix.
        var name = new StringBuilder(path.Length + 5);
        uint length = GetFinalPathNameByHandle(handle, name, (uint)name.Capacity, 0);
        if (length == 0 || length >= name.Capacity || !string.Equals(name.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected protected object location.");
        if (!GetFileInformationByHandleEx(handle, 18, out FileId id, 24))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return $"{id.Volume:X16}{id.Id:N}";
    }

    /// <summary>Hold the verified target exclusively through the durable acknowledgement of its new bytes.</summary>
    internal static void ReplaceContents(string path, MediaFileStamp expected, Stream source, MediaFileStamp result,
        Action acknowledge)
    {
        SmokeWorkspace.CheckPath(path);
        using var target = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (Read(target, path) != expected) throw new InvalidDataException("Protected file changed.");
        target.Position = 0;
        source.Position = 0;
        source.CopyTo(target);
        target.SetLength(target.Position);
        target.Flush(true);
        if (Read(target, path) != result) throw new InvalidDataException("Protected write did not verify.");
        acknowledge();
    }

    /// <summary>Keep the proven creation exclusive until its rename or delete disposition is acknowledged.</summary>
    internal static void MoveOrRemoveCreation(string path, MediaFileStamp expected, Action acknowledge, string? destination = null)
    {
        SmokeWorkspace.CheckPath(path);
        using var handle = CreateFile(path, 0x80010000, 0, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        using var file = new FileStream(handle, FileAccess.Read);
        if (Read(file, path) != expected) throw new InvalidDataException("Attempt creation was replaced.");
        if (destination != null)
        {
            // FILE_RENAME_INFO leaves ReplaceIfExists and RootDirectory zero. Cross-volume moves fail closed.
            SmokeWorkspace.CheckPath(destination);
            int lengthOffset = 2 * IntPtr.Size;
            byte[] name = Encoding.Unicode.GetBytes(destination);
            byte[] rename = new byte[lengthOffset + sizeof(int) + name.Length + 2];
            BitConverter.GetBytes(name.Length).CopyTo(rename, lengthOffset);
            name.CopyTo(rename, lengthOffset + sizeof(int));
            if (!Rename(handle, 3, rename, (uint)rename.Length)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (Read(file, destination) != expected) throw new InvalidDataException("Unexpected moved creation.");
            acknowledge();
            return;
        }
        byte delete = 1;
        if (!SetFileInformationByHandle(handle, 4, ref delete, 1)) throw new Win32Exception(Marshal.GetLastWin32Error());
        acknowledge();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId { internal ulong Volume; internal Guid Id; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        internal long Allocation, Length;
        internal uint Links;
        internal byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder name, uint capacity, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileId id, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    private static extern bool GetStandardInfo(SafeFileHandle file, int kind, out StandardInfo info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref byte delete, uint size);

    [DllImport("kernel32.dll", EntryPoint = "SetFileInformationByHandle", SetLastError = true)]
    private static extern bool Rename(SafeFileHandle file, int kind, byte[] rename, uint size);
}
