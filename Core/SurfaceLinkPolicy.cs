using System;

namespace MetroStudio.Core
{
    internal static class SurfaceLinkPolicy
    {
        // Short walking transition only, never a substitute for a crossing.
        internal static bool Fits(float distance, float heightDifference)
            => distance >= 0f && distance <= 6f && Math.Abs(heightDifference) <= 1.25f;

        // Only explicit public paths may bridge a wider gap. Do not enlarge the
        // legacy portal search or let the game invent a long direct connection.
        internal const float CourseRadius = 10f;
        internal static bool FitsCourse(float run, float rise)
            => run >= 0.75f && run <= CourseRadius
                && Math.Abs(rise) <= Math.Min(1.25f, run * 0.35f);

        // Both points must be on the same side, with the mouth outside the
        // carriageway (allow a small inset near the middle of a sidewalk).
        internal static bool SameRoadSide(float sidewalk, float mouth)
            => Math.Abs(sidewalk) > 0.5f && sidewalk * mouth > 0f
                && Math.Abs(mouth) >= Math.Abs(sidewalk) - 0.85f;
    }
}
