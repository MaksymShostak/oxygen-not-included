#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Observe Klei's load pause and the exact one-button notice about adding this Local QA companion.</summary>
    internal sealed class FixtureLoadControls : IDisposable
    {
        private static FixtureLoadControls? active;
        private static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo? Screens = typeof(KScreenManager).GetField("screenStack", Fields);
        private static readonly FieldInfo? Count = typeof(SpeedControlScreen).GetField("pauseCount", Fields);
        private static readonly MethodInfo Notify = AccessTools.DeclaredMethod(typeof(KMod.Manager), nameof(KMod.Manager.NotifyDialog));
        private static readonly MethodInfo DisplayDialog = AccessTools.DeclaredMethod(typeof(KMod.Manager), "Dialog");
        private static readonly MethodInfo PopulateDialog = AccessTools.DeclaredMethod(typeof(ConfirmDialogScreen), nameof(ConfirmDialogScreen.PopupConfirmDialog));
        private static readonly MethodInfo Pause = AccessTools.DeclaredMethod(typeof(SpeedControlScreen), nameof(SpeedControlScreen.Pause));
        private static readonly MethodInfo Unpause = AccessTools.DeclaredMethod(typeof(SpeedControlScreen), nameof(SpeedControlScreen.Unpause));
        private static readonly MethodInfo GameSpawn = AccessTools.DeclaredMethod(typeof(Game), "OnSpawn");
        private static readonly MethodInfo Footprint = AccessTools.DeclaredMethod(typeof(KMod.Manager), "MatchFootprint");
        private static readonly MethodInfo ReadSave = AccessTools.DeclaredMethod(typeof(SaveLoader), "Load", new[] { typeof(IReader) });
        private static readonly MethodInfo ModalShow = AccessTools.DeclaredMethod(typeof(KModalScreen), "OnShow");
        private static readonly MethodInfo ModalMenuShow = AccessTools.DeclaredMethod(typeof(KModalButtonMenu), "OnShow");
        private static readonly MethodInfo FormatEvents = AccessTools.DeclaredMethod(typeof(KMod.Manager), "MakeEventList",
            new[] { typeof(List<KMod.Event>) });

        private readonly Harmony harmony;
        private readonly Func<bool> ownsFixture;
        private readonly KMod.Label companion;
        private readonly string attempt;
        private readonly bool allowSavedModNotice;
        private KMod.Event[]? matchedSaveEvents;
        private readonly LoadPauseOwnership pauses = new LoadPauseOwnership();
        private SpeedControlScreen? speedOwner;
        private Notice? opening;
        private Notice? pending;
        private KScreen? changingModal;
        private bool acknowledged, disabled;
        private System.Action? heldTransition;
        private int pauseMessages;
        internal bool Detached { get; private set; }

        private FixtureLoadControls(string id, KMod.Label label, Func<bool> owns, bool allowSavedModNotice)
        {
            attempt = id;
            companion = label;
            ownsFixture = owns;
            this.allowSavedModNotice = allowSavedModNotice;
            harmony = new Harmony("MaksymShostak.OniPlayerTests.load." + id);
        }

        internal static FixtureLoadControls Install(string attempt, KMod.Label companion, Func<bool> ownsFixture, bool allowSavedModNotice = false)
        {
            if (active != null) throw new InvalidOperationException("A fixture observer is already active.");
            var controls = new FixtureLoadControls(attempt, companion, ownsFixture, allowSavedModNotice);
            active = controls;
            try
            {
                var h = controls.harmony;
                if (allowSavedModNotice) h.Patch(Footprint, prefix: Hook(nameof(BeforeFootprint)), finalizer: Hook(nameof(AfterFootprint)));
                h.Patch(Notify, prefix: Hook(nameof(BeforeNotice)), finalizer: Hook(nameof(AfterNotice)));
                h.Patch(PopulateDialog, postfix: Hook(nameof(AfterPopup)));
                foreach (var show in new[] { ModalShow, ModalMenuShow })
                    h.Patch(show, prefix: Hook(nameof(BeforeModalChange)), finalizer: Hook(nameof(AfterModalChange)));
                h.Patch(Pause, prefix: Hook(nameof(BeforePause)), postfix: Hook(nameof(AfterChange)));
                h.Patch(Unpause, prefix: Hook(nameof(BeforeUnpause)), postfix: Hook(nameof(AfterChange)));
                return controls;
            }
            catch { controls.Dispose(); throw; }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(FixtureLoadControls), name);
        private static List<KScreen>? Stack => KScreenManager.Instance == null ? null :
            Screens?.GetValue(KScreenManager.Instance) as List<KScreen>;

        internal static string? ActiveModal() => Stack == null ? "unknown" : TopModal()?.GetType().Name;

        internal static KScreen? TopModal()
        {
            var stack = Stack;
            if (stack != null)
                for (int i = stack.Count - 1; i >= 0; i--)
                    if (stack[i] != null && stack[i].IsScreenActive() && stack[i].IsModal()) return stack[i];
            return null;
        }

        internal bool OwnsLoadPause(SpeedControlScreen speed) => !disabled && speed == speedOwner && pauses.Owns(PauseCount(speed));
        // A nested modal can open and close between Unity updates and return the pause count to one.
        internal void WatchHeldTransitions(System.Action refuse) => heldTransition = refuse;
        private static int PauseCount(SpeedControlScreen speed) => Count?.GetValue(speed) is int count ? count : -1;

        private sealed class Notice
        {
            internal readonly Game Game;
            internal readonly string Title, Body;
            internal readonly ConfirmDialogScreen[] Previous;
            internal ConfirmDialogScreen? Dialog;
            internal bool Ambiguous;
            internal bool SavedDifferences;
            internal Notice(Game game, string title, string body, ConfirmDialogScreen[] previous)
            { Game = game; Title = title; Body = body; Previous = previous; }
        }

        private static void BeforeFootprint(KMod.Manager __instance, out bool __state)
        {
            var self = active; __state = false;
            if (self == null || !self.allowSavedModNotice) return;
            self.matchedSaveEvents = null;
            try { __state = __instance == Global.Instance.modManager && __instance.events.Count == 0 && NativePatchCallers.DirectCaller(Footprint) == ReadSave; }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        private static void AfterFootprint(KMod.Manager __instance, bool __state, bool __runOriginal, Exception? __exception)
        {
            var self = active;
            if (self == null || !__state || !__runOriginal || __exception != null) return;
            try
            {
                if (FixtureNoticePolicy.IsSavedModAdvisory(__instance.events)) self.matchedSaveEvents = __instance.events.ToArray();
            }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        private static void BeforeNotice(KMod.Manager __instance, string title, string message_format, out Notice? __state)
        {
            __state = null;
            var self = active;
            if (self == null || self.disabled || self.acknowledged) return;
            try
            {
                if (self.opening != null) { self.StopObserving(new InvalidOperationException("Nested mod notification.")); return; }
                if (!self.ownsFixture() || __instance != Global.Instance.modManager ||
                    title != (string)STRINGS.UI.FRONTEND.MOD_DIALOGS.SAVE_GAME_MODS_DIFFER.TITLE ||
                    message_format != (string)STRINGS.UI.FRONTEND.MOD_DIALOGS.SAVE_GAME_MODS_DIFFER.MESSAGE) return;
                bool own = FixtureNoticePolicy.IsOnlyNewCompanion(__instance.events, self.companion);
                bool saved = !own && self.allowSavedModNotice && self.matchedSaveEvents != null && NativePatchCallers.DirectCaller(Notify) == GameSpawn &&
                    self.matchedSaveEvents.SequenceEqual(__instance.events) && FixtureNoticePolicy.IsSavedModAdvisory(__instance.events);
                if (!own && !saved)
                {
                    if (self.allowSavedModNotice && __instance.events.Count > 0) UnityEngine.Debug.LogWarning("[ONI Player Tests] saved-mod notice awaiting operator " + self.attempt +
                        " events=" + string.Join(",", __instance.events.Select(e => e.event_type.ToString()).Distinct().Take(8).ToArray()));
                    return;
                }
                var stack = Stack;
                if (stack == null) return;
                var rendered = (string)FormatEvents.Invoke(null, new object[] { new List<KMod.Event>(__instance.events) });
                __state = new Notice(Game.Instance, title, string.Format(message_format, rendered), stack.OfType<ConfirmDialogScreen>().ToArray()) { SavedDifferences = saved };
                self.opening = __state;
                UnityEngine.Debug.Log("[ONI Player Tests] observed " + (saved ? "saved-mod notice " : "companion-only mod difference ") + self.attempt);
            }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        // The original notification always runs, including its native event clearing and any other mods' callbacks.
        private static void AfterPopup(ConfirmDialogScreen __instance, bool __runOriginal, string text, string title_text,
            System.Action? on_confirm, System.Action? on_cancel, System.Action? on_configurable_clicked)
        {
            var self = active;
            var note = self?.opening;
            if (self == null || note == null) return;
            try
            {
                if (!__runOriginal || note.Dialog != null || note.Previous.Contains(__instance) ||
                    title_text != note.Title || text != note.Body || on_confirm != null || on_cancel != null ||
                    on_configurable_clicked != null || !NativePatchCallers.HasDirectCallers(PopulateDialog, DisplayDialog, Notify))
                {
                    note.Ambiguous = true;
                    return;
                }
                note.Dialog = __instance;
            }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        private static void AfterNotice(Notice? __state, Exception? __exception, bool __runOriginal)
        {
            var self = active;
            if (self == null || __state == null || self.opening != __state) return;
            self.opening = null;
            try
            {
                if (!__runOriginal || __exception != null || __state.Ambiguous || __state.Dialog == null ||
                    TopModal() != __state.Dialog)
                {
                    UnityEngine.Debug.LogWarning("[ONI Player Tests] native companion notice ownership was not confirmed " + self.attempt);
                    return;
                }
                if (MatchesNotice(__state)) self.pending = __state;
                else UnityEngine.Debug.LogWarning("[ONI Player Tests] companion notice presentation did not match " + self.attempt);
            }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        private static bool MatchesNotice(Notice n) => IsPlainNotice(n.Dialog, n.Title, n.Body);

        internal static bool IsPlainNotice(ConfirmDialogScreen? d, string title, string body)
        {
            if (d == null || d.GetType() != typeof(ConfirmDialogScreen) || !d.deactivateOnConfirmAction || d.onDeactivateCB != null) return false;
            var ok = typeof(ConfirmDialogScreen).GetField("confirmButton", Fields)?.GetValue(d) as GameObject;
            var cancel = typeof(ConfirmDialogScreen).GetField("cancelButton", Fields)?.GetValue(d) as GameObject;
            var extra = typeof(ConfirmDialogScreen).GetField("configurableButton", Fields)?.GetValue(d) as GameObject;
            if (ok == null || !ok.activeInHierarchy || (cancel != null && cancel.activeInHierarchy) || (extra != null && extra.activeInHierarchy)) return false;
            // A mod can replace callbacks or text even on the original instance. Recheck immediately before OK.
            foreach (string name in new[] { "confirmAction", "cancelAction", "configurableAction" })
            {
                var field = typeof(ConfirmDialogScreen).GetField(name, Fields);
                if (field == null || field.GetValue(d) != null) return false;
            }
            return (typeof(ConfirmDialogScreen).GetField("titleText", Fields)?.GetValue(d) as LocText)?.text == title &&
                (typeof(ConfirmDialogScreen).GetField("popupMessage", Fields)?.GetValue(d) as LocText)?.text == body;
        }

        internal void AcknowledgeCompanionNotice()
        {
            if (disabled || acknowledged || pending == null || !ownsFixture()) return;
            var n = pending;
            if (n.Game != Game.Instance || n.Dialog == null || TopModal() != n.Dialog || !MatchesNotice(n)) return;
            pending = null;
            acknowledged = true;
            n.Dialog.OnSelect_OK();
            UnityEngine.Debug.Log("[ONI Player Tests] acknowledged " + (n.SavedDifferences ? "saved-mod notice " : "companion-only mod difference ") + attempt);
        }

        // Track only the pause actually added or released by this same native modal instance.
        // Observing a modal never grants permission to acknowledge it.
        private static void BeforeModalChange(KScreen __instance, out KScreen? __state)
        {
            active?.heldTransition?.Invoke();
            __state = active?.changingModal;
            if (active != null) active.changingModal = __instance;
        }

        private static void AfterModalChange(KScreen? __state)
        {
            if (active != null) active.changingModal = __state;
        }

        private sealed class Change
        {
            internal readonly FixtureLoadControls Owner;
            internal readonly int Before;
            internal readonly LoadPauseOwnership.Origin Source;
            internal readonly KScreen? Modal;
            internal readonly string Caller;
            internal Change(FixtureLoadControls owner, int before, LoadPauseOwnership.Origin source, KScreen? modal, string caller)
            { Owner = owner; Before = before; Source = source; Modal = modal; Caller = caller; }
        }

        private static void BeforePause(SpeedControlScreen __instance, out Change? __state) =>
            __state = BeforeChange(__instance, Pause);

        private static void BeforeUnpause(SpeedControlScreen __instance, out Change? __state) =>
            __state = BeforeChange(__instance, Unpause);

        private static Change? BeforeChange(SpeedControlScreen speed, MethodInfo method)
        {
            var self = active;
            self?.heldTransition?.Invoke();
            if (self == null || self.disabled) return null;
            try
            {
                if (speed != SpeedControlScreen.Instance || !self.ownsFixture()) return null;
                var source = LoadPauseOwnership.Origin.Other;
                var caller = NativePatchCallers.DirectCaller(method);
                if (method == Pause && caller == GameSpawn) source = LoadPauseOwnership.Origin.Load;
                else if ((caller == ModalShow || caller == ModalMenuShow) && self.changingModal != null)
                    source = method == Pause ? LoadPauseOwnership.Origin.ModalOpened : LoadPauseOwnership.Origin.ModalClosed;
                string name = caller == null ? "unknown" : caller.DeclaringType?.Name + "." + caller.Name;
                return new Change(self, PauseCount(speed), source, self.changingModal, name);
            }
            catch (Exception ex) { self.StopObserving(ex); return null; }
        }


        private static void AfterChange(SpeedControlScreen __instance, Change? __state)
        {
            if (__state == null || active != __state.Owner) return;
            var self = __state.Owner;
            try
            {
                int after = PauseCount(__instance);
                if (!ReferenceEquals(self.speedOwner, __instance)) self.pauses.Reset();
                self.pauses.Record(__state.Before, after, __state.Source, __state.Modal);
                self.speedOwner = __instance;
                if (self.pauseMessages < 12)
                {
                    self.pauseMessages++;
                    UnityEngine.Debug.Log($"[ONI Player Tests] {self.attempt} pause {__state.Before}->{after} {__state.Source} caller={__state.Caller}");
                }
            }
            catch (Exception ex) { self.StopObserving(ex); }
        }

        private void StopObserving(Exception error)
        {
            disabled = true;
            pending = null;
            opening = null;
            UnityEngine.Debug.LogWarning("[ONI Player Tests] fixture load controls unavailable: " + error.GetType().Name);
        }

        public void Dispose()
        {
            if (active != this) return;
            active = null;
            Detached = true;
            foreach (var target in new[] { Footprint, Notify, PopulateDialog, ModalShow, ModalMenuShow, Pause, Unpause })
            {
                try
                {
                    if (Harmony.GetPatchInfo(target)?.Owners.Contains(harmony.Id) == true)
                        harmony.Unpatch(target, HarmonyPatchType.All, harmony.Id);
                    if (Harmony.GetPatchInfo(target)?.Owners.Contains(harmony.Id) == true) Detached = false;
                }
                catch (Exception ex) { Detached = false; StopObserving(ex); }
            }
        }
    }

    internal static class FixtureNoticePolicy
    {
        internal static bool IsSavedModAdvisory(List<KMod.Event> events) => events.Count > 0 && events.Count <= 128 &&
            events.All(e => !string.IsNullOrWhiteSpace(e.mod.id) && (e.event_type == KMod.EventType.ExpectedActive || e.event_type == KMod.EventType.ExpectedInactive ||
                e.event_type == KMod.EventType.NotFound || e.event_type == KMod.EventType.OutOfOrder));

        internal static bool IsOnlyNewCompanion(List<KMod.Event> events, KMod.Label expected)
        {
            if (events.Count != 1 || expected.distribution_platform != KMod.Label.DistributionPlatform.Local ||
                expected.id != "OniPlayerTests") return false;
            var change = events[0];
            return change.event_type == KMod.EventType.ExpectedInactive &&
                change.mod.distribution_platform == expected.distribution_platform && change.mod.id == expected.id;
        }
    }
}
