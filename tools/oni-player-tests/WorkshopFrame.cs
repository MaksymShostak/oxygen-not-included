#nullable enable
using System;

namespace OniPlayerTests
{
    /// <summary>Only a pending presentation can be retried, and only before the capture hold.</summary>
    internal sealed class WorkshopLayoutPending : InvalidOperationException
    {
        internal WorkshopLayoutPending(string message) : base(message) { }
    }

    /// <summary>Compare complete, ordered view facts across renders and through the capture hold.</summary>
    internal sealed class WorkshopFrame
    {
        private string? previous;
        private int rendered = -1;
        private bool held, failed;

        /// <summary>Null breaks stability while retaining the render ordering boundary.</summary>
        internal bool Sample(int render, string? facts)
        {
            if (failed || held || render < rendered)
            {
                failed = true;
                throw new InvalidOperationException("Out-of-order Workshop frame.");
            }
            held = facts != null && render > rendered && previous == facts;
            previous = facts;
            rendered = render;
            return held;
        }

        internal void RequireSame(string facts)
        {
            if (failed || !held || previous != facts)
            {
                failed = true;
                throw new InvalidOperationException("The Workshop view changed during capture.");
            }
        }

        internal static void RequireRange(bool second, int low, int high, string lowText, string highText)
        {
            if (low != (second ? 223 : 243) || high != (second ? 278 : 293) ||
                lowText != (second ? "-50" : "-30") || highText != (second ? "5" : "20"))
                throw new InvalidOperationException("Unexpected Celsius values or committed Kelvin bounds.");
        }

        internal static void RequireText(string actual, string expected)
        {
            if (actual.TrimEnd('\u200B') != expected)
                throw new InvalidOperationException("Unexpected Workshop control text.");
        }

        internal static void RequireFinite(float left, float bottom, float right, float top)
        {
            if (!float.IsFinite(left) || !float.IsFinite(bottom) || !float.IsFinite(right) || !float.IsFinite(top))
                throw new InvalidOperationException("Invalid Workshop projection.");
        }

        /// <summary>Enclose the projection without silently cropping a partially offscreen control.</summary>
        internal static (int x, int y, int width, int height) Pixels(
            float left, float bottom, float right, float top, int width, int height)
        {
            RequireFinite(left, bottom, right, top);
            if (!(0 <= left && left < right && right <= width && 0 <= bottom && bottom < top && top <= height))
                throw new WorkshopLayoutPending("Invalid or clipped Workshop rectangle.");
            int x = (int)Math.Floor(left), y = height - (int)Math.Ceiling(top);
            return (x, y, (int)Math.Ceiling(right) - x, height - (int)Math.Floor(bottom) - y);
        }
    }
}
