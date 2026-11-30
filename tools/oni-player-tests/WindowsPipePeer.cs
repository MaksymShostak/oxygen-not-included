#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OniPlayerTests
{
    /// <summary>Authenticate the local pipe server's live process and Windows account before sending game data.</summary>
    internal static class WindowsPipePeer
    {
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenQuery = 0x0008;
        private const int TokenUser = 1;
        private const int InsufficientBuffer = 122;

        internal static bool Matches(SafePipeHandle pipe, RunPermit permit)
        {
            if (!GetNamedPipeServerProcessId(pipe, out uint pid) || pid != permit.HostId) return false;
            // The retail Mono WindowsIdentity.Owner used by the managed client is unimplemented.
            using var player = OpenProcess(ProcessQueryLimitedInformation, false, GetCurrentProcessId());
            if (player.IsInvalid) return false;
            var playerSid = ReadUserSid(player);
            return playerSid != null && MatchesProcess(pid, permit.HostStartedMs, playerSid);
        }

        /// <summary>Check the start time and account on the same live process handle to avoid PID reuse.</summary>
        internal static bool MatchesProcess(uint pid, long expectedStartMs, byte[] expectedSid)
        {
            using var server = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (server.IsInvalid || !GetProcessTimes(server, out long created, out _, out _, out _)) return false;
            var startedMs = new DateTimeOffset(System.DateTime.FromFileTimeUtc(created)).ToUnixTimeMilliseconds();
            if (startedMs != expectedStartMs) return false;
            var serverSid = ReadUserSid(server);
            return serverSid != null && serverSid.SequenceEqual(expectedSid);
        }

        private static byte[]? ReadUserSid(NativeHandle process)
        {
            if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
            using (token)
            {
                GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out int length);
                if (Marshal.GetLastWin32Error() != InsufficientBuffer || length <= 0) return null;
                IntPtr data = Marshal.AllocHGlobal(length);
                try
                {
                    if (!GetTokenInformation(token, TokenUser, data, length, out _)) return null;
                    // TOKEN_USER starts with SID_AND_ATTRIBUTES, whose first field is the SID pointer.
                    IntPtr sid = Marshal.ReadIntPtr(data);
                    if (sid == IntPtr.Zero || !IsValidSid(sid)) return null;
                    int size = GetLengthSid(sid);
                    if (size <= 0 || size > length) return null;
                    var copy = new byte[size];
                    Marshal.Copy(sid, copy, 0, size);
                    return copy;
                }
                finally { Marshal.FreeHGlobal(data); }
            }
        }

        private sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public NativeHandle() : base(true) { }
            protected override bool ReleaseHandle() => CloseHandle(handle);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern NativeHandle OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(NativeHandle process, out long creation, out long exit, out long kernel, out long user);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(NativeHandle process, uint access, out NativeHandle token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(NativeHandle token, int informationClass, IntPtr data, int length, out int returned);
        [DllImport("advapi32.dll")]
        private static extern bool IsValidSid(IntPtr sid);
        [DllImport("advapi32.dll")]
        private static extern int GetLengthSid(IntPtr sid);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
