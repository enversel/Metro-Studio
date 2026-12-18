using System;

namespace MetroStudio.Core
{
    internal static class PlacementRotation
    {
        public const double CoarseStep = 45.0;
        public const double FineStep = 2.5;

        public static double FromScroll(double angle, float delta)
        {
            if (delta == 0f || float.IsNaN(delta) || float.IsInfinity(delta)) return angle;

            // Unity input can provide normalized ticks, or Windows wheel
            // units (120 per detent). Preserve batched detents either way.
            double magnitude = Math.Abs((double)delta);
            int ticks = (int)Math.Round(magnitude >= 120.0 ? magnitude / 120.0
                : magnitude <= 8.0 ? magnitude : 1.0, MidpointRounding.AwayFromZero);
            ticks = Math.Max(1, Math.Min(ticks, 24));
            return PlatformPlan.Rotate(angle, delta > 0 ? -ticks : ticks, FineStep);
        }
    }
}
