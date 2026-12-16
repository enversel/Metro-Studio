using System;
using System.Collections.Generic;

namespace MetroStudio.Core
{
    /// <summary>One validation failure, as a stable code the UI localises.</summary>
    public sealed class PlanIssue
    {
        public string Code { get; }
        public int Number { get; } // exit/platform number, 0 when n/a
        public double Value { get; }

        public PlanIssue(string code, int number = 0, double value = 0)
        {
            Code = code;
            Number = number;
            Value = value;
        }
    }

    /// <summary>
    /// Derived station geometry shared by the phase-3 plan preview and
    /// the phase-4 build: shaft position, which platform each exit
    /// connects to, and validation. Pure core, no game types.
    /// </summary>
    public sealed class StationPlan
    {
        // Vanilla footprints (prefab survey 2026-12-15), metres.
        public const double UndergroundLength = 200.0;
        public const double UndergroundWidth = 24.0;
        public const double SurfaceLength = 167.6;
        public const double SurfaceWidth = 47.6;

        /// <summary>Levels closer than this vertically count as one level.</summary>
        public const double MinLevelSeparation = 8.0;

        public Vec2 Shaft { get; private set; }
        public bool HasShaft { get; private set; }
        public List<PlanIssue> Issues { get; } = new List<PlanIssue>();
        public bool IsValid => Issues.Count == 0;

        /// <summary>Exit number -> index into PlatformPlan.Platforms (-1 none).</summary>
        public Dictionary<int, int> ExitPlatform { get; } =
            new Dictionary<int, int>();

        public static StationPlan Compute(
            PlatformPlan plan, ExitPlan exits, double shaftClearance)
        {
            var result = new StationPlan();
            var platforms = plan.Platforms;

            if (platforms.Count == 0 || exits.Count == 0)
                result.Issues.Add(new PlanIssue("minimum"));

            if (platforms.Count > 0 && platforms[platforms.Count - 1].Depth < PlatformPlan.MinDepth)
                result.Issues.Add(new PlanIssue("depthLimit"));
            if (exits.Count > exits.MaxExits)
                result.Issues.Add(new PlanIssue("exitLimit"));
            // Shaft: geometric median of underground platform
            // centres (surface platforms are not transfer-connected),
            // pushed off every track centreline (length axis).
            var underground = new List<PlatformRecord>();
            foreach (var p in platforms)
                if (!p.Surface) underground.Add(p);
            if (underground.Count > 0)
            {
                var centres = new List<Vec2>();
                var tracks = new List<TrackSegment>();
                foreach (var p in underground)
                {
                    centres.Add(p.Centre);
                    double rad = p.AngleDeg * Math.PI / 180.0;
                    var along = new Vec2(Math.Cos(rad), -Math.Sin(rad));
                    double half = UndergroundLength * 0.5;
                    tracks.Add(new TrackSegment(
                        p.Centre - along * half, p.Centre + along * half));
                }
                result.Shaft = ShaftPlacement.PlaceShaft(
                    centres, tracks, Math.Max(0, shaftClearance));
                result.HasShaft = true;
            }

            // Grade separation: overlapping footprints must sit on
            // different levels (surface vs underground always differs).
            for (int i = 0; i < platforms.Count; i++)
            for (int j = i + 1; j < platforms.Count; j++)
            {
                var a = platforms[i];
                var b = platforms[j];
                if (Math.Abs(a.Depth - b.Depth) >= MinLevelSeparation)
                    continue;
                if (RectsOverlap(a, b))
                    result.Issues.Add(new PlanIssue("gradeCrossing",
                        a.Surface ? 0 : a.UndergroundIndex));
            }

            // Use the nearest footprint for the distance allowance. All
            // exits enter the shared shaft at its upper landing.
            foreach (var e in exits.Exits)
            {
                double d = ExitPlan.NearestPlatformDistance(
                    e.X, e.Z, plan,
                    UndergroundLength, UndergroundWidth,
                    SurfaceLength, SurfaceWidth, out var nearest);
                if (nearest == null || double.IsInfinity(d))
                {
                    result.ExitPlatform[e.Number] = -1;
                    result.Issues.Add(new PlanIssue("exitUnconnected", e.Number));
                    continue;
                }
                result.ExitPlatform[e.Number] = 0;
                if (d > exits.MaxDistance)
                    result.Issues.Add(new PlanIssue("exitTooFar", e.Number, d));
            }

            return result;
        }

        /// <summary>Separating-axis test for two rotated platform footprints.</summary>
        public static bool RectsOverlap(PlatformRecord a, PlatformRecord b)
        {
            var axes = new List<Vec2>();
            foreach (var p in new[] { a, b })
            {
                double rad = p.AngleDeg * Math.PI / 180.0;
                axes.Add(new Vec2(Math.Cos(rad), -Math.Sin(rad)));
                axes.Add(new Vec2(Math.Sin(rad), Math.Cos(rad)));
            }
            var ca = Corners(a);
            var cb = Corners(b);
            foreach (var axis in axes)
            {
                Project(ca, axis, out double minA, out double maxA);
                Project(cb, axis, out double minB, out double maxB);
                if (maxA < minB || maxB < minA) return false;
            }
            return true;
        }

        private static Vec2[] Corners(PlatformRecord p)
        {
            double rad = p.AngleDeg * Math.PI / 180.0;
            var along = new Vec2(Math.Cos(rad), -Math.Sin(rad));
            var across = new Vec2(Math.Sin(rad), Math.Cos(rad));
            double hl = (p.Surface ? SurfaceLength : UndergroundLength) * 0.5;
            double hw = (p.Surface ? SurfaceWidth : UndergroundWidth) * 0.5;
            return new[]
            {
                p.Centre + along * hl + across * hw,
                p.Centre + along * hl - across * hw,
                p.Centre - along * hl - across * hw,
                p.Centre - along * hl + across * hw,
            };
        }

        private static void Project(
            Vec2[] points, Vec2 axis, out double min, out double max)
        {
            min = double.MaxValue;
            max = double.MinValue;
            foreach (var p in points)
            {
                double v = p.X * axis.X + p.Z * axis.Z;
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }
    }
}
