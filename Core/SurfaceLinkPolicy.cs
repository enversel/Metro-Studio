using System;

namespace MetroStudio.Core
{
    internal static class SurfaceLinkPolicy
    {
        // Short walking transition only, never a substitute for a crossing.
        internal static bool Fits(float distance, float heightDifference)
            => distance >= 0f && distance <= 6f && Math.Abs(heightDifference) <= 1.25f;

        // Both points must be on the same side, with the mouth outside the
        // carriageway (allow a small inset near the middle of a sidewalk).
        internal static bool SameRoadSide(float sidewalk, float mouth)
            => Math.Abs(sidewalk) > 0.5f && sidewalk * mouth > 0f
                && Math.Abs(mouth) >= Math.Abs(sidewalk) - 0.85f;
    }
}
