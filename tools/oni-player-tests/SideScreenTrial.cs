#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UIEvents = UnityEngine.EventSystems.EventSystem;

namespace OniPlayerTests
{
    /// <summary>Drive one live temperature side screen through Unity selection, TMP editing, Klei keyboard dispatch and ordinary deliveries.</summary>
    internal sealed class SideScreenTrial : IDisposable
    {
        private readonly string attempt;
        private readonly JObject plan;
        private readonly Assembly product;
        private readonly Func<bool> owns;
        private readonly Type widgetType, inputType;
        private readonly BuildingComplete bin;
        private readonly Component limit;
        private readonly PropertyInfo lowK, highK;
        private Component? widget;
        private TMP_InputField? low, high;
        private KScreen? lowScreen, highScreen;
        private GameObject? clearButton;
        private readonly JArray edits = new JArray(), keys = new JArray(), cameraEvents = new JArray();
        private StorageDeliveryTrial? delivery;
        private SideScreenCameraProbe? camera;
        private readonly IEnumerator<int> steps;
        private readonly string unit, lowText, highText, invalidText;
        internal readonly JObject Facts;
        internal bool Detached { get; private set; }

        internal SideScreenTrial(string attempt, JObject plan, Assembly product, Func<bool> owns)
        {
            this.attempt = attempt; this.plan = plan; this.product = product; this.owns = owns;
            int id = (int)plan["binId"]!, world = (int)plan["world"]!, cell = (int)plan["cell"]!;
            bin = Components.BuildingCompletes.Items.SingleOrDefault(b => b != null && b.Def?.PrefabID == StorageLockerConfig.ID &&
                b.GetComponent<KPrefabID>().InstanceID == id && StorageBinFixture.InWorld(b.gameObject, world, out int pos) && pos == cell)
                ?? throw new InvalidOperationException("The selected standard bin does not exist in the fixture world.");
            var limitType = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true);
            limit = bin.gameObject.GetComponent(limitType) ?? throw new InvalidOperationException("The bin lacks its temperature controls.");
            lowK = limitType.GetProperty("LowLimit")!; highK = limitType.GetProperty("HighLimit")!;
            if ((int)highK.GetValue(limit) != 0) throw new InvalidOperationException("The UI fixture must begin with a disabled limit.");
            widgetType = product.GetType("DeliveryTemperatureLimit.TemperatureLimitWidget", true);
            inputType = product.GetType("DeliveryTemperatureLimit.TemperatureLimitInputScreen", true);
            unit = GameUtil.temperatureUnit.ToString().ToLowerInvariant();
            (lowText, highText, invalidText) = unit switch { "celsius" => ("10", "30", "40"), "fahrenheit" => ("50", "86", "104"),
                "kelvin" => ("283", "303", "313"), _ => throw new InvalidOperationException("Unsupported native temperature unit.") };
            Facts = new JObject { ["observationVersion"] = 2, ["world"] = world, ["cell"] = cell, ["binId"] = id, ["unit"] = unit, ["nativeUnitSuffix"] = GameUtil.GetTemperatureUnitSuffix().Trim(),
                ["startFrame"] = Time.frameCount, ["startTime"] = GameClock.Instance.GetTimeAsDouble(), ["edits"] = edits, ["keys"] = keys, ["camera"] = cameraEvents };
            steps = Run().GetEnumerator();
        }

        internal bool Advance()
        {
            if (!owns()) throw new InvalidOperationException("The identified UI fixture is no longer active.");
            return steps.MoveNext();
        }

        private T? Field<T>(string name) where T : class => widget == null ? null : AccessTools.Field(widgetType, name).GetValue(widget) as T;
        private static bool Captures(KScreen? s) => s != null && (bool)AccessTools.Property(typeof(KScreen), "isEditing").GetValue(s);

        private JObject Focus()
        {
            var selected = UIEvents.current?.currentSelectedGameObject;
            return new JObject { ["detailsOpen"] = DetailsScreen.Instance != null && DetailsScreen.Instance.IsScreenActive(),
                ["panel"] = widget != null && widget.gameObject.activeInHierarchy && ReferenceEquals(Field<Component>("target"), limit),
                ["selected"] = selected == null ? "none" : low != null && selected == low.gameObject ? "low" :
                    high != null && selected == high.gameObject ? "high" : "other", ["lowFocused"] = low != null && low.isFocused,
                ["highFocused"] = high != null && high.isFocused, ["lowCapture"] = Captures(lowScreen), ["highCapture"] = Captures(highScreen) };
        }

