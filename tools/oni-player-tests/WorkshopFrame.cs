#nullable enable
using System;

namespace OniPlayerTests
{
    /// <summary>Compare complete, ordered view facts across renders and through the capture hold.</summary>
    internal sealed class WorkshopFrame
    {
        private string? previous;
        private int rendered;
        private bool held;

        internal bool Sample(int render, string facts)
        {
            if (held || (previous != null && render < rendered))
                throw new InvalidOperationException("Out-of-order Workshop frame.");
            held = render > rendered && previous == facts;
            previous = facts;
            rendered = render;
            return held;
        }

        internal void RequireSame(string facts)
        {
            if (!held || previous != facts)
                throw new InvalidOperationException("The Workshop view changed during capture.");
        }

        /// <summary>Enclose the projection without silently cropping a partially offscreen control.</summary>
        internal static (int x, int y, int width, int height) Pixels(
            float left, float bottom, float right, float top, int width, int height)
        {
            if (!(0 <= left && left < right && right <= width && 0 <= bottom && bottom < top && top <= height))
                throw new InvalidOperationException("Invalid or clipped Workshop rectangle.");
            int x = (int)Math.Floor(left), y = height - (int)Math.Ceiling(top);
            return (x, y, (int)Math.Ceiling(right) - x, height - (int)Math.Floor(bottom) - y);
        }
    }
}
