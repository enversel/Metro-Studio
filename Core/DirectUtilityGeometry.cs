namespace MetroStudio.Core
{
    internal static class DirectUtilityGeometry
    {
        internal const float PowerDepth = -6f;
        internal const float PipeDepth = -8f;

        internal static bool RequiresTap(bool vanillaProbe, bool legacySingleLayout)
            => !vanillaProbe && !legacySingleLayout;

        internal static bool FitsReach(float horizontalMetres) => horizontalMetres >= 24f && horizontalMetres <= 180f;
        // Allow only the source approach to rise to the ground-level road
        // node. After the drop the entire service alignment must stay buried.
        internal static bool FitsCover(float t, float terrainCover)
            => t > 0f && t <= 1f && terrainCover >= (t < 0.30f ? -0.05f : 2f);
    }
}
