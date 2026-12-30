#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UIEvents = UnityEngine.EventSystems.EventSystem;
using static OniPlayerTests.LiveTemperatureEditor;

namespace OniPlayerTests
{
    /// <summary>
    /// Two ordered views of a paused building or blueprint. The supplied guard must throw on loss of
    /// the authenticated permit, loaded game, product generation, pause, clock or modal-free window.
    /// Call on the Unity thread only. Any exception ends this attempt.
    /// </summary>
    internal sealed partial class WorkshopBinView : IDisposable
    {
        private readonly int cell;
        private readonly bool coldRoom;
        private readonly System.Action guard;
        private readonly int world, binId;
        private readonly WorkshopRocket? rocket;
        private readonly WorkshopConstruction? construction;
        private readonly string prefab;
        private readonly BuildingComplete? bin;
        private readonly KSelectable? selectable;
        private readonly Component limit;
        private readonly MethodInfo registered;
        private readonly PropertyInfo lowK, highK;
        private readonly Type widgetType, inputType;
        private readonly SelectTool selection;
        private readonly DetailsScreen details;
        private readonly CameraController controller;
        private readonly Camera camera;
        private readonly UIEvents events;
        private readonly LiveTemperatureEditor editor;
        private Component widget = null!;
        private TMP_InputField low = null!, high = null!;
        private KScreen lowScreen = null!, highScreen = null!;
        private TMP_Text lowLabel = null!, highLabel = null!;
        private bool bound, second, held, disposed;
        private IEnumerator<int> steps;
        private WorkshopFrame frame = new WorkshopFrame();
        private JObject? first;
        internal string Stage { get; private set; } = "bind";

        internal string EditorDiagnostic()
        {
            if (!bound) return " editors=unbound";
            var selected = events.currentSelectedGameObject;
            string selectionState = selected == null ? "none" : selected == low.gameObject ? "low" :
                selected == high.gameObject ? "high" : "other";
            string State(bool lower, bool upper) => lower ? (upper ? "both" : "low") : upper ? "high" : "none";
            string feedback = Field<GameObject>("statusLabel").activeInHierarchy ? "visible" :
                !string.IsNullOrEmpty(Field<TMP_Text>("statusText").text) ? "hidden-text" : "clear";
            return $" selected={selectionState} focus={State(low.isFocused, high.isFocused)}" +
                $" capture={State(Captures(lowScreen), Captures(highScreen))} feedback={feedback}";
        }

        internal WorkshopBinView(Assembly product, int world, System.Action guard, WorkshopColdRoom? room = null,
            WorkshopRocket? rocket = null, WorkshopConstruction? construction = null)
        {
            this.guard = guard;
            this.world = world;
            this.rocket = rocket;
            this.construction = construction;
            cell = construction != null ? -1 : rocket?.Cell ?? room?.Cell ?? 137495;
            coldRoom = room != null;
            guard();
            if (world != (rocket?.World ?? 0) || ClusterManager.Instance.activeWorldId != world)
                throw new InvalidOperationException("Unexpected active world for the editor.");
            var type = product.GetType("DeliveryTemperatureLimit.TemperatureLimit", true)!;
            registered = type.GetMethod("Get", new[] { typeof(GameObject) })!;
            if (construction != null)
            {
                prefab = InsulationTileConfig.ID;
                limit = construction.Target;
                binId = limit.GetInstanceID();
            }
            else
            {
                prefab = rocket != null ? StorageTileConfig.ID : StorageLockerConfig.ID;
                bin = Components.BuildingCompletes.Items.Single(b => b != null && b.gameObject.activeInHierarchy &&
                    b.Def?.PrefabID == prefab && StorageBinFixture.InWorld(b.gameObject, world, out int pos) && pos == cell);
                binId = bin.GetComponent<KPrefabID>().InstanceID;
                selectable = bin.GetComponent<KSelectable>();
                limit = bin.gameObject.GetComponent(type);
            }
            lowK = type.GetProperty("LowLimit")!;
            highK = type.GetProperty("HighLimit")!;
            widgetType = product.GetType("DeliveryTemperatureLimit.TemperatureLimitWidget", true)!;
            inputType = product.GetType("DeliveryTemperatureLimit.TemperatureLimitInputScreen", true)!;
            selection = SelectTool.Instance;
            details = DetailsScreen.Instance;
            controller = CameraController.Instance;
            camera = controller.baseCamera;
            events = UIEvents.current;
            editor = new LiveTemperatureEditor(RequireControl);
            Check();
            if (construction != null && (Low != 223 || High != 318))
                throw new InvalidOperationException("Unexpected initial blueprint bounds.");
            if (rocket != null && binId != rocket.TileId)
                throw new InvalidOperationException("Unexpected Storage Tile in the cabin.");
            if (construction == null && rocket == null &&
                (High != 0 || binId < 0 || bin!.GetComponent<StorageLocker>() == null || bin.GetComponent<Storage>() == null))
                throw new InvalidOperationException("Expected a saved, unrestricted Blueprints Storage Bin.");
            steps = Prepare().GetEnumerator();
        }

