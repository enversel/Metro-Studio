using System;
using System.Collections.Generic;

namespace MetroStudio.Core
{
    /// <summary>A straight track centreline segment the shaft must not touch.</summary>
    public readonly struct TrackSegment
    {
        public readonly Vec2 A;
        public readonly Vec2 B;

        public TrackSegment(Vec2 a, Vec2 b)
        {
            A = a;
            B = b;
        }

        /// <summary>Closest point on the segment to p, and its distance.</summary>
        public Vec2 ClosestPoint(Vec2 p, out double distance)
        {
            Vec2 ab = B - A;
            double lenSq = ab.X * ab.X + ab.Z * ab.Z;
            double t = lenSq < 1e-12
                ? 0
                : Math.Max(0, Math.Min(1,
                    ((p.X - A.X) * ab.X + (p.Z - A.Z) * ab.Z) / lenSq));
            Vec2 closest = A + ab * t;
            distance = p.DistanceTo(closest);
            return closest;
        }
    }

    /// <summary>
    /// Transfer shaft placement: geometric median of the platform centres
    /// (minimises total horizontal corridor length), then pushed away
    /// from any track segment it would touch.
    /// </summary>
    public static class ShaftPlacement
    {
        /// <summary>
        /// Geometric median via Weiszfeld iteration.
        /// 1 point: itself. 2 points: midpoint (any point on the segment
        /// is optimal; midpoint keeps corridors balanced).
        /// </summary>
        public static Vec2 GeometricMedian(IReadOnlyList<Vec2> points)
        {
            if (points == null || points.Count == 0)
                throw new ArgumentException("At least one point is required.", nameof(points));
            if (points.Count == 1)
                return points[0];
            if (points.Count == 2)
                return (points[0] + points[1]) * 0.5;

            // Start at the centroid.
            double sx = 0, sz = 0;
            foreach (Vec2 p in points) { sx += p.X; sz += p.Z; }
            var current = new Vec2(sx / points.Count, sz / points.Count);

            for (int i = 0; i < 200; i++)
            {
                double wx = 0, wz = 0, wSum = 0;
                foreach (Vec2 p in points)
                {
                    double d = current.DistanceTo(p);
                    if (d < 1e-9)
                        continue; // sitting on a data point; skip its term
                    double w = 1.0 / d;
                    wx += p.X * w;
                    wz += p.Z * w;
                    wSum += w;
                }
                if (wSum < 1e-12)
                    break;
                var next = new Vec2(wx / wSum, wz / wSum);
                if (next.DistanceTo(current) < 1e-7)
                {
                    current = next;
                    break;
                }
                current = next;
            }
            return current;
        }

        /// <summary>
        /// Push the shaft point out of every track segment's clearance
        /// radius. Iterates because pushing away from one segment can
        /// move it into another. Stub-level: final placement also has
        /// to respect platform footprints and corridor routing.
        /// </summary>
        public static Vec2 AvoidTracks(
            Vec2 point,
            IReadOnlyList<TrackSegment> tracks,
            double clearance)
        {
            Vec2 result = point;
            for (int pass = 0; pass < 16; pass++)
            {
                bool moved = false;
                foreach (TrackSegment track in tracks)
                {
                    Vec2 closest = track.ClosestPoint(result, out double distance);
                    if (distance >= clearance)
                        continue;
                    Vec2 away = (result - closest).Normalized();
                    if (away.Length < 0.5)
                    {
                        // Point is on the centreline: push perpendicular.
                        Vec2 dir = (track.B - track.A).Normalized();
                        away = new Vec2(-dir.Z, dir.X);
                    }
                    result = closest + away * clearance;
                    moved = true;
                }
                if (!moved)
                    break;
            }
            return result;
        }

        /// <summary>Full stub pipeline: median, then track avoidance.</summary>
        public static Vec2 PlaceShaft(
            IReadOnlyList<Vec2> platformCentres,
            IReadOnlyList<TrackSegment> tracks,
            double clearance)
        {
            return AvoidTracks(GeometricMedian(platformCentres), tracks, clearance);
        }
    }
}
