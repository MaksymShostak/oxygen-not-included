#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace OniPlayerTests
{
    /// <summary>The outer filename overload discards the inner reader's bool. Require both in order, exactly once.</summary>
    internal sealed class MediaLoadProof
    {
        private enum State { Waiting, Read, Loaded, Refused }
        private State state;
        private object? pauseOwner;
        private int? cleanBoundary;
        public bool Loaded => state == State.Loaded;
        internal string Diagnostic => state.ToString();
        public void Read(bool ok) => state = ok && state == State.Waiting ? State.Read : State.Refused;
        public void Complete(bool ok) => state = ok && state == State.Read ? State.Loaded : State.Refused;
        public void Refuse() => state = State.Refused;

        public static bool PinnedProbe(string pinned, string requested, FileMode mode, object? bound, object? current) =>
            mode == FileMode.Open && bound != null && ReferenceEquals(bound, current) &&
            string.Equals(pinned, requested, StringComparison.OrdinalIgnoreCase);

        // Two consecutive clean frame ends bracket a whole frame after initialization.
        public bool EndLoadFrame(int frame, bool clear)
        {
            bool ready = Loaded && pauseOwner == null && clear && cleanBoundary == frame - 1;
            cleanBoundary = clear ? frame : (int?)null;
            return ready;
        }

        // Only the two delivery intervals can interrupt the settled pause. Consume the
        // permission in the prefix, before native code can cause a nested transition.
        private enum Change { Idle, Expected, Seen }
        private Change change;
        private bool allowHaul;
        public int HaulRuns { get; private set; }
        public bool Hauling { get; private set; }
        public void WatchPause(object owner, bool allowHaul = false)
        {
            if (!Loaded || pauseOwner != null || owner == null) Refuse();
            else { pauseOwner = owner; this.allowHaul = allowHaul; }
        }
        public void ObserveTransition()
        {
            cleanBoundary = null;
            if (pauseOwner != null) Refuse();
        }
        private bool Owns(object owner) => Loaded && pauseOwner != null && ReferenceEquals(pauseOwner, owner);
        public bool HoldsPause(object owner) => Owns(owner) && !Hauling && change == Change.Idle;
        public bool CanQuit(object owner) => HoldsPause(owner) && (!allowHaul || HaulRuns == 2);
        // The host can close a failed recording at a held command boundary. Only step 19 earns a haul take.
        public bool CanSettleQuit(object owner, int step)
        {
            if (!allowHaul || step == 19) return CanQuit(owner);
            if (!HoldsPause(owner)) return false;
            if (step == 15 || step == 17) return HaulRuns == 1;
            return HaulRuns == 0 && (step == 5 || step == 7 || step == 9 || step == 11 || step == 13);
        }
        public bool Matches(object owner, int count) =>
            Owns(owner) && change == Change.Idle && count == (Hauling ? 0 : 1);

        public bool Expect(object owner, bool run, int count)
        {
            if (!allowHaul || !Matches(owner, count) || run == Hauling || (run && HaulRuns >= 2))
            { Refuse(); return false; }
            change = Change.Expected;
            return true;
        }

        public void ObserveOwned(object owner, bool run, int count)
        {
            if (change != Change.Expected || !Owns(owner) || run == Hauling || count != (run ? 1 : 0)) Refuse();
            else change = Change.Seen;
        }

        public bool Confirm(object owner, int count)
        {
            if (change != Change.Seen || !Owns(owner) || count != (Hauling ? 1 : 0))
            { Refuse(); return false; }
            change = Change.Idle;
            Hauling = !Hauling;
            if (Hauling) HaulRuns++;
            return true;
        }
    }

    /// <summary>
    /// Process-lifetime protection of the selected loader, independent of observer lifetime and pipe liveness.
    /// This build's MoveCorruptFile is a bare return. LoadFromWorldGen, InitialSave and delayed autosave are not.
    /// </summary>
    internal sealed class MediaSaveGuard
    {
        private static MediaSaveGuard? active;
        private readonly FileStream outcome;
        private readonly FileStream copyPin;
        private readonly string path;
        private readonly PrivateSaveHistory history;
        private readonly MediaLoadProof proof = new MediaLoadProof();
        private SaveLoader? loader;
        private Game? game;
        private GameClock? clock;
        private bool failed;
        private string? refusal;
        private int armedFrame = -1, transitionFrame = -1;
        private string transition = "none";
        internal string Diagnostic => $"proof={proof.Diagnostic} guard={refusal ?? "clear"} armed={armedFrame} last={transition}@{transitionFrame}";
        private readonly Harmony harmony;
        private readonly MethodInfo[] methods;
        private readonly MethodInfo[] transitions = FixtureLoadControls.PauseTransitions;
        private static readonly MethodInfo TransitionPrefix = AccessTools.DeclaredMethod(typeof(MediaSaveGuard), nameof(ObserveTransition));
        private static readonly MethodInfo HaulCaller = AccessTools.DeclaredMethod(typeof(MediaSaveGuard), nameof(ChangeHaul));
        private static readonly MethodInfo Tick = AccessTools.DeclaredMethod(typeof(GameClock), nameof(GameClock.Sim33ms), new[] { typeof(float) });
        private static readonly MethodInfo ProbeTranspiler = AccessTools.DeclaredMethod(typeof(MediaSaveGuard), nameof(ReplaceProbeOpen));

        private MediaSaveGuard(string attempt, FileStream copy, PrivateSaveHistory history)
        {
            this.history = history;
            copyPin = copy;
            path = copy.Name;
            harmony = new Harmony("MaksymShostak.OniPlayerTests.media." + attempt);
            methods = new[]
            {
                AccessTools.DeclaredMethod(typeof(SaveLoader), "OnSpawn"),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "Load", new[] { typeof(IReader) }),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "Load", new[] { typeof(string) }),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "LoadFromWorldGen", Type.EmptyTypes),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "InitialSave", Type.EmptyTypes),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "Save", new[] { typeof(string), typeof(bool), typeof(bool) }),
                AccessTools.DeclaredMethod(typeof(GameClock), "DoAutoSave", new[] { typeof(int) }),
                AccessTools.DeclaredMethod(typeof(GameClock), "AddTime", new[] { typeof(float) }),
                AccessTools.DeclaredMethod(typeof(SaveLoader), "SetActiveSaveFilePath", new[] { typeof(string) }),
                AccessTools.DeclaredMethod(typeof(ProcGenGame.WorldGen), "CanLoad", new[] { typeof(string) })
            };
            if (methods.Any(m => m == null || Harmony.GetPatchInfo(m)?.Owners.Any() == true) ||
                !methods[9].IsStatic || methods[9].ReturnType != typeof(bool) ||
                methods[9].Module.ModuleVersionId != new Guid("41e84cff-1b2c-485b-a1a3-f7235d6240d6") ||
                transitions.Any(m => m == null))
                throw new InvalidOperationException("The native media save path is unavailable.");
            // Hold exclusively to process exit, including any late native callbacks after observer destruction.
            string file = Path.Combine(Path.GetDirectoryName(path)!, "media", "scene-outcome");
            SaveReloadFixture.RequireOrdinaryPath(file);
            outcome = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

        internal static MediaSaveGuard Install(string attempt, FileStream copy, PrivateSaveHistory history)
        {
            if (active != null) throw new InvalidOperationException("Media save protection is already installed.");
            var guard = new MediaSaveGuard(attempt, copy, history);
            active = guard;
            var h = guard.harmony;
            var m = guard.methods;
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(MediaSaveGuard), name);
            h.Patch(m[0], prefix: Hook(nameof(Bind)));
            h.Patch(m[1], postfix: Hook(nameof(Read)));
            h.Patch(m[2], postfix: Hook(nameof(Complete)));
            foreach (int i in new[] { 3, 4, 5 }) h.Patch(m[i], prefix: Hook(nameof(BlockLoaderEffect)));
            h.Patch(m[6], prefix: Hook(nameof(BlockAutoSave)));
            h.Patch(m[7], prefix: Hook(nameof(ObserveTime)));
            h.Patch(m[8], prefix: Hook(nameof(ObserveSelection)));
            h.Patch(m[9], transpiler: new HarmonyMethod(ProbeTranspiler));
            foreach (var target in guard.transitions)
                h.Patch(target, prefix: new HarmonyMethod(TransitionPrefix));
            guard.RequireInstalled();
            return guard;
        }

        internal void RequireInstalled()
        {
            if (failed || !copyPin.CanRead || !history.Installed ||
                methods.Any(m => Harmony.GetPatchInfo(m)?.Owners.SingleOrDefault() != harmony.Id) ||
                Harmony.GetPatchInfo(methods[9])?.Transpilers.SingleOrDefault()?.PatchMethod != ProbeTranspiler ||
                transitions.Any(m => Harmony.GetPatchInfo(m)?.Prefixes.Any(p =>
                    p.owner == harmony.Id && p.PatchMethod == TransitionPrefix) != true))
                throw new InvalidOperationException("Media protection was refused or changed.");
        }

        // Build 766861 probes readability with an exclusive read/write open. Keep the native
        // existence check, BinaryReader, disposal and result, including labels on the call.
        private static IEnumerable<CodeInstruction> ReplaceProbeOpen(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var open = typeof(File).GetMethod(nameof(File.Open), new[] { typeof(string), typeof(FileMode) });
            var call = code.Single(c => c.opcode == OpCodes.Call && Equals(c.operand, open));
            int index = code.IndexOf(call);
            if (index < 2 || code[index - 2].opcode != OpCodes.Ldarg_0 || code[index - 1].opcode != OpCodes.Ldc_I4_3)
                throw new InvalidOperationException("The native save probe has changed.");
            call.operand = AccessTools.DeclaredMethod(typeof(MediaSaveGuard), nameof(OpenProbe));
            return code;
        }

        private static FileStream OpenProbe(string fileName, FileMode mode)
        {
            var guard = active;
            if (guard != null && !guard.failed && guard.copyPin.CanRead && guard.loader != null &&
                MediaLoadProof.PinnedProbe(guard.path, fileName, mode, guard.loader, SaveLoader.Instance) && guard.IsSelected)
                return File.OpenRead(fileName);
            return File.Open(fileName, mode);
        }

        // A void prefix only records loss. Never interrupt a native pause or modal operation with outcome I/O.
        private static void ObserveTransition(MethodBase __originalMethod, object __instance)
        {
            var guard = active!;
            try
            {
                string kind = __originalMethod.DeclaringType == typeof(SpeedControlScreen)
                    ? (__originalMethod.Name == nameof(SpeedControlScreen.Pause) ? "pause" : "unpause") : "modal";
                if (guard.armedFrame >= 0 && __instance is SpeedControlScreen speed &&
                    NativePatchCallers.DirectCaller((MethodInfo)__originalMethod) == HaulCaller)
                    guard.proof.ObserveOwned(speed, kind == "unpause", LiveCount(speed));
                else guard.proof.ObserveTransition();
                if (guard.armedFrame >= 0 && !guard.proof.Loaded) guard.refusal ??= kind;
                guard.transition = kind;
                guard.transitionFrame = UnityEngine.Time.frameCount;
            }
            catch (Exception) { guard.proof.ObserveTransition(); }
        }

        internal bool EndLoadFrame(bool clear) => proof.EndLoadFrame(UnityEngine.Time.frameCount, clear);

        internal void WatchPause(SpeedControlScreen owner, bool allowHaul = false)
        {
            proof.WatchPause(owner, allowHaul);
            if (allowHaul && LiveCount(owner) != 1) proof.Refuse();
            if (proof.Loaded) armedFrame = UnityEngine.Time.frameCount;
            else refusal ??= "arm";
        }

        internal int HaulRuns => proof.HaulRuns;
        internal bool Hauling => proof.Hauling;
        internal void BeginHaul(SpeedControlScreen speed) => ChangeHaul(speed, true);
        internal void EndHaul(SpeedControlScreen speed) => ChangeHaul(speed, false);

        private static int LiveCount(SpeedControlScreen speed)
        {
            if (speed == null || !ReferenceEquals(speed, SpeedControlScreen.Instance)) return -1;
            int count = FixtureLoadControls.PauseCount(speed);
            return speed.IsPaused == (count == 1) ? count : -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ChangeHaul(SpeedControlScreen speed, bool run)
        {
            try
            {
                RequireInstalled();
                RequireLoaded();
                if (FixtureLoadControls.ActiveModal() != null || !proof.Expect(speed, run, LiveCount(speed)))
                    throw new InvalidOperationException("The private haul transition was refused.");
                if (run) speed.Unpause(false);
                else speed.Pause(false);
                if (!proof.Confirm(speed, LiveCount(speed)) || FixtureLoadControls.ActiveModal() != null)
                    throw new InvalidOperationException("The native haul transition did not complete.");
            }
            catch { Refuse("haul"); throw; }
        }

        internal void Refuse() => Refuse("observer");

        private void Refuse(string reason)
        {
            refusal ??= reason;
            proof.Refuse();
            if (failed) return;
            failed = true;
            outcome.WriteByte(0);
            outcome.Flush(true);
        }

        internal void ObserveQuit(int step)
        {
            RequireInstalled();
            var speed = SpeedControlScreen.Instance;
            if (!proof.CanSettleQuit(speed, step) || LiveCount(speed) != 1) throw new InvalidOperationException("The private scene was refused.");
            outcome.WriteByte(1);
            outcome.Flush(true);
        }

        private bool Exact(string? selected) => string.Equals(selected, path, StringComparison.OrdinalIgnoreCase);
        private static void Bind(SaveLoader __instance)
        {
            var guard = active!;
            if (!guard.Exact(SaveLoader.GetActiveSaveFilePath())) return;
            if (guard.loader is object) { guard.Refuse("duplicate-loader"); return; }
            guard.loader = __instance;
            guard.game = Game.Instance;
            if (!guard.history.BindActiveFixture(guard.path, __instance)) guard.Refuse("history-spawn");
        }

        private static void Read(SaveLoader __instance, bool __runOriginal, bool __result)
        {
            var guard = active!;
            if (!ReferenceEquals(guard.loader, __instance)) return;
            guard.proof.Read(__runOriginal && __result);
            if (!__runOriginal || !__result) guard.Refuse("reader");
        }

        private static void Complete(SaveLoader __instance, string __0, bool __runOriginal, bool __result)
        {
            var guard = active!;
            if (!ReferenceEquals(guard.loader, __instance)) return;
            guard.proof.Complete(__runOriginal && __result && guard.Exact(__0) && guard.Exact(SaveLoader.GetActiveSaveFilePath()));
            if (!guard.proof.Loaded) guard.Refuse("completion");
            // The observer may already be disconnected when the native load supplies the save actor.
            else if (__instance == null || !ReferenceEquals(__instance, SaveLoader.Instance) ||
                !guard.history.BindActiveFixture(guard.path, __instance)) guard.Refuse("completion-binding");
        }

        // Returning false interrupts the native body before folder creation, pruning, file open or fallback.
        private static bool BlockLoaderEffect(SaveLoader __instance)
        {
            var guard = active!;
            if (!ReferenceEquals(guard.loader, __instance) && !guard.Exact(SaveLoader.GetActiveSaveFilePath())) return true;
            guard.Refuse("loader-effect");
            return false;
        }

        private static bool BlockAutoSave(GameClock __instance)
        {
            var guard = active!;
            if (!ReferenceEquals(guard.clock, __instance) && !guard.Exact(SaveLoader.GetActiveSaveFilePath()) &&
                !(guard.loader is object && ReferenceEquals(guard.loader, SaveLoader.Instance)) &&
                !(guard.game is object && ReferenceEquals(guard.game, Game.Instance))) return true;
            guard.Refuse("autosave");
            return false;
        }

        private static void ObserveTime(GameClock __instance, float __0)
        {
            var guard = active!;
            if (guard.Hauling && __0 > 0 && !float.IsInfinity(__0) && ReferenceEquals(guard.clock, __instance))
            {
                try
                {
                    var speed = SpeedControlScreen.Instance;
                    if (ReferenceEquals(GameClock.Instance, __instance) && guard.IsSelected &&
                        guard.proof.Matches(speed, LiveCount(speed)) &&
                        Tick != null && NativePatchCallers.DirectCaller(guard.methods[7]) == Tick) return;
                }
                catch (Exception) { } // Missing native caller evidence is a refusal.
            }
            if (__0 != 0 && (ReferenceEquals(guard.clock, __instance) ||
                (guard.proof.Loaded && guard.IsSelected && ReferenceEquals(GameClock.Instance, __instance)))) guard.Refuse("add-time");
        }

        private static void ObserveSelection(string __0)
        {
            var guard = active!;
            if (guard.loader is object && ReferenceEquals(guard.loader, SaveLoader.Instance) && !guard.Exact(__0))
                guard.Refuse("selection");
        }

        internal bool IsSelected => Exact(SaveLoader.GetActiveSaveFilePath());

        internal void RequireLoaded()
        {
            if (armedFrame >= 0 && !proof.Matches(SpeedControlScreen.Instance, LiveCount(SpeedControlScreen.Instance)))
                Refuse("pause-owner");
            if (failed || !proof.Loaded || loader == null || !ReferenceEquals(loader, SaveLoader.Instance) ||
                !loader.loadedFromSave || loader.GameInfo.isAutoSave || Game.Instance == null || GameClock.Instance == null ||
                (game is object && !ReferenceEquals(game, Game.Instance)) || (clock is object && !ReferenceEquals(clock, GameClock.Instance)) ||
                !IsSelected || !ExactAutoSavePath())
                throw new InvalidOperationException("The media colony was not loaded from the protected private copy.");
            game = Game.Instance;
            clock = GameClock.Instance;
            if (!history.BindActiveFixture(path, loader)) throw new InvalidOperationException("The private history scene changed.");
        }

        // The native helper falls back to a profile location if the active path is absent.
        private bool ExactAutoSavePath() => string.Equals(SaveLoader.GetActiveAutoSavePath(),
            Path.Combine(Path.GetDirectoryName(path)!, "auto_save"), StringComparison.OrdinalIgnoreCase);
    }
}
