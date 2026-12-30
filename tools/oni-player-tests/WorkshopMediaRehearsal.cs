#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>One opportunity to quit in the update that detached the observers. Only teardown may wait.</summary>
    internal sealed class MediaShutdown
    {
        private Task? write;
        private bool closed;

        public bool ContinueUpdate()
        {
            if (write != null) closed = true; // Unity vetoed or deferred quit. Observation continuity was lost.
            return !closed;
        }

        public bool Request(Task delivery)
        {
            if (closed || write != null) return false;
            write = delivery;
            return true;
        }

        public bool TryComplete(System.DateTime deadline, Func<System.DateTime> utcNow)
        {
            if (closed) return false;
            closed = true;
            if (write == null) return false;
            var remaining = deadline - utcNow();
            if (remaining <= TimeSpan.Zero) return false;
            var limit = TimeSpan.FromSeconds(2);
            try
            {
                return write.Wait(remaining < limit ? remaining : limit) &&
                    write.Status == TaskStatus.RanToCompletion && utcNow() < deadline;
            }
            catch (AggregateException) { return false; }
        }
    }

    /// <summary>Apply the host's windowed identity requirements to fresh Unity observations.</summary>
    internal static class MediaDisplay
    {
        public static bool IsWindowed(string mode, string graphics, bool batch) =>
            mode == "Windowed" && !batch && !string.IsNullOrWhiteSpace(graphics) && graphics != "Null";
    }

    /// <summary>One main-thread media rehearsal. No QA dispatcher, tick sampling or gameplay resume.</summary>
    internal sealed class WorkshopMediaRehearsal : MonoBehaviour
    {
        private enum Phase { Identify, Authorize, Menu, Loading, Settling, Held }
        private Phase phase;
        private SmokeConnection channel = null!;
        private RunPermit permit = null!;
        private IReadOnlyList<KMod.Mod> mods = null!;
        private Task<JObject> request = null!;
        private readonly MediaShutdown shutdown = new MediaShutdown();
        private string session = null!;
        private FixtureLoadControls? controls;
        private MediaSaveGuard guard = null!;
        private MethodInfo capture = null!;
        private object? productSession;
        private GameScheduler? scheduler;
        private ClusterManager? cluster;
        private SpeedControlScreen? speed;
        private int world;
        private Assembly product = null!;
        private WorkshopBinView? view;
        private int step = 3;
        private bool rendering, preparing, quitting;
        private bool clearAtUpdate;
        private long timeBits, generation;
        private static string LocalData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        internal void Begin(SmokeConnection connection, IReadOnlyList<KMod.Mod> loaded, RunPermit authorization)
        {
            channel = connection;
            permit = authorization;
            mods = loaded;
            request = channel.ExchangeAsync(null);
        }

        private void RequireOwner()
        {
            var current = RunPermit.Read(LocalData);
            if (current == null || current.Attempt != permit.Attempt || current.Nonce != permit.Nonce ||
                current.MediaFixture != permit.MediaFixture || current.MediaInventory != permit.MediaInventory ||
                current.HostId != permit.HostId || current.HostStartedMs != permit.HostStartedMs ||
                current.DeadlineUtc != permit.DeadlineUtc || !channel.IsAuthorizedServer(permit))
                throw new InvalidOperationException("The private media owner changed.");
        }

        private void Update()
        {
            try
            {
                if (!shutdown.ContinueUpdate()) throw new InvalidOperationException("The media player continued after quit.");
                if (System.DateTime.UtcNow >= permit.DeadlineUtc || !channel.IsAuthorizedServer(permit))
                    throw new InvalidOperationException("Media permit expired.");
                switch (phase)
                {
                    case Phase.Identify:
                    case Phase.Authorize:
                        if (request.IsCompleted) Receive(request.GetAwaiter().GetResult());
                        break;
                    case Phase.Menu:
                        if (Game.Instance != null) throw new InvalidOperationException("Another game is active.");
                        if (MainMenu.Instance != null && MainMenu.Instance.gameObject.activeInHierarchy) Load();
                        break;
                    case Phase.Loading:
                        CheckLoad();
                        break;
                    case Phase.Settling:
                        clearAtUpdate = CheckColony();
                        break;
                    case Phase.Held:
                        // Never let an outstanding pipe read hide a transient change of scene or simulation state.
                        RequireHeld();
                        if (!rendering && request.IsCompleted) Receive(request.GetAwaiter().GetResult());
                        break;
                }
            }
            catch (Exception ex) { Refuse(ex); }
        }

        private void Refuse(Exception ex)
        {
            string pause = "unknown", modal = "unknown";
            try
            {
                var current = SpeedControlScreen.Instance;
                if (current != null && controls != null)
                    pause = !current.IsPaused ? "unpaused" : controls.OwnsLoadPause(current) ? "owned" : "unowned";
                modal = FixtureLoadControls.ActiveModal() switch
                {
                    null => "none",
                    nameof(ConfirmDialogScreen) => "confirm",
                    nameof(KModalButtonMenu) => "button-menu",
                    "unknown" => "unknown",
                    _ => "other"
                };
            }
            catch (Exception) { } // Diagnostic reads must not prevent refusal.
            string bin = view != null ? $" bin={view.Stage}" : preparing && step == 5 ? " bin=construct" : "";
            try { if (view != null) bin += view.EditorDiagnostic(); }
            catch (Exception) { bin += " editors=unknown"; }
            UnityEngine.Debug.LogWarning($"[ONI Player Tests] Media rehearsal refused: {ex.GetType().Name} " +
                $"phase={phase} step={step} frame={Time.frameCount} {guard?.Diagnostic} pause={pause} modal={modal}{bin}");
            try { guard?.Refuse(); }
            finally { Stop(); }
        }

        private void Receive(JObject frame)
        {
            RequireOwner();
            if (phase == Phase.Identify && permit.MatchesMediaRequest(frame))
            {
                var reply = permit.MediaEnvelope("media-identity", 2);
                RetailSmoke.ObserveIdentity(reply, mods, permit, checkCloud: false);
                if (typeof(Game).Assembly.ManifestModule.ModuleVersionId != new Guid("41e84cff-1b2c-485b-a1a3-f7235d6240d6") ||
                    (string?)reply["gameSha256"] != "cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5")
                    throw new InvalidOperationException("The native save path has not been verified for this player.");
                RequireOwner();
                phase = Phase.Authorize;
                request = channel.ExchangeAsync(reply);
                return;
            }
            if (!permit.MatchesMediaCommand(frame, session, step)) throw new InvalidDataException("Unexpected media command.");
            if (phase == Phase.Authorize)
            {
                session = (string)frame["session"]!;
                phase = Phase.Menu;
                return;
            }
            if (phase != Phase.Held) throw new InvalidDataException("Unexpected media transition.");
            RequireHeld();
            if ((string?)frame["kind"] != "media-quit")
            {
                preparing = step == 5 || step == 9;
                if (step == 5) view = new WorkshopBinView(product, world, RequireHeld);
                if (step == 9) view!.BeginSecond();
                rendering = true;
                return;
            }
            quitting = true;
            view?.Observe();
            view?.Dispose();
            view = null;
            var detached = Observation("media-detached", step + 1);
            detached["detached"] = true;
            controls!.Dispose();
            if (!controls.Detached) throw new InvalidOperationException("The media observers did not detach.");
            // The media guard still observes pause and modal transitions after load controls detach.
            // The host must receive this final reply AND observe the quit callback and normal process exit.
            RequireHeld();
            if (!shutdown.Request(channel.SendAsync(detached))) throw new InvalidOperationException("Repeated media quit.");
            Application.Quit();
        }

        /// <summary>Advance native edits once per completed frame. Keep checking both holds while the host records.</summary>
        private IEnumerator RenderViews()
        {
            var end = new WaitForEndOfFrame();
            while (enabled && !quitting)
            {
                yield return end;
                if (!enabled || quitting) yield break;
                try
                {
                    if (phase == Phase.Settling)
                    {
                        if (!guard.EndLoadFrame(CheckColony() && clearAtUpdate)) continue;
                        guard.WatchPause(speed!);
                        RequireHeld();
                        phase = Phase.Held;
                        request = channel.ExchangeAsync(Observation("media-held", 4));
                        step = 5;
                        continue;
                    }
                    if (view == null)
                    {
                        RequireHeld();
                        continue;
                    }
                    // Both Advance and Observe check the same hold before touching the view.
                    if (rendering && preparing && view.Advance()) continue;
                    var facts = view.Observe();
                    if (!rendering) continue;
                    var reply = Observation("media-view", step + 1);
                    reply["render"] = Time.renderedFrameCount;
                    reply["shot"] = step < 9 ? "before" : "after";
                    reply["view"] = facts;
                    RequireHeld();
                    request = channel.ExchangeAsync(reply);
                    step += 2;
                    rendering = false;
                }
                catch (Exception ex) { Refuse(ex); }
            }
        }

        private static void RequireWindowed()
        {
            if (!MediaDisplay.IsWindowed(Screen.fullScreenMode.ToString(), SystemInfo.graphicsDeviceType.ToString(), Application.isBatchMode))
                throw new InvalidOperationException("The media player requires windowed graphics.");
        }

        private void Load()
        {
            RequireOwner();
            RequireWindowed();
            string path = Path.Combine(LocalData, "MaksymShostak", "OniPlayerTests", "attempts", permit.Attempt, "colony.sav");
            SaveReloadFixture.RequireOrdinaryPath(path);
            product = mods.Single(m => m.staticID == "MaksymShostak.DeliveryTemperatureLimit" && m.IsLocal && m.IsEnabledForActiveDlc())
                .loaded_mod_data.dlls.Single(a => a.GetName().Name == "DeliveryTemperatureLimit");
            capture = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureGameSessionHost", true), "TryCaptureCurrent");
            var companion = mods.Single(m => m.staticID == "MaksymShostak.OniPlayerTests" && m.IsLocal && m.IsEnabledForActiveDlc());
            // The host can disappear while ONI asynchronously opens the named save. Pin it independently here.
            var copy = File.OpenRead(path);
            try
            {
                if (SaveReloadFixture.Hash(path) != permit.MediaFixture || SaveLoader.LoadHeader(path, out _).isAutoSave)
                    throw new InvalidDataException("Only a verified manual Blueprints copy can be loaded.");
                var history = PrivateSaveHistory.Install(permit.Attempt, false, media: true);
                guard = MediaSaveGuard.Install(permit.Attempt, copy, history);
            }
            catch { copy.Dispose(); throw; }
            controls = FixtureLoadControls.Install(permit.Attempt, companion.label, () =>
                enabled && Game.Instance != null && guard.IsSelected && System.DateTime.UtcNow < permit.DeadlineUtc,
                allowSavedModNotice: true);
            guard.RequireInstalled();
            RequireOwner();
            if (Game.Instance != null || MainMenu.Instance == null || !MainMenu.Instance.gameObject.activeInHierarchy ||
                FixtureLoadControls.ActiveModal() != null)
                throw new InvalidOperationException("The main menu is no longer available.");
            RequireWindowed();
            phase = Phase.Loading;
            LoadScreen.DoLoad(path);
        }

        private object CaptureSession()
        {
            object?[] args = { null };
            if (!(bool)capture.Invoke(null, args)! || args[0] == null ||
                (int)AccessTools.Property(args[0]!.GetType(), "GameInstanceId").GetValue(args[0]) != Game.Instance.GetInstanceID())
                throw new InvalidOperationException("The product has no session for this colony.");
            return args[0]!;
        }

        private static long Generation(object current)
        {
            var value = AccessTools.Property(current.GetType(), "Generation").GetValue(current);
            return (long)AccessTools.Property(value.GetType(), "Value").GetValue(value);
        }

        private void CheckLoad()
        {
            RequireWindowed();
            if (!guard.IsSelected) throw new InvalidOperationException("The private selection changed.");
            guard.RequireInstalled();
            if (Game.Instance == null || !Game.Instance.GameStarted()) return;
            guard.RequireLoaded();
            RequireOwner();
            controls!.AcknowledgeCompanionNotice();
            guard.RequireLoaded();
            productSession = CaptureSession();
            generation = Generation(productSession);
            scheduler = GameScheduler.Instance;
            cluster = ClusterManager.Instance;
            speed = SpeedControlScreen.Instance;
            world = cluster.activeWorldId;
            timeBits = BitConverter.DoubleToInt64Bits(GameClock.Instance.GetTimeAsDouble());
            phase = Phase.Settling;
            clearAtUpdate = CheckColony();
            StartCoroutine(RenderViews());
        }

        private void RequireHeld()
        {
            if (!CheckColony()) throw new InvalidOperationException("A modal interrupted the media hold.");
        }

        private bool CheckColony()
        {
            RequireOwner();
            RequireWindowed();
            guard.RequireInstalled();
            guard.RequireLoaded();
            if (!Game.Instance.GameStarted() || scheduler == null || !ReferenceEquals(scheduler, GameScheduler.Instance) ||
                cluster == null || !ReferenceEquals(cluster, ClusterManager.Instance) || cluster.activeWorldId != world ||
                speed == null || !ReferenceEquals(speed, SpeedControlScreen.Instance) || !speed.IsPaused ||
                BitConverter.DoubleToInt64Bits(GameClock.Instance.GetTimeAsDouble()) != timeBits ||
                !ReferenceEquals(CaptureSession(), productSession) || Generation(productSession!) != generation)
                throw new InvalidOperationException("The media colony lost its verified load pause.");
            if (FixtureLoadControls.ActiveModal() != null) return false;
            if (!controls!.OwnsLoadPause(speed)) throw new InvalidOperationException("The load pause is not owned.");
            return true;
        }

        private JObject Observation(string kind, int number)
        {
            var reply = permit.MediaEnvelope(kind, number);
            reply["session"] = session;
            reply["generation"] = generation;
            reply["world"] = world;
            reply["game"] = Game.Instance.GetInstanceID();
            reply["timeBits"] = timeBits;
            reply["frame"] = Time.frameCount;
            reply["paused"] = true;
            reply["modal"] = false;
            return reply;
        }

        private void Stop()
        {
            enabled = false;
            view?.Dispose();
            view = null;
            controls?.Dispose();
            channel.Dispose();
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            view?.Dispose();
            controls?.Dispose();
            channel?.Dispose();
        }

        private void OnApplicationQuit()
        {
            if (guard == null) return;
            try
            {
                if (!enabled || controls?.Detached != true || phase != Phase.Held)
                    throw new InvalidOperationException("Unrequested media teardown.");
                RequireHeld();
                if (!shutdown.TryComplete(permit.DeadlineUtc, () => System.DateTime.UtcNow))
                    throw new InvalidOperationException("Media detachment was not delivered in time.");
                RequireHeld();
                if (System.DateTime.UtcNow >= permit.DeadlineUtc) throw new InvalidOperationException("Media permit expired.");
                guard.ObserveQuit();
            }
            catch (Exception ex)
            {
                guard.Refuse();
                UnityEngine.Debug.LogWarning("[ONI Player Tests] Media shutdown refused: " + ex.GetType().Name);
            }
        }
    }
}