        private void ObserveEdit(string stage)
        {
            string Label(string field) => Field<GameObject>(field)?.GetComponentInChildren<TMP_Text>(true)?.text ?? "";
            edits.Add(new JObject { ["stage"] = stage, ["frame"] = Time.frameCount, ["time"] = GameClock.Instance.GetTimeAsDouble(), ["focus"] = Focus(),
                ["lowK"] = (int)lowK.GetValue(limit), ["highK"] = (int)highK.GetValue(limit), ["lowText"] = low!.text, ["highText"] = high!.text,
                ["lowUnit"] = Label("lowUnitLabel"), ["highUnit"] = Label("highUnitLabel"), ["feedback"] = Field<TMP_Text>("statusText")?.text ?? "",
                ["feedbackActive"] = Field<GameObject>("statusLabel")?.activeInHierarchy == true });
        }

        private static IEnumerable<int> Until(Func<bool> ready, string condition)
        {
            float end = Time.realtimeSinceStartup + 8;
            while (!ready())
            {
                if (Time.realtimeSinceStartup >= end) throw new InvalidOperationException("Timed out waiting for " + condition + ".");
                yield return 0;
            }
        }

        private void RequireWidget(GameObject control)
        {
            if (!owns() || bin == null || widget == null || !widget.gameObject.activeInHierarchy || !control.activeInHierarchy ||
                !ReferenceEquals(Field<Component>("target"), limit) || bin.GetComponent<KPrefabID>().InstanceID != (int)plan["binId"]! ||
                !StorageBinFixture.InWorld(bin.gameObject, (int)plan["world"]!, out int cell) || cell != (int)plan["cell"]! ||
                (control != Field<TMP_InputField>("lowField")?.gameObject && control != Field<TMP_InputField>("highField")?.gameObject && control != Field<GameObject>("clearButton")))
                throw new InvalidOperationException("The live widget or control is no longer bound to the approved bin.");
        }

