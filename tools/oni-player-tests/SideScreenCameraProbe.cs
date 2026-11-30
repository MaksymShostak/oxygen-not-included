#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Queue one mapped pan through Klei and observe who consumes that exact push and release.</summary>
    internal sealed class SideScreenCameraProbe : IDisposable
    {
        private static SideScreenCameraProbe? active;
        private readonly Harmony harmony;
        private readonly List<MethodInfo> hooked = new List<MethodInfo>();
        private readonly KInputController controller;
        private readonly IList queue;
        private readonly string binding;
        private readonly Func<bool> owns;
        private readonly global::Action action = global::Action.PanRight;
        private KButtonEvent? down, up;
        private KScreen? fieldScreen;
        private KScreen? lowEditor, highEditor;
        private JObject? sample;
        private bool held;
        internal bool Detached { get; private set; }

        private SideScreenCameraProbe(string attempt, Func<bool> owns)
        {
            this.owns = owns;
            harmony = new Harmony("MaksymShostak.OniPlayerTests.ui." + attempt);
            controller = Global.GetInputManager().GetDefaultController();
            var mapped = GameInputMapping.GetBindingEntries().Where(b => b.mAction == action && b.mKeyCode != KKeyCode.None).ToArray();
            if (controller == null || controller.IsGamepad || mapped.Length == 0) throw new InvalidOperationException("The default keyboard has no mapped PanRight action.");
            binding = mapped[0].mKeyCode.ToString();
            queue = (IList)AccessTools.Field(typeof(KInputController), "mEvents").GetValue(controller);
        }

        internal static void Install(string attempt, Type productInput, Func<bool> owns, out SideScreenCameraProbe? installed)
        {
            installed = null;
            if (active != null) throw new InvalidOperationException("An input observation is already running.");
            var probe = new SideScreenCameraProbe(attempt, owns); installed = active = probe;
            try
            {
                foreach (var t in new[] { typeof(CameraController), productInput })
                foreach (string name in new[] { "OnKeyDown", "OnKeyUp" })
                {
                    var m = AccessTools.DeclaredMethod(t, name, new[] { typeof(KButtonEvent) }) ?? throw new MissingMethodException(t.Name, name);
                    probe.hooked.Add(m);
                    probe.harmony.Patch(m, prefix: new HarmonyMethod(typeof(SideScreenCameraProbe), nameof(Before)) { priority = Priority.Last },
                        postfix: new HarmonyMethod(typeof(SideScreenCameraProbe), nameof(After)) { priority = Priority.First });
                }
            }
            catch { probe.Dispose(); throw; }
        }

        internal void BindEditors(KScreen lower, KScreen upper) { lowEditor = lower; highEditor = upper; }

        private static void Before(KButtonEvent __0, out bool __state) => __state = __0.Consumed;
        private static void After(object __instance, KButtonEvent __0, bool __state, bool __runOriginal)
        {
            var t = active;
            if (t == null || t.sample == null || !__runOriginal) return;
            string direction = ReferenceEquals(__0, t.down) ? "Down" : ReferenceEquals(__0, t.up) ? "Up" : "";
            string handler = ReferenceEquals(__instance, CameraController.Instance) ? "camera" :
                ReferenceEquals(__instance, t.fieldScreen) || ReferenceEquals(__instance, t.lowEditor) || ReferenceEquals(__instance, t.highEditor) ? "field" : "";
            if (direction.Length == 0 || handler.Length == 0) return;
            t.sample[handler + direction] = true;
            if (!__state && __0.Consumed) t.sample[handler + direction + "Consumed"] = true;
        }

        private KButtonEvent Queue(bool press)
        {
            int before = queue.Count;
            controller.QueueControllerEvent(action, press);
            if (queue.Count != before + 1 || !(queue[before] is KButtonEvent e) || !e.IsAction(action) || !ReferenceEquals(e.Controller, controller))
                throw new InvalidOperationException("Klei did not queue the requested camera event in this focused player.");
            return e;
        }

        private static float X => CameraController.Instance.baseCamera.transform.position.x;
        private static bool CameraPanning => (bool)AccessTools.Field(typeof(CameraController), "panRight").GetValue(CameraController.Instance);

        internal IEnumerable<int> Measure(string stage, Func<JObject> focus, KScreen? expectedField, JArray output)
        {
            if (!owns() || !KInputManager.isFocused || CameraController.Instance == null || controller.IsActive(action) || CameraPanning)
                throw new InvalidOperationException("A focused, stationary player with the pan action released is required.");
            float previous = X, until = Time.realtimeSinceStartup + 6; int still = 0;
            while (still < 5)
            {
                yield return 0;
                float now = X;
                still = Mathf.Abs(now - previous) <= 0.0005f ? still + 1 : 0; previous = now;
                if (Time.realtimeSinceStartup > until) throw new InvalidOperationException("The camera did not settle before " + stage + ".");
            }
            fieldScreen = expectedField;
            sample = new JObject { ["stage"] = stage, ["action"] = action.ToString(), ["binding"] = binding,
                ["startFrame"] = Time.frameCount, ["beforeX"] = X, ["focusBefore"] = focus() };
            output.Add(sample);
            held = true; down = Queue(true);
            int first = Time.frameCount; float hold = Time.realtimeSinceStartup + 0.30f;
            while (queue.Contains(down) || Time.frameCount < first + 3 || Time.realtimeSinceStartup < hold)
            {
                if (Time.realtimeSinceStartup > hold + 4) throw new InvalidOperationException("The queued pan press did not dispatch.");
                yield return 0;
            }
            sample["heldX"] = X; sample["downConsumed"] = down.Consumed; sample["focusHeld"] = focus();
            up = Queue(false);
            until = Time.realtimeSinceStartup + 4;
            while (queue.Contains(up))
            {
                if (Time.realtimeSinceStartup > until) throw new InvalidOperationException("The queued pan release did not dispatch.");
                yield return 0;
            }
            sample["upConsumed"] = up.Consumed; sample["endFrame"] = Time.frameCount; sample["afterX"] = X;
            sample["cameraPanningAfter"] = CameraPanning;
            sample["actionReleased"] = !controller.IsActive(action) && !CameraPanning;
            if (!(bool)sample["actionReleased"]!) throw new InvalidOperationException("The native camera or controller retained the pan after dispatch.");
            held = false;
            down = up = null; fieldScreen = null; sample = null;
        }

        public void Dispose()
        {
            if (Detached) return;
            Detached = true;
            if (held)
            {
                try
                {
                    if (owns() && KInputManager.isFocused)
                    {
                        if (up == null || !queue.Contains(up)) up = Queue(false);
                        // Only flush input belonging to this probe. A foreign queued event stays with ONI.
                        if (queue.Cast<object>().All(e => ReferenceEquals(e, down) || ReferenceEquals(e, up))) controller.Dispatch();
                        if (!queue.Contains(up) && !controller.IsActive(action) && !CameraPanning) held = false;
                    }
                }
                catch (Exception) { /* The unconfirmed release remains pending. */ }
                if (held) Detached = false;
            }
            if (active == this) active = null;
            foreach (var m in hooked)
            {
                try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); if (Harmony.GetPatchInfo(m)?.Owners.Contains(harmony.Id) == true) Detached = false; }
                catch (Exception) { Detached = false; }
            }
        }
    }
}
