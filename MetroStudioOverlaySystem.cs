using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Prefabs;
using Game.Rendering;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// Draws phase-1 platform footprints: placed platforms as rotated
    /// rectangles projected on the surface (dashed blue underground,
    /// solid white surface), plus the cursor ghost for the next one
    /// (green when it can be placed, red when the limit is reached).
    ///
    /// Footprint sizes come from the first prefab survey
    /// (2026-12-15): underground SubwayStation03 measures
    /// 151.6 x 31.6 m and surface SubwayStation02 measures
    /// 167.6 x 47.6 m (geometry x/z).  Only outlines are drawn;
    /// no station entities exist yet.
    /// </summary>
    public sealed partial class MetroStudioOverlaySystem : GameSystemBase
    {
        // Vanilla station footprints, metres (length x width).
        internal const float UndergroundPlatformLength = 151.6f;
        internal const float UndergroundPlatformWidth = 31.6f;
        internal const float SurfacePlatformLength = 167.6f;
        internal const float SurfacePlatformWidth = 47.6f;

        private static readonly Color Underground = new Color(0.35f, 0.65f, 1f, 0.95f);
        private static readonly Color Surface = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color GhostOk = new Color(0.4f, 1f, 0.5f, 0.9f);
        private static readonly Color GhostFull = new Color(1f, 0.35f, 0.3f, 0.9f);
        // Sky-blue cuboid at the platform's real depth, so stacked
        // levels read as separate boxes underground instead of
        // overlapping outlines on the surface.
        private static readonly Color Cuboid = new Color(0.45f, 0.85f, 1f, 0.95f);
        private static readonly Color CuboidGhost = new Color(0.45f, 0.85f, 1f, 0.55f);
        private static readonly Color DropLine = new Color(0.45f, 0.85f, 1f, 0.35f);
        internal const float PlatformHeight = 8f;

        private OverlayRenderSystem _overlay;
        private int _errorCount;

        // Filled-cuboid rendering: the overlay buffer only draws
        // lines/circles, so sky-blue solid boxes are our own mesh
        // drawn with the game's overlay material (same approach as
        // Parking Lot Tool / Placemaker filled previews).
        private Material _fillTemplate;
        private int _fillTemplateAttempts;
        private bool _fillReported;
        private readonly FillLayer _placedFill = new FillLayer();
        private readonly FillLayer _ghostFill = new FillLayer();

        private sealed class FillLayer
        {
            public Mesh Mesh;
            public Material Material;
            public ComputeBuffer Data;
            public ComputeBuffer Args;
            public readonly uint[] ArgValues = new uint[5];
            public Color Color;
            public Bounds Bounds;
        }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (!BuilderState.PanelOpen) return;
            try
            {
                var buffer = _overlay.GetBuffer(out JobHandle deps);
                deps.Complete();
                float w = LineWidth();

                foreach (var p in BuilderState.Plan.Platforms)
                {
                    // Ground projection stays for every platform.
                    DrawFootprint(buffer, w,
                        new float3((float)p.X, (float)p.GroundY + 0.5f, (float)p.Z),
                        (float)p.AngleDeg,
                        p.Surface ? Surface : Underground,
                        dashed: !p.Surface,
                        length: p.Surface
                            ? SurfacePlatformLength
                            : UndergroundPlatformLength,
                        width: p.Surface
                            ? SurfacePlatformWidth
                            : UndergroundPlatformWidth);
                    if (!p.Surface)
                        DrawCuboid(buffer, w,
                            new float3((float)p.X, (float)p.GroundY, (float)p.Z),
                            (float)p.AngleDeg, (float)p.Depth, Cuboid);
                }

                if (BuilderState.Phase == MetroStudioUISystem.PhasePlatform
                    && BuilderState.CursorValid)
                {
                    bool canAdd = BuilderState.Plan.CanAdd(BuilderState.SurfaceMode);
                    DrawFootprint(buffer, w,
                        new float3(BuilderState.CursorX, BuilderState.CursorY + 0.5f, BuilderState.CursorZ),
                        (float)BuilderState.AngleDeg,
                        canAdd ? GhostOk : GhostFull,
                        dashed: false,
                        length: BuilderState.SurfaceMode
                            ? SurfacePlatformLength
                            : UndergroundPlatformLength,
                        width: BuilderState.SurfaceMode
                            ? SurfacePlatformWidth
                            : UndergroundPlatformWidth);
                    if (!BuilderState.SurfaceMode)
                        DrawCuboid(buffer, w,
                            new float3(BuilderState.CursorX, BuilderState.CursorY, BuilderState.CursorZ),
                            (float)BuilderState.AngleDeg,
                            (float)BuilderState.Plan.NextUndergroundDepth,
                            canAdd ? CuboidGhost : GhostFull);
                }
                DrawFilledCuboids();
            }
            catch (Exception e)
            {
                if (_errorCount++ < 10)
                    Mod.log.Error(e, "Metro Studio: overlay failed");
            }
        }

        private static void DrawFootprint(
            OverlayRenderSystem.Buffer buffer, float w,
            float3 centre, float angleDeg, Color color, bool dashed,
            float length, float width)
        {
            float rad = math.radians(angleDeg);
            // Heading 0 = +X (east); length runs along the heading.
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            float hl = length * 0.5f;
            float hw = width * 0.5f;

            float3 c0 = centre + along * hl + across * hw;
            float3 c1 = centre + along * hl - across * hw;
            float3 c2 = centre - along * hl - across * hw;
            float3 c3 = centre - along * hl + across * hw;

            DrawEdge(buffer, w, color, dashed, c0, c1);
            DrawEdge(buffer, w, color, dashed, c1, c2);
            DrawEdge(buffer, w, color, dashed, c2, c3);
            DrawEdge(buffer, w, color, dashed, c3, c0);
            // Centre tick along the heading so rotation reads at a glance.
            DrawEdge(buffer, w, color, dashed,
                centre - along * (hl * 0.25f), centre + along * (hl * 0.25f));
            buffer.DrawCircle(color, centre, w * 3f);
        }

        /// <summary>
        /// Cuboid edges (platform footprint x PlatformHeight) whose
        /// top sits at groundY + depth, with faint drop lines from
        /// its top corners to the ground projection. The faces are
        /// filled separately by DrawFilledCuboids; these edges keep
        /// the box readable against the terrain cutaway.
        /// </summary>
        private static void DrawCuboid(
            OverlayRenderSystem.Buffer buffer, float w,
            float3 groundCentre, float angleDeg, float depth, Color color)
        {
            float rad = math.radians(angleDeg);
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            float hl = UndergroundPlatformLength * 0.5f;
            float hw = UndergroundPlatformWidth * 0.5f;
            var top = new float3(groundCentre.x, groundCentre.y + depth, groundCentre.z);
            var bottom = top - new float3(0f, PlatformHeight, 0f);

            float3[] t = Corners(top, along, across, hl, hw);
            float3[] b = Corners(bottom, along, across, hl, hw);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                buffer.DrawLine(color, new Line3.Segment(t[i], t[j]), w);
                buffer.DrawLine(color, new Line3.Segment(b[i], b[j]), w);
                buffer.DrawLine(color, new Line3.Segment(t[i], b[i]), w);
                // Drop line to the surface projection corner.
                var proj = new float3(t[i].x, groundCentre.y + 0.5f, t[i].z);
                buffer.DrawDashedLine(DropLine, new Line3.Segment(proj, t[i]), w * 0.7f, w * 4f, w * 3f);
            }
            // Heading tick on the top face.
            buffer.DrawLine(color, new Line3.Segment(
                top - along * (hl * 0.25f), top + along * (hl * 0.25f)), w);
        }

        private static float3[] Corners(
            float3 centre, float3 along, float3 across, float hl, float hw)
            => new[]
            {
                centre + along * hl + across * hw,
                centre + along * hl - across * hw,
                centre - along * hl - across * hw,
                centre - along * hl + across * hw,
            };

        private static void DrawEdge(
            OverlayRenderSystem.Buffer buffer, float w,
            Color color, bool dashed, float3 a, float3 b)
        {
            var segment = new Line3.Segment(a, b);
            if (dashed) buffer.DrawDashedLine(color, segment, w, w * 4f, w * 3f);
            else buffer.DrawLine(color, segment, w);
        }


        private void DrawFilledCuboids()
        {
            var placed = new List<(float3 centre, float angle, float depth)>();
            foreach (var p in BuilderState.Plan.Platforms)
                if (!p.Surface)
                    placed.Add((new float3((float)p.X, (float)p.GroundY, (float)p.Z),
                        (float)p.AngleDeg, (float)p.Depth));
            DrawFillLayer(_placedFill, placed,
                new Color(0.45f, 0.85f, 1f, 0.45f));

            var ghost = new List<(float3 centre, float angle, float depth)>();
            Color ghostColor = new Color(0.45f, 0.85f, 1f, 0.30f);
            if (BuilderState.Phase == MetroStudioUISystem.PhasePlatform
                && BuilderState.CursorValid && !BuilderState.SurfaceMode)
            {
                ghost.Add((new float3(BuilderState.CursorX, BuilderState.CursorY, BuilderState.CursorZ),
                    (float)BuilderState.AngleDeg,
                    (float)BuilderState.Plan.NextUndergroundDepth));
                if (!BuilderState.Plan.CanAdd(false))
                    ghostColor = new Color(1f, 0.35f, 0.3f, 0.35f);
            }
            DrawFillLayer(_ghostFill, ghost, ghostColor);
        }

        private bool EnsureFillTemplate()
        {
            if (_fillTemplate != null) return true;
            if (_fillTemplateAttempts > 30) return false;
            _fillTemplateAttempts++;
            try
            {
                var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
                var query = GetEntityQuery(
                    Unity.Entities.ComponentType.ReadOnly<OverlayConfigurationData>());
                if (query.IsEmptyIgnoreFilter) return false;
                var config = prefabs.GetSingletonPrefab<OverlayConfigurationPrefab>(query);
                if (config == null || config.m_SolidObjectMaterial == null) return false;
                _fillTemplate = config.m_SolidObjectMaterial;
                return true;
            }
            catch (Exception e)
            {
                if (!_fillReported)
                {
                    _fillReported = true;
                    Mod.log.Warn("Metro Studio: overlay fill material unavailable (" + e.Message + ")");
                }
                _fillTemplateAttempts = 999;
                return false;
            }
        }

        private void DrawFillLayer(
            FillLayer layer,
            List<(float3 centre, float angle, float depth)> boxes,
            Color color)
        {
            if (boxes.Count == 0 || !EnsureFillTemplate()) return;

            var verts = new List<Vector3>();
            var tris = new List<int>();
            float3 min = new float3(float.MaxValue);
            float3 max = new float3(float.MinValue);
            foreach (var (centre, angle, depth) in boxes)
                AddBox(verts, tris, ref min, ref max, centre, angle, depth);
            if (verts.Count == 0) return;

            layer.Mesh ??= new Mesh { hideFlags = HideFlags.HideAndDontSave };
            layer.Mesh.Clear();
            layer.Mesh.SetVertices(verts);
            layer.Mesh.SetTriangles(tris, 0);
            layer.Mesh.RecalculateBounds();
            layer.Bounds = new Bounds(
                (min + max) * 0.5f,
                math.max(max - min, new float3(1f)) + 8f);

            layer.Material ??= new Material(_fillTemplate)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "Metro Studio cuboid fill",
            };
            if (layer.Data == null || !layer.Color.Equals(color))
            {
                layer.Color = color;
                var data = new OverlayRenderSystem.CustomMeshdData
                {
                    m_Matrix = Matrix4x4.identity,
                    m_InverseMatrix = Matrix4x4.identity,
                    m_FillColor = color.linear,
                    m_Size = new float2(1f, 1f),
                    m_CustomMeshType = (int)OverlayRenderSystem.CustomMeshType.Plane,
                };
                layer.Data ??= new ComputeBuffer(1,
                    System.Runtime.InteropServices.Marshal.SizeOf(
                        typeof(OverlayRenderSystem.CustomMeshdData)));
                layer.Data.SetData(new[] { data });
                layer.Material.SetBuffer(
                    Shader.PropertyToID("colossal_OverlayCustomMeshBuffer"), layer.Data);
                layer.Material.SetFloat("_TransparentSortPriority", -90f);
            }

            bool fresh = layer.Args == null;
            layer.Args ??= new ComputeBuffer(1, 5 * sizeof(uint),
                ComputeBufferType.IndirectArguments);
            uint index = layer.Mesh.GetIndexCount(0);
            uint start = layer.Mesh.GetIndexStart(0);
            uint baseVertex = layer.Mesh.GetBaseVertex(0);
            if (fresh || layer.ArgValues[0] != index
                || layer.ArgValues[2] != start || layer.ArgValues[3] != baseVertex)
            {
                layer.ArgValues[0] = index;
                layer.ArgValues[1] = 1;
                layer.ArgValues[2] = start;
                layer.ArgValues[3] = baseVertex;
                layer.ArgValues[4] = 0;
                layer.Args.SetData(layer.ArgValues);
            }
            Graphics.DrawMeshInstancedIndirect(layer.Mesh, 0, layer.Material,
                layer.Bounds, layer.Args, 0, null,
                UnityEngine.Rendering.ShadowCastingMode.Off, false, 0, null);
        }

        /// <summary>One filled cuboid: 6 faces, both windings so the
        /// overlay material's culling cannot hide a face.</summary>
        private static void AddBox(
            List<Vector3> verts, List<int> tris,
            ref float3 min, ref float3 max,
            float3 groundCentre, float angleDeg, float depth)
        {
            float rad = math.radians(angleDeg);
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            float hl = UndergroundPlatformLength * 0.5f;
            float hw = UndergroundPlatformWidth * 0.5f;
            var top = new float3(groundCentre.x, groundCentre.y + depth, groundCentre.z);
            var bottom = top - new float3(0f, PlatformHeight, 0f);
            float3[] t = Corners(top, along, across, hl, hw);
            float3[] b = Corners(bottom, along, across, hl, hw);
            // Faces: top, bottom, then four sides.
            AddFace(verts, tris, ref min, ref max, t[0], t[1], t[2], t[3]);
            AddFace(verts, tris, ref min, ref max, b[0], b[1], b[2], b[3]);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                AddFace(verts, tris, ref min, ref max, t[i], t[j], b[j], b[i]);
            }
        }

        private static void AddFace(
            List<Vector3> verts, List<int> tris,
            ref float3 min, ref float3 max,
            float3 a, float3 b, float3 c, float3 d)
        {
            int i = verts.Count;
            foreach (var v in new[] { a, b, c, d })
            {
                verts.Add(new Vector3(v.x, v.y, v.z));
                min = math.min(min, v);
                max = math.max(max, v);
            }
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
            tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }

        [Preserve]
        protected override void OnDestroy()
        {
            foreach (var layer in new[] { _placedFill, _ghostFill })
            {
                layer.Data?.Release();
                layer.Args?.Release();
                if (layer.Mesh != null) UnityEngine.Object.Destroy(layer.Mesh);
                if (layer.Material != null) UnityEngine.Object.Destroy(layer.Material);
            }
            base.OnDestroy();
        }

        private static float LineWidth()
        {
            var cam = Camera.main;
            if (cam == null) return 1f;
            float h = cam.transform.position.y;
            return math.clamp(math.max(10f, h) * 0.0022f, 0.25f, 6f);
        }
    }
}
