using System;

namespace MetroStudio.Core
{
    internal static class PedestrianBayPlan
    {
        internal const float SideWidth = 1.8f;
        internal const float EndWidth = 1.5f;
        internal const float RimGap = 0.12f;

        internal readonly struct Rect
        {
            public readonly float MinX, MinZ, MaxX, MaxZ;

            public Rect(float minX, float minZ, float maxX, float maxZ)
            {
                MinX = minX;
                MinZ = minZ;
                MaxX = maxX;
                MaxZ = maxZ;
            }
        }

        internal static Rect[] Strips(Rect cut)
        {
            float x0 = cut.MinX - RimGap, x1 = cut.MaxX + RimGap;
            float z0 = cut.MinZ - RimGap, z1 = cut.MaxZ + RimGap;
            float l = x0 - EndWidth, r = x1 + EndWidth;
            float b = z0 - SideWidth, t = z1 + SideWidth;
            return new[]
            {
                new Rect(l,b,r,z0),
                new Rect(l,z1,r,t),
                new Rect(l,z0,x0,z1),
                new Rect(x1,z0,r,z1)
            };
        }
    }
}
