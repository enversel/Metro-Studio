using System.Collections.Generic;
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

        /// <summary>Placed platforms (phase 1 records; entities come later).</summary>
        public static readonly PlatformPlan Plan = new PlatformPlan();

        /// <summary>Placed exits (phase 2 records; entities come later).</summary>
        public static readonly ExitPlan Exits = new ExitPlan();
        public static ExitAssetKind ExitAsset = ExitAssetKind.Type1;

        /// <summary>Heading for the next placement, in degrees.</summary>
        public static double AngleDeg;

        // Cursor preview, written by the tool each frame it runs.
        // Cursor* is the raw terrain hit; Ghost* is where the next
        // platform/exit would actually land.
        public static bool CursorValid;
        public static float CursorX;
        public static float CursorY;
        public static float CursorZ;
        public static float GhostX;
        public static float GhostY;
        public static float GhostZ;
        public static double GhostAngleDeg;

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

        // Post-build pedestrian diagnosis: snapshot of the last built
        // station (the plan itself is cleared on build), filled by
        // FinishBuild and re-checked against the live network by
        // WalkDiagnosticSystem while the panel is open.
        public sealed class BuiltAccess
        {
            public int Number;            // exit number / underground index
            public int TargetPlatform;    // exits: underground index served
            public float X, Y, Z;         // pedestrian access point
            public float CentreX, CentreY, CentreZ;
        }

        public sealed class BuiltLinkDraw
        {
            public float FromX, FromY, FromZ, ToX, ToY, ToZ;
            public bool Connected;
        }

        public static int BuiltGroupId;
        public static readonly List<BuiltAccess> BuiltExits =
            new List<BuiltAccess>();
        public static readonly List<BuiltAccess> BuiltPlatforms =
            new List<BuiltAccess>();
        public static bool BuiltHasShaft;
        public static float BuiltShaftX, BuiltShaftZ;
        public static float BuiltShaftTopY, BuiltShaftBottomY;
        /// <summary>Encoded reachability, same format as
        /// WalkDiagnostics.Encode; empty until first check.</summary>
        public static string BuiltDiagText = "";
        public static readonly List<BuiltLinkDraw> BuiltLinks =
            new List<BuiltLinkDraw>();

        public static void ClearBuilt()
        {
            BuiltGroupId = 0;
            BuiltExits.Clear();
            BuiltPlatforms.Clear();
            BuiltHasShaft = false;
            BuiltDiagText = "";
            BuiltLinks.Clear();
        }

        /// <summary>Sync depth options into the plan (cheap, idempotent).</summary>
        public static void SyncSettings()
        {
            var s = Mod.Settings;
            if (s == null) return;
            if (Plan.DepthStart != PlatformPlan.NormalizeStart(s.DepthStart)
                || Plan.DepthStep != PlatformPlan.NormalizeStep(s.DepthStep))
            {
                Plan.SetDepthParams(s.DepthStart, s.DepthStep);
                InvalidateStation();
            }
            Exits.SetLimits(s.MaxExits, s.ExitMaxDistance);
        }
    }
}
