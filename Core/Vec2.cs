using System;

namespace MetroStudio.Core
{
    /// <summary>
    /// Pure 2D point/vector in metres, ground plane (x = east, z = north).
    /// No game types: the whole Core folder must stay headless-testable.
    /// </summary>
    public readonly struct Vec2
    {
        public readonly double X;
        public readonly double Z;

        public Vec2(double x, double z)
        {
            X = x;
            Z = z;
        }

        public double Length => Math.Sqrt(X * X + Z * Z);

        public double DistanceTo(Vec2 other)
        {
            double dx = X - other.X;
            double dz = Z - other.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        public Vec2 Normalized()
        {
            double len = Length;
            return len < 1e-12 ? new Vec2(0, 0) : new Vec2(X / len, Z / len);
        }

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Z + b.Z);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Z - b.Z);
        public static Vec2 operator *(Vec2 a, double s) => new Vec2(a.X * s, a.Z * s);

        public override string ToString() => $"({X:F2}, {Z:F2})";
    }
}
