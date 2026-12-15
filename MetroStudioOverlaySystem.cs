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
    /// Footprint size is a placeholder until the vanilla station
    /// prefab is identified and measured; only the outline is drawn,
    /// no entities exist yet.
    /// </summary>
    public sealed partial class MetroStudioOverlaySystem : GameSystemBase
    {
        // Placeholder vanilla-platform footprint, metres (length x width).
        internal const float PlatformLength = 120f;
        internal const float PlatformWidth = 24f;

        private static readonly Color Underground = new Color(0.35f, 0.65f, 1f, 0.95f);
        private static readonly Color Surface = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color GhostOk = new Color(0.4f, 1f, 0.5f, 0.9f);
        private static readonly Color GhostFull = new Color(1f, 0.35f, 0.3f, 0.9f);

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
                    DrawFootprint(buffer, w,
                        new float3((float)p.X, (float)p.GroundY + 0.5f, (float)p.Z),
                        (float)p.AngleDeg,
                        p.Surface ? Surface : Underground,
                        dashed: !p.Surface);
                }

                if (BuilderState.Phase == MetroStudioUISystem.PhasePlatform
                    && BuilderState.CursorValid)
                {
                    bool canAdd = BuilderState.Plan.CanAdd(BuilderState.SurfaceMode);
                    DrawFootprint(buffer, w,
                        new float3(BuilderState.CursorX, BuilderState.CursorY + 0.5f, BuilderState.CursorZ),
                        (float)BuilderState.AngleDeg,
                        canAdd ? GhostOk : GhostFull,
                        dashed: false);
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
            float3 centre, float angleDeg, Color color, bool dashed)
        {
            float rad = math.radians(angleDeg);
            // Heading 0 = +X (east); length runs along the heading.
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            float hl = PlatformLength * 0.5f;
            float hw = PlatformWidth * 0.5f;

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
