using System;
using System.Collections.Generic;

namespace MetroStudio.Core
{
    public enum ExitAssetKind { Type1 = 0, Type2 = 1, VanillaStairs = 2 }

    /// <summary>
    /// One placed exit (phase 2 record). Temporary entrance footprint:
    /// a Korean-style stair entrance, 16 x 4 m (sidewalk width),
    /// until the real asset
    /// replaces it (docs/ENTRANCE_RESEARCH.md). Pure record, no game
    /// types.
    /// </summary>
    public sealed class ExitRecord
    {
        public const double Length = 16.0;
        public const double Width = 4.0;

        /// <summary>1-based exit number in placement order.</summary>
        public int Number { get; internal set; }
        public double X { get; }
        public double Z { get; }
        public double GroundY { get; }
        public double AngleDeg { get; }
        public ExitAssetKind AssetKind { get; }

        public ExitRecord(double x, double z, double groundY,
            double angleDeg, ExitAssetKind assetKind = ExitAssetKind.Type1)
        {
            X = x;
            Z = z;
            GroundY = groundY;
            AngleDeg = PlatformPlan.NormalizeAngle(angleDeg);
            AssetKind = assetKind;
        }

        public Vec2 Centre => new Vec2(X, Z);
    }

    /// <summary>
    /// Phase-2 exit plan: exits numbered from 1 in placement order,
    /// at most MaxExits (option, default 12), each within
    /// MaxDistance metres of the nearest platform footprint edge
    /// (option, default 200). Right-click removes the last exit and
    /// numbers are reassigned by order.
    /// </summary>
    public sealed class ExitPlan
    {
        public const int HardLimit = 12;
        private readonly List<ExitRecord> _exits = new List<ExitRecord>();

        public IReadOnlyList<ExitRecord> Exits => _exits;
        public int Count => _exits.Count;
        public int MaxExits { get; private set; } = HardLimit;
        public double MaxDistance { get; private set; } = 200.0;

        public int NextNumber => _exits.Count + 1;
        public bool IsFull => _exits.Count >= MaxExits;

        public void SetLimits(int maxExits, double maxDistance)
        {
            MaxExits = Math.Max(1, Math.Min(HardLimit, maxExits));
            MaxDistance = Math.Max(1.0, maxDistance);
        }

        public bool CanAdd(double nearestPlatformDistance)
            => !IsFull && nearestPlatformDistance <= MaxDistance;

        public ExitRecord TryAdd(double x, double z, double groundY,
            double angleDeg, double nearestPlatformDistance,
            ExitAssetKind assetKind = ExitAssetKind.Type1)
        {
            if (!CanAdd(nearestPlatformDistance)) return null;
            var record = new ExitRecord(x, z, groundY, angleDeg, assetKind);
            _exits.Add(record);
            Renumber();
            return record;
        }

        public ExitRecord UndoLast()
        {
            if (_exits.Count == 0) return null;
            var last = _exits[_exits.Count - 1];
            _exits.RemoveAt(_exits.Count - 1);
            Renumber();
            return last;
        }

        public void Clear() => _exits.Clear();

        private void Renumber()
        {
            for (int i = 0; i < _exits.Count; i++)
                _exits[i].Number = i + 1;
        }

        /// <summary>
        /// Distance from a point to the nearest platform footprint
        /// edge (0 inside a footprint). Platform sizes are passed in
        /// because they live with the overlay/vanilla survey.
        /// Returns +infinity when no platform is placed, and the
        /// nearest platform centre via <paramref name="nearest"/>.
        /// </summary>
        public static double NearestPlatformDistance(
            double x, double z, PlatformPlan plan,
            double undergroundLength, double undergroundWidth,
            double surfaceLength, double surfaceWidth,
            out PlatformRecord nearest)
        {
            nearest = null;
            double best = double.PositiveInfinity;
            foreach (var p in plan.Platforms)
            {
                // Exits serve underground platforms only; a surface
                // platform has its own street-level access.
                if (p.Surface) continue;
                double length = undergroundLength;
                double width = undergroundWidth;
                double d = FootprintDistance(x, z, p.X, p.Z, p.AngleDeg,
                    length, width);
                if (d < best)
                {
                    best = d;
                    nearest = p;
                }
            }
            return best;
        }

        /// <summary>Point-to-rotated-rectangle distance, metres.</summary>
        public static double FootprintDistance(
            double x, double z, double cx, double cz, double angleDeg,
            double length, double width)
        {
            double rad = angleDeg * Math.PI / 180.0;
            // Heading 0 = +X; length along heading, width across.
            // Matches the overlay's along/across convention.
            double alongX = Math.Cos(rad), alongZ = -Math.Sin(rad);
            double acrossX = Math.Sin(rad), acrossZ = Math.Cos(rad);
            double dx = x - cx, dz = z - cz;
            double localAlong = dx * alongX + dz * alongZ;
            double localAcross = dx * acrossX + dz * acrossZ;
            double overAlong = Math.Max(0.0,
                Math.Abs(localAlong) - length * 0.5);
            double overAcross = Math.Max(0.0,
                Math.Abs(localAcross) - width * 0.5);
            return Math.Sqrt(overAlong * overAlong
                             + overAcross * overAcross);
        }
    }
}
