#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Observe one authorized Moono launch in its private run home. Each stage uses a fresh player.</summary>
    internal sealed class MoonoPickupTrial : MonoBehaviour
    {
        private const string WarningTitle = "Delivery temperature limits are off";
        private const string WarningBody = "Make a copy of your colony save before you continue. Saving over the original could erase the temperature limits you set on buildings.";
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
        private const int BinCell = 137495;
        private const int LowK = 250, HighK = 295;
        private SmokeConnection channel = null!;
        private RunPermit permit = null!;
        private IReadOnlyList<KMod.Mod> mods = null!;
        private Task<JObject>? pending;
        private readonly JObject result = new JObject();
        private string stage = "", fixture = "", fixtureHash = "", checkpoint = "";
        private Assembly product = null!;
        private Process? host;
        private int earliestFrame, nextLog;
        private ConfirmDialogScreen? warningDialog;
        private int warningFirstFrame, warningLastFrame;
        private FixtureLoadControls? controls;
        private StorageDeliveryTrial? delivery;
        private PickupRouteObservation? route;
        private Game? ownedGame;
        private enum Phase { Waiting, Menu, Dismissed, Loading, Saving, Delivering, Reporting }
        private Phase phase;

        internal void Begin(SmokeConnection connection, IReadOnlyList<KMod.Mod> loaded, RunPermit authorization)
        {
            channel = connection;
            permit = authorization;
            mods = loaded;
            pending = channel.ExchangeAsync(null);
        }

        private void Update()
        {
            try
            {
                if (System.DateTime.UtcNow >= permit.DeadlineUtc || host?.HasExited == true)
                    throw new InvalidOperationException("The private player authorization expired.");
                if (pending != null)
                {
                    if (!pending.IsCompleted) return;
                    JObject command = pending.GetAwaiter().GetResult();
                    pending = null;
                    Receive(command);
                    return;
                }
                if (Time.frameCount < earliestFrame) return;

                if (phase == Phase.Menu || phase == Phase.Dismissed) ObserveMenu();
                else if (phase == Phase.Loading) ObserveLoad();
                else if (phase == Phase.Saving) WriteCheckpoint();
                else if (phase == Phase.Delivering) ObserveDelivery();
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[ONI Player Tests] Moono " + phase + " " + ex);
                if (phase == Phase.Waiting || phase == Phase.Reporting || host == null || host.HasExited)
                {
                    enabled = false;
                    return;
                }
                Finish(ex.Message);
            }
        }

        private void Receive(JObject command)
        {
            if ((int?)command["schemaVersion"] != 1 || (string?)command["attemptId"] != permit.Attempt ||
                (string?)command["nonce"] != permit.Nonce || !channel.IsAuthorizedServer(permit))
                throw new InvalidDataException("Invalid private Moono trial command.");
            if (phase == Phase.Reporting && (string?)command["kind"] == "moono-quit")
            {
                bool mayQuit = Game.Instance == null || OwnsFixture();
                enabled = false;
                if (mayQuit) Application.Quit();
                return;
            }
            if (phase != Phase.Waiting || (string?)command["kind"] != "moono-start")
                throw new InvalidDataException("Unexpected Moono trial request.");

            host = Process.GetProcessById(permit.HostId);
            stage = (string?)command["stage"] ?? "";
            phase = Phase.Menu;
            result["schemaVersion"] = 1;
            result["kind"] = "moono-result";
            result["attemptId"] = permit.Attempt;
            result["nonce"] = permit.Nonce;
            result["stage"] = stage;
            fixtureHash = (string?)command["fixtureSha256"] ?? "";
            if (stage != "warning" && stage != "delivery" && stage != "reload")
                throw new InvalidDataException("Unknown Moono trial stage.");

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Path.GetFullPath(Path.Combine(local, "..", ".."));
            string klei = Path.GetFullPath(Util.RootFolder());
            var run = Directory.GetParent(home);
            if (run == null || !run.Name.StartsWith("oni-moono-", StringComparison.Ordinal) ||
                !Same(home, Path.Combine(run.FullName, "home")) ||
                !Same(klei, Path.Combine(home, "Documents", "Klei", "OxygenNotIncluded")) ||
                !Same(Application.persistentDataPath, Path.Combine(home, "AppData", "LocalLow", "Klei", "Oxygen Not Included")) ||
                !Same(GetType().Assembly.Location, Path.Combine(klei, "mods", "Local", "OniPlayerTests", "OniPlayerTests.dll")) ||
                Game.Instance != null || Application.isBatchMode)
                throw new InvalidDataException("The player is outside its private Moono home.");
            string attemptRoot = Path.Combine(local, "MaksymShostak", "OniPlayerTests", "attempts", permit.Attempt);
            fixture = Path.Combine(attemptRoot, "colony.sav");
            checkpoint = Path.Combine(attemptRoot, "checkpoint.sav");
            var active = mods.Where(m => m.IsEnabledForActiveDlc()).ToArray();
            if (active.Length != 2 || active.Any(m => !m.IsLocal))
                throw new InvalidDataException("Expected only the local product and QA companion.");
            product = active.Single(m => m.staticID == "MaksymShostak.DeliveryTemperatureLimit").loaded_mod_data.dlls
                .Single(a => a.GetName().Name == "DeliveryTemperatureLimit");
            if (!Same(product.Location, Path.Combine(klei, "mods", "Local", "DeliveryTemperatureLimit", "DeliveryTemperatureLimit.dll")))
                throw new InvalidDataException("The product is outside the trial's private Local mod directory.");
            result["activeMods"] = JArray.FromObject(active.Select(m => m.staticID).ToArray());
            result["activeDlc"] = JArray.FromObject(DlcManager.GetActiveDLCIds());
            result["kleiRoot"] = klei;
            result["persistentData"] = Application.persistentDataPath;
            result["gameBuild"] = Convert.ToInt32(typeof(KleiVersion).GetField(nameof(KleiVersion.ChangeList))!.GetRawConstantValue());
            result["gameSha256"] = Hash(typeof(Game).Assembly.Location);
            result["productPath"] = product.Location;
            result["productSha256"] = Hash(product.Location);
            result["companionPath"] = GetType().Assembly.Location;
            result["companionSha256"] = Hash(GetType().Assembly.Location);
            result["hookPresent"] = HasPileHook();
            result["disabled"] = Disabled();
            if (stage == "warning")
            {
                var buffer = product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureSupportReporter", true)
                    .GetField("DiagnosticBuffer", Hidden)!.GetValue(null)!;
                var records = (IEnumerable)buffer.GetType().GetMethod("CaptureSnapshot", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(buffer, null);
                var entry = records.Cast<object>().Single(e => (string)e.GetType().GetProperty("Code")!.GetValue(e) == "DTL-GAMEPLAY-DISABLED");
                result["conflict"] = (string)entry.GetType().GetProperty("ExceptionMessage")!.GetValue(entry);
            }
            else if (Disabled() || HasPileHook())
                throw new InvalidOperationException("The hook is still present or temperature limits are disabled after restart.");
            Log("armed");
        }

        private bool Disabled()
        {
            object failure = product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureGameSessionHost", true)
                .GetField("RuntimeFailure", Hidden)!.GetValue(null)!;
            return (bool)failure.GetType().GetProperty("HasFailed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(failure);
        }

        private static bool HasPileHook()
        {
            var target = typeof(FetchManager.FetchablesByPrefabId).GetMethod("UpdatePickups", new[] { typeof(Navigator), typeof(int) });
            return Harmony.GetPatchInfo(target)?.Prefixes.Any(patch => patch.owner == "OniMoono.Host.GameTweaks.fetch-by-cell" &&
                patch.PatchMethod.DeclaringType?.FullName == "OniMoono.GameTweaks.FetchByCell" && patch.PatchMethod.Name == "GroupPre") == true;
        }

        private static string Text(ConfirmDialogScreen screen, string field) =>
            (typeof(ConfirmDialogScreen).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(screen) as LocText)?.text ?? "";

        private void ObserveMenu()
        {
            if (Game.Instance != null) throw new InvalidOperationException("A different colony has started.");
            if (MainMenu.Instance == null || !MainMenu.Instance.gameObject.activeInHierarchy || KScreenManager.Instance == null)
                return;
            var modal = FixtureLoadControls.TopModal();
            if (modal != null)
            {
                if (modal is VideoScreen intro && typeof(VideoScreen).GetField("videoSkippable",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public)?.GetValue(intro) is true)
                {
                    intro.Stop();
                    return;
                }
                if (!(modal is ConfirmDialogScreen dialog)) { WaitingFor(modal.GetType().Name); return; }
                string title = Text(dialog, "titleText"), body = Text(dialog, "popupMessage");
                if (!FixtureLoadControls.IsPlainNotice(dialog, title, body)) { WaitingFor("interactive dialog " + title); return; }
                if (title == WarningTitle && body == WarningBody && stage == "warning" && phase == Phase.Menu)
                {
                    // Count only consecutive observations of this exact foreground dialog.
                    int frame = Time.frameCount;
                    if (warningDialog != dialog || warningLastFrame != frame - 1) warningFirstFrame = frame;
                    warningDialog = dialog;
                    warningLastFrame = frame;
                    if (frame < 1850) return;
                    result["warningFirstFrame"] = warningFirstFrame;
                    result["warningLastFrame"] = warningLastFrame;
                    result["warningTitle"] = title;
                    result["warningBody"] = body;
                    dialog.OnSelect_OK();
                    phase = Phase.Dismissed;
                    earliestFrame = Time.frameCount + 45;
                    Log("acknowledged the inactive-limits dialog");
                    return;
                }
                if (title == "MOD EVENTS" && body.Contains("Installation succeeded") && !body.Contains("failed"))
                {
                    dialog.OnSelect_OK();
                    earliestFrame = Time.frameCount + 5;
                    return;
                }
                WaitingFor("menu dialog " + title);
                return;
            }

            if (stage == "warning")
            {
                if (phase != Phase.Dismissed) { WaitingFor("inactive-limits warning"); return; }
                result["warningDismissed"] = true;
                result["menuResponsive"] = true;
                result["hookPresent"] = HasPileHook();
                Finish(null);
                return;
            }
            SaveReloadFixture.RequireOrdinaryPath(fixture);
            if (!string.Equals(Hash(fixture), fixtureHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The private save changed before load.");
            var companion = mods.Single(m => m.staticID == "MaksymShostak.OniPlayerTests" && m.IsLocal && m.IsEnabledForActiveDlc());
            controls = FixtureLoadControls.Install(permit.Attempt, companion.label, OwnsFixture, allowSavedModNotice: true);
            phase = Phase.Loading;
            Log("loading the private copy");
            LoadScreen.DoLoad(fixture);
        }

        private void ObserveLoad()
        {
            if (Game.Instance == null || GameClock.Instance == null || ClusterManager.Instance == null ||
                SpeedControlScreen.Instance == null || !Game.Instance.GameStarted()) return;
            if (!OwnsFixture()) throw new InvalidDataException("Unexpected colony after load.");
            ownedGame = Game.Instance;
            controls!.AcknowledgeCompanionNotice();
            if (FixtureLoadControls.ActiveModal() is string modal) { WaitingFor("colony dialog " + modal); return; }
            // On a fresh reload GameStarted can precede both building and minion registration.
            int world = ClusterManager.Instance.activeWorldId;
            if (!Components.BuildingCompletes.Items.Any(b => b != null && b.Def?.PrefabID == StorageLockerConfig.ID &&
                    StorageBinFixture.InWorld(b.gameObject, world, out int cell) && cell == BinCell) ||
                !Components.LiveMinionIdentities.Items.Any(m => m != null && StorageBinFixture.InWorld(m.gameObject, world, out _)))
            {
                WaitingFor("the fixture bin and a living Duplicant in the same world");
                return;
            }
            controls.Dispose();
            if (!controls.Detached) throw new InvalidOperationException("Could not detach the fixture load observers.");
            var facts = StorageBinFixture.Capture(product, world);
            result["inventory"] = facts;
            result["loadedPath"] = Path.GetFullPath(SaveLoader.GetActiveSaveFilePath());
            result["fixtureSha256"] = Hash(fixture);
            var bin = ((JArray)facts["binExamples"]!).Single(example => (int)example["cell"]! == BinCell);
            bool reload = stage == "reload";
            if (reload && ((int?)bin["lowK"] != LowK || (int?)bin["highK"] != HighK || (bool?)bin["acceptsCeramic"] != true))
                throw new InvalidDataException("The reloaded bin did not retain both saved limits and the ceramic filter.");
            var cold = facts["coldest"]!;
            var hot = facts["hottest"]!;
            var plan = new JObject
            {
                ["world"] = world,
                ["binId"] = bin["id"],
                ["cell"] = BinCell,
                ["lowK"] = LowK,
                ["highK"] = HighK,
                ["phaseSeconds"] = 90,
                ["coldId"] = cold["id"],
                ["coldCell"] = cold["cell"],
                ["hotId"] = hot["id"],
                ["hotCell"] = hot["cell"],
                ["enableCeramic"] = !reload
            };
            result["plan"] = plan;
            route = new PickupRouteObservation(plan, reload);
            StorageDeliveryTrial.Start(permit.Attempt, plan, product, null, null, OwnsFixture, out delivery, route);
            var speed = SpeedControlScreen.Instance;
            if (!reload)
            {
                if (!speed.IsPaused) speed.Pause(false);
                phase = Phase.Saving;
                earliestFrame = Time.frameCount + 3;
            }
            else
                BeginDelivery();
        }

        private void WriteCheckpoint()
        {
            if (!OwnsFixture() || !SpeedControlScreen.Instance.IsPaused)
                throw new InvalidOperationException("The working copy must remain paused during checkpointing.");
            if (!Game.Instance.CanSave()) { WaitingFor("native save readiness"); return; }
            SaveReloadFixture.RequireOrdinaryPath(checkpoint);
            if (File.Exists(checkpoint) || File.Exists(Path.ChangeExtension(checkpoint, ".png")))
                throw new IOException("The private checkpoint is already occupied.");
            string saved = SaveLoader.Instance.Save(checkpoint, false, false);
            if (!Same(saved, checkpoint) || !OwnsFixture())
                throw new InvalidDataException("Unexpected save destination or active colony after checkpointing.");
            result["checkpointSha256"] = Hash(saved);
            Log("wrote native checkpoint");
            BeginDelivery();
        }

        private void BeginDelivery()
        {
            if (SpeedControlScreen.Instance.IsPaused) SpeedControlScreen.Instance.Unpause(false);
            phase = Phase.Delivering;
            Log("observing bounded delivery");
        }

        private void ObserveDelivery()
        {
            if (!OwnsFixture()) throw new InvalidOperationException("The active fixture changed.");
            if (!delivery!.CanReport) return;
            if (Disabled() || HasPileHook())
                throw new InvalidOperationException("The pickup authority or enforcement state changed.");
            var observations = delivery.Report();
            observations["choices"] = route!.Choices;
            delivery.Dispose();
            observations["cleanupFailed"] = !delivery.Detached;
            result["observations"] = observations;
            Finish(null);
        }

        private bool OwnsFixture() => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < permit.DeadlineUtc &&
            Game.Instance != null && (ownedGame == null || ReferenceEquals(ownedGame, Game.Instance)) &&
            Same(SaveLoader.GetActiveSaveFilePath(), fixture);

        private void Finish(string? error)
        {
            controls?.Dispose();
            delivery?.Dispose();
            result["error"] = error;
            phase = Phase.Reporting;
            pending = channel.ExchangeAsync(result);
        }

        private void WaitingFor(string message)
        {
            if (Time.frameCount < nextLog) return;
            nextLog = Time.frameCount + 240;
            Log("waiting for " + message);
        }

        private void Log(string message) => UnityEngine.Debug.Log("[ONI Player Tests] Moono " + stage + " " + message);

        private static bool Same(string? actual, string expected) => !string.IsNullOrWhiteSpace(actual) &&
            string.Equals(Path.GetFullPath(actual).TrimEnd('\\', '/'), Path.GetFullPath(expected).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        private static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private void OnDestroy()
        {
            controls?.Dispose();
            delivery?.Dispose();
            channel?.Dispose();
            host?.Dispose();
        }
    }

    /// <summary>Measure both candidate costs using the actual Duplicant and navigator at assignment.</summary>
    internal sealed class PickupRouteObservation
    {
        private readonly Pickupable hot, cold;
        internal bool Reload { get; }
        internal JArray Choices { get; } = new JArray();

        internal PickupRouteObservation(JObject plan, bool reload)
        {
            Reload = reload;
            int world = (int)plan["world"]!;
            hot = FixtureCeramicPile.Find((int)plan["hotId"]!, (int)plan["hotCell"]!, world);
            cold = FixtureCeramicPile.Find((int)plan["coldId"]!, (int)plan["coldCell"]!, world);
        }

        internal void Observe(FetchChore chore, Chore.Precondition.Context context, GameObject worker, int workerId,
            double time, bool hotRefusedAtAssignment)
        {
            if (hot == null || cold == null || hot.storage != null || cold.storage != null || Choices.Count >= 24) return;
            var navigator = worker.GetComponent<Navigator>();
            if (navigator == null || !(context.data is Pickupable selected)) return;
            // Read the two actual candidates retained by Klei's grouping for this material.
            if (!Game.Instance.fetchManager.prefabIdToFetchables.TryGetValue(hot.KPrefabID.PrefabTag, out var group)) return;
            var nearer = group.finalPickups.SingleOrDefault(p => p.pickupable == hot);
            var eligible = group.finalPickups.SingleOrDefault(p => p.pickupable == cold);
            if (nearer.pickupable == null || eligible.pickupable == null) return;
            Choices.Add(new JObject
            {
                ["worker"] = workerId,
                ["chore"] = chore.id,
                ["selected"] = selected.KPrefabID.InstanceID,
                ["time"] = time,
                ["hotRefusedAtAssignment"] = hotRefusedAtAssignment,
                ["hotId"] = hot.KPrefabID.InstanceID,
                ["coldId"] = cold.KPrefabID.InstanceID,
                ["hotK"] = hot.PrimaryElement.Temperature,
                ["coldK"] = cold.PrimaryElement.Temperature,
                ["hotKg"] = hot.PrimaryElement.Mass,
                ["coldKg"] = cold.PrimaryElement.Mass,
                ["hotUnreservedKg"] = hot.UnreservedFetchAmount,
                ["hotPriority"] = nearer.masterPriority,
                ["coldPriority"] = eligible.masterPriority,
                ["hotTagBitsHash"] = nearer.tagBitsHash,
                ["coldTagBitsHash"] = eligible.tagBitsHash,
                ["hotCost"] = hot.GetNavigationCost(navigator, hot.cachedCell),
                ["coldCost"] = cold.GetNavigationCost(navigator, cold.cachedCell)
            });
        }
    }
}
