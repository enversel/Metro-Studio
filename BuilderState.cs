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

        /// <summary>Placed exits (phase 2 records; entities come later).</summary>
        public static readonly ExitPlan Exits = new ExitPlan();

        /// <summary>Heading for the next platform, degrees (Q/E).</summary>
        public static double AngleDeg;

        // Cursor preview, written by the tool each frame it runs.
        // Cursor* is the raw terrain hit; Ghost* is where the next
        // platform/exit would actually land after road-edge snapping.
        public static bool CursorValid;
        public static float CursorX;
        public static float CursorY;
        public static float CursorZ;
        public static float GhostX;
        public static float GhostY;
        public static float GhostZ;
        public static double GhostAngleDeg;
        public static bool GhostSnapped;

        /// <summary>Phase 2: ghost exit distance to nearest platform
        /// footprint edge, metres; -1 when no platform exists.</summary>
        public static double GhostExitDistance = -1;

        // Phase 3/4: derived plan (shaft, connections, validation),
        // recomputed lazily when records or options change.
        private static StationPlan _station;
        private static string _stationKey;

        public static StationPlan Station
        {
            get
            {
                SyncSettings();
                double clearance = Mod.Settings?.ShaftClearance ?? 8;
                string key = Plan.TotalCount + "/" + Exits.Count + "/"
                    + clearance + "/" + Exits.MaxDistance;
                // Records are append/undo only, so counts + options
                // identify the plan within a session; ResetPlan also
                // clears the cache explicitly.
                if (_station == null || _stationKey != key)
                {
                    _station = StationPlan.Compute(Plan, Exits, clearance);
                    _stationKey = key;
                }
                return _station;
            }
        }

        public static void InvalidateStation() => _station = null;

        // Phase 4 build handshake between UI trigger and tool system.
        public static bool BuildRequested;
        public static bool Building;
        public static bool BuildDone;
        public static string BuildStatus = "";

        /// <summary>Sync depth options into the plan (cheap, idempotent).</summary>
        public static void SyncSettings()
        {
            var s = Mod.Settings;
            if (s == null) return;
            if (Plan.DepthStart != s.DepthStart || Plan.DepthStep != System.Math.Abs(s.DepthStep))
                Plan.SetDepthParams(s.DepthStart, s.DepthStep);
            Exits.SetLimits(s.MaxExits, s.ExitMaxDistance);
        }
    }
}
