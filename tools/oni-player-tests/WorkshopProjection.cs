#nullable enable
using System;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OniPlayerTests
{
    /// <summary>Project the actual canvas into the Unity client. A clipped crop cannot attest to a full control.</summary>
    internal static class WorkshopProjection
    {
        private static Camera? CanvasCamera(RectTransform rect)
        {
            Canvas root = rect.GetComponentInParent<Canvas>().rootCanvas;
            if (root.renderMode == RenderMode.ScreenSpaceOverlay) return null;
            if (root.worldCamera == null || !root.worldCamera.isActiveAndEnabled)
                throw new InvalidOperationException("The view has no active UI camera.");
            return root.worldCamera;
        }

        private static Rect Project(RectTransform rect, Vector4 padding = default)
        {
            var camera = CanvasCamera(rect);
            var local = rect.rect;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(camera,
                rect.TransformPoint(local.xMin + padding.x, local.yMin + padding.y, 0));
            Vector2 b = RectTransformUtility.WorldToScreenPoint(camera,
                rect.TransformPoint(local.xMax - padding.z, local.yMax - padding.w, 0));
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        private static void Within(Rect inner, Rect outer)
        {
            WorkshopFrame.RequireFinite(inner.xMin, inner.yMin, inner.xMax, inner.yMax);
            WorkshopFrame.RequireFinite(outer.xMin, outer.yMin, outer.xMax, outer.yMax);
            if (!(inner.xMin >= outer.xMin && inner.yMin >= outer.yMin &&
                  inner.xMax <= outer.xMax && inner.yMax <= outer.yMax))
                throw new WorkshopLayoutPending("A mask or control clips the Workshop view.");
        }

        private static void CheckMasks(RectTransform child, Rect bounds)
        {
            foreach (var mask in child.GetComponentsInParent<RectMask2D>())
                if (mask.isActiveAndEnabled && mask.transform != child) Within(bounds, Project(mask.rectTransform, mask.padding));
            foreach (var mask in child.GetComponentsInParent<Mask>())
                if (mask.isActiveAndEnabled && mask.transform != child) Within(bounds, Project(mask.rectTransform));
        }

        internal static JObject Rectangle(Component control, RectTransform? panel = null)
        {
            var rect = (RectTransform)control.transform;
            Rect bounds = Project(rect);
            if (panel != null) Within(bounds, Project(panel));
            CheckMasks(rect, bounds);
            var p = WorkshopFrame.Pixels(bounds.xMin, bounds.yMin, bounds.xMax, bounds.yMax, Screen.width, Screen.height);
            return new JObject { ["x"] = p.x, ["y"] = p.y, ["width"] = p.width, ["height"] = p.height };
        }

        /// <summary>Validate all bindings before allowing any unfinished mesh to defer a sample.</summary>
        internal static TMP_Text RequireLabel(TMP_Text label, string expected, RectTransform container)
        {
            if (label == null || !label.isActiveAndEnabled || !label.transform.IsChildOf(container) ||
                !(label.canvasRenderer.GetInheritedAlpha() > 0) || label.color.a == 0)
                throw new InvalidOperationException("Missing or hidden Workshop text.");
            WorkshopFrame.RequireText(label.text, expected);
            return label;
        }

        /// <summary>Check the validated text against TMP's rendered mesh, allowing the trailing input sentinel.</summary>
        internal static string Read(TMP_Text label, RectTransform container)
        {
            string expected = label.text.TrimEnd('\u200B');
            if (label.canvasRenderer.cull || label.isTextTruncated || label.isTextOverflowing ||
                label.textInfo == null || label.textInfo.characterCount < expected.Length)
                throw new WorkshopLayoutPending("Stale or clipped Workshop text.");
            var rect = label.rectTransform;
            for (int i = expected.Length; i < label.textInfo.characterCount; i++)
                if (label.textInfo.characterInfo[i].character != '\u200B')
                    throw new WorkshopLayoutPending("Stale trailing Workshop glyphs.");
            var camera = CanvasCamera(rect);
            var bounds = Project(container);
            Vector2 min = bounds.max, max = bounds.min;
            for (int i = 0; i < expected.Length; i++)
            {
                var glyph = label.textInfo.characterInfo[i];
                if (glyph.character != expected[i] || (!char.IsWhiteSpace(glyph.character) && !glyph.isVisible))
                    throw new WorkshopLayoutPending("The rendered Workshop glyphs changed.");
                if (!glyph.isVisible) continue;
                var a = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(glyph.bottomLeft));
                var b = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(glyph.topRight));
                Within(Rect.MinMaxRect(a.x, a.y, b.x, b.y), bounds);
                min = Vector2.Min(min, a);
                max = Vector2.Max(max, b);
            }
            CheckMasks(rect, Rect.MinMaxRect(min.x, min.y, max.x, max.y));
            return expected;
        }
    }
}
