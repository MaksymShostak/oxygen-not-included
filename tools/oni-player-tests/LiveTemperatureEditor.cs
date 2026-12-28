#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UIEvents = UnityEngine.EventSystems.EventSystem;

namespace OniPlayerTests
{
    /// <summary>Drive the selected TMP control. The caller validates its own live target before each event.</summary>
    internal sealed class LiveTemperatureEditor
    {
        private readonly System.Action<GameObject> requireWidget;
        private static readonly MethodInfo ProcessKey = typeof(TMP_InputField).GetMethod("ProcessEvent")!;
        private static readonly Type UnityEvent = ProcessKey.GetParameters()[0].ParameterType;
        private static readonly PropertyInfo Editing = AccessTools.Property(typeof(KScreen), "isEditing");

        internal LiveTemperatureEditor(System.Action<GameObject> requireWidget) => this.requireWidget = requireWidget;

        internal static bool Captures(KScreen? screen) => screen != null && (bool)Editing.GetValue(screen)!;

        internal static IEnumerable<int> Until(Func<bool> ready, string condition)
        {
            float end = Time.realtimeSinceStartup + 8;
            while (!ready())
            {
                if (Time.realtimeSinceStartup >= end) throw new InvalidOperationException("Timed out waiting for " + condition + ".");
                yield return 0;
            }
        }

        internal void Click(GameObject target)
        {
            var e = new PointerEventData(UIEvents.current) { button = PointerEventData.InputButton.Left };
            requireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerDownHandler);
            requireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerUpHandler);
            requireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerClickHandler);
        }

        internal IEnumerable<int> FocusField(TMP_InputField field)
        {
            requireWidget(field.gameObject);
            UIEvents.current.SetSelectedGameObject(field.gameObject);
            Click(field.gameObject);
            foreach (int tick in Until(() => field.isFocused && UIEvents.current.currentSelectedGameObject == field.gameObject,
                "live TMP input focus")) yield return tick;
        }

        /// <summary>Use TMP's public editor path without a compile-time dependency on the IMGUI module.</summary>
        private void Key(TMP_InputField field, KeyCode code, char character = '\0', bool control = false)
        {
            requireWidget(field.gameObject);
            if (!field.isFocused || UIEvents.current.currentSelectedGameObject != field.gameObject)
                throw new InvalidOperationException("The selected TMP field lost focus before the edit.");
            var e = Activator.CreateInstance(UnityEvent)!;
            var kind = UnityEvent.GetProperty("type")!;
            kind.SetValue(e, Enum.Parse(kind.PropertyType, "KeyDown"));
            UnityEvent.GetProperty("keyCode")!.SetValue(e, code);
            UnityEvent.GetProperty("character")!.SetValue(e, character);
            UnityEvent.GetProperty("control")!.SetValue(e, control);
            ProcessKey.Invoke(field, new[] { e });
        }

        internal void Replace(TMP_InputField field, string text)
        {
            Key(field, KeyCode.A, control: true);
            if (text.Length == 0) Key(field, KeyCode.Delete);
            foreach (char c in text)
                Key(field, c == '-' ? KeyCode.Minus : (KeyCode)((int)KeyCode.Alpha0 + c - '0'), c);
        }

        internal IEnumerable<int> Release(TMP_InputField field, KScreen? screen, string condition = "end-of-frame input release")
        {
            requireWidget(field.gameObject);
            UIEvents.current.SetSelectedGameObject(null);
            yield return 0;
            foreach (int tick in Until(() => !field.isFocused && !Captures(screen), condition))
                yield return tick;
        }
    }
}
