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
        internal string Scenario { get; }
        internal string PlayerMode { get; }
        internal string? MediaFixture { get; }
        internal string? MediaInventory { get; }
        internal int MediaProtocol { get; }
        private static string MediaScene(int protocol) => protocol == 7 ? "blueprints-construction" :
            protocol == 6 ? "proto-rocket" : protocol == 5 ? "blueprints-haul" :
            protocol == 4 ? "blueprints-cold" : "blueprints-delivery";
        internal JObject? StorageBinPlan { get; }
        internal JObject? ConstructionPlan { get; }
        internal JObject? SavePlan { get; }
        internal int HostId { get; }
        internal long HostStartedMs { get; }
        internal System.DateTime DeadlineUtc { get; }

        private RunPermit(string attempt, string nonce, string scope, string scenario, int pid, long startedMs,
            System.DateTime deadline, JObject? binPlan, JObject? constructionPlan, JObject? savePlan, string playerMode,
            string? mediaFixture = null, string? mediaInventory = null, int mediaProtocol = 0)
        {
            Attempt = attempt; Nonce = nonce; Scope = scope; Scenario = scenario;
            HostId = pid; HostStartedMs = startedMs; DeadlineUtc = deadline;
            StorageBinPlan = binPlan; ConstructionPlan = constructionPlan; SavePlan = savePlan; PlayerMode = playerMode;
            MediaFixture = mediaFixture; MediaInventory = mediaInventory;
            MediaProtocol = mediaProtocol;
        }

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
            var auth = SmokeConnection.ParseRecord(reader.ReadToEnd());
            if (auth["schemaVersion"]?.Type == JTokenType.Integer && (int?)auth["schemaVersion"] == 2)
                return ReadMedia(auth);
            if ((int?)auth["schemaVersion"] != 1 || (string?)auth["state"] != "armed" || auth["mediaPermit"] != null ||
                auth["mediaProtocol"] != null)
                return null;
            int? session = (int?)auth["sessionId"];
            using var player = Process.GetCurrentProcess();
            if (!session.HasValue || session.Value < 0 || !InSession(player.Id, session.Value)) return null;
            string id = (string?)auth["attemptId"] ?? "", nonce = (string?)auth["nonce"] ?? "", scope = (string?)auth["profileScope"] ?? "";
            string scenario = (string?)auth["scenario"] ?? "smoke";
            const string fallback = "storage-bin-fallback-copy";
            const string tile = "storage-tile-temperature-filter";
            const string construction = "construction-temperature-filter";
            const string ui = "temperature-side-screen";
            const string save = "save-load-temperature-limits";
            const string support = "live-support-report";
            const string moono = "moono-pickups";
            if (scenario != "smoke" && scenario != "storage-bin-fixture" && scenario != "storage-bin-temperature-filter" && scenario != fallback && scenario != tile && scenario != construction && scenario != ui && scenario != save && scenario != support && scenario != moono) return null;
            string mode = (string?)auth["playerMode"] ?? "windowed";
            if (mode != "windowed" && ((mode != "batch" && mode != "batch-nographics") || scope != "isolated" ||
                (scenario != "smoke" && scenario != "storage-bin-temperature-filter"))) return null;
            var savePlan = auth["savePlan"] as JObject;
            if ((scenario == save) != (savePlan != null)) return null;
            if (savePlan != null)
            {
                foreach (string flag in new[] { "verifyReloadedFilter", "prepareRefusalPiles", "stageRefusalPiles", "holdRefusalTemperature", "boardForSupply" })
                    if (savePlan[flag] != null && savePlan[flag]!.Type != JTokenType.Boolean) return null;
                if ((bool?)savePlan["stageRefusalPiles"] == true
                    ? savePlan["stageRefusalProtocol"]?.Type != JTokenType.Integer || (int?)savePlan["stageRefusalProtocol"] != 3
                    : savePlan["stageRefusalProtocol"] != null) return null;
                if ((bool?)savePlan["holdRefusalTemperature"] == true && (bool?)savePlan["stageRefusalPiles"] != true) return null;
                if (((bool?)savePlan["stageRefusalPiles"] == true && (bool?)savePlan["prepareRefusalPiles"] != true) ||
                    ((bool?)savePlan["prepareRefusalPiles"] == true && (bool?)savePlan["verifyReloadedFilter"] != true) ||
                    ((bool?)savePlan["verifyReloadedFilter"] == true && (bool?)savePlan["boardForSupply"] != true)) return null;
                if (savePlan["boardForSupply"] != null && (savePlan["boardForSupply"]!.Type != JTokenType.Boolean ||
                    ((bool)savePlan["boardForSupply"]! && (savePlan["tiles"] as JArray)?.Count != 1))) return null;
                bool Hash(string key) => (string?)savePlan[key] is string value && value.Length == 64 && value.All(Uri.IsHexDigit);
                if ((int?)savePlan["historyProtocol"] != 2 || !Hash("sourceHash") || !Hash("colony") || !Hash("sentinelColony") || !Hash("sentinelHash") ||
                    (string?)savePlan["sourceHash"] == (string?)savePlan["sentinelHash"] || (string?)savePlan["colony"] == (string?)savePlan["sentinelColony"] ||
                    ((string?)savePlan["kind"] != "legacy" && (string?)savePlan["kind"] != "current") || !(savePlan["bin"] is JObject bin) || ((int?)bin["id"] ?? -1) < 0 ||
                    !(savePlan["tiles"] is JArray tiles) || tiles.Count < 1 || tiles.Count > 16 || ((int?)savePlan["observationSeconds"] ?? 0) <= 0) return null;
            }
            var buildPlan = auth["constructionPlan"] as JObject;
            if ((scenario == construction) != (buildPlan != null)) return null;
            if (buildPlan != null)
            {
                if (!Guid.TryParseExact((string?)buildPlan["comparisonId"], "N", out _) || buildPlan["enabled"]?.Type != JTokenType.Boolean ||
                    new[] { "world", "cell", "coldId", "middleId", "hotId", "coldCell", "middleCell", "hotCell", "phaseSeconds" }
                        .Any(k => buildPlan[k]?.Type != JTokenType.Integer || (int)buildPlan[k]! < 0) || (int)buildPlan["phaseSeconds"]! == 0 ||
                    new[] { "coldId", "middleId", "hotId" }.Select(k => (int)buildPlan[k]!).Distinct().Count() != 3 ||
                    new[] { "cell", "coldCell", "middleCell", "hotCell" }.Select(k => (int)buildPlan[k]!).Distinct().Count() != 4) return null;
            }
            var binPlan = auth["storageBinPlan"] as JObject;
            if ((scenario == "storage-bin-temperature-filter" || scenario == fallback || scenario == tile || scenario == ui) != (binPlan != null) ||
                (scenario == fallback) != ((bool?)binPlan?["addFallback"] == true) ||
                (scenario == tile) != ((bool?)binPlan?["isStorageTile"] == true) || (scenario != tile && (bool?)binPlan?["placeTile"] == true)) return null;
            if (scenario == ui && ((int?)binPlan?["lowK"] != 0 || (int?)binPlan?["highK"] != 303 || (int?)binPlan?["fallbackSourceId"] >= 0 ||
                new[] { "world", "cell", "binId", "coldId", "hotId", "coldCell", "hotCell", "phaseSeconds" }
                    .Any(k => binPlan?[k]?.Type != JTokenType.Integer || (int)binPlan[k]! < 0) || (int)binPlan!["phaseSeconds"]! == 0)) return null;
            var resize = binPlan?["coldControl"];
            if (resize != null && resize.Type != JTokenType.Null)
            {
                if (scenario != tile || (int?)binPlan?["tileEvidenceVersion"] != 3 || !(resize is JObject masses)) return null;
                bool Numeric(JToken? value) => value?.Type == JTokenType.Integer || value?.Type == JTokenType.Float;
                if (!Numeric(masses["beforeKg"]) || !Numeric(masses["afterKg"])) return null;
                double before = (double)masses["beforeKg"]!, after = (double)masses["afterKg"]!;
                if (!(after > 0 && after < before && before <= float.MaxValue)) return null;
            }
            string sharedScope = scenario == support ? "shared-profile-support" : scenario == "smoke" ? "shared-profile-smoke" : scenario == save ? "shared-profile-save-reload" : scenario == ui ? "shared-profile-ui" : scenario == construction ? "shared-profile-construction" : scenario == tile ? "shared-profile-storage-tile" : scenario == fallback ?
                "shared-profile-storage-bin-fallback" : "shared-profile-storage-bin";
            int pid = (int?)auth["hostProcessId"] ?? 0;
            var deadline = ((System.DateTime?)auth["deadlineUtc"] ?? System.DateTime.MinValue).ToUniversalTime();
            bool validScope = scenario == moono ? scope == "moono-home" : scope == "isolated" || scope == sharedScope;
            if (!Guid.TryParseExact(id, "N", out _) || nonce.Length != 64 || !nonce.All(Uri.IsHexDigit) ||
                !validScope || pid <= 0 || deadline <= System.DateTime.UtcNow) return null;
            if (!MatchesHost(pid, session.Value, (long?)auth["hostStartedMs"])) return null;
            return new RunPermit(id, nonce, scope, scenario, pid, (long)auth["hostStartedMs"]!, deadline, binPlan, buildPlan, savePlan, mode);
        }

        private static bool MatchesHost(int pid, int session, long? expectedStart)
        {
            if (!InSession(pid, session)) return false;
            using var owner = Process.GetProcessById(pid);
            long startMs = new DateTimeOffset(owner.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
            return !owner.HasExited && expectedStart == startMs;
        }

        /// <summary>Schema two is inert unless an exact, live media permit belongs to this recovery revision.</summary>
        private static RunPermit? ReadMedia(JObject record)
        {
            if (record.Count != 5 || (string?)record["state"] != "media-recovery" ||
                !(record["mediaPermit"] is JObject media) || media.Count != 14 || (string?)media["state"] != "armed" ||
                (string?)media["scenario"] != "workshop-media" ||
                (string?)media["profileScope"] != "shared-profile-workshop-media" || (string?)media["playerMode"] != "windowed" ||
                media["mediaProtocol"]?.Type != JTokenType.Integer ||
                media["hostProcessId"]?.Type != JTokenType.Integer || media["hostStartedMs"]?.Type != JTokenType.Integer ||
                media["sessionId"]?.Type != JTokenType.Integer || media["deadlineUtc"]?.Type != JTokenType.Date ||
                record["attemptId"]?.Type != JTokenType.String || record["inventorySha256"]?.Type != JTokenType.String ||
                !JToken.DeepEquals(record["attemptId"], media["attemptId"]) ||
                !JToken.DeepEquals(record["inventorySha256"], media["inventorySha256"])) return null;
            int protocol = (int)media["mediaProtocol"]!;
            if (protocol < 3 || protocol > 7 || (string?)media["scene"] != MediaScene(protocol)) return null;
            string id = (string)record["attemptId"]!;
            var deadline = (System.DateTime)media["deadlineUtc"]!;
            bool Hash(string key) => media[key]?.Type == JTokenType.String &&
                (string?)media[key] is string value && value.Length == 64 && value.All(Uri.IsHexDigit) &&
                value == (key == "inventorySha256" ? value.ToUpperInvariant() : value.ToLowerInvariant());
            if (!Guid.TryParseExact(id, "N", out var guid) || guid.ToString("N") != id ||
                !Hash("inventorySha256") || !Hash("fixtureSha256") || !Hash("nonce") ||
                deadline.Kind != DateTimeKind.Utc || deadline <= System.DateTime.UtcNow) return null;
            using var player = Process.GetCurrentProcess();
            int session = (int)media["sessionId"]!, pid = (int)media["hostProcessId"]!;
            long start = (long)media["hostStartedMs"]!;
            if (session < 0 || !InSession(player.Id, session) || pid <= 0 || !MatchesHost(pid, session, start)) return null;
            return new RunPermit(id, (string)media["nonce"]!, (string)media["profileScope"]!, (string)media["scenario"]!,
                pid, start, deadline, null, null, null, "windowed", (string)media["fixtureSha256"]!, (string)media["inventorySha256"]!, protocol);
        }

        internal bool MatchesMediaRequest(JObject request) => MediaFixture != null && System.DateTime.UtcNow < DeadlineUtc &&
            JToken.DeepEquals(request, MediaEnvelope("media-identify", 1));

        /// <summary>A fresh host challenge binds one load. Only that challenge can later close the live colony.</summary>
        internal bool MatchesMediaCommand(JObject request, string? session, int step)
        {
            if (MediaFixture == null || System.DateTime.UtcNow >= DeadlineUtc ||
                request["session"]?.Type != JTokenType.String || !(request["session"]!.Value<string>() is string challenge) ||
                !Guid.TryParseExact(challenge, "N", out var guid) || guid == Guid.Empty || guid.ToString("N") != challenge ||
                challenge == Attempt) return false;
            if ((session == null) != (step == 3)) return false;
            JObject expected;
            if (step == 3) expected = MediaEnvelope("media-load", step);
            else if (step == 5 || step == 7 || step == 9 || step == 11 || step == 13 ||
                (MediaProtocol == 5 && (step == 15 || step == 17 || step == 19)))
            {
                // Capture errors can close a still-owned scene instead of advancing the shot.
                if (request["kind"]?.Value<string>() == "media-quit") expected = MediaEnvelope("media-quit", step);
                else if (step >= 13)
                {
                    if (MediaProtocol != 5 || step == 19) return false;
                    expected = MediaEnvelope(step == 13 ? "media-haul" : step == 15 ? "media-check-haul" : "media-clear", step);
                }
                else
                {
                    expected = MediaEnvelope(step == 5 || step == 9 ? "media-prepare" : "media-confirm", step);
                    expected["shot"] = step < 9 ? "before" : "after";
                }
            }
            else return false;
            expected["session"] = session ?? challenge;
            return JToken.DeepEquals(request, expected);
        }

        internal JObject MediaEnvelope(string kind, int step) => new JObject
        {
            ["schemaVersion"] = 1, ["kind"] = kind, ["step"] = step, ["mediaProtocol"] = MediaProtocol,
            ["attemptId"] = Attempt, ["nonce"] = Nonce, ["scenario"] = Scenario, ["scene"] = MediaScene(MediaProtocol),
            ["profileScope"] = Scope, ["playerMode"] = PlayerMode, ["fixtureSha256"] = MediaFixture
        };

        // The Windows retail Mono Process.SessionId getter returns zero for every process.
        // Ask Windows about both PIDs so a different desktop session still cannot arm the companion.
        private static bool InSession(int pid, int expected) =>
            ProcessIdToSessionId((uint)pid, out uint actual) && actual == (uint)expected;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);
    }
}
