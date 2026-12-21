using System;
using Game.Prefabs;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class StationClonePrefabSystem
    {
        private const string TypeOneName = "MetroExitType1_4m";
        private const float TypeOneEmissionScale = 0.10f;

        internal ObjectSubAreaInfo TypeOneExitClip { get; private set; }
        internal ExitVisualLayout TypeOneLayout { get; private set; }

        private static bool TryMeasureLayout(BuildingPrefab donor, out ExitVisualLayout layout)
        {
            layout = default;
            return TryMeasureBounds(donor, out var min, out var max)
                && ExitVisualLayout.TryCreate(min, max, out layout);
        }

        private static bool TryMeasureBounds(BuildingPrefab donor, out float3 min, out float3 max)
        {
            min = new float3(float.PositiveInfinity);
            max = new float3(float.NegativeInfinity);
            if (donor.m_Meshes == null) return false;
            foreach (var slot in donor.m_Meshes)
            {
                if (slot == null || slot.m_IsPlaceholder || slot.m_RequireState != default
                    || !(slot.m_Mesh is RenderPrefab render)) continue;
                var bounds = render.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    var c = new float3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                    var p = slot.m_Position + math.rotate(slot.m_Rotation, c);
                    min = math.min(min, p);
                    max = math.max(max, p);
                }
            }
            return math.all(math.isfinite(min)) && math.all(math.isfinite(max));
        }

        private void SetTypeOneLayout(BuildingPrefab donor, ExitVisualLayout layout)
        {
            TypeOneLayout = layout;
            TypeOneExitClip = FindTypeOneClip(donor);
            if (TypeOneExitClip != null)
                for (int i = 0; i < TypeOneExitClip.m_NodePositions.Length; ++i)
                    TypeOneExitClip.m_NodePositions[i] = layout.TransformPoint(TypeOneExitClip.m_NodePositions[i]);
            Mod.log.Info($"[exit visual] aligned width={layout.Width:F2} length={layout.Length:F2} centre={layout.Centre}");
        }

        // Only change an unregistered clone. A reload reuses the same prefab ID;
        // never rewrite live entities or the imported asset's mesh descriptors.
        private void ApplyTypeOneVisual(BuildingPrefab exit, bool align)
        {
            try
            {
                var donor = FindSource(TypeOneName);
                ExitVisualLayout layout = default;
                if (align && donor != null && !TryMeasureLayout(donor, out layout))
                {
                    Mod.log.Warn("[exit visual] unsupported Type1 bounds; using the vanilla footprint");
                    return;
                }
                if (donor != null && TryCopyVisual(exit, donor, layout))
                {
                    Mod.log.Info($"[exit visual] Type1 {TypeOneName} meshes={exit.m_Meshes.Length}");
                    if (align) SetTypeOneLayout(donor, layout);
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

        private static string DimmedExitRenderName(int slot)
            => "MetroStudio Type1 Dimmed Render " + slot;

        private RenderPrefabBase DimTypeOneRender(RenderPrefabBase original, int slot)
        {
            if (!(original is RenderPrefab render) || !render.hasGeometryAsset
                || !render.TryGet<EmissiveProperties>(out var source) || !source.hasAnyLights)
                return original;

            var name = DimmedExitRenderName(slot);
            if (_prefabs.TryGetPrefab(new PrefabID(nameof(RenderPrefab), name), out var existing)
                && existing is RenderPrefab saved)
                return saved;

            RenderPrefab dim = null;
            try
            {
                dim = (RenderPrefab)render.Clone(name);
                // Keep the donor's geometry, material and texture assets; only
                // the emission mapping on this unique mesh prefab changes.
                if (!dim.hasGeometryAsset || dim.materialCount != render.materialCount
                    || !dim.TryGet<EmissiveProperties>(out var copy))
                    throw new InvalidOperationException("render clone lost its asset references");
                if (source.m_SingleLights != null)
                {
                    if (copy.m_SingleLights == null || copy.m_SingleLights.Count != source.m_SingleLights.Count)
                        throw new InvalidOperationException("single-light mapping was not cloned");
                    for (int i = 0; i < copy.m_SingleLights.Count; ++i)
                        if (ReferenceEquals(copy.m_SingleLights[i], source.m_SingleLights[i]))
                            throw new InvalidOperationException("single-light mapping is shared");
                }
                if (source.m_MultiLights != null)
                {
                    if (copy.m_MultiLights == null || copy.m_MultiLights.Count != source.m_MultiLights.Count)
                        throw new InvalidOperationException("multi-light mapping was not cloned");
                    for (int i = 0; i < copy.m_MultiLights.Count; ++i)
                        if (ReferenceEquals(copy.m_MultiLights[i], source.m_MultiLights[i]))
                            throw new InvalidOperationException("multi-light mapping is shared");
                }
                if (copy.m_SingleLights != null)
                    foreach (var light in copy.m_SingleLights) light.intensity *= TypeOneEmissionScale;
                if (copy.m_MultiLights != null)
                    foreach (var light in copy.m_MultiLights) light.intensity *= TypeOneEmissionScale;
                if (!_prefabs.AddPrefab(dim))
                    throw new InvalidOperationException("render clone registration refused");
                float Peak(EmissiveProperties p)
                {
                    float peak = 0f;
                    if (p.m_SingleLights != null)
                        foreach (var light in p.m_SingleLights) peak = Math.Max(peak, light.intensity);
                    if (p.m_MultiLights != null)
                        foreach (var light in p.m_MultiLights) peak = Math.Max(peak, light.intensity);
                    return peak;
                }
                Mod.log.Info($"[exit visual] emission scale={TypeOneEmissionScale:F2} slot={slot} "
                    + $"mesh='{dim.name}' peak={Peak(source):F3}->{Peak(copy):F3}");
                return dim;
            }
            catch (Exception ex)
            {
                if (dim != null) UnityEngine.Object.Destroy(dim);
                Mod.log.Warn($"[exit visual] unmodified emission slot={slot}: {ex.Message}");
                return original;
            }
        }

        private bool TryCopyVisual(BuildingPrefab exit, BuildingPrefab donor, ExitVisualLayout layout, bool dim = true)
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
                    m_Position = layout.Active ? layout.TransformPoint(src.m_Position) : src.m_Position,
                    m_Rotation = layout.Active ? math.mul(layout.Rotation, src.m_Rotation) : src.m_Rotation,
                    m_RequireState = src.m_RequireState,
                    m_IsPlaceholder = src.m_IsPlaceholder
                };
            }
            if (!visible) return false;
            if (layout.Active && dim)
                for (int i = 0; i < copy.Length; ++i)
                    copy[i].m_Mesh = DimTypeOneRender(copy[i].m_Mesh, i);
            exit.m_Meshes = copy;
            return true;
        }
    }
}
