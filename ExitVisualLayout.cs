using Unity.Mathematics;

namespace MetroStudio
{
    // Keep the saved entity and its native pedestrian anchor unchanged.
    // Register a separately named prefab for the rotated visual so old
    // exits never move away from their already-built terrain clips.
    internal readonly struct ExitVisualLayout
    {
        private const float NativeMouthX = 1.8f;
        public readonly quaternion Rotation;
        public readonly float3 Offset;
        public readonly float3 Centre;
        public readonly float Length;
        public readonly float Width;
        public bool Active => Length > 0f;

        private ExitVisualLayout(quaternion rotation, float3 offset, float length, float width)
        {
            Rotation = rotation;
            Offset = offset;
            Length = length;
            Width = width;
            Centre = new float3(NativeMouthX - length * 0.5f, 0f, 0f);
        }

        public float3 TransformPoint(float3 point) => math.rotate(Rotation, point) + Offset;

        public static bool TryCreate(float3 min, float3 max, out ExitVisualLayout layout)
        {
            layout = default;
            if (!math.all(math.isfinite(min)) || !math.all(math.isfinite(max))) return false;
            var size = max - min;
            if (size.x < 1.85f || size.x > 2.15f || size.z < 8.4f || size.z > 9.0f)
                return false;

            // The supported Type1 asset has an asymmetric pivot. The
            // entrance lip is the short end (1.1 m from the pivot),
            // the back is 7.6 m away. Accept both importer z conventions.
            bool mouthAtMinZ = math.abs(min.z) < math.abs(max.z);
            float mouthZ = mouthAtMinZ ? min.z : max.z;
            float backZ = mouthAtMinZ ? max.z : min.z;
            if (math.abs(mouthZ) > 1.5f || math.abs(mouthZ) < 0.7f
                || math.abs(backZ) < 7f || mouthZ * backZ >= 0f) return false;
            layout = FromZEnd(min, max, mouthAtMinZ);
            return true;
        }

        // The Type2 Rev D asset's street lip is 4.455 m from its authored
        // origin; its far end is 4.085 m away. Use that asymmetric pivot to
        // recognize either FBX Z convention. The clip is not an entrance marker.
        internal static bool TryCreateTypeTwo(float3 min, float3 max, out ExitVisualLayout layout)
        {
            layout = default;
            if (!math.all(math.isfinite(min)) || !math.all(math.isfinite(max))) return false;
            var size = max - min;
            if (size.x < 2.85f || size.x > 3.15f || min.z >= 0f || max.z <= 0f) return false;
            bool mouthAtMinZ = -min.z > max.z;
            float mouth = mouthAtMinZ ? -min.z : max.z;
            float rear = mouthAtMinZ ? max.z : -min.z;
            if (math.abs(mouth - 4.455f) > 0.15f || math.abs(rear - 4.085f) > 0.15f)
                return false;
            layout = FromZEnd(min, max, mouthAtMinZ);
            return true;
        }

        private static ExitVisualLayout FromZEnd(float3 min, float3 max, bool mouthAtMinZ)
        {
            float mouthZ = mouthAtMinZ ? min.z : max.z;
            var size = max - min;
            var rotation = quaternion.RotateY(math.radians(mouthAtMinZ ? -90f : 90f));
            var authoredMouth = new float3((min.x + max.x) * 0.5f, 0f, mouthZ);
            var offset = new float3(NativeMouthX, 0f, 0f) - math.rotate(rotation, authoredMouth);
            return new ExitVisualLayout(rotation, offset, size.z, size.x);
        }
    }
}
