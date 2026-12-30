#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static OniPlayerTests.LiveTemperatureEditor;

namespace OniPlayerTests
{
    internal sealed partial class WorkshopBinView
    {
        private Pickupable hot = null!;
        private int hotId, hotCell, hoverStart;
        private Vector3 previousPoint, hoverPoint;
        private HoverTextScreen hoverScreen = null!;
        private bool hovering, hoverHeld, cleared;
        private readonly WorkshopFrame hoverFrame = new WorkshopFrame();
        private readonly HashSet<string> reportedHoverWaits = new HashSet<string>();
        private string? hoverCandidate;
        private int candidateFirstRender, candidateRender;
        private float candidateSince;

        private PrimaryElement HotElement()
        {
            if (hot == null || !hot.gameObject.activeInHierarchy || hot.storage != null ||
                hot.KPrefabID.InstanceID != hotId || !StorageBinFixture.InWorld(hot.gameObject, world, out int pos) ||
                pos != hotCell)
                throw new InvalidOperationException("The refused pile moved or was collected.");
            var element = hot.GetComponent<PrimaryElement>();
            if (element == null || element.ElementID != SimHashes.Dirt || !(element.Mass > 0) ||
                !float.IsFinite(element.Temperature) || element.Temperature < High)
                throw new InvalidOperationException("Expected loose Dirt above the bin's upper limit.");
            return element;
        }

        internal void BeginHotHover(int hotId, int cell)
        {
            Observe();
            if (!second || !coldRoom || hovering || hoverHeld || KInputManager.isMousePosLocked ||
                HoverTextScreen.Instance.gameObject.activeSelf || PlayerController.Instance.ActiveTool != selection)
                throw new InvalidOperationException("Unexpected tool, hover or range before the refused pile view.");
            RequireFirstPose();
            hot = Components.Pickupables.Items.Single(p => p != null && p.KPrefabID != null &&
                p.KPrefabID.InstanceID == hotId);
            this.hotId = hotId;
            hotCell = cell;
            HotElement();
            hoverPoint = camera.WorldToScreenPoint(hot.transform.position);
            if (!(hoverPoint.z > 0 && hoverPoint.x > 0 && hoverPoint.x < Screen.width &&
                hoverPoint.y > 0 && hoverPoint.y < Screen.height))
                throw new InvalidOperationException("The refused pile is outside the camera.");
            hoverPoint.z = 0;
            previousPoint = KInputManager.lockedMousePos;
            hoverScreen = HoverTextScreen.Instance;
            hoverStart = Time.renderedFrameCount;
            hovering = true;
            KInputManager.lockedMousePos = hoverPoint;
            KInputManager.isMousePosLocked = true;
            // InterfaceTool.LateUpdate performs the hit test, hover and drawing on subsequent frames.
            hoverScreen.gameObject.SetActive(true);
        }

        private JObject? ReadHotCard()
        {
            var element = HotElement();
            if (!KInputManager.isMousePosLocked || KInputManager.lockedMousePos != hoverPoint ||
                PlayerController.Instance.ActiveTool != selection || hoverScreen == null ||
                hoverScreen != HoverTextScreen.Instance || !hoverScreen.isActiveAndEnabled ||
                Grid.PosToCell(Camera.main.ScreenToWorldPoint(hoverPoint)) != hotCell)
                throw new InvalidOperationException("The native hover context changed.");
            Stage = "hover-focus";
            if (!Application.isFocused) return null;
            Stage = "hover-render";
            if (Time.renderedFrameCount <= hoverStart) return null;
            Stage = "hover-show-ui";
            if (!selection.ShowHoverUI()) return null;
            Stage = "hover-selection";
            var target = hot.GetComponent<KSelectable>();
            if (target == null || selection.hover != target) return null;
            Stage = "hover-overlay";
            var card = AccessTools.Field(typeof(InterfaceTool), "hoverTextConfiguration").GetValue(selection)
                as SelectToolHoverTextCard;
            if (card == null ||
                !((List<KSelectable>)AccessTools.Field(typeof(SelectToolHoverTextCard), "overlayValidHoverObjects")
                    .GetValue(card)).Contains(target)) return null;

            // DescribeDrawnText reads the drawer's current LocText pool in draw order. Only accept
            // the temperature under this pile's own title, before the next selectable or cell title.
            Stage = "hover-title";
            string text = hoverScreen.drawer.DescribeDrawnText();
            string title = GameUtil.GetUnitFormattedName(hot.gameObject, true);
            string temperature = GameUtil.GetFormattedTemperature(element.Temperature, 0, 0, true, false);
            var labels = hoverScreen.GetComponentsInChildren<LocText>(false).Where(label =>
                label.isActiveAndEnabled && !label.canvasRenderer.cull && label.canvasRenderer.GetInheritedAlpha() > 0 &&
                label.color.a > 0 && !label.isTextTruncated && label.textInfo.characterCount > 0).ToArray();
            var titles = new HashSet<string>(labels.Where(label => label.textStyleSetting == card.Styles_Title.Standard ||
                label.textStyleSetting == card.Styles_Title.Selected).Select(label => label.text));
            if (!titles.Contains(title)) return null;
            Stage = "hover-temperature";
            var lines = text.Split(new[] { " | " }, StringSplitOptions.None);
            int start = Array.IndexOf(lines, title);
            if (start < 0 || !lines.Skip(start + 1).TakeWhile(line => !titles.Contains(line))
                .Any(line => line == temperature && labels.Any(label => label.text == line))) return null;
            Stage = "hover-sample";
            return new JObject { ["id"] = hotId, ["cell"] = hotCell, ["element"] = element.ElementID.ToString(),
                ["temperatureK"] = element.Temperature, ["text"] = text };
        }

