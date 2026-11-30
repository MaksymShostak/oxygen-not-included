using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace MaksymShostak.OniModPipeline.RetailPlayer;

/// <summary>Check all sessions that can share the active account's Documents and Unity data.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPlayerInventory
{
    internal static void RequireClosed(Process host)
    {
        using var identity = WindowsIdentity.GetCurrent();
        foreach (var player in Process.GetProcessesByName("OxygenNotIncluded"))
        {
            using (player)
            {
                if (player.HasExited) continue;
                if (player.SessionId == host.SessionId || OwnedBy(player.Id, identity.User!))
                    throw new InvalidOperationException("An ONI player is already open for this Windows profile.");
            }
        }
    }

    private static bool OwnedBy(int processId, SecurityIdentifier account)
    {
        using var handle = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle.IsInvalid && Marshal.GetLastWin32Error() == 87) return false; // Already exited.
        if (handle.IsInvalid || !OpenProcessToken(handle, 0x0008, out var token)) // TOKEN_QUERY
            throw new InvalidOperationException("Cannot establish ownership of another ONI process.", new Win32Exception(Marshal.GetLastWin32Error()));
        using (token)
        using (var owner = new WindowsIdentity(token.DangerousGetHandle())) return owner.User == account;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
}
