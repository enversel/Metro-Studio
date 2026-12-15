using MetroStudio.Core;

namespace MetroStudio
{
    /// <summary>
    /// Shared builder-session state between the UI system, the
    /// placement tool, and the overlay renderer. Static on purpose:
    /// the three systems are created independently and this avoids
    /// GetOrCreateSystemManaged cycles in OnCreate. One builder
    /// session exists at a time, so one state object is enough.
    /// </summary>
    internal static class BuilderState
    {
        public static bool PanelOpen;
        public static int Phase = MetroStudioUISystem.PhasePlatform;
        public static bool SurfaceMode;

        /// <summary>Placed platforms (phase 1 records; entities come later).</summary>
        public static readonly PlatformPlan Plan = new PlatformPlan();

        /// <summary>Heading for the next platform, degrees (Q/E).</summary>
        public static double AngleDeg;

        // Cursor preview, written by the tool each frame it runs.
        public static bool CursorValid;
        public static float CursorX;
        public static float CursorY;
        public static float CursorZ;

        /// <summary>Sync depth options into the plan (cheap, idempotent).</summary>
        public static void SyncSettings()
        {
            var s = Mod.Settings;
            if (s == null) return;
            if (Plan.DepthStart != s.DepthStart || Plan.DepthStep != System.Math.Abs(s.DepthStep))
                Plan.SetDepthParams(s.DepthStart, s.DepthStep);
        }
    }
}
