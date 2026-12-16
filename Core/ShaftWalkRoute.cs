using System;
using System.Collections.Generic;

namespace MetroStudio.Core
{
    internal readonly struct WalkPoint
    {
        public readonly Vec2 Xz;
        public readonly double Y;
        public WalkPoint(Vec2 xz, double y) { Xz = xz; Y = y; }
    }

    internal readonly struct WalkLeg
    {
        public readonly WalkPoint A, B;
        public WalkLeg(WalkPoint a, WalkPoint b) { A = a; B = b; }
    }

    /// <summary>One shared transfer shaft with an offset stair run. No
    /// zero-length vertical net courses, and no branch from street to B2.</summary>
    internal sealed class ShaftWalkRoute
    {
        private const double RunPerRise = 1.8;
        public readonly List<WalkLeg> Legs = new List<WalkLeg>();
        public WalkPoint Entry { get; private set; }
        public WalkPoint Upper { get; private set; }
        public WalkPoint Lower { get; private set; }
        public WalkPoint UpperAccess { get; private set; }
        public WalkPoint LowerAccess { get; private set; }

        public static ShaftWalkRoute Create(WalkPoint entry, Vec2 shaft, Vec2 axis,
            IReadOnlyList<WalkPoint> upperMarkers, IReadOnlyList<WalkPoint> lowerMarkers)
        {
            if (upperMarkers.Count == 0 || lowerMarkers.Count == 0) return null;
            var top = upperMarkers[0];
            var bottom = lowerMarkers[0];
            if (top.Y - bottom.Y < StationPlan.MinLevelSeparation
                || entry.Y <= top.Y || axis.DistanceTo(new Vec2(0, 0)) < 0.5)
                return null;
            axis = axis.Normalized();
            double run = Math.Max(18.0, (top.Y - bottom.Y) * RunPerRise);
            var route = new ShaftWalkRoute
            {
                Entry = entry,
                Upper = new WalkPoint(shaft - axis * (run * 0.5), top.Y),
                Lower = new WalkPoint(shaft + axis * (run * 0.5), bottom.Y),
            };
            route.UpperAccess = route.AddPlatform(route.Upper, upperMarkers);
            route.LowerAccess = route.AddPlatform(route.Lower, lowerMarkers);
            route.AddWithGrade(entry, route.Upper, axis);
            route.Legs.Add(new WalkLeg(route.Upper, route.Lower));
            return route;
        }

        private WalkPoint AddPlatform(WalkPoint landing, IReadOnlyList<WalkPoint> markers)
        {
            int nearest = 0;
            for (int i = 1; i < markers.Count; i++)
                if (markers[i].Xz.DistanceTo(landing.Xz) < markers[nearest].Xz.DistanceTo(landing.Xz))
                    nearest = i;
            TryAdd(landing, markers[nearest]);
            for (int i = 1; i < markers.Count; i++)
                TryAdd(markers[i - 1], markers[i]);
            return markers[nearest];
        }

        private void AddWithGrade(WalkPoint a, WalkPoint b, Vec2 fallbackAxis)
        {
            double d = a.Xz.DistanceTo(b.Xz);
            double needed = Math.Abs(a.Y - b.Y) * RunPerRise;
            if (d >= needed)
            {
                TryAdd(a, b);
                return;
            }
            Vec2 dir = (b.Xz - a.Xz).Normalized();
            if (d < 0.01) dir = fallbackAxis;
            Vec2 sideways = new Vec2(-dir.Z, dir.X);
            double offset = 0.5 * Math.Sqrt(Math.Max(0, needed * needed - d * d)) + 2.0;
            var knee = new WalkPoint((a.Xz + b.Xz) * 0.5 + sideways * offset, (a.Y + b.Y) * 0.5);
            TryAdd(a, knee);
            TryAdd(knee, b);
        }

        private void TryAdd(WalkPoint a, WalkPoint b)
        {
            if (a.Xz.DistanceTo(b.Xz) > 0.05 || Math.Abs(a.Y - b.Y) > 0.05)
                Legs.Add(new WalkLeg(a, b));
        }
    }
}
