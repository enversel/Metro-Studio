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
    /// Footprint sizes from the prefab survey (2026-12-15,
    /// re-read): the underground station SubwayStation01 carries
    /// a 200 m double track at y=-20 (footprint 200 x 24 m with
    /// platform margins); surface SubwayStation02 measures
    /// 167.6 x 47.6 m. Only outlines are drawn in phase 1.
    /// </summary>
    public sealed partial class MetroStudioOverlaySystem : GameSystemBase
    {
        // Vanilla station footprints, metres (length x width).
        internal const float UndergroundPlatformLength = 200f;
        internal const float UndergroundPlatformWidth = 24f;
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
        // Temporary entrance (phase 2): warm yellow so exits read
        // apart from platforms; red ghost when placement is blocked.
        private static readonly Color ExitColor = new Color(1f, 0.8f, 0.25f, 0.95f);
        private static readonly Color ExitGhost = new Color(1f, 0.85f, 0.4f, 0.8f);
        private static readonly Color ConnectLine = new Color(1f, 0.8f, 0.25f, 0.55f);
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
                    bool canAdd = BuilderState.Plan.CanAdd(false);
                    DrawFootprint(buffer, w,
                        new float3(BuilderState.GhostX, BuilderState.GhostY + 0.5f, BuilderState.GhostZ),
                        (float)BuilderState.GhostAngleDeg,
                        canAdd ? GhostOk : GhostFull,
                        dashed: false,
                        length: UndergroundPlatformLength,
                        width: UndergroundPlatformWidth);
                    if (BuilderState.Plan.NextUndergroundDepth >= Core.PlatformPlan.MinDepth)
                        DrawCuboid(buffer, w,
                            new float3(BuilderState.GhostX, BuilderState.GhostY, BuilderState.GhostZ),
                            (float)BuilderState.GhostAngleDeg,
                            (float)BuilderState.Plan.NextUndergroundDepth,
                            canAdd ? CuboidGhost : GhostFull);
                }
                DrawExits(buffer, w);
                if (BuilderState.Phase >= MetroStudioUISystem.PhasePlan)
                {
                    DrawPlan(buffer, w);
                    DrawStreetCourses(buffer, w);
                }
                else if (BuilderState.Plan.TotalCount == 0)
                    DrawBuiltDiagnostics(buffer, w);
                DrawFilledCuboids();
            }
            catch (Exception e)
            {
                if (_errorCount++ < 10)
                    Mod.log.Error(e, "Metro Studio: overlay failed");
            }
        }


        /// <summary>
        /// Phase-2 exits: selected asset footprint when available, or the
        /// vanilla stair box outline with its number drawn as ground-plane
        /// digit strokes, a dashed preview line to the nearest
        /// platform, and the cursor ghost (red when the exit limit
        /// or the max-distance rule blocks placement).
        /// </summary>
        private void DrawExits(OverlayRenderSystem.Buffer buffer, float w)
        {
            var clones = World.GetExistingSystemManaged<StationClonePrefabSystem>();
            bool split = MetroStudioToolSystem.IsSplitB1PlatformPlan();
            foreach (var e in BuilderState.Exits.Exits)
            {
                var centre = new float3((float)e.X, (float)e.GroundY + 0.6f, (float)e.Z);
                DrawExitFootprint(buffer, w, centre, (float)e.AngleDeg, e.Number,
                    ExitColor, false, clones == null || ReleaseDiagnostics.VanillaB1 ? default
                        : clones.SelectedExitLayout(e.AssetKind, split && BuilderState.Exits.Count == 1));
                DrawExitMouth(buffer, w, centre, (float)e.AngleDeg, true);
                DrawConnection(buffer, w, centre, ExitColor);
            }

            if (BuilderState.Phase != MetroStudioUISystem.PhaseExit
                || !BuilderState.CursorValid) return;

            double distance = BuilderState.GhostExitDistance;
            bool canPlace = BuilderState.Exits.CanAdd(
                distance < 0 ? double.PositiveInfinity : distance);
            var ghostCentre = new float3(
                BuilderState.GhostX, BuilderState.GhostY + 0.6f, BuilderState.GhostZ);
            var color = canPlace ? ExitGhost : GhostFull;
            DrawExitFootprint(buffer, w, ghostCentre, (float)BuilderState.GhostAngleDeg,
                BuilderState.Exits.NextNumber, color, !canPlace,
                clones == null || ReleaseDiagnostics.VanillaB1 ? default
                    : clones.SelectedExitLayout(BuilderState.ExitAsset, split && BuilderState.Exits.Count == 0));
            DrawConnection(buffer, w, ghostCentre,
                canPlace ? ConnectLine : GhostFull);
            DrawExitMouth(buffer, w, ghostCentre, (float)BuilderState.GhostAngleDeg, canPlace);
        }

        private static void DrawExitFootprint(OverlayRenderSystem.Buffer buffer, float w,
            float3 origin, float angleDeg, int number, Color color, bool dashed, ExitVisualLayout layout)
        {
            var centre = layout.Active
                ? origin + math.rotate(quaternion.RotateY(math.radians(angleDeg)), layout.Centre)
                : origin;
            DrawFootprint(buffer, w, centre, angleDeg, color, dashed,
                layout.Active ? layout.Length : (float)Core.ExitRecord.Length,
                layout.Active ? layout.Width : (float)Core.ExitRecord.Width);
            DrawNumber(buffer, w, centre, angleDeg, number, color);
        }

        // Both current entrance prefabs retain SubwayStation01's authored ramp:
        // the ground endpoint is local (+1.8, 0, 0), not the end of the 16 m box.
        private static void DrawExitMouth(
            OverlayRenderSystem.Buffer buffer, float w, float3 centre, float angleDeg, bool canPlace)
        {
            float rad = math.radians(angleDeg);
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            var tip = centre + along * 1.8f + new float3(0f, 0.18f, 0f);
            var tail = tip + along * 3.3f;
            var head = tip + along * 1.25f;
            var color = canPlace ? new Color(1f, 1f, 0.92f, 1f) : GhostFull;
            float width = math.clamp(w * 1.15f, 0.22f, 0.65f);
            buffer.DrawLine(color, new Line3.Segment(tail, tip), width);
            buffer.DrawLine(color, new Line3.Segment(head + across * 0.85f, tip), width);
            buffer.DrawLine(color, new Line3.Segment(head - across * 0.85f, tip), width);
        }

        private void DrawStreetCourses(OverlayRenderSystem.Buffer buffer, float w)
        {
            if (ReleaseDiagnostics.VanillaB1 ||
                (BuilderState.Plan.TotalCount < 2 && BuilderState.Exits.Count < 2)) return;
            var tool = World.GetExistingSystemManaged<MetroStudioToolSystem>();
            if (tool == null) return;
            var lift = new float3(0, 0.8f, 0);
            foreach (var exit in BuilderState.Exits.Exits)
            {
                if (tool.TryGetStreetPreview(exit.Number, out var course))
                    buffer.DrawDashedLine(ExitColor, new Line3.Segment(course.Mouth + lift, course.Street + lift),
                        math.clamp(w, 0.15f, 0.45f), 0.45f, 0.25f);
                else
                {
                    float rad = math.radians((float)exit.AngleDeg);
                    var mouth = new float3((float)exit.X + 1.8f * math.cos(rad),
                        (float)exit.GroundY, (float)exit.Z - 1.8f * math.sin(rad));
                    DrawBrokenMarker(buffer, math.min(w, 0.25f), mouth + lift);
                }
            }
        }

        private static readonly Color ShaftColor = new Color(0.6f, 1f, 0.75f, 0.95f);
        private static readonly Color PlanLine = new Color(0.35f, 1f, 0.45f, 0.85f);
        private static readonly Color PlanBad = new Color(1f, 0.3f, 0.25f, 0.95f);

        /// <summary>
        /// Phase 3/4 plan + pedestrian diagnosis: transfer shaft
        /// (vertical line through all levels), platform-to-shaft
        /// corridors and exit-to-platform links in 3D, green when
        /// the planned walk graph connects, red with a cross marker
        /// at the midpoint when a link is broken.
        /// </summary>
        private static void DrawPlan(OverlayRenderSystem.Buffer buffer, float w)
        {
            var station = BuilderState.Station;
            var platforms = BuilderState.Plan.Platforms;
            var diag = Core.WalkDiagnostics.Compute(
                BuilderState.Plan, BuilderState.Exits, station);
            if (platforms.Count == 0) return;
            if (!ReleaseDiagnostics.VanillaB1 && BuilderState.Exits.Count > 0
                && (platforms.Count > 1 || BuilderState.Exits.Count > 1) && station.HasShaft
                && DrawSharedShaft(buffer, w, station, platforms))
                return;

            float topY = float.MinValue, bottomY = float.MaxValue;
            foreach (var p in platforms)
            {
                float y = (float)(p.GroundY + p.Depth);
                topY = math.max(topY, (float)p.GroundY + 2f);
                bottomY = math.min(bottomY, y - 4f);
            }

            if (station.HasShaft && BuilderState.Plan.UndergroundCount >= 2)
            {
                var shaftTop = new float3((float)station.Shaft.X, topY, (float)station.Shaft.Z);
                var shaftBottom = new float3((float)station.Shaft.X, bottomY, (float)station.Shaft.Z);
                buffer.DrawLine(ShaftColor, new Line3.Segment(shaftTop, shaftBottom), w * 1.6f);
                buffer.DrawCircle(ShaftColor,
                    new float3(shaftTop.x, topY - 2f, shaftTop.z), w * 5f);
                for (int i = 0; i < platforms.Count; i++)
                {
                    var p = platforms[i];
                    if (p.Surface) continue;
                    float y = (float)(p.GroundY + p.Depth) + 1f;
                    var link = diag.ShaftLink(i);
                    bool ok = link == null || link.Connected;
                    var a = new float3((float)p.X, y, (float)p.Z);
                    var b = new float3((float)station.Shaft.X, y, (float)station.Shaft.Z);
                    buffer.DrawLine(ok ? PlanLine : PlanBad,
                        new Line3.Segment(a, b), w * 1.2f);
                    if (!ok) DrawBrokenMarker(buffer, w, (a + b) * 0.5f);
                }
            }

            foreach (var e in BuilderState.Exits.Exits)
            {
                var link = diag.ExitLink(e.Number);
                bool ok = link != null && link.Connected;
                var color = ok ? PlanLine : PlanBad;
                var from = new float3((float)e.X, (float)e.GroundY - 6.3f, (float)e.Z);
                // Surface marker so the exit mouth reads from above.
                buffer.DrawLine(color, new Line3.Segment(
                    new float3(from.x, (float)e.GroundY + 2f, from.z), from), w);
                if (link == null || link.PlatformIndex < 0
                    || link.PlatformIndex >= platforms.Count)
                {
                    DrawBrokenMarker(buffer, w, from);
                    continue;
                }
                var p = platforms[link.PlatformIndex];
                var to = new float3((float)p.X,
                    (float)(p.GroundY + p.Depth) + 1f, (float)p.Z);
                buffer.DrawDashedLine(color,
                    new Line3.Segment(from, to), w * 1.2f, w * 4f, w * 3f);
                if (!ok) DrawBrokenMarker(buffer, w, (from + to) * 0.5f);
            }
        }

        // Schematic only: the build resolves authored access points and
        // picks a buried orientation against actual terrain before Apply.
        private static bool DrawSharedShaft(OverlayRenderSystem.Buffer buffer, float w,
            Core.StationPlan station, System.Collections.Generic.IReadOnlyList<Core.PlatformRecord> platforms)
        {
            var entries = new List<Core.WalkPoint>();
            var mouths = new List<float3>();
            var floors = new List<List<Core.WalkPoint>>();
            foreach (var p in platforms)
                floors.Add(new List<Core.WalkPoint>
                {
                    new Core.WalkPoint(p.Centre, p.GroundY + p.Depth + 1)
                });
            foreach (var e in BuilderState.Exits.Exits)
            {
                double angle = e.AngleDeg * System.Math.PI / 180.0;
                entries.Add(new Core.WalkPoint(e.Centre + new Core.Vec2(-9.2 * System.Math.Cos(angle),
                    9.2 * System.Math.Sin(angle)), e.GroundY - 6.3));
                mouths.Add(new float3((float)e.X, (float)e.GroundY + 1.5f, (float)e.Z));
            }
            var route = Core.ShaftWalkRoute.Create(entries, station.Shaft, new Core.Vec2(1, 0), floors);
            if (route == null) return false;
            float3 ToWorld(Core.WalkPoint p) => new float3((float)p.Xz.X, (float)p.Y, (float)p.Xz.Z);
            for (int i = 0; i < entries.Count; i++)
                buffer.DrawDashedLine(ExitColor, new Line3.Segment(mouths[i], ToWorld(entries[i])), w, w * 4f, w * 3f);
            foreach (var leg in route.Legs)
                buffer.DrawDashedLine(ShaftColor, new Line3.Segment(ToWorld(leg.A), ToWorld(leg.B)),
                    w * 1.2f, w * 4f, w * 3f);
            return true;
        }

        /// <summary>Red cross + ring marking a broken walk link.</summary>
        private static void DrawBrokenMarker(
            OverlayRenderSystem.Buffer buffer, float w, float3 centre)
        {
            float r = w * 6f;
            buffer.DrawCircle(PlanBad, centre, r);
            buffer.DrawLine(PlanBad, new Line3.Segment(
                centre + new float3(-r, 0f, -r),
                centre + new float3(r, 0f, r)), w * 1.4f);
            buffer.DrawLine(PlanBad, new Line3.Segment(
                centre + new float3(-r, 0f, r),
                centre + new float3(r, 0f, -r)), w * 1.4f);
        }

        /// <summary>
        /// Post-build diagnosis overlay (shown while no new plan is
        /// being placed): the built station's walk links from the
        /// live network check, green when reachable, red + cross
        /// when broken, plus exit/platform access markers.
        /// </summary>
        private static void DrawBuiltDiagnostics(
            OverlayRenderSystem.Buffer buffer, float w)
        {
            if (BuilderState.BuiltGroupId == 0) return;
            if (BuilderState.BuiltHasShaft)
            {
                var top = new float3(BuilderState.BuiltShaftX,
                    BuilderState.BuiltShaftTopY, BuilderState.BuiltShaftZ);
                var bottom = new float3(BuilderState.BuiltShaftX,
                    BuilderState.BuiltShaftBottomY, BuilderState.BuiltShaftZ);
                buffer.DrawLine(ShaftColor, new Line3.Segment(top, bottom), w * 1.6f);
            }
            foreach (var link in BuilderState.BuiltLinks)
            {
                var a = new float3(link.FromX, link.FromY, link.FromZ);
                var b = new float3(link.ToX, link.ToY, link.ToZ);
                var color = link.Connected ? PlanLine : PlanBad;
                buffer.DrawDashedLine(color, new Line3.Segment(a, b),
                    w * 1.2f, w * 4f, w * 3f);
                if (!link.Connected)
                    DrawBrokenMarker(buffer, w, (a + b) * 0.5f);
            }
            foreach (var e in BuilderState.BuiltExits)
            {
                var mouth = new float3(e.CentreX, e.CentreY + 2f, e.CentreZ);
                buffer.DrawCircle(ExitColor, mouth, w * 4f);
                DrawNumber(buffer, w, mouth, 0f, e.Number, ExitColor);
            }
            foreach (var p in BuilderState.BuiltPlatforms)
            {
                var centre = new float3(p.CentreX, p.CentreY + 1f, p.CentreZ);
                buffer.DrawCircle(Cuboid, centre, w * 4f);
                DrawNumber(buffer, w, centre, 0f, p.Number, Cuboid);
            }
        }

        private static void DrawConnection(
            OverlayRenderSystem.Buffer buffer, float w,
            float3 exitCentre, Color color)
        {
            double d = Core.ExitPlan.NearestPlatformDistance(
                exitCentre.x, exitCentre.z, BuilderState.Plan,
                UndergroundPlatformLength, UndergroundPlatformWidth,
                SurfacePlatformLength, SurfacePlatformWidth,
                out var nearest);
            if (nearest == null || double.IsInfinity(d)) return;
            var target = new float3((float)nearest.X,
                (float)nearest.GroundY + 0.6f, (float)nearest.Z);
            buffer.DrawDashedLine(color,
                new Line3.Segment(exitCentre, target), w * 0.8f, w * 4f, w * 3f);
        }

        // Seven-segment style digit strokes on the ground plane,
        // aligned with the exit heading. The overlay buffer has no
        // text primitive; this keeps exit numbers readable in world.
        private static readonly int[] DigitSegments =
        {
            0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F,
        };

        private static void DrawNumber(
            OverlayRenderSystem.Buffer buffer, float w,
            float3 centre, float angleDeg, int number, Color color)
        {
            string text = number.ToString();
            float rad = math.radians(angleDeg);
            var along = new float3(math.cos(rad), 0f, -math.sin(rad));
            var across = new float3(math.sin(rad), 0f, math.cos(rad));
            const float digitW = 2.2f, digitH = 3.6f, gap = 0.8f;
            float total = text.Length * digitW + (text.Length - 1) * gap;
            float start = -total * 0.5f;
            // Sit above the footprint so digits float over the box.
            var origin = centre + new float3(0f, 2.5f, 0f);
            for (int i = 0; i < text.Length; i++)
            {
                int digit = text[i] - '0';
                if (digit < 0 || digit > 9) continue;
                float x0 = start + i * (digitW + gap);
                int seg = DigitSegments[digit];
                // Segment endpoints in (along, across) digit space:
                // a top, b upper-right, c lower-right, d bottom,
                // e lower-left, f upper-left, g middle.
                float hw = digitW * 0.5f, hh = digitH * 0.5f;
                var pts = new[]
                {
                    new float2(-hw, hh), new float2(hw, hh),
                    new float2(hw, 0f), new float2(hw, -hh),
                    new float2(-hw, -hh), new float2(-hw, 0f),
                };
                var lines = new[]
                {
                    (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 0), (5, 2),
                };
                for (int k = 0; k < 7; k++)
                {
                    if ((seg & (1 << k)) == 0) continue;
                    var a = pts[lines[k].Item1];
                    var b = pts[lines[k].Item2];
                    float3 pa = origin + along * (x0 + hw + a.x) + across * a.y;
                    float3 pb = origin + along * (x0 + hw + b.x) + across * b.y;
                    buffer.DrawLine(color, new Line3.Segment(pa, pb), w * 1.4f);
                }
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
                && BuilderState.CursorValid)
            {
                ghost.Add((new float3(BuilderState.GhostX, BuilderState.GhostY, BuilderState.GhostZ),
                    (float)BuilderState.GhostAngleDeg,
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
