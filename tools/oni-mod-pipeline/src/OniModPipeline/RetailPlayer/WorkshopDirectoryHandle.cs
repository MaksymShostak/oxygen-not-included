using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Open a Windows directory without following its last component or sharing deletion.</summary>
internal static class WorkshopDirectoryHandle
{
    private const uint ListAndReadAttributes = 0x81; // Include data access so the no-delete share applies.
    internal static SafeFileHandle Open(string path) => Open(path, FileShare.Read);

    // NTFS needs write sharing on the destination directory for child renames and replacements.
    // Keep list access and deny deletion so the directory itself cannot move.
    internal static SafeFileHandle OpenOrdinary(string path) => Open(path, FileShare.ReadWrite);

    private static SafeFileHandle Open(string path, FileShare share)
    {
        // OPEN_EXISTING with FILE_FLAG_BACKUP_SEMANTICS and FILE_FLAG_OPEN_REPARSE_POINT.
        var handle = CreateFile(@"\\?\" + path, ListAndReadAttributes, share, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    /// <summary>
    /// FILE_CREATE returns the new directory's handle in the same operation. Creating by pathname
    /// and opening later could accidentally adopt a different directory in the intervening gap.
    /// </summary>
    internal static SafeFileHandle Create(SafeFileHandle parent, string leaf)
    {
        if (leaf.Length is 0 or > 255 || leaf is "." or ".." || leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("A single workshop directory name is required.");
        bool retained = false;
        IntPtr text = Marshal.StringToHGlobalUni(leaf);
        try
        {
            parent.DangerousAddRef(ref retained);
            ushort bytes = checked((ushort)(leaf.Length * sizeof(char)));
            var name = new UnicodeString { Length = bytes, Capacity = (ushort)(bytes + 2), Buffer = text };
            IntPtr descriptor = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
            try
            {
                Marshal.StructureToPtr(name, descriptor, false);
                var attributes = new ObjectAttributes
                {
                    Size = Marshal.SizeOf<ObjectAttributes>(), Root = parent.DangerousGetHandle(),
                    Name = descriptor, Flags = 0x40 // OBJ_CASE_INSENSITIVE
                };
                // SYNCHRONIZE, FILE_CREATE, FILE_DIRECTORY_FILE | FILE_SYNCHRONOUS_IO_NONALERT.
                // Keep the new empty output strict against redirection before the first pathname write.
                int status = NtCreateFile(out var handle, ListAndReadAttributes | 0x100000, ref attributes, out _,
                    IntPtr.Zero, 0, FileShare.Read, 2, 0x21, IntPtr.Zero, 0);
                if (status == 0 && !handle.IsInvalid) return handle;
                handle.Dispose();
                throw new IOException($"Exclusive workshop directory creation failed (NTSTATUS 0x{status:X8}).");
            }
            finally { Marshal.FreeHGlobal(descriptor); }
        }
        finally
        {
            if (retained) parent.DangerousRelease();
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>Compare the pinned object with the object currently named, including its resolved DOS path.</summary>
    internal static void RequireSame(SafeFileHandle held, string path)
    {
        SmokeWorkspace.CheckPath(path);
        using var current = OpenOrdinary(path);
        if (MediaFileStamp.RequireObjectIdentity(held, path) != MediaFileStamp.RequireObjectIdentity(current, path) ||
            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new InvalidDataException("The selected workshop directory is no longer an ordinary directory at its original path.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString { internal ushort Length, Capacity; internal IntPtr Buffer; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        internal int Size;
        internal IntPtr Root, Name;
        internal uint Flags;
        internal IntPtr Security, Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatus { internal IntPtr Status, Information; }

    [DllImport("ntdll.dll")]
    private static extern int NtCreateFile(out SafeFileHandle file, uint access, ref ObjectAttributes attributes,
        out IoStatus status, IntPtr allocation, uint fileAttributes, FileShare share, uint disposition, uint options,
        IntPtr extendedAttributes, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
        uint creation, uint flags, IntPtr template);
}
