using System;
using Game.Prefabs;

namespace MetroStudio
{
    public sealed partial class StationClonePrefabSystem
    {
        private const string TypeOneName = "MetroExitType1_4m";

        internal ObjectSubAreaInfo TypeOneExitClip { get; private set; }

        // Only change an unregistered clone. A reload reuses the same prefab ID;
        // never rewrite live entities or the imported asset's mesh descriptors.
        private void ApplyTypeOneVisual(BuildingPrefab exit)
        {
            try
            {
                var donor = FindSource(TypeOneName);
                if (donor != null && TryCopyVisual(exit, donor))
                {
                    Mod.log.Info($"[exit visual] Type1 {TypeOneName} meshes={exit.m_Meshes.Length}");
                    TypeOneExitClip = FindTypeOneClip(donor);
                    return;
                }
                Mod.log.Info($"[exit visual] vanilla fallback: {TypeOneName} "
                    + (donor == null ? "not loaded" : "incompatible mesh slots"));
            }
            catch (Exception ex)
            {
                Mod.log.Warn($"[exit visual] vanilla fallback: {ex.Message}");
            }
        }

        private static ObjectSubAreaInfo FindTypeOneClip(BuildingPrefab donor)
        {
            if (donor.TryGet<ObjectSubAreas>(out var areas) && areas.m_SubAreas != null)
            {
                ObjectSubAreaInfo clip = null;
                foreach (var area in areas.m_SubAreas)
                {
                    if (area?.m_AreaPrefab == null || !area.m_AreaPrefab.TryGet<ClipArea>(out _)) continue;
                    if (clip != null || !ExitClipFootprint.TryCopy(area.m_NodePositions, out var vertices))
                    {
                        Mod.log.Warn("[exit clip] skipped: expected one small stair-mouth Clip Surface");
                        return null;
                    }
                    clip = new ObjectSubAreaInfo { m_AreaPrefab = area.m_AreaPrefab, m_NodePositions = vertices };
                }
                if (clip != null)
                {
                    Mod.log.Info($"[exit clip] donor ready vertices={clip.m_NodePositions.Length}");
                    return clip;
                }
            }
            Mod.log.Info("[exit clip] no authored stair-mouth Clip Surface; visuals only");
            return null;
        }

        private static bool TryCopyVisual(BuildingPrefab exit, BuildingPrefab donor)
        {
            var meshes = donor.m_Meshes;
            if (meshes == null || meshes.Length == 0) return false;

            // The retained ramp and access objects can reference a parent mesh.
            // Never leave a dangling index if a donor has fewer mesh slots.
            if (exit.TryGet<ObjectSubObjects>(out var children) && children.m_SubObjects != null)
                foreach (var child in children.m_SubObjects)
                    if (child.m_ParentMesh >= meshes.Length) return false;
            if (exit.TryGet<ObjectSubNets>(out var paths) && paths.m_SubNets != null)
                foreach (var path in paths.m_SubNets)
                    if (path.m_ParentMesh.x >= meshes.Length || path.m_ParentMesh.y >= meshes.Length)
                        return false;

            bool visible = false;
            var copy = new ObjectMeshInfo[meshes.Length];
            for (int i = 0; i < meshes.Length; ++i)
            {
                var src = meshes[i];
                if (src == null || src.m_Mesh == null) return false;
                if (!src.m_IsPlaceholder && src.m_RequireState == default) visible = true;
                // Reference the imported render prefab including materials and LODs.
                copy[i] = new ObjectMeshInfo
                {
                    m_Mesh = src.m_Mesh,
                    m_Position = src.m_Position,
                    m_Rotation = src.m_Rotation,
                    m_RequireState = src.m_RequireState,
                    m_IsPlaceholder = src.m_IsPlaceholder
                };
            }
            if (!visible) return false;
            exit.m_Meshes = copy;
            return true;
        }
    }
}
