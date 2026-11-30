#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;

namespace OniPlayerTests
{
    /// <summary>Identifies the runner independently of anything offered by a named-pipe server.</summary>
    internal sealed class RunPermit
    {
        internal string Attempt { get; }
        internal string Nonce { get; }
        internal string Scope { get; }
        internal int HostId { get; }
        internal long HostStartedMs { get; }
        internal System.DateTime DeadlineUtc { get; }

        private RunPermit(string attempt, string nonce, string scope, int pid, long startedMs, System.DateTime deadline)
        { Attempt = attempt; Nonce = nonce; Scope = scope; HostId = pid; HostStartedMs = startedMs; DeadlineUtc = deadline; }

        internal static RunPermit? Read(string accountLocalData)
        {
            if (string.IsNullOrWhiteSpace(accountLocalData) || !Path.IsPathRooted(accountLocalData)) return null;
            string path = Path.Combine(accountLocalData, "MaksymShostak", "OniPlayerTests", "active-attempt.json");
            if (!File.Exists(path)) return null;
            for (string? entry = path; entry != null; entry = Path.GetDirectoryName(entry))
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length <= 0 || file.Length > 4096) return null;
            using var reader = new StreamReader(file);
            var auth = JObject.Parse(reader.ReadToEnd());
            if ((int?)auth["schemaVersion"] != 1 || (string?)auth["state"] != "armed")
                return null;
            int? session = (int?)auth["sessionId"];
            using var player = Process.GetCurrentProcess();
            if (!session.HasValue || session.Value < 0 || !InSession(player.Id, session.Value)) return null;
            string id = (string?)auth["attemptId"] ?? "", nonce = (string?)auth["nonce"] ?? "", scope = (string?)auth["profileScope"] ?? "";
            int pid = (int?)auth["hostProcessId"] ?? 0;
            var deadline = ((System.DateTime?)auth["deadlineUtc"] ?? System.DateTime.MinValue).ToUniversalTime();
            if (!Guid.TryParseExact(id, "N", out _) || nonce.Length != 64 || !nonce.All(Uri.IsHexDigit) ||
                (scope != "isolated" && scope != "shared-profile-smoke") || pid <= 0 || deadline <= System.DateTime.UtcNow) return null;
            if (!InSession(pid, session.Value)) return null;
            using var owner = Process.GetProcessById(pid);
            long startMs = new DateTimeOffset(owner.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
            if (owner.HasExited || (long?)auth["hostStartedMs"] != startMs) return null;
            return new RunPermit(id, nonce, scope, pid, startMs, deadline);
        }

        // The Windows retail Mono Process.SessionId getter returns zero for every process.
        // Ask Windows about both PIDs so a different desktop session still cannot arm the companion.
        private static bool InSession(int pid, int expected) =>
            ProcessIdToSessionId((uint)pid, out uint actual) && actual == (uint)expected;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);
    }
}
