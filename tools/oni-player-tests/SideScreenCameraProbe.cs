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
        private readonly global::Action action = global::Action.PanRight;
        private KButtonEvent? down, up;
        private KScreen? fieldScreen;
        private JObject? sample;
        private bool held;
        internal bool Detached { get; private set; }

        internal SideScreenCameraProbe(string attempt, Type productInput)
        {
            harmony = new Harmony("MaksymShostak.OniPlayerTests.ui." + attempt);
            controller = Global.GetInputManager().GetDefaultController();
            var mapped = GameInputMapping.GetBindingEntries().Where(b => b.mAction == action && b.mKeyCode != KKeyCode.None).ToArray();
            if (controller == null || controller.IsGamepad || mapped.Length == 0) throw new InvalidOperationException("The default keyboard has no mapped PanRight action.");
            binding = mapped[0].mKeyCode.ToString();
            queue = (IList)AccessTools.Field(typeof(KInputController), "mEvents").GetValue(controller);
            if (active != null) throw new InvalidOperationException("An input observation is already running.");
            active = this;
            try
            {
                foreach (var t in new[] { typeof(CameraController), productInput })
                foreach (string name in new[] { "OnKeyDown", "OnKeyUp" })
                {
                    var m = AccessTools.DeclaredMethod(t, name, new[] { typeof(KButtonEvent) }) ?? throw new MissingMethodException(t.Name, name);
                    hooked.Add(m);
                    harmony.Patch(m, prefix: new HarmonyMethod(typeof(SideScreenCameraProbe), nameof(Before)) { priority = Priority.Last },
                        postfix: new HarmonyMethod(typeof(SideScreenCameraProbe), nameof(After)) { priority = Priority.First });
                }
            }
            catch { Dispose(); throw; }
        }

        private static void Before(KButtonEvent __0, out bool __state) => __state = __0.Consumed;
        private static void After(object __instance, KButtonEvent __0, bool __state, bool __runOriginal)
        {
            var t = active;
            if (t == null || t.sample == null || !__runOriginal) return;
            string direction = ReferenceEquals(__0, t.down) ? "Down" : ReferenceEquals(__0, t.up) ? "Up" : "";
            string handler = ReferenceEquals(__instance, CameraController.Instance) ? "camera" :
                ReferenceEquals(__instance, t.fieldScreen) ? "field" : "";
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

        internal IEnumerable<int> Measure(string stage, Func<JObject> focus, KScreen? expectedField, JArray output)
        {
            if (!KInputManager.isFocused || CameraController.Instance == null || controller.IsActive(action))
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
            up = Queue(false); held = false;
            until = Time.realtimeSinceStartup + 4;
            while (queue.Contains(up))
            {
                if (Time.realtimeSinceStartup > until) throw new InvalidOperationException("The queued pan release did not dispatch.");
                yield return 0;
            }
            sample["upConsumed"] = up.Consumed; sample["endFrame"] = Time.frameCount; sample["afterX"] = X;
            sample["actionReleased"] = !controller.IsActive(action);
            down = up = null; fieldScreen = null; sample = null;
        }

        public void Dispose()
        {
            if (Detached) return;
            if (active == this) active = null;
            Detached = true;
            if (held) { if (controller.IsActive(action)) controller.QueueControllerEvent(action, false); held = false; if (controller.IsActive(action)) Detached = false; }
            foreach (var m in hooked)
            {
                try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); if (Harmony.GetPatchInfo(m)?.Owners.Contains(harmony.Id) == true) Detached = false; }
                catch (Exception) { Detached = false; }
            }
        }
    }
}
