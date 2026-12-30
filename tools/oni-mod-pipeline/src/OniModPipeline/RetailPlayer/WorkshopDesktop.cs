using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check the host session at a launch or capture boundary. Window identity and pixels need separate checks.</summary>
internal static class WorkshopDesktop
{
    private const uint CurrentSession = uint.MaxValue; // WTS_CURRENT_SESSION on the local server
    private const int SessionInfoEx = 25;
    private const int PrefixLength = 20;

    // The x64 level-one prefix is followed by 33 + 21 + 18 WCHARs and alignment to LARGE_INTEGER.
    private const int LogonTimeOffset = 168;

    // Include disconnected and locked sessions.
    internal static int[] SessionIds()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!WTSEnumerateSessionsW(0, 0, 1, out var buffer, out int count)) throw new Win32Exception();
        try
        {
            if (buffer == 0 || count <= 0) throw new InvalidDataException("Windows session inventory unavailable.");
            var ids = new int[count];
            // WTS_SESSION_INFOW starts with the session ID followed by an aligned pointer and state.
            int stride = IntPtr.Size * 3;
            for (int i = 0; i < count; i++) ids[i] = Marshal.ReadInt32(buffer, checked(i * stride));
            return ids;
        }
        finally { if (buffer != 0) WTSFreeMemory(buffer); }
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool WTSEnumerateSessionsW(nint server, int reserved, int version, out nint buffer, out int count);

    /// <summary>Require the caller's active, unlocked session to match the expected host or authenticated peer.</summary>
    internal static void RequireVisible(int expectedSession) => QuerySession(expectedSession, requireVisible: true);

    internal static long LogonTime(int expectedSession) => QuerySession(expectedSession, requireVisible: false);

    private static long QuerySession(int expectedSession, bool requireVisible)
    {
        // Windows 7 and Server 2008 R2 reversed lock semantics. Only the Windows x64 layout is supported here.
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2) ||
            RuntimeInformation.OSArchitecture != Architecture.X64 ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("Workshop capture requires a supported Windows x64 session.");

        if (!WTSQuerySessionInformationW(0, CurrentSession, SessionInfoEx, out var buffer, out uint bytes))
            throw new Win32Exception();
        try
        {
            if (buffer == 0 || bytes < PrefixLength)
                throw new InvalidDataException("Windows returned incomplete session information.");

            // Keep account and station names outside managed memory and diagnostics.
            var prefix = new byte[PrefixLength];
            Marshal.Copy(buffer, prefix, 0, prefix.Length);
            if (requireVisible)
            {
                RequireVisibleSession(expectedSession, prefix);
                return 0;
            }
            RequireIdentity(expectedSession, prefix);
            if (bytes < LogonTimeOffset + sizeof(long))
                throw new InvalidDataException("Windows returned incomplete logon information.");
            return Marshal.ReadInt64(buffer, LogonTimeOffset);
        }
        finally
        {
            if (buffer != 0) WTSFreeMemory(buffer);
        }
    }

    internal static long RequireLogonTime(long value) => value > 0 && value <= DateTime.MaxValue.ToFileTimeUtc()
        ? value : throw new InvalidDataException("Invalid Windows logon time.");

    private static void RequireIdentity(int expectedSession, ReadOnlySpan<byte> response)
    {
        if (response.Length < PrefixLength || BinaryPrimitives.ReadUInt32LittleEndian(response) != 1)
            throw new InvalidDataException("Unsupported Windows session information.");

        // Bytes 4 through 7 are alignment padding. Session zero is reserved for services.
        if (expectedSession <= 0 || BinaryPrimitives.ReadUInt32LittleEndian(response[8..]) != (uint)expectedSession)
            throw new InvalidDataException("Workshop capture requires the same interactive Windows session.");
    }

    internal static void RequireVisibleSession(int expectedSession, ReadOnlySpan<byte> response)
    {
        RequireIdentity(expectedSession, response);
        if (BinaryPrimitives.ReadInt32LittleEndian(response[12..]) != 0 || // WTSActive
            BinaryPrimitives.ReadInt32LittleEndian(response[16..]) != 1)   // WTS_SESSIONSTATE_UNLOCK
            throw new InvalidDataException("Workshop capture requires an active, unlocked Windows session.");
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(nint server, uint session, int infoClass,
        out nint buffer, out uint bytes);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(nint buffer);
}
