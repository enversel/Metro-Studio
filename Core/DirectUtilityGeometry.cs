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
        internal static bool NearCorePort(float horizontalDeltaSquared) => horizontalDeltaSquared <= 8f * 8f;

        internal static bool SafeCorePortCover(float cover) => cover >= -1f;

        // A socket snapped up to the surface needs a short final approach.
        // Pull only the last horizontal control toward the socket, keeping
        // both endpoints and the existing terrain clearance limits unchanged.
        internal static float LastControlFraction(float length, float portCover)
            => portCover < 2f && length > 0f
                ? System.Math.Max(0.63f, 1f - EndCollar / length)
                : 0.63f;

        internal static float RequiredCover(float t, float fromTap, float tapRise,
            float fromCorePort = float.MaxValue, float corePortCover = 2f)
        {
            float required = 2f;
            if (t < 0.30f)
            {
                float fraction = System.Math.Max(0f, 1f - fromTap / EndCollar);
                required = -0.05f - fraction * System.Math.Max(0f, System.Math.Min(2f, tapRise));
            }
            // Permit a shallow native core socket only in the final 6 m.
            // The middle of the run still needs the full cover.
            if (fromCorePort < EndCollar && corePortCover < 2f)
            {
                float fraction = fromCorePort / EndCollar;
                required = System.Math.Min(required, corePortCover + (2f - corePortCover) * fraction);
            }
            return required;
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
