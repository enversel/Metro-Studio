using System;
using System.Collections.Generic;

namespace MetroStudio.Core
{
    /// <summary>
    /// One placed platform in the builder session. Pure record: position
    /// on the ground plane, terrain height there, heading, and the depth
    /// assigned by placement order. No game types (headless-testable).
    /// </summary>
    public sealed class PlatformRecord
    {
        public bool Surface { get; }
        public double X { get; }
        public double Z { get; }

        /// <summary>Terrain height at the centre when placed, metres.</summary>
        public double GroundY { get; }

        /// <summary>Heading in degrees, normalised to [0, 360).</summary>
        public double AngleDeg { get; }

        /// <summary>1..4 for underground platforms in placement order, 0 for surface.</summary>
        public int UndergroundIndex { get; internal set; }

        /// <summary>Depth below ground, negative; 0 for the surface platform.</summary>
        public double Depth { get; internal set; }

        public PlatformRecord(bool surface, double x, double z, double groundY, double angleDeg)
        {
            Surface = surface;
            X = x;
            Z = z;
            GroundY = groundY;
            AngleDeg = PlatformPlan.NormalizeAngle(angleDeg);
        }

        public Vec2 Centre => new Vec2(X, Z);
    }

    /// <summary>
    /// Phase-1 platform plan (docs/DESIGN.md §2.2, §2.6):
    /// underground platforms take depths in placement order
    /// (start, start-step, ...), at most 4 and never below the game's
    /// -50 m floor. Surface records are no longer accepted; existing
    /// built stations are not changed. Undo removes the most
    /// recently placed platform and depths are reassigned by order.
    /// </summary>
    public sealed class PlatformPlan
    {
        public const int MaxUnderground = 4;
        public const double MinDepth = -50.0;

        private readonly List<PlatformRecord> _platforms = new List<PlatformRecord>();

        public IReadOnlyList<PlatformRecord> Platforms => _platforms;
        public double DepthStart { get; private set; }
        public double DepthStep { get; private set; }

        public PlatformPlan(double depthStart = -20, double depthStep = 10)
        {
            DepthStart = NormalizeStart(depthStart);
            DepthStep = NormalizeStep(depthStep);
        }

        public int TotalCount => _platforms.Count;

        public int UndergroundCount
        {
            get
            {
                int n = 0;
                foreach (var p in _platforms) if (!p.Surface) n++;
                return n;
            }
        }

        public bool HasSurface
        {
            get
            {
                foreach (var p in _platforms) if (p.Surface) return true;
                return false;
            }
        }

        /// <summary>Depth the next underground platform would get.</summary>
        public double NextUndergroundDepth => DepthStart - DepthStep * UndergroundCount;

        public bool CanAdd(bool surface)
        {
            if (surface) return false;
            return UndergroundCount < MaxUnderground
                   && NextUndergroundDepth >= MinDepth;
        }

        /// <summary>Place a platform; returns the record, or null when full.</summary>
        public PlatformRecord TryAdd(bool surface, double x, double z, double groundY, double angleDeg)
        {
            if (!CanAdd(surface)) return null;
            var record = new PlatformRecord(surface, x, z, groundY, angleDeg);
            _platforms.Add(record);
            ReassignDepths();
            return record;
        }

        /// <summary>
        /// Right-click undo: remove the last placed platform (either
        /// kind) and step back. Returns the removed record, or null
        /// when nothing is placed.
        /// </summary>
        public PlatformRecord UndoLast()
        {
            if (_platforms.Count == 0) return null;
            var last = _platforms[_platforms.Count - 1];
            _platforms.RemoveAt(_platforms.Count - 1);
            ReassignDepths();
            return last;
        }

        public void Clear() => _platforms.Clear();

        /// <summary>Option values changed: re-derive every depth by order.</summary>
        public void SetDepthParams(double depthStart, double depthStep)
        {
            DepthStart = NormalizeStart(depthStart);
            DepthStep = NormalizeStep(depthStep);
            ReassignDepths();
        }

        private void ReassignDepths()
        {
            int index = 0;
            foreach (var p in _platforms)
            {
                if (p.Surface)
                {
                    p.UndergroundIndex = 0;
                    p.Depth = 0;
                }
                else
                {
                    index++;
                    p.UndergroundIndex = index;
                    p.Depth = DepthStart - DepthStep * (index - 1);
                }
            }
        }

        // The station uses authored 5 m depth variants, with enough
        // spacing for distinct tunnels and a pedestrian ramp between floors.
        public static double NormalizeStart(double metres)
            => Math.Max(-40, Math.Min(-10, 5 * Math.Round(metres / 5, MidpointRounding.AwayFromZero)));

        public static double NormalizeStep(double metres)
            => Math.Max(10, Math.Min(20, 5 * Math.Round(Math.Abs(metres) / 5, MidpointRounding.AwayFromZero)));

        public static double NormalizeAngle(double deg)
        {
            double a = deg % 360.0;
            return a < 0 ? a + 360.0 : a;
        }

        /// <summary>Q/E rotation: steps of the configured size, wrapped.</summary>
        public static double Rotate(double angleDeg, int steps, double stepDeg)
            => NormalizeAngle(angleDeg + steps * stepDeg);
    }
}
