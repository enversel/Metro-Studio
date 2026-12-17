namespace MetroStudio.Core
{
    internal static class DirectUtilityGeometry
    {
        internal const float PowerDepth = -6f;
        internal const float PipeDepth = -8f;

        internal static bool RequiresTap(bool vanillaProbe, bool legacySingleLayout)
            => !vanillaProbe && !legacySingleLayout;

        internal static bool FitsReach(float horizontalMetres) => horizontalMetres >= 24f && horizontalMetres <= 180f;
        internal const float MaxControlDrop = 8f;
        private const float EndCollar = 6f;

        // A road node can legitimately sit above its terrain sample. Permit
        // only that measured difference, tapering it over the road-side collar.
        internal static float RequiredCover(float t, float fromTap, float tapRise)
        {
            if (t >= 0.30f) return 2f;
            float fraction = System.Math.Max(0f, 1f - fromTap / EndCollar);
            return -0.05f - fraction * System.Math.Max(0f, System.Math.Min(2f, tapRise));
        }

        // Matching Y changes to both inner Bezier controls affect Y(t) by
        // 3*t*(1-t)*drop. Neither native endpoint can be moved by this fit.
        internal static float RequiredControlDrop(float t, float deficit)
        {
            if (deficit <= 0f) return 0f;
            float influence = 3f * t * (1f - t);
            return influence > 0f ? (deficit + 0.02f) / influence : float.PositiveInfinity;
        }
    }
}
