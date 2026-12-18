using Unity.Mathematics;

namespace MetroStudio
{
    internal static class ExitClipFootprint
    {
        internal static bool TryCopy(float3[] input, out float3[] output)
        {
            output = null;
            if (input == null || input.Length < 3 || input.Length > 9) return false;
            int n = input.Length;
            if (math.lengthsq(input[0] - input[n - 1]) < 0.000001f) n--;
            if (n < 3 || n > 8) return false;
            var copy = new float3[n];
            float lowZ = float.MaxValue, highZ = float.MinValue;
            for (int i = 0; i < n; ++i)
            {
                var p = input[i];
                // Donor-specific limits: inside the 2 m model and near ground.
                if (!math.all(math.isfinite(p)) || math.abs(p.x) > 1.005f
                    || math.abs(p.z) > 7.605f || math.abs(p.y) > 0.5f) return false;
                lowZ = System.Math.Min(lowZ, p.z);
                highZ = System.Math.Max(highZ, p.z);
                copy[i] = new float3(p.x, 0f, p.z);
            }
            if (highZ - lowZ > 8.71f) return false;
            float direction = 0f;
            for (int i = 0; i < n; ++i)
            {
                var a = copy[i];
                var edge = copy[(i + 1) % n] - a;
                if (edge.x * edge.x + edge.z * edge.z < 0.0001f) return false;
                for (int j = 0; j < n; ++j)
                {
                    if (j == i || j == (i + 1) % n) continue;
                    var p = copy[j] - a;
                    float side = edge.x * p.z - edge.z * p.x;
                    if (math.abs(side) < 0.0001f) return false;
                    if (direction == 0f) direction = side;
                    else if ((side > 0f) != (direction > 0f)) return false;
                }
            }
            output = copy;
            return true;
        }
    }
}
