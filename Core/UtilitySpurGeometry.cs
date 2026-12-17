using System;

namespace MetroStudio.Core
{
    internal static class UtilitySpurGeometry
    {
        internal const float MinLength = 12f;
        internal const float MaxLength = 100f;
        internal const float MaxGrade = 0.08f;

        internal static double DistanceSquared(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az;
            double lengthSq = dx * dx + dz * dz;
            double t = lengthSq == 0 ? 0 : ((x - ax) * dx + (z - az) * dz) / lengthSq;
            t = Math.Max(0, Math.Min(1, t));
            dx = x - (ax + dx * t);
            dz = z - (az + dz * t);
            return dx * dx + dz * dz;
        }

        // The ground profile must be both gentle and close to the drawn course.
        internal static bool GradeFits(float step, float previousGround, float ground, float courseY)
            => step > 0 && Math.Abs(ground - previousGround) <= MaxGrade * step
                && Math.Abs(ground - courseY) <= 0.45f;
    }
}
