#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Require one Local product and the reporting Local companion, each with only its own DLL.</summary>
    internal sealed class MediaModuleInventory
    {
        private bool product, companion;
        public bool Invalid { get; private set; }
        public bool Eligible => !Invalid && product && companion;

        /// <summary>Observe every supplied mod. Disabled entries may remain only without loaded assemblies.</summary>
        public void Observe(bool enabled, string id, bool local, Assembly[]? dlls)
        {
            if (!enabled)
            {
                // Disabling a mod after load does not unload its code.
                if (dlls != null && dlls.Length != 0) Invalid = true;
            }
            else if (!local || dlls == null || dlls.Length != 1 || dlls[0] == null)
                Invalid = true;
            else if (!product && id == "MaksymShostak.DeliveryTemperatureLimit" && dlls[0].GetName().Name == "DeliveryTemperatureLimit")
                product = true;
            else if (!companion && id == "MaksymShostak.OniPlayerTests" && dlls[0].GetName().Name == "OniPlayerTests" &&
                ReferenceEquals(dlls[0], typeof(MediaModuleInventory).Assembly))
                companion = true;
            else
                Invalid = true;
        }
    }

    /// <summary>Loads one identified QA copy through ONI's load screen and samples two native simulation ticks.</summary>
    internal sealed class RetailSmoke : MonoBehaviour
    {
        private enum Phase { Identify, AuthorizeLoad, Menu, Scene, Sampling, BinPreparation, BinBounded, BinRelaxed, Construction, SideScreen, Support, SaveReady, SaveQuiesce, SaveMenu, SaveNext, SaveSupply, Quit }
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
        private SmokeSamplingStart samplingStart = new SmokeSamplingStart();
        private FixtureLoadControls? loadControls;
        private Game? sampledGame;
        private JObject? binFixture;
        private bool sentBinFixture;
        private StorageDeliveryTrial? binTrial;
        private bool binStarted;
        private BinCopyFixture? extraBin;
        private StorageTileFixture? tileFixture;
        private double placementStart;
        private ConstructionFixture? construction;
        private SideScreenTrial? sideScreen;
        private SupportDialogTrial? support;
        private bool supportStarted;
        private SaveReloadFixture? saveTrial;
        private RocketSupplyFixture? rocketSupply;
        private PrivateSaveHistory? privateHistory;
        private string saveStage = "source", nextSaveStage = "";
        private JObject? transitionTicks;
        private Game? departingGame;
        private int pauseFrame;
        private float transitionStarted, nextMenuDiagnostic;
        private JObject? constructionStartup;
        private JObject? finalBounded;
        private GameClock? sampledClock;
        private GameScheduler? sampledScheduler;
        private float nextSamplingCheck;
        private int readinessMessages;
        private SmokeSamplingStart.Action? lastDecision;
        private int samplesPendingReported;
        private float nextPendingReport;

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
                else if ((phase == Phase.Scene || phase == Phase.Sampling) && Time.realtimeSinceStartup >= nextSamplingCheck)
                {
                    nextSamplingCheck = Time.realtimeSinceStartup + 0.25f;
                    CheckSimulation();
                }
                else if (phase == Phase.BinPreparation && Time.realtimeSinceStartup >= nextSamplingCheck)
                {
                    nextSamplingCheck = Time.realtimeSinceStartup + 0.25f;
                    PrepareBinTrial();
                }
                else if (phase == Phase.SaveReady || phase == Phase.SaveQuiesce)
                {
                    VerifySampleSource();
                    try
                    {
                        if (Time.realtimeSinceStartup - transitionStarted > 45) throw new InvalidOperationException("The native safe-save or preview completion control did not settle.");
                        var pause = PauseScreen.Instance;
                        if (Time.frameCount <= pauseFrame + 1 || pause == null || !pause.IsScreenActive() || !SpeedControlScreen.Instance.IsPaused) return;
                        if (phase == Phase.SaveReady)
                        {
                            if (!Game.Instance.CanSave()) return;
                            saveTrial!.Save(privateHistory ?? throw new InvalidOperationException("The private profile writers are not protected."));
                            UnityEngine.Debug.Log("[ONI Player Tests] wrote native checkpoint " + attempt);
                            ReturnForSave("sentinel");
                        }
                        else
                        {
                            if (saveStage == "source" && !saveTrial!.PreviewFinished()) return;
                            saveTrial!.EnterMenu(saveStage); nextMenuDiagnostic = Time.realtimeSinceStartup + 4; phase = Phase.SaveMenu;
                        }
                    }
                    catch (Exception ex) { FinishSave(ex); }
                }
                else if (phase == Phase.SaveMenu)
                {
                    if (Time.realtimeSinceStartup >= nextMenuDiagnostic)
                    {
                        nextMenuDiagnostic = Time.realtimeSinceStartup + 15;
                        UnityEngine.Debug.Log("[ONI Player Tests] awaiting main menu " + attempt + " game=" + (Game.Instance != null) +
                            " menu=" + (MainMenu.Instance != null && MainMenu.Instance.gameObject.activeInHierarchy));
                    }
                    if (Game.Instance != null)
                    {
                        if (!ReferenceEquals(Game.Instance, departingGame) || (!string.IsNullOrEmpty(SaveLoader.GetActiveSaveFilePath()) && !IsActiveFixture()))
                            throw new InvalidOperationException("The selected colony changed outside the authorized return to menu.");
                    }
                    else if (MainMenu.Instance != null && MainMenu.Instance.gameObject.activeInHierarchy)
                    {
                        saveTrial!.SawMenu(); saveStage = nextSaveStage;
                        fixturePath = saveStage == "sentinel" ? saveTrial.Sentinel : saveTrial.Checkpoint;
                        fixtureHash = saveStage == "sentinel" ? (string)permit.SavePlan!["sentinelHash"]! : saveTrial.CheckpointHash;
                        samplingStart = new SmokeSamplingStart(); sampledGame = null; sampledClock = null; sampledScheduler = null;
                        lastDecision = null; nextSamplingCheck = 0; firstTime = 0; readinessMessages = 0;
                        phase = Phase.Menu; LoadFixture();
                    }
                }
                else if (phase == Phase.SaveNext)
                {
                    VerifySampleSource();
                    try
                    {
                        if (saveStage == "sentinel") { saveTrial!.ObserveSentinel(transitionTicks!); ReturnForSave("checkpoint"); }
                        else
                        {
                            saveTrial!.ObserveReload(transitionTicks!);
                            StorageDeliveryTrial.StartAfterReload(attempt, ProductAssembly(), saveTrial, (int)permit.SavePlan!["observationSeconds"]!,
                                () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc && Game.Instance == sampledGame && IsActiveFixture(), out binTrial);
                            if ((bool?)permit.SavePlan["boardForSupply"] == true)
                            {
                                rocketSupply = new RocketSupplyFixture(saveTrial,
                                    () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc && Game.Instance == sampledGame && IsActiveFixture());
                                saveTrial.Facts["boarding"] = rocketSupply.Facts;
                                try { rocketSupply.Prepare(); }
                                catch (InvalidOperationException ex) { rocketSupply.Facts["issue"] = ex.Message; }
                            }
                            phase = Phase.SaveSupply;
                        }
                    }
                    catch (Exception ex) { FinishSave(ex); }
                }
                else if (phase == Phase.SaveSupply && Time.realtimeSinceStartup >= nextSamplingCheck)
                {
                    nextSamplingCheck = Time.realtimeSinceStartup + 0.25f; VerifySampleSource();
                    rocketSupply?.Observe();
                    if (rocketSupply == null ? binTrial!.CanReport : binTrial!.CanReportAfterBoarding(rocketSupply))
                    { saveTrial!.Facts["supply"] = binTrial.Report(); FinishSave(null); }
                }
                else if (phase == Phase.Support)
                {
                    VerifySampleSource();
                    try { if (!support!.Advance()) FinishSupport(null); }
                    catch (Exception ex) { FinishSupport(ex); }
                }
                else if (phase == Phase.SideScreen)
                {
                    VerifySampleSource();
                    try { if (!sideScreen!.Advance()) FinishSideScreen(null); }
                    catch (Exception ex) { FinishSideScreen(ex); }
                }
                else if (phase == Phase.Construction && Time.realtimeSinceStartup >= nextSamplingCheck)
                {
                    nextSamplingCheck = Time.realtimeSinceStartup + 0.25f;
                    VerifySampleSource();
                    if (binTrial!.CanReport)
                    {
                        var reply = Envelope("construction-observed");
                        reply["observations"] = binTrial.Report();
                        binTrial.Dispose();
                        UnityEngine.Debug.Log("[ONI Player Tests] observed construction " + attempt);
                        phase = Phase.Quit; pending = channel.ExchangeAsync(reply);
                    }
                }
                else if ((phase == Phase.BinBounded || phase == Phase.BinRelaxed) && Time.realtimeSinceStartup >= nextSamplingCheck)
                {
                    nextSamplingCheck = Time.realtimeSinceStartup + 0.25f;
                    VerifySampleSource();
                    if (binTrial!.CanReport)
                    {
                        bool relaxed = phase == Phase.BinRelaxed;
                        var reply = Envelope(relaxed ? "bin-relaxed" : "bin-bounded");
                        var observations = binTrial.Report();
                        reply["observations"] = observations;
                        if (relaxed)
                        {
                            reply["finalBounded"] = finalBounded;
                            binTrial.Dispose();
                            observations["cleanupFailed"] = !binTrial.Detached;
                        }
                        UnityEngine.Debug.Log("[ONI Player Tests] observed " + phase + " " + attempt);
                        phase = Phase.Quit;
                        pending = channel.ExchangeAsync(reply);
                    }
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
                    (string?)message["profileScope"] != permit.Scope || ((string?)message["scenario"] ?? "smoke") != permit.Scenario ||
                    ((string?)message["playerMode"] ?? "windowed") != permit.PlayerMode)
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
                if (PrivateSaveHistory.Required(permit.Scope, permit.SavePlan != null))
                    privateHistory = PrivateSaveHistory.Install(attempt, permit.SavePlan != null);
                phase = Phase.Menu;
            }
            else if (kind == "inspect-bin-fixture" && phase == Phase.Quit && permit.Scenario == "storage-bin-fixture" &&
                !sentBinFixture && binFixture != null)
            {
                VerifySampleSource();
                var reply = Envelope("bin-fixture");
                reply["beforePlay"] = binFixture;
                reply["facts"] = ReadBinFixture();
                UnityEngine.Debug.Log("[ONI Player Tests] observed storage inventory " + attempt);
                sentBinFixture = true;
                pending = channel.ExchangeAsync(reply);
            }
            else if (kind == "start-save-reload" && phase == Phase.Quit && permit.SavePlan != null && saveTrial == null &&
                JToken.DeepEquals(message["plan"], permit.SavePlan))
            {
                VerifySampleSource(); saveTrial = new SaveReloadFixture(ProductAssembly(), permit.SavePlan, fixturePath);
                try
                {
                    SaveReloadFixture.RequireOrdinaryPath(saveTrial.Sentinel);
                    if (Hash(saveTrial.Sentinel) != (string?)permit.SavePlan["sentinelHash"]) throw new InvalidOperationException("The private intervening save changed.");
                    OpenSavePause(); phase = Phase.SaveReady;
                }
                catch (Exception ex) { FinishSave(ex); }
            }
            else if (kind == "start-support" && phase == Phase.Quit && permit.Scenario == "live-support-report" && !supportStarted)
            {
                VerifySampleSource(); supportStarted = true;
                try
                {
                    support = new SupportDialogTrial(attempt, ProductAssembly(),
                        () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc && Game.Instance == sampledGame && IsActiveFixture());
                    UnityEngine.Debug.Log("[ONI Player Tests] observing support report " + attempt);
                    phase = Phase.Support;
                }
                catch (Exception ex) { FinishSupport(ex); }
            }
            else if (kind == "start-side-screen" && phase == Phase.Quit && permit.Scenario == "temperature-side-screen" && permit.StorageBinPlan != null &&
                sideScreen == null && !binStarted && JToken.DeepEquals(message["plan"], permit.StorageBinPlan))
            {
                VerifySampleSource(); binStarted = true;
                try
                {
                    sideScreen = new SideScreenTrial(attempt, permit.StorageBinPlan, ProductAssembly(),
                        () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc && Game.Instance == sampledGame && IsActiveFixture());
                    phase = Phase.SideScreen;
                }
                catch (Exception ex) { FinishSideScreen(ex); }
            }
            else if (kind == "start-construction" && phase == Phase.Quit && permit.ConstructionPlan != null && construction == null &&
                constructionStartup != null && JToken.DeepEquals(message["plan"], permit.ConstructionPlan))
            {
                VerifySampleSource();
                var product = ProductAssembly();
                var plan = permit.ConstructionPlan;
                construction = new ConstructionFixture(product, plan);
                try
                {
                    construction.Place(plan, product, constructionStartup);
                    StorageDeliveryTrial.StartConstruction(attempt, plan, product, construction,
                        () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc && Game.Instance == sampledGame && IsActiveFixture(), out binTrial);
                    phase = Phase.Construction;
                    UnityEngine.Debug.Log("[ONI Player Tests] observing construction " + attempt);
                }
                catch (Exception ex)
                {
                    var reply = Envelope("construction-observed");
                    UnityEngine.Debug.LogWarning("[ONI Player Tests] construction setup " + ex);
                    reply["observations"] = new JObject { ["ready"] = false, ["setup"] = construction.Facts.DeepClone(), ["cleanupFailed"] = binTrial != null && !binTrial.Detached,
                        ["reason"] = ex is InvalidOperationException ? ex.Message : "The native construction setup was unavailable: " + ex.GetType().Name };
                    pending = channel.ExchangeAsync(reply);
                }
            }
            else if (kind == "start-bin" && phase == Phase.Quit &&
                (permit.Scenario == "storage-bin-temperature-filter" || permit.Scenario == "storage-bin-fallback-copy" || permit.Scenario == "storage-tile-temperature-filter") &&
                permit.StorageBinPlan != null && !binStarted && JToken.DeepEquals(message["plan"], permit.StorageBinPlan))
            {
                VerifySampleSource();
                binStarted = true;
                placementStart = GameClock.Instance.GetTimeAsDouble();
                phase = Phase.BinPreparation;
                PrepareBinTrial();
            }
            else if (kind == "relax-bin" && phase == Phase.Quit && binTrial != null && finalBounded == null)
            {
                VerifySampleSource();
                finalBounded = binTrial.Report();
                binTrial.Relax();
                phase = Phase.BinRelaxed;
                UnityEngine.Debug.Log("[ONI Player Tests] relaxed storage-bin trial " + attempt);
            }
            else if (kind == "quit" && phase == Phase.Quit)
            {
                VerifyActiveFixture();
                binTrial?.Dispose();
                sideScreen?.Dispose();
                support?.Dispose();
                quitRequested = true;
                Application.Quit();
            }
            else throw new InvalidDataException("Unexpected smoke protocol phase.");
        }

        private void ReturnForSave(string stage)
        {
            VerifySampleSource(); nextSaveStage = stage; departingGame = Game.Instance;
            OpenSavePause(); phase = Phase.SaveQuiesce;
        }

        private void OpenSavePause()
        {
            var pause = PauseScreen.Instance ?? throw new InvalidOperationException("The game's pause screen is unavailable.");
            if (!pause.IsScreenActive()) pause.Show(true);
            pauseFrame = Time.frameCount; transitionStarted = Time.realtimeSinceStartup;
        }

        private void FinishSave(Exception? error)
        {
            rocketSupply?.ReleaseStagingGuards();
            VerifyActiveFixture(); binTrial?.Dispose();
            var facts = saveTrial!.Facts;
            facts["lastStage"] = saveStage; facts["terminalWorld"] = ClusterManager.Instance.activeWorldId;
            if (error != null)
            {
                facts["issue"] = error is InvalidOperationException ? error.Message : "Native save stage unavailable: " + error.GetType().Name;
                UnityEngine.Debug.LogWarning("[ONI Player Tests] save test " + error);
            }
            var reply = Envelope("save-observed"); reply["observations"] = facts;
            UnityEngine.Debug.Log("[ONI Player Tests] observed save round trip " + attempt);
            phase = Phase.Quit; pending = channel.ExchangeAsync(reply);
        }

        private void FinishSupport(Exception? error)
        {
            support?.Dispose();
            var facts = support?.Facts ?? new JObject();
            if (error != null)
            {
                UnityEngine.Debug.LogWarning("[ONI Player Tests] support dialog " + error);
                facts["issue"] = "Live support dialog stopped at " + error.GetType().Name;
            }
            facts["observersDetached"] = support == null || support.Detached;
            var reply = Envelope("support-observed"); reply["observations"] = facts;
            UnityEngine.Debug.Log("[ONI Player Tests] observed support report " + attempt);
            phase = Phase.Quit; pending = channel.ExchangeAsync(reply);
        }

        private void FinishSideScreen(Exception? error)
        {
            sideScreen?.Dispose();
            var facts = sideScreen?.Facts ?? new JObject();
            if (error != null)
            {
                UnityEngine.Debug.LogWarning("[ONI Player Tests] side screen " + error);
                facts["issue"] = error is InvalidOperationException ? error.Message : "Live UI unavailable: " + error.GetType().Name;
            }
            facts["observersDetached"] = sideScreen == null || sideScreen.Detached;
            var reply = Envelope("side-screen-observed"); reply["observations"] = facts;
            UnityEngine.Debug.Log("[ONI Player Tests] observed side screen " + attempt);
            phase = Phase.Quit; pending = channel.ExchangeAsync(reply);
        }

        private void PrepareBinTrial()
        {
            VerifySampleSource();
            if (host == null || host.HasExited || System.DateTime.UtcNow >= expiresUtc)
                throw new IOException("The fixture setup authorization expired.");
            try
            {
                var product = mods.Single(m => m.staticID == "MaksymShostak.DeliveryTemperatureLimit" && m.IsEnabledForActiveDlc());
                var assembly = product.loaded_mod_data.dlls.Single(a => a.GetName().Name == "DeliveryTemperatureLimit");
                var plan = permit.StorageBinPlan!;
                if (permit.Scenario == "storage-bin-fallback-copy")
                {
                    // Place exactly once; ONI may register the new building on a later native frame.
                    extraBin ??= BinCopyFixture.Place(plan);
                    if (!extraBin.IsSpawned(assembly.GetType("DeliveryTemperatureLimit.TemperatureLimit", true)))
                    {
                        if (GameClock.Instance.GetTimeAsDouble() - placementStart >= (int)plan["phaseSeconds"]!)
                            throw new InvalidOperationException("The newly placed receiver did not register before the fixture deadline.");
                        return;
                    }
                }
                if (permit.Scenario == "storage-tile-temperature-filter")
                {
                    tileFixture ??= StorageTileFixture.Locate(plan);
                    var type = assembly.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
                    if (!tileFixture.Prepare(plan, type, ElementLoader.FindElementByHash(SimHashes.Ceramic).tag))
                    {
                        if (GameClock.Instance.GetTimeAsDouble() - placementStart >= (int)plan["phaseSeconds"]!)
                            throw new InvalidOperationException("ONI did not finish applying the tile's Ceramic selection before the setup deadline.");
                        return;
                    }
                }
                StorageDeliveryTrial.Start(attempt, plan, assembly, extraBin, tileFixture, StorageDeliverySetup.Configure,
                    () => enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc &&
                        Game.Instance == sampledGame && IsActiveFixture(), out binTrial);
                phase = Phase.BinBounded;
                UnityEngine.Debug.Log("[ONI Player Tests] bounded storage-bin trial " + attempt);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[ONI Player Tests] bin setup " + ex.GetType().Name + ": " + ex.Message);
                var reply = Envelope("bin-bounded");
                reply["observations"] = new JObject { ["ready"] = false, ["cleanupFailed"] = binTrial != null && !binTrial.Detached,
                    ["tileSetup"] = tileFixture?.Setup.DeepClone(),
                    ["reason"] = ex is InvalidOperationException ? ex.Message : "Native observer or fixture setup unavailable." };
                phase = Phase.Quit;
                pending = channel.ExchangeAsync(reply);
            }
        }

        private JObject Identity(bool checkCloud)
        {
            var reply = Envelope("identity");
            ObserveIdentity(reply, mods, permit, checkCloud);
            if (permit.ConstructionPlan != null) reply["constructionStartup"] = constructionStartup = ConstructionFixture.Settings(ProductAssembly());
            return reply;
        }

        /// <summary>Report the same native observations for QA and media, with stronger module attribution for media.</summary>
        internal static void ObserveIdentity(JObject reply, IReadOnlyList<KMod.Mod> mods, RunPermit permit, bool checkCloud)
        {
            using var process = Process.GetCurrentProcess();
            var activeIds = new JArray();
            var modules = new JArray();
            var media = permit.MediaFixture == null ? null : new MediaModuleInventory();
            foreach (var mod in mods)
            {
                var enabled = mod.IsEnabledForActiveDlc();
                if (!enabled && media == null) continue;
                IEnumerable<Assembly>? dlls = mod.loaded_mod_data?.dlls;
                if (media != null)
                {
                    var snapshot = dlls?.ToArray();
                    media.Observe(enabled, mod.staticID, mod.IsLocal, snapshot);
                    if (media.Invalid) throw new InvalidDataException("Unexpected loaded media module.");
                    if (!enabled) continue;
                    dlls = snapshot;
                }
                activeIds.Add(mod.staticID);
                if (dlls == null) continue;
                foreach (var assembly in dlls)
                {
                    var name = assembly.GetName().Name;
                    if (name != "DeliveryTemperatureLimit" && name != "OniPlayerTests") continue;
                    var module = new JObject { ["id"] = mod.staticID, ["name"] = name,
                        ["moduleId"] = assembly.ManifestModule.ModuleVersionId.ToString("D"),
                        ["path"] = assembly.Location, ["sha256"] = Hash(assembly.Location) };
                    if (media != null)
                    {
                        module["local"] = mod.IsLocal;
                        module["executing"] = ReferenceEquals(assembly, typeof(PlayerTestMod).Assembly);
                    }
                    modules.Add(module);
                }
            }
            if (media != null && !media.Eligible) throw new InvalidDataException("Incomplete media module inventory.");
            reply["processId"] = process.Id;
            reply["privateHistoryProtocol"] = 1;
            // ChangeList is a const. Direct access would report the companion compiler's build after a game update.
            reply["gameBuild"] = (uint)(typeof(KleiVersion).GetField(nameof(KleiVersion.ChangeList))?.GetRawConstantValue()
                ?? throw new InvalidDataException("The game's changelist is unavailable."));
            reply["gameSha256"] = Hash(typeof(Game).Assembly.Location);
            reply["kleiRoot"] = Path.GetFullPath(Util.RootFolder());
            reply["modsRoot"] = Path.GetFullPath(KMod.Manager.GetDirectory());
            reply["persistentData"] = Application.persistentDataPath;
            reply["logPath"] = Application.consoleLogPath;
            reply["batch"] = Application.isBatchMode;
            var args = Environment.GetCommandLineArgs();
            reply["batchSwitch"] = args.Contains("-batchmode", StringComparer.OrdinalIgnoreCase);
            reply["noGraphicsSwitch"] = args.Contains("-nographics", StringComparer.OrdinalIgnoreCase);
            if (permit.PlayerMode != "windowed" || permit.MediaFixture != null) reply["graphicsDevice"] = SystemInfo.graphicsDeviceType.ToString();
            reply["displayMode"] = Screen.fullScreenMode.ToString();
            reply["activeDlc"] = JArray.FromObject(DlcManager.GetActiveDLCIds());
            reply["steamCloudEnabled"] = checkCloud ? SteamCloudEnabled() : JValue.CreateNull();
            reply["activeMods"] = activeIds;
            reply["modules"] = modules;
        }

        private void LoadFixture()
        {
            if (Game.Instance != null) throw new InvalidOperationException("A colony is already active.");
            if (!string.Equals(Hash(fixturePath), fixtureHash, StringComparison.Ordinal))
                throw new InvalidDataException("QA save changed before load.");
            phase = Phase.Scene;
            var companion = mods.Single(m => m.staticID == "MaksymShostak.OniPlayerTests" && m.IsLocal && m.IsEnabledForActiveDlc());
            loadControls = FixtureLoadControls.Install(attempt, companion.label, () =>
                enabled && host != null && !host.HasExited && System.DateTime.UtcNow < expiresUtc &&
                (phase == Phase.Scene || phase == Phase.Sampling) && Game.Instance != null && IsActiveFixture(),
                (bool?)permit.SavePlan?["allowSavedModNotice"] == true &&
                ((saveStage == "source" && fixtureHash == (string?)permit.SavePlan?["sourceHash"]) ||
                 (saveStage == "sentinel" && fixtureHash == (string?)permit.SavePlan?["sentinelHash"]) ||
                 (saveStage == "checkpoint" && saveTrial != null && fixtureHash == saveTrial.CheckpointHash)));
            UnityEngine.Debug.Log("[ONI Player Tests] " + (saveStage == "source" ? "loading " : "entering " + saveStage + " ") + attempt);
            // This retail overload accepts the named copy directly, without enumerating the player's colonies.
            LoadScreen.DoLoad(fixturePath);
        }

        private void CheckSimulation()
        {
            var game = Game.Instance;
            var clock = GameClock.Instance;
            var scheduler = GameScheduler.Instance;
            var speed = SpeedControlScreen.Instance;
            if (game == null || clock == null || scheduler == null || ClusterManager.Instance == null || speed == null) return;
            if (phase == Phase.Sampling) VerifySampleSource();
            else VerifyActiveFixture();
            loadControls!.AcknowledgeCompanionNotice();
            bool started = game.GameStarted();
            if (started && binFixture == null && permit.Scenario == "storage-bin-fixture")
                binFixture = ReadBinFixture();
            bool paused = speed.IsPaused;
            string? modal = started && paused ? FixtureLoadControls.ActiveModal() : null;
            var decision = samplingStart.Evaluate(started, paused, modal != null, loadControls.OwnsLoadPause(speed));
            if (decision != lastDecision)
            {
                if (readinessMessages < 12)
                {
                    readinessMessages++;
                    UnityEngine.Debug.Log($"[ONI Player Tests] {attempt} {decision} started={started} paused={paused} modal={modal ?? "none"} frame={Time.frameCount} sim={clock.GetTimeAsDouble():R}");
                }
                lastDecision = decision;
            }
            if (phase == Phase.Sampling && samplesPendingReported < 2 && Time.realtimeSinceStartup >= nextPendingReport)
            {
                samplesPendingReported++;
                nextPendingReport = Time.realtimeSinceStartup + 15;
                UnityEngine.Debug.Log($"[ONI Player Tests] awaiting native tick {attempt} frame={Time.frameCount} sim={clock.GetTimeAsDouble():R} paused={paused}");
            }
            if (decision == SmokeSamplingStart.Action.Resume) { speed.Unpause(false); return; }
            if (decision != SmokeSamplingStart.Action.Observe || phase == Phase.Sampling) return;
            // OnSpawn pauses the colony during initialization. Queue against its final clock and scheduler only
            // after ONI has started this loaded game; neither frame progress nor a resume request proves a tick.
            sampledGame = game;
            sampledClock = clock;
            sampledScheduler = scheduler;
            phase = Phase.Sampling;
            nextPendingReport = Time.realtimeSinceStartup + 5;
            scheduler.ScheduleNextGameTick("QA smoke first observation", FirstTick);
        }

        private System.Reflection.Assembly ProductAssembly()
        {
            var product = mods.Single(m => m.staticID == "MaksymShostak.DeliveryTemperatureLimit" && m.IsEnabledForActiveDlc());
            return product.loaded_mod_data.dlls.Single(a => a.GetName().Name == "DeliveryTemperatureLimit");
        }

        private JObject ReadBinFixture() => StorageBinFixture.Capture(ProductAssembly(), ClusterManager.Instance.activeWorldId);

        private void VerifySampleSource()
        {
            VerifyActiveFixture();
            if (sampledGame != Game.Instance || sampledClock != GameClock.Instance || sampledScheduler != GameScheduler.Instance)
                throw new InvalidOperationException("The native simulation source changed during sampling.");
        }

        private void FirstTick(object _)
        {
            if (phase != Phase.Sampling || !enabled) return;
            try
            {
                VerifySampleSource();
                firstTime = GameClock.Instance.GetTimeAsDouble();
                firstFrame = Time.frameCount;
                world = ClusterManager.Instance.activeWorldId;
                UnityEngine.Debug.Log($"[ONI Player Tests] first native tick {attempt} frame={firstFrame} sim={firstTime:R}");
                // Two zero-delay entries can both be dequeued in one Scheduler.Update.
                GameScheduler.Instance.Schedule("QA smoke second observation", 1f, SecondTick);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void SecondTick(object _)
        {
            if (phase != Phase.Sampling || !enabled) return;
            try
            {
                VerifySampleSource();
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
                loadControls?.Dispose();
                if (loadControls?.Detached != true) throw new InvalidOperationException("The QA load observers did not detach.");
                if (saveStage == "source")
                {
                    UnityEngine.Debug.Log("[ONI Player Tests] observed ticks " + attempt);
                    pending = channel.ExchangeAsync(observed);
                }
                else
                {
                    UnityEngine.Debug.Log("[ONI Player Tests] observed " + saveStage + " ticks " + attempt);
                    transitionTicks = observed; phase = Phase.SaveNext;
                }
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
            privateHistory?.BindActiveFixture(fixturePath);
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
            rocketSupply?.ReleaseStagingGuards();
            loadControls?.Dispose();
            binTrial?.Dispose();
            sideScreen?.Dispose();
            support?.Dispose();
            // A load in progress may already belong to an operator-selected scene.
            if (permit.Scope == "isolated" && Game.Instance != null && IsActiveFixture() && (sampledGame == null || Game.Instance == sampledGame))
                Application.Quit();
        }

        private void OnDestroy()
        {
            rocketSupply?.ReleaseStagingGuards();
            loadControls?.Dispose();
            binTrial?.Dispose();
            sideScreen?.Dispose();
            support?.Dispose();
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
                terminal["observersDetached"] = loadControls?.Detached == true && (binTrial == null || binTrial.Detached) &&
                    (rocketSupply == null || rocketSupply.StagingGuardsReleased) && (sideScreen == null || sideScreen.Detached) && (support == null || support.Detached);
                if (privateHistory != null) terminal["privateHistoryThroughQuit"] = privateHistory.Installed;
                UnityEngine.Debug.Log("[ONI Player Tests] quitting verified fixture " + attempt);
                // The already-waiting host reads this small frame. A lost reader must not hang the game during teardown.
                channel.SendAsync(terminal).Wait(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex) { UnityEngine.Debug.LogWarning("[ONI Player Tests] shutdown acknowledgement unavailable: " + ex.GetType().Name); }
            finally { channel.Dispose(); }
        }

    }
}
