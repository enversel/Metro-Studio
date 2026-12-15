using System;
using Colossal.Mathematics;
using Game;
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
        /// Wireframe cuboid (platform footprint x PlatformHeight)
        /// whose top sits at groundY + depth, with faint drop lines
        /// from its top corners to the ground projection. The
        /// overlay buffer has no filled-box primitive (lines,
        /// circles, curves, custom meshes only), so the box is its
        /// 12 edges; in underground view that reads as a solid
        /// level marker against the terrain cutaway.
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

        private static float LineWidth()
        {
            var cam = Camera.main;
            if (cam == null) return 1f;
            float h = cam.transform.position.y;
            return math.clamp(math.max(10f, h) * 0.0022f, 0.25f, 6f);
        }
    }
}
