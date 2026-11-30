#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Loads one identified QA copy through ONI's load screen and samples two native simulation ticks.</summary>
    internal sealed class RetailSmoke : MonoBehaviour
    {
        private enum Phase { Identify, AuthorizeLoad, Menu, Scene, Sampling, Quit }
        private Phase phase;
        private SmokeConnection channel = null!;
        private Task<JObject>? pending;
        private bool quitRequested;
        private RunPermit permit = null!;
        private IReadOnlyList<KMod.Mod> mods = null!;
        private string attempt = "", nonce = "", fixturePath = "", fixtureHash = "";
        private double firstTime;
        private int firstFrame, world;
        private Process? host;
        private System.DateTime expiresUtc;
        private float nextHostCheck;

        internal void Begin(SmokeConnection connection, IReadOnlyList<KMod.Mod> loadedMods, RunPermit authorization)
        {
            channel = connection;
            mods = loadedMods;
            permit = authorization;
            pending = channel.ExchangeAsync(null);
        }

        private void Update()
        {
            try
            {
                if (host != null && Time.realtimeSinceStartup >= nextHostCheck)
                {
                    nextHostCheck = Time.realtimeSinceStartup + 1;
                    if (host.HasExited || System.DateTime.UtcNow >= expiresUtc)
                        throw new IOException("The QA runner is gone or its attempt has expired.");
                }
                if (quitRequested) VerifyActiveFixture();
                else if (pending != null)
                {
                    if (!pending.IsCompleted) return;
                    var message = pending.GetAwaiter().GetResult();
                    pending = null;
                    Receive(message);
                }
                else if (phase == Phase.Menu && MainMenu.Instance != null)
                    LoadFixture();
                else if (phase == Phase.Scene && Game.Instance != null && GameClock.Instance != null
                    && GameScheduler.Instance != null && ClusterManager.Instance != null && SpeedControlScreen.Instance != null)
                {
                    VerifyActiveFixture();
                    phase = Phase.Sampling;
                    if (SpeedControlScreen.Instance.IsPaused) SpeedControlScreen.Instance.Unpause(false);
                    GameScheduler.Instance.ScheduleNextGameTick("QA smoke first observation", FirstTick);
                }
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void Receive(JObject message)
        {
            if ((int?)message["schemaVersion"] != 1) throw new InvalidDataException("Unknown QA protocol.");
            string kind = (string?)message["kind"] ?? "";
            string id = (string?)message["attemptId"] ?? "";
            string challenge = (string?)message["nonce"] ?? "";
            if (phase == Phase.Identify)
            {
                if (kind != "identify" || id != permit.Attempt || challenge != permit.Nonce ||
                    (string?)message["profileScope"] != permit.Scope)
                    throw new InvalidDataException("Invalid QA identity request.");
                attempt = id;
                nonce = challenge;
                int pid = (int?)message["hostProcessId"] ?? 0;
                expiresUtc = permit.DeadlineUtc;
                if (pid != permit.HostId || !channel.IsAuthorizedServer(permit) || expiresUtc <= System.DateTime.UtcNow)
                    throw new InvalidDataException("The QA request is not owned by a live local runner.");
                host = Process.GetProcessById(pid);
                var identity = Identity((string?)message["profileScope"] == "isolated");
                phase = Phase.AuthorizeLoad;
                pending = channel.ExchangeAsync(identity);
                return;
            }
            if (id != attempt || challenge != nonce) throw new InvalidDataException("Wrong QA attempt.");
            if (kind == "load-fixture" && phase == Phase.AuthorizeLoad)
            {
                fixtureHash = (string?)message["fixtureSha256"] ?? "";
                if (fixtureHash.Length != 64 || !fixtureHash.All(Uri.IsHexDigit) || Game.Instance != null)
                    throw new InvalidDataException("Invalid fixture or existing game session.");
                // Only this attempt's fixed private copy can be selected by the protocol.
                fixturePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MaksymShostak", "OniPlayerTests", "attempts", attempt, "colony.sav");
                phase = Phase.Menu;
            }
            else if (kind == "quit" && phase == Phase.Quit)
            {
                VerifyActiveFixture();
                quitRequested = true;
                Application.Quit();
            }
            else throw new InvalidDataException("Unexpected smoke protocol phase.");
        }

        private JObject Identity(bool checkCloud)
        {
            var active = mods.Where(m => m.IsEnabledForActiveDlc()).ToArray();
            using var process = Process.GetCurrentProcess();
            var modules = new JArray();
            foreach (var mod in active)
            {
                if (mod.loaded_mod_data?.dlls == null) continue;
                foreach (var assembly in mod.loaded_mod_data.dlls)
                {
                    var name = assembly.GetName().Name;
                    if (name != "DeliveryTemperatureLimit" && name != "OniPlayerTests") continue;
                    modules.Add(new JObject { ["id"] = mod.staticID, ["name"] = name,
                        ["moduleId"] = assembly.ManifestModule.ModuleVersionId.ToString("D"),
                        ["path"] = assembly.Location, ["sha256"] = Hash(assembly.Location) });
                }
            }
            var reply = Envelope("identity");
            reply["processId"] = process.Id;
            // ChangeList is a const. Direct access would report the companion compiler's build after a game update.
            reply["gameBuild"] = (uint)(typeof(KleiVersion).GetField(nameof(KleiVersion.ChangeList))?.GetRawConstantValue()
                ?? throw new InvalidDataException("The game's changelist is unavailable."));
            reply["gameSha256"] = Hash(typeof(Game).Assembly.Location);
            reply["kleiRoot"] = Path.GetFullPath(Util.RootFolder());
            reply["modsRoot"] = Path.GetFullPath(KMod.Manager.GetDirectory());
            reply["persistentData"] = Application.persistentDataPath;
            reply["logPath"] = Application.consoleLogPath;
            reply["batch"] = Application.isBatchMode;
            reply["displayMode"] = Screen.fullScreenMode.ToString();
            reply["activeDlc"] = JArray.FromObject(DlcManager.GetActiveDLCIds());
            reply["steamCloudEnabled"] = checkCloud ? SteamCloudEnabled() : JValue.CreateNull();
            reply["activeMods"] = JArray.FromObject(active.Select(m => m.staticID).ToArray());
            reply["modules"] = modules;
            return reply;
        }

        private void LoadFixture()
        {
            if (Game.Instance != null) throw new InvalidOperationException("A colony is already active.");
            if (!string.Equals(Hash(fixturePath), fixtureHash, StringComparison.Ordinal))
                throw new InvalidDataException("QA save changed before load.");
            phase = Phase.Scene;
            UnityEngine.Debug.Log("[ONI Player Tests] loading " + attempt);
            // This retail overload accepts the named copy directly, without enumerating the player's colonies.
            LoadScreen.DoLoad(fixturePath);
        }

        private void FirstTick(object _)
        {
            if (phase != Phase.Sampling || !enabled) return;
            try
            {
                VerifyActiveFixture();
                firstTime = GameClock.Instance.GetTimeAsDouble();
                firstFrame = Time.frameCount;
                world = ClusterManager.Instance.activeWorldId;
                GameScheduler.Instance.ScheduleNextGameTick("QA smoke second observation", SecondTick);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void SecondTick(object _)
        {
            if (phase != Phase.Sampling || !enabled) return;
            try
            {
                VerifyActiveFixture();
                var observed = Envelope("ticks");
                observed["loadedPath"] = Path.GetFullPath(SaveLoader.GetActiveSaveFilePath());
                observed["fixtureSha256"] = fixtureHash;
                observed["firstTime"] = firstTime;
                observed["lastTime"] = GameClock.Instance.GetTimeAsDouble();
                observed["firstFrame"] = firstFrame;
                observed["lastFrame"] = Time.frameCount;
                observed["firstWorld"] = world;
                observed["lastWorld"] = ClusterManager.Instance.activeWorldId;
                phase = Phase.Quit;
                UnityEngine.Debug.Log("[ONI Player Tests] observed ticks " + attempt);
                pending = channel.ExchangeAsync(observed);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private bool IsActiveFixture()
        {
            string active = SaveLoader.GetActiveSaveFilePath();
            return fixturePath.Length != 0 && !string.IsNullOrWhiteSpace(active) &&
                string.Equals(Path.GetFullPath(active), fixturePath, StringComparison.OrdinalIgnoreCase);
        }

        // Steamworks is optional for the mod loader. Unknown availability cannot qualify an isolated run.
        private static JToken SteamCloudEnabled()
        {
            if (!SteamManager.Initialized) return JValue.CreateNull();
            var storage = Type.GetType("Steamworks.SteamRemoteStorage, com.rlabrecque.steamworks.net");
            bool? account = storage?.GetMethod("IsCloudEnabledForAccount", Type.EmptyTypes)?.Invoke(null, null) as bool?;
            bool? app = storage?.GetMethod("IsCloudEnabledForApp", Type.EmptyTypes)?.Invoke(null, null) as bool?;
            return account.HasValue && app.HasValue ? new JValue(account.Value && app.Value) : JValue.CreateNull();
        }

        private void VerifyActiveFixture()
        {
            if (Game.Instance == null || !IsActiveFixture()) throw new InvalidOperationException("Active save is not the QA copy.");
        }

        private JObject Envelope(string kind) => new JObject
            { ["schemaVersion"] = 1, ["kind"] = kind, ["attemptId"] = attempt, ["nonce"] = nonce };

        private static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private void Fail(Exception error)
        {
            UnityEngine.Debug.LogWarning("[ONI Player Tests] " + phase + " " + error.GetType().Name + " " + attempt);
            // A broken channel or user-driven scene change grants no authority over another colony.
            enabled = false;
            quitRequested = false;
            channel.Dispose();
            // Native scene loading is asynchronous. An authorized isolated load with no live world is also ours to end.
            if (permit.Scope == "isolated" && (IsActiveFixture() || (phase == Phase.Scene && Game.Instance == null)))
                Application.Quit();
        }

        private void OnDestroy()
        {
            host?.Dispose();
            channel?.Dispose();
        }

        private void OnApplicationQuit()
        {
            if (!quitRequested || !enabled) return;
            quitRequested = false;
            try
            {
                // A quit request can be vetoed. Only actual teardown of the same live fixture authorizes the terminal record.
                VerifyActiveFixture();
                var terminal = Envelope("quitting-fixture");
                terminal["loadedPath"] = Path.GetFullPath(SaveLoader.GetActiveSaveFilePath());
                terminal["world"] = ClusterManager.Instance.activeWorldId;
                // The already-waiting host reads this small frame. A lost reader must not hang the game during teardown.
                channel.SendAsync(terminal).Wait(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex) { UnityEngine.Debug.LogWarning("[ONI Player Tests] shutdown acknowledgement unavailable: " + ex.GetType().Name); }
            finally { channel.Dispose(); }
        }

    }
}