        private int Low => (int)lowK.GetValue(limit)!;
        private int High => (int)highK.GetValue(limit)!;

        private T Field<T>(string name) where T : UnityEngine.Object
        {
            var value = AccessTools.Field(widgetType, name).GetValue(widget) as T;
            if (value == null) throw new InvalidOperationException("Missing temperature control " + name);
            return value;
        }

        private void Check()
        {
            if (disposed) throw new ObjectDisposedException(nameof(WorkshopBinView));
            guard();
            if (ClusterManager.Instance.activeWorldId != world || limit == null ||
                selection == null || !ReferenceEquals(selection, SelectTool.Instance) ||
                details == null || !ReferenceEquals(details, DetailsScreen.Instance) ||
                controller == null || !ReferenceEquals(controller, CameraController.Instance) ||
                camera == null || !ReferenceEquals(camera, controller.baseCamera) || !camera.isActiveAndEnabled ||
                events == null || !ReferenceEquals(events, UIEvents.current) ||
                !string.Equals(GameUtil.temperatureUnit.ToString(), "Celsius", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The live target or UI context changed.");
            if (construction != null)
            {
                construction.Check();
                if (!ReferenceEquals(limit, construction.Target) || limit.GetInstanceID() != binId ||
                    (bound && !ReferenceEquals(widget, construction.Widget)))
                    throw new InvalidOperationException("The active blueprint editor changed.");
            }
            else if (bin == null || !bin.gameObject.activeInHierarchy ||
                bin.Def?.PrefabID != prefab || bin.GetComponent<KPrefabID>().InstanceID != binId ||
                !StorageBinFixture.InWorld(bin.gameObject, world, out int pos) || pos != cell ||
                selectable == null || !ReferenceEquals(bin.GetComponent<KSelectable>(), selectable) ||
                !ReferenceEquals(registered.Invoke(null, new object[] { bin.gameObject }), limit) ||
                (bound && (!ReferenceEquals(selection.selected, selectable) || !ReferenceEquals(details.target, bin.gameObject) ||
                    !details.IsScreenActive() || widget == null || !widget.transform.IsChildOf(details.transform))))
                throw new InvalidOperationException("The selected building or side screen changed.");
            if (!bound) return;
            if (widget == null || !widget.gameObject.activeInHierarchy || !ReferenceEquals(Field<Component>("target"), limit) ||
                !Current(low, lowScreen, "lowField") || !Current(high, highScreen, "highField") ||
                low == high || lowLabel == null || highLabel == null ||
                !ReferenceEquals(lowLabel, Label("LowLabel")) || !ReferenceEquals(highLabel, Label("HighLabel")))
                throw new InvalidOperationException("The target no longer owns these live editors.");
            var help = Field<Component>("helpScreen");
            if ((bool)AccessTools.Property(help.GetType(), "IsHelpVisible").GetValue(help)!)
                throw new InvalidOperationException("The temperature help popover is open.");
        }

        private bool Current(TMP_InputField field, KScreen screen, string name) =>
            field != null && field.isActiveAndEnabled && field.IsInteractable() && field.transform.IsChildOf(widget.transform) &&
            ReferenceEquals(field, Field<TMP_InputField>(name)) && screen != null && screen.isActiveAndEnabled &&
            ReferenceEquals(screen, field.GetComponent(inputType));

        private void RequireControl(GameObject control)
        {
            Check();
            if (!bound || (control != low.gameObject && control != high.gameObject))
                throw new InvalidOperationException("Unexpected temperature editor.");
        }

        private TMP_Text Label(string name) => widget.GetComponentsInChildren<RectTransform>(false)
            .Single(t => t.name == name).GetComponentsInChildren<TMP_Text>(false).Single();

        private bool Bind()
        {
            if (construction != null) widget = construction.Widget;
            else
            {
                if (!details.IsScreenActive() || !ReferenceEquals(selection.selected, selectable) ||
                    !ReferenceEquals(details.target, bin!.gameObject)) return false;
                var found = details.GetComponentsInChildren(widgetType, false).SingleOrDefault(w =>
                    ReferenceEquals(AccessTools.Field(widgetType, "target").GetValue(w), limit));
                if (found == null) return false;
                widget = found;
            }
            low = Field<TMP_InputField>("lowField");
            high = Field<TMP_InputField>("highField");
            lowScreen = (KScreen)low.GetComponent(inputType);
            highScreen = (KScreen)high.GetComponent(inputType);
            lowLabel = Label("LowLabel");
            highLabel = Label("HighLabel");
            bound = true;
            Check();
            return true;
        }

        // Unpause calls SetSpeed, which selects the corresponding native toggle synchronously.
        internal void ReleaseHaulSpeedSelection(SpeedControlScreen speed)
        {
            Stage = "haul-speed";
            Check();
            var button = speed.GetSpeed() switch
            {
                0 => speed.speedButtonWidget_slow,
                1 => speed.speedButtonWidget_medium,
                2 => speed.speedButtonWidget_fast,
                _ => throw new InvalidOperationException("Unexpected delivery speed.")
            };
            if (button != null && events.currentSelectedGameObject == button && button.GetComponent<KToggle>() != null)
                events.SetSelectedGameObject(null);
            RequireReleased();
        }

        private void RequireReleased(bool initial = false)
        {
            // Config can leave a navigation control selected. Never displace a selected text editor.
            var selected = events.currentSelectedGameObject;
            if (selected != null && (!initial || selected.GetComponentInParent<TMP_InputField>() != null ||
                selected.GetComponentInParent<UnityEngine.UI.InputField>() != null))
                throw new InvalidOperationException("Unexpected selection before a temperature edit or capture.");
            if (low.isFocused || high.isFocused ||
                Captures(lowScreen) || Captures(highScreen) || Field<GameObject>("statusLabel").activeInHierarchy ||
                !string.IsNullOrEmpty(Field<TMP_Text>("statusText").text))
                throw new InvalidOperationException("The temperature editor still has focus or validation feedback.");
            if (AccessTools.Field(widgetType, "lowDraft").GetValue(widget) != null ||
                AccessTools.Field(widgetType, "highDraft").GetValue(widget) != null)
                throw new InvalidOperationException("The released editor still has an uncommitted draft.");
        }

        private IEnumerable<int> Edit(TMP_InputField field, KScreen screen, string value)
        {
            Stage = field == high ? "focus-high" : "focus-low";
            foreach (int tick in editor.FocusField(field)) yield return tick;
            if (!Captures(screen)) throw new InvalidOperationException("The temperature editor did not capture input.");
            Stage = field == high ? "replace-high" : "replace-low";
            editor.Replace(field, value);
            // ProcessEvent bypasses the label refresh at the end of TMP's OnUpdateSelected.
            field.ForceLabelUpdate();
            if (field.text != value || !field.isFocused || events.currentSelectedGameObject != field.gameObject ||
                !Captures(screen))
                throw new InvalidOperationException("TMP lost focus or did not accept the requested value.");
            Stage = field == high ? "release-high" : "release-low";
            foreach (int tick in editor.Release(field, screen)) yield return tick;
            Check();
            RequireReleased();
        }

        // SearchBar.OnSpawn requests focus, which TMP applies on the next LateUpdate.
        private void ReleaseTileSearch()
        {
            Stage = "tile-search-owner";
            Check();
            var target = bin!.gameObject.GetSMI<StorageTile.Instance>();
            var panel = details.GetComponentsInChildren<SingleItemSelectionSideScreen>(false).Single();
            if (target == null || !panel.isActiveAndEnabled ||
                !ReferenceEquals(AccessTools.Field(typeof(SingleItemSelectionSideScreen), "CurrentTarget").GetValue(panel), target))
                throw new InvalidOperationException("The material panel does not own the selected tile.");

            Stage = "tile-search-field";
            var search = AccessTools.Field(typeof(SingleItemSelectionSideScreenBase), "searchbar").GetValue(panel) as SearchBar;
            if (search == null || !search.isActiveAndEnabled || !search.transform.IsChildOf(panel.transform))
                throw new InvalidOperationException("The tile search bar is unavailable.");
            var input = AccessTools.Field(typeof(SearchBar), "inputField").GetValue(search) as KInputTextField;
            if (input == null || !input.isActiveAndEnabled || !input.IsInteractable() ||
                !input.transform.IsChildOf(search.transform))
                throw new InvalidOperationException("The tile search editor is unavailable.");

            Stage = "tile-search-focus";
            if (!string.IsNullOrEmpty(input.text) || !string.IsNullOrEmpty(Input.compositionString))
                throw new InvalidOperationException("The tile search contains input.");
            if (events.currentSelectedGameObject == null && !input.isFocused && !search.isEditing) return;
            if (events.currentSelectedGameObject != input.gameObject || !input.isFocused || !search.isEditing)
                throw new InvalidOperationException("Unexpected focus in the tile editor.");

            Stage = "tile-search-release";
            events.SetSelectedGameObject(null);
            Check();
            if (events.currentSelectedGameObject != null || input.isFocused || search.isEditing)
                throw new InvalidOperationException("The native tile search did not release focus.");
        }

        private IEnumerable<int> Prepare()
        {
            if (first == null)
            {
                if (construction == null)
                {
                    if (rocket != null)
                    {
                        Stage = "tile-preselection";
                        var selected = events.currentSelectedGameObject;
                        if (selected != null && (selected.GetComponentInParent<TMP_InputField>() != null ||
                            selected.GetComponentInParent<UnityEngine.UI.InputField>() != null))
                            throw new InvalidOperationException("A text editor was already selected before entering the tile panel.");
                    }
                    Stage = "select-building";
                    selection.Select(selectable!, true);
                    Check();
                    details.SelectSideScreenTab(DetailsScreen.SidescreenTabTypes.Config);
                }
                Stage = "bind-controls";
                foreach (int tick in Until(Bind, "the live temperature controls")) yield return tick;
                Stage = "initial";
                // Restore framing after selection, then leave the same native pose untouched for both stills.
                if (rocket != null) rocket.FrameCabin(true);
                else if (construction == null)
                {
                    var center = coldRoom ? Grid.CellToPosCTC(cell, Grid.SceneLayer.BuildingFront) + new Vector3(1.5f, 0.4f)
                        : bin!.transform.position;
                    controller.SnapTo(center, Mathf.Max(5f, controller.minOrthographicSize));
                }
                yield return 0;
                if (rocket != null)
                {
                    ReleaseTileSearch();
                    Stage = "tile-initial";
                }
                if (construction != null && (Low != 223 || High != 318 || low.text != "-50" || high.text != "45"))
                    throw new InvalidOperationException("The blueprint editor did not show the configured range.");
                if (construction == null && rocket == null && (High != 0 || low.text != "" || high.text != ""))
                    throw new InvalidOperationException("Expected unbounded Blueprints fields.");
            }
            else
            {
                // BeginSecond and the next end-of-frame callback can span a render.
                VerifyHold();
                second = true;
                frame = new WorkshopFrame();
            }
            RequireReleased(initial: first == null);
            var upper = WorkshopFrame.Upper(second, construction != null);
            string lowerText = second ? "-50" : "-30";
            // A saved cabin range can start entirely above the desired range. Widen it first.
            bool lowerFirst = rocket != null && High != 0 && Low >= upper.kelvin;
            if (lowerFirst)
                foreach (int tick in Edit(low, lowScreen, lowerText)) yield return tick;
            int priorLow = High == 0 ? 0 : Low;
            string priorText = low.text;
            foreach (int tick in Edit(high, highScreen, upper.text)) yield return tick;
            if (High != upper.kelvin || Low != priorLow || high.text != upper.text || low.text != priorText)
                throw new InvalidOperationException("The high-only edit committed unexpected bounds.");
            if (!lowerFirst)
                foreach (int tick in Edit(low, lowScreen, lowerText)) yield return tick;
            yield return 0;
            Stage = "sample";
            foreach (int tick in Until(Sample, "a stable rendered bin view"))
                yield return tick;
        }

        private bool Sample()
        {
            string? facts;
            try { facts = Facts()?.ToString(Formatting.None); }
            catch (WorkshopLayoutPending) { facts = null; }
            return frame.Sample(Time.renderedFrameCount, facts);
        }

        private JObject CameraFacts()
        {
            Vector3 p = camera.transform.position;
            float zoom = camera.orthographicSize;
            if (!camera.orthographic || !(zoom > 0 && zoom < float.PositiveInfinity))
                throw new InvalidOperationException("Expected a live orthographic view.");
            if (construction == null)
            {
                Vector3 point = camera.WorldToScreenPoint(bin!.transform.position);
                if (!(point.z > 0 && point.x > 0 && point.x < Screen.width && point.y > 0 && point.y < Screen.height))
                    throw new InvalidOperationException("The camera cannot see the building.");
            }
            return new JObject { ["x"] = p.x, ["y"] = p.y, ["z"] = p.z, ["zoom"] = zoom };
        }

        private void RequireFirstPose()
        {
            if (!JToken.DeepEquals(first!["camera"], CameraFacts()) || controller.isTargetPosSet)
                throw new InvalidOperationException("The original bin framing changed.");
        }

        private TMP_Text Unit(string field, string suffix) => WorkshopProjection.RequireLabel(
            Field<GameObject>(field).GetComponentsInChildren<TMP_Text>(false).Single(), suffix, (RectTransform)widget.transform);

        private JObject? Facts()
        {
            Stage = "range";
            RequireReleased();
            string suffix = GameUtil.GetTemperatureUnitSuffix().Trim();
            if (suffix != "\u00B0C" && suffix != "\u00BAC")
                throw new InvalidOperationException("Unexpected temperature unit.");
            WorkshopFrame.RequireRange(second, Low, High, low.text, high.text, construction != null);
            Stage = "labels";
            var panel = (RectTransform)widget.transform;
            var lowRect = (RectTransform)low.transform;
            var highRect = (RectTransform)high.transform;
            var lowText = WorkshopProjection.RequireLabel(low.textComponent, low.text, lowRect);
            var highText = WorkshopProjection.RequireLabel(high.textComponent, high.text, highRect);
            WorkshopProjection.RequireLabel(lowLabel, "At least", panel);
            WorkshopProjection.RequireLabel(highLabel, "Below", panel);
            var lowUnit = Unit("lowUnitLabel", suffix);
            var highUnit = Unit("highUnitLabel", suffix);
            Stage = "camera";
            if (controller.isTargetPosSet) return null;
            var pose = CameraFacts();
            Stage = "projection";
            var result = new JObject
            {
                ["world"] = world, ["cell"] = cell, ["binId"] = binId, ["prefab"] = prefab,
                ["lowK"] = Low, ["highK"] = High, ["unit"] = "celsius", ["nativeUnitSuffix"] = suffix,
                ["lowText"] = WorkshopProjection.Read(lowText, lowRect),
                ["highText"] = WorkshopProjection.Read(highText, highRect),
                ["lowLabel"] = WorkshopProjection.Read(lowLabel, panel),
                ["highLabel"] = WorkshopProjection.Read(highLabel, panel),
                ["lowUnit"] = WorkshopProjection.Read(lowUnit, panel), ["highUnit"] = WorkshopProjection.Read(highUnit, panel),
                ["focused"] = false, ["feedbackActive"] = false, ["camera"] = pose,
                ["viewport"] = new JObject { ["width"] = Screen.width, ["height"] = Screen.height },
                ["panelRect"] = WorkshopProjection.Rectangle(widget),
                ["lowRect"] = WorkshopProjection.Rectangle(low, panel),
                ["highRect"] = WorkshopProjection.Rectangle(high, panel)
            };
            if (second)
                foreach (string key in new[] { "viewport", "panelRect", "lowRect", "highRect" })
                    if (!JToken.DeepEquals(result[key], first![key]))
                        throw new WorkshopLayoutPending("The second view changed " + key);
            Stage = "sample";
            return result;
        }

        /// <summary>Call once per WaitForEndOfFrame until false. Continue with Observe throughout each host hold.</summary>
        internal bool Advance()
        {
            if (first != null && !second) Stage = "hold-context";
            Check();
            if (held) throw new InvalidOperationException("The view is already held for capture.");
            if (second) RequireFirstPose();
            held = !steps.MoveNext();
            return !held;
        }

        /// <summary>Fresh facts on every held frame, including before and after the host writes the PNG.</summary>
        internal JObject Observe()
        {
            Stage = "hold-context";
            Check();
            if (!held) throw new InvalidOperationException("The requested view has not settled.");
            return VerifyHold();
        }

        private JObject VerifyHold()
        {
            var result = Facts() ?? throw new InvalidOperationException("The camera resumed moving.");
            Stage = "hold-compare";
            frame.RequireSame(result.ToString(Formatting.None));
            Stage = "held";
            return result;
        }

        /// <summary>Only after authenticating the first still's acknowledgement and observing its unchanged view.</summary>
        internal void BeginSecond()
        {
            if (first != null) throw new InvalidOperationException("The second view was already requested.");
            first = Observe();
            held = false;
            steps.Dispose();
            steps = Prepare().GetEnumerator();
        }

        public void Dispose()
        {
            EndHotHover();
            disposed = true;
            steps.Dispose();
        }
    }
}
