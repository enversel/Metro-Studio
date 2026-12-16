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

    /// <summary>Every exit enters the upper landing; alternating
    /// ramps connect consecutive floors without vertical net segments.</summary>
    internal sealed class ShaftWalkRoute
    {
        private const double RunPerRise = 1.8;
        public readonly List<WalkLeg> Legs = new List<WalkLeg>();
        public readonly List<WalkPoint> Entries = new List<WalkPoint>();
        public readonly List<WalkPoint> Landings = new List<WalkPoint>();
        public readonly List<WalkPoint> Accesses = new List<WalkPoint>();

        public static ShaftWalkRoute Create(IReadOnlyList<WalkPoint> entries, Vec2 shaft,
            Vec2 axis, IReadOnlyList<List<WalkPoint>> floors)
        {
            if (entries.Count == 0 || floors.Count == 0 || axis.DistanceTo(new Vec2(0, 0)) < 0.5) return null;
            axis = axis.Normalized();
            for (int i = 0; i < floors.Count; i++)
            {
                if (floors[i].Count == 0 || (i > 0 &&
                    floors[i - 1][0].Y - floors[i][0].Y < StationPlan.MinLevelSeparation))
                    return null;
            }

            double run = 18;
            for (int i = 1; i < floors.Count; i++)
                run = Math.Max(run, (floors[i - 1][0].Y - floors[i][0].Y) * RunPerRise);
            var route = new ShaftWalkRoute();
            for (int i = 0; i < floors.Count; i++)
            {
                var xz = shaft + axis * (i % 2 == 0 ? -0.5 * run : 0.5 * run);
                var landing = new WalkPoint(xz, floors[i][0].Y);
                route.Landings.Add(landing);
                route.Accesses.Add(route.AddPlatform(landing, floors[i]));
            }
            foreach (var entry in entries)
            {
                if (entry.Y <= route.Landings[0].Y) return null;
                route.Entries.Add(entry);
                route.AddWithGrade(entry, route.Landings[0], axis);
            }
            for (int i = 1; i < route.Landings.Count; i++)
                route.TryAdd(route.Landings[i - 1], route.Landings[i]);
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