        internal JObject? ObserveHotHover()
        {
            Observe();
            RequireFirstPose();
            if (!hovering) throw new InvalidOperationException("No refused pile hover is active.");
            Stage = "hot-hover";
            var result = ReadHotCard();
            string? facts = result?.ToString(Formatting.None);
            if (hoverHeld) hoverFrame.RequireSame(facts ?? throw new InvalidOperationException("Lost the hot card."));
            else
            {
                int render = Time.renderedFrameCount;
                float now = Time.realtimeSinceStartup;
                if (facts == null || facts != hoverCandidate || render > candidateRender + 1)
                {
                    hoverCandidate = facts;
                    candidateFirstRender = render;
                    candidateSince = now;
                }
                candidateRender = render;
                // Keep the two-render latch empty until the paused native card has settled.
                if (facts != null && (render == candidateFirstRender || now - candidateSince < 0.75f))
                {
                    Stage = "hover-dwell";
                    facts = null;
                }
                if (facts == null && reportedHoverWaits.Add(Stage))
                    UnityEngine.Debug.Log($"[ONI Player Tests] Media hover pending bin={Stage} render={render}");
                hoverHeld = hoverFrame.Sample(render, facts);
            }
            return hoverHeld ? result : null;
        }

        private void EndHotHover()
        {
            if (!hovering) return;
            hovering = false;
            KInputManager.isMousePosLocked = false;
            KInputManager.lockedMousePos = previousPoint;
            if (hoverScreen != null) hoverScreen.gameObject.SetActive(false);
            if (selection != null && hot != null && selection.hover != null && selection.hover.gameObject == hot.gameObject)
                AccessTools.Method(typeof(InterfaceTool), "ClearHover").Invoke(selection, null);
        }

        private void RequireClearButton(GameObject control)
        {
            Check();
            RequireFirstPose();
            var button = Field<UnityEngine.UI.Selectable>("clearSelectable");
            if (control != Field<GameObject>("clearButton") || button.gameObject != control ||
                !button.isActiveAndEnabled || !button.IsInteractable() || !control.transform.IsChildOf(widget.transform))
                throw new InvalidOperationException("The selected bin's Clear button is unavailable.");
        }

        internal IEnumerable<int> ClearRange()
        {
            if (ObserveHotHover() == null) throw new InvalidOperationException("The refused pile view has not settled.");
            EndHotHover();
            Stage = "clear-range";
            var button = Field<GameObject>("clearButton");
            new LiveTemperatureEditor(RequireClearButton).Click(button);
            Check();
            if (events.currentSelectedGameObject == button) events.SetSelectedGameObject(null);
            yield return 0;
            foreach (int tick in Until(ClearVisible, "the native Clear action")) yield return tick;
            cleared = true;
            RequireCleared();
        }

        private bool ClearVisible()
        {
            Check();
            RequireFirstPose();
            RequireReleased();
            return Low == 223 && High == 0 && low.text == "" && high.text == "" &&
                low.textComponent.text.TrimEnd('\u200B') == "" && high.textComponent.text.TrimEnd('\u200B') == "" &&
                !Field<UnityEngine.UI.Selectable>("clearSelectable").interactable;
        }

        internal void RequireCleared()
        {
            if (!cleared || !ClearVisible() || hoverScreen.gameObject.activeSelf || KInputManager.isMousePosLocked)
                throw new InvalidOperationException("The cleared bin view changed.");
        }
    }
}