        private void Click(GameObject target)
        {
            var e = new PointerEventData(UIEvents.current) { button = PointerEventData.InputButton.Left };
            RequireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerDownHandler);
            RequireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerUpHandler);
            RequireWidget(target);
            ExecuteEvents.Execute(target, e, ExecuteEvents.pointerClickHandler);
        }

        private IEnumerable<int> FocusField(TMP_InputField f)
        {
            RequireWidget(f.gameObject);
            UIEvents.current.SetSelectedGameObject(f.gameObject);
            Click(f.gameObject);
            foreach (int tick in Until(() => f.isFocused && UIEvents.current.currentSelectedGameObject == f.gameObject,
                "live TMP input focus")) yield return tick;
        }

        private static readonly MethodInfo ProcessKey = typeof(TMP_InputField).GetMethod("ProcessEvent")!;
        private static readonly Type UnityEvent = ProcessKey.GetParameters()[0].ParameterType;

        // This is the live TMP editor's public path to KeyPressed. No product listener is called directly.
        private void Key(TMP_InputField field, KeyCode code, char character = '\0', bool control = false)
        {
            RequireWidget(field.gameObject);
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

        private IEnumerable<int> Edit(TMP_InputField field, string text, string stage)
        {
            foreach (int f in FocusField(field)) yield return f;
            var trace = new JObject { ["stage"] = stage, ["field"] = field == low ? "low" : "high", ["before"] = field.text,
                ["focus"] = Focus(), ["frame"] = Time.frameCount, ["route"] = "TMP_InputField.ProcessEvent" };
            Key(field, KeyCode.A, control: true);
            if (text.Length == 0) Key(field, KeyCode.Delete);
            else foreach (char digit in text) Key(field, (KeyCode)((int)KeyCode.Alpha0 + digit - '0'), digit);
            trace["typed"] = field.text; trace["delete"] = text.Length == 0; keys.Add(trace);
            RequireWidget(field.gameObject);
            UIEvents.current.SetSelectedGameObject(null);
            yield return 0;
            foreach (int f in Until(() => !field.isFocused && !Captures(field == low ? lowScreen : highScreen), "end-of-frame input release")) yield return f;
            ObserveEdit(stage);
        }

        private IEnumerable<int> Pan(string stage, KScreen? expected = null)
        {
            if (camera == null || Facts["keyboardIssue"] != null) yield break;
            using var e = camera.Measure(stage, Focus, expected, cameraEvents).GetEnumerator();
            while (true)
            {
                bool more;
                try { more = e.MoveNext(); }
                catch (Exception ex)
                {
                    Facts["keyboardIssue"] = ex.Message; camera.Dispose();
                    if (!camera.Detached) throw new InvalidOperationException("The queued pan could not be released in the authorized fixture.");
                    more = false;
                }
                if (!more) yield break;
                yield return 0;
            }
        }

        private IEnumerable<int> Run()
        {
            DetailsScreen.Instance.DeselectAndClose();
            yield return 0;
            try { SideScreenCameraProbe.Install(attempt, inputType, owns, out camera); }
            catch (Exception ex) { Facts["keyboardIssue"] = ex.Message; }
            foreach (int f in Pan("closed")) yield return f;
            SelectTool.Instance.Select(bin.GetComponent<KSelectable>(), true);
            DetailsScreen.Instance.SelectSideScreenTab(DetailsScreen.SidescreenTabTypes.Config);
            foreach (int f in Until(() =>
            {
                widget = DetailsScreen.Instance.GetComponentsInChildren(widgetType, false).SingleOrDefault(w => w.gameObject.activeInHierarchy &&
                    ReferenceEquals(AccessTools.Field(widgetType, "target").GetValue(w), limit));
                if (widget == null) return false;
                low = Field<TMP_InputField>("lowField"); high = Field<TMP_InputField>("highField"); clearButton = Field<GameObject>("clearButton");
                return low != null && high != null && clearButton != null;
            }, "the active temperature widget bound to the fixture bin")) yield return f;
            lowScreen = (KScreen)low!.GetComponent(inputType); highScreen = (KScreen)high!.GetComponent(inputType);
            if (lowScreen == null || highScreen == null) throw new InvalidOperationException("The active fields lack their native keyboard capture screens.");
            camera?.BindEditors(lowScreen, highScreen);
            ObserveEdit("initial");
            foreach (int f in Pan("open")) yield return f;
            foreach (int f in Edit(high, highText, "high-first")) yield return f;
            foreach (int f in Edit(low, lowText, "bounded")) yield return f;
            foreach (int f in FocusField(high)) yield return f;
            foreach (int f in Pan("focused", highScreen)) yield return f;
            RequireWidget(high.gameObject);
            UIEvents.current.SetSelectedGameObject(null);
            yield return 0;
            foreach (int f in Until(() => !high.isFocused && !Captures(highScreen), "the released temperature editor")) yield return f;
            foreach (int f in Pan("released")) yield return f;
            camera?.Dispose();
            foreach (int f in Edit(low, invalidText, "invalid")) yield return f;
            foreach (int f in Edit(low, lowText, "restored")) yield return f;
            foreach (int f in Edit(low, "", "low-deleted")) yield return f;
            foreach (int f in Edit(high, "", "both-deleted")) yield return f;
            foreach (int f in Edit(high, highText, "before-button")) yield return f;
            Click(clearButton!); yield return 0; ObserveEdit("button-cleared");
            Facts["editingComplete"] = true;
            StorageDeliveryTrial.StartAfterUiClear(attempt, plan, product, bin, owns, out delivery);
            while (!delivery!.CanReport) yield return 0;
            Facts["delivery"] = delivery.Report();
            Facts["endFrame"] = Time.frameCount; Facts["endTime"] = GameClock.Instance.GetTimeAsDouble();
            Facts["complete"] = true;
        }

        public void Dispose()
        {
            steps.Dispose(); camera?.Dispose(); delivery?.Dispose();
            Detached = (camera == null || camera.Detached) && (delivery == null || delivery.Detached);
        }
    }
}
