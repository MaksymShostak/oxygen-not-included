#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        internal System.DateTime DeadlineUtc { get; }

        private RunPermit(string attempt, string nonce, string scope, int pid, System.DateTime deadline)
        { Attempt = attempt; Nonce = nonce; Scope = scope; HostId = pid; DeadlineUtc = deadline; }

        internal static RunPermit? Read(string accountLocalData, int sessionId)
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
            if ((int?)auth["schemaVersion"] != 1 || (string?)auth["state"] != "armed" || (int?)auth["sessionId"] != sessionId)
                return null;
            string id = (string?)auth["attemptId"] ?? "", nonce = (string?)auth["nonce"] ?? "", scope = (string?)auth["profileScope"] ?? "";
            int pid = (int?)auth["hostProcessId"] ?? 0;
            var deadline = ((System.DateTime?)auth["deadlineUtc"] ?? System.DateTime.MinValue).ToUniversalTime();
            if (!Guid.TryParseExact(id, "N", out _) || nonce.Length != 64 || !nonce.All(Uri.IsHexDigit) ||
                (scope != "isolated" && scope != "shared-profile-smoke") || pid <= 0 || deadline <= System.DateTime.UtcNow) return null;
            using var owner = Process.GetProcessById(pid);
            long startMs = new DateTimeOffset(owner.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
            if (owner.HasExited || owner.SessionId != sessionId || (long?)auth["hostStartedMs"] != startMs) return null;
            return new RunPermit(id, nonce, scope, pid, deadline);
        }
    }
}
