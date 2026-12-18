using System;
using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Buildings;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    /// <summary>
    /// Road-edge snapping for surface platforms and exits.
    ///
    /// Reads the game's net search tree around the cursor (bounded
    /// query, never a whole-map scan) and finds the nearest road
    /// curb curve (EdgeGeometry left/right). The snapped centre sits
    /// outside the curb by half the footprint width, so the footprint
    /// edge touches the sidewalk/road boundary, and the heading runs
    /// parallel to the curb tangent. Pedestrian-only paths carry no
    /// Road component, so exits snap to road sidewalks; a dedicated
    /// pedestrian-road snap can be added once its prefab layer is
    /// identified in game.
    /// </summary>
    internal sealed class RoadSnap
    {
        private readonly EntityManager _em;
        private readonly global::Game.Net.SearchSystem _netSearch;
        private readonly Game.Objects.SearchSystem _objects;
        private readonly HashSet<Entity> _seen = new HashSet<Entity>();

        public RoadSnap(EntityManager em, World world)
        {
            _em = em;
            _objects = world.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            _netSearch = world.GetOrCreateSystemManaged<global::Game.Net.SearchSystem>();
        }

        private struct EntityIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds2 Bounds;
            public NativeList<Entity> Results;
            public bool Intersect(QuadTreeBoundsXZ bounds)
                => MathUtils.Intersect(bounds.m_Bounds.xz, Bounds);
            public void Iterate(QuadTreeBoundsXZ bounds, Entity e)
            {
                if (MathUtils.Intersect(bounds.m_Bounds.xz, Bounds))
                    Results.Add(e);
            }
        }

        /// <summary>
        /// Try to snap a footprint of the given width to the nearest
        /// curb within <paramref name="maxCurbDistance"/> metres of
        /// the cursor. On success, centre/angleDeg describe the
        /// snapped placement (parallel to the curb, edge touching it,
        /// on the cursor's side of the road).
        /// </summary>
        public bool TrySnap(float3 cursor, float footprintWidth,
            float maxCurbDistance, out float3 centre, out double angleDeg)
            => TrySnap(cursor, footprintWidth, maxCurbDistance, false,
                out centre, out angleDeg, out _);

        // Use only road edges the native building-connection system can
        // register buildings on. Unlike the visual snap, face the lot front
        // towards the carriageway, regardless of the road's drawing direction.
        public bool TrySnapBuilding(float3 cursor, int lotDepth, float maxCurbDistance,
            out float3 centre, out double angleDeg, out Entity road)
            => TrySnap(cursor, lotDepth * 8f, maxCurbDistance, true,
                out centre, out angleDeg, out road);

        // C2 targets the carriageway-side edge of the sidewalk. Retain the
        // outer-boundary snap when this road has no measurable sidewalk.
        public bool TrySnapC2Entrance(float3 cursor, int lotDepth, float maxCurbDistance,
            out float3 centre, out double angleDeg, out Entity road)
            => TrySnap(cursor, lotDepth * 8f, maxCurbDistance, true,
                out centre, out angleDeg, out road, streetCurb: true);

        // Validate the actual native lot front, not the entrance centre.
        // Filter incompatible streets before choosing the nearest candidate.
        public bool TryMatchEntranceFront(float3 front, float2 facing, bool streetCurb,
            out float3 curb, out Entity road)
            => TrySnap(front, 0f, 2f, true, out curb, out _, out road, streetCurb, facing);

        private bool TrySnap(float3 cursor, float footprintWidth, float maxCurbDistance,
            bool buildingFront, out float3 centre, out double angleDeg, out Entity road,
            bool streetCurb = false, float2 facing = default)
        {
            centre = cursor;
            angleDeg = 0;
            road = Entity.Null;
            if (_netSearch == null) return false;

            float radius = maxCurbDistance + 40f;
            var tree = _netSearch.GetNetSearchTree(true, out var deps);
            deps.Complete();
            var results = new NativeList<Entity>(16, Allocator.Temp);
            try
            {
                var it = new EntityIterator
                {
                    Bounds = new Bounds2(cursor.xz - radius, cursor.xz + radius),
                    Results = results,
                };
                tree.Iterate(ref it);
                _seen.Clear();

                float bestDist = maxCurbDistance;
                bool found = false;
                float3 bestCentre = cursor;
                double bestAngle = 0;

                for (int i = 0; i < results.Length; i++)
                {
                    var e = results[i];
                    if (!_seen.Add(e)) continue;
                    if (!_em.HasComponent<Edge>(e)
                        || !_em.HasComponent<Road>(e)
                        || _em.HasComponent<Owner>(e)
                        || _em.HasComponent<Temp>(e)
                        || _em.HasComponent<Deleted>(e)
                        || !_em.HasComponent<EdgeGeometry>(e)) continue;
                    if (IsTunnel(e)) continue;

                    if (buildingFront && (!_em.HasBuffer<ConnectedBuilding>(e)
                        || !_em.HasComponent<Curve>(e))) continue;
                    var centreLine = buildingFront
                        ? _em.GetComponentData<Curve>(e).m_Bezier : default;
                    var g = _em.GetComponentData<EdgeGeometry>(e);
                    float previousDist = bestDist;
                    Consider(g.m_Start.m_Left, cursor, footprintWidth, buildingFront, centreLine,
                        ref bestDist, ref found, ref bestCentre, ref bestAngle, streetCurb ? e : Entity.Null, facing);
                    Consider(g.m_Start.m_Right, cursor, footprintWidth, buildingFront, centreLine,
                        ref bestDist, ref found, ref bestCentre, ref bestAngle, streetCurb ? e : Entity.Null, facing);
                    Consider(g.m_End.m_Left, cursor, footprintWidth, buildingFront, centreLine,
                        ref bestDist, ref found, ref bestCentre, ref bestAngle, streetCurb ? e : Entity.Null, facing);
                    Consider(g.m_End.m_Right, cursor, footprintWidth, buildingFront, centreLine,
                        ref bestDist, ref found, ref bestCentre, ref bestAngle, streetCurb ? e : Entity.Null, facing);
                    if (bestDist < previousDist) road = e;
                }

                if (!found) return false;
                centre = bestCentre;
                angleDeg = bestAngle;
                return true;
            }
            finally
            {
                results.Dispose();
            }
        }

        // Read only: observe a public sidewalk/path close to the actual stair
        // mouth. Do not snap the building or split the road to make this link.
        internal bool TryFindPublicWalk(float3 mouth, out Entity street, out float3 point,
            Func<float3, float3, bool> acceptCourse = null)
        {
            float radius = acceptCourse == null ? 6f : Core.SurfaceLinkPolicy.CourseRadius;
            street = Entity.Null;
            point = default;
            float best = float.PositiveInfinity;
            var tree = _netSearch.GetNetSearchTree(true, out var deps);
            deps.Complete();
            using var results = new NativeList<Entity>(16, Allocator.Temp);
            var query = new EntityIterator
            {
                Bounds = new Bounds2(mouth.xz - radius, mouth.xz + radius),
                Results = results,
            };
            tree.Iterate(ref query);
            _seen.Clear();
            for (int i = 0; i < results.Length; i++)
            {
                var edge = results[i];
                if (!_seen.Add(edge) || !_em.HasComponent<Edge>(edge) || !_em.HasComponent<Curve>(edge)
                    || _em.HasComponent<Owner>(edge) || _em.HasComponent<Temp>(edge)
                    || _em.HasComponent<Deleted>(edge) || IsTunnel(edge)
                    || !_em.HasBuffer<Game.Net.SubLane>(edge)) continue;

                var centre = _em.GetComponentData<Curve>(edge).m_Bezier;
                bool road = _em.HasComponent<Road>(edge);
                var lanes = _em.GetBuffer<Game.Net.SubLane>(edge, true);
                for (int j = 0; j < lanes.Length; j++)
                {
                    var lane = lanes[j].m_SubLane;
                    if (!_em.HasComponent<Game.Net.PedestrianLane>(lane) || !_em.HasComponent<Curve>(lane)
                        || _em.HasComponent<Temp>(lane) || _em.HasComponent<Deleted>(lane)) continue;
                    var flags = _em.GetComponentData<Game.Net.PedestrianLane>(lane).m_Flags;
                    const PedestrianLaneFlags excluded = PedestrianLaneFlags.Crosswalk | PedestrianLaneFlags.OnWater
                        | PedestrianLaneFlags.SideConnection | PedestrianLaneFlags.Unsafe;
                    if ((flags & excluded) != 0 || (flags & PedestrianLaneFlags.AllowMiddle) == 0) continue;
                    var curve = _em.GetComponentData<Curve>(lane).m_Bezier;
                    MathUtils.Distance(curve.xz, mouth.xz, out float t);
                    // The closest point can be almost coincident, too steep or
                    // blocked. Also project two probes along this very same lane;
                    // never move the visible exit or submit a zero-length spur.
                    var along = math.normalizesafe(MathUtils.Tangent(curve, t).xz);
                    for (int k = 0; k < (acceptCourse == null ? 1 : 3); k++)
                    {
                        float u = t;
                        if (k != 0)
                            MathUtils.Distance(curve.xz, mouth.xz + along * (k == 1 ? 2f : -2f), out u);
                        var candidate = MathUtils.Position(curve, u);
                        if (!math.all(math.isfinite(candidate))) continue;
                        float distance = math.distancesq(mouth, candidate);
                        if (distance >= best) continue;
                        if (acceptCourse == null)
                        {
                            if (!Core.SurfaceLinkPolicy.Fits(math.distance(mouth.xz, candidate.xz),
                                candidate.y - mouth.y)) continue;
                        }
                        else if (!acceptCourse(mouth, candidate)) continue;

                        if (road)
                        {
                            MathUtils.Distance(centre.xz, candidate.xz, out var roadT);
                            var crossSection = MathUtils.Position(centre, roadT).xz;
                            var tangent = math.normalizesafe(MathUtils.Tangent(centre, roadT).xz);
                            var normal = new float2(-tangent.y, tangent.x);
                            float side = math.dot(candidate.xz - crossSection, normal);
                            float mouthSide = math.dot(mouth.xz - crossSection, normal);
                            if (!Core.SurfaceLinkPolicy.SameRoadSide(side, mouthSide)) continue;
                        }
                        if (acceptCourse != null && !ClearSurface(mouth, candidate, results)) continue;
                        street = edge;
                        point = candidate;
                        best = distance;
                    }
                }
            }
            return street != Entity.Null;
        }

        // Conservative additional guard for extended links, including Anarchy.
        // Reject overlapping building bounds and any intervening car lane.
        // Read-only conservative bounds test for the optional paving.
        internal bool IsPedestrianBayClear(float2 min, float2 max)
        {
            using var netHits = new NativeList<Entity>(8, Allocator.Temp);
            var net = _netSearch.GetNetSearchTree(true, out var netDeps);
            netDeps.Complete();
            var query = new EntityIterator { Bounds = new Bounds2(min, max), Results = netHits };
            net.Iterate(ref query);
            for (int i = 0; i < netHits.Length; ++i)
            {
                var e = netHits[i];
                if (_em.HasComponent<Edge>(e) && !_em.HasComponent<Temp>(e)
                    && !_em.HasComponent<Deleted>(e) && !IsTunnel(e)) return false;
            }
            using var props = new NativeList<Entity>(8, Allocator.Temp);
            var objects = _objects.GetStaticSearchTree(true, out var objDeps);
            objDeps.Complete();
            query.Results = props;
            objects.Iterate(ref query);
            for (int i = 0; i < props.Length; ++i)
            {
                var e = props[i];
                if (_em.HasComponent<Building>(e) && !_em.HasComponent<Temp>(e)
                    && !_em.HasComponent<Deleted>(e)) return false;
            }
            return true;
        }

        private bool ClearSurface(float3 a, float3 b, NativeList<Entity> nearby)
        {
            for (int i = 0; i < nearby.Length; i++)
            {
                var edge = nearby[i];
                if (!_em.HasComponent<Road>(edge) || !_em.HasBuffer<Game.Net.SubLane>(edge)
                    || _em.HasComponent<Temp>(edge) || _em.HasComponent<Deleted>(edge) || IsTunnel(edge)) continue;
                var lanes = _em.GetBuffer<Game.Net.SubLane>(edge, true);
                for (int j = 0; j < lanes.Length; j++)
                {
                    var lane = lanes[j].m_SubLane;
                    if (!_em.HasComponent<Game.Net.CarLane>(lane) || !_em.HasComponent<Curve>(lane)) continue;
                    var path = _em.GetComponentData<Curve>(lane).m_Bezier;
                    for (int sample = 0; sample <= 12; sample++)
                    {
                        var p = math.lerp(a, b, sample / 12f);
                        if (MathUtils.Distance(path.xz, p.xz, out var t) < 1.25f
                            && math.abs(MathUtils.Position(path, t).y - p.y) < 2f) return false;
                    }
                }
            }
            if (math.distancesq(a.xz, b.xz) <= 36f) return true;
            using var hits = new NativeList<Entity>(8, Allocator.Temp);
            var tree = _objects.GetStaticSearchTree(true, out var deps);
            deps.Complete();
            var query = new EntityIterator
            {
                Bounds = new Bounds2(math.min(a.xz, b.xz) - 0.5f, math.max(a.xz, b.xz) + 0.5f),
                Results = hits
            };
            tree.Iterate(ref query);
            for (int i = 0; i < hits.Length; i++)
                if (_em.HasComponent<Building>(hits[i]) && !_em.HasComponent<Deleted>(hits[i])
                    && !_em.HasComponent<Temp>(hits[i])) return false;
            return true;
        }

        private bool IsTunnel(Entity edge)
        {
            if (!_em.HasComponent<Composition>(edge)) return false;
            var comp = _em.GetComponentData<Composition>(edge).m_Edge;
            if (comp == Entity.Null
                || !_em.HasComponent<NetCompositionData>(comp)) return false;
            var flags = _em.GetComponentData<NetCompositionData>(comp).m_Flags;
            return (flags.m_General
                    & (CompositionFlags.General.Tunnel
                       | CompositionFlags.General.Elevated)) != 0;
        }

        private void Consider(Bezier4x3 curve, float3 cursor,
            float footprintWidth, bool buildingFront, Bezier4x3 centreLine, ref float bestDist, ref bool found,
            ref float3 bestCentre, ref double bestAngle, Entity curbRoad, float2 facing)
        {
            if (!math.all(math.isfinite(curve.a))
                || !math.all(math.isfinite(curve.d))
                || math.distancesq(curve.a.xz, curve.d.xz) < 0.01f) return;
            float dist = MathUtils.Distance(curve.xz, cursor.xz, out float t);
            if (dist > bestDist + (curbRoad == Entity.Null ? 0f : 5f)) return;

            float3 curbPoint = MathUtils.Position(curve, t);
            float2 tangent = math.normalizesafe(MathUtils.Tangent(curve, t).xz);
            if (math.lengthsq(tangent) < 0.5f) return;

            var normal = new float2(-tangent.y, tangent.x);
            float2 outward = cursor.xz - curbPoint.xz;
            if (buildingFront)
            {
                MathUtils.Distance(centreLine.xz, curbPoint.xz, out float roadT);
                outward = curbPoint.xz - MathUtils.Position(centreLine, roadT).xz;
                if (math.abs(math.dot(normal, outward)) < 0.1f) return;
            }
            if (math.dot(normal, outward) < 0) normal = -normal;

            // Local +Z faces right of local +X. Reverse the tangent
            // when necessary so the vanilla lot's +Z faces the road.
            if (buildingFront && math.dot(new float2(-tangent.y, tangent.x), normal) > 0)
                tangent = -tangent;

            float offset = footprintWidth * 0.5f;
            if (curbRoad != Entity.Null && TryFindStreetCurb(curbRoad, curbPoint, normal, out float inset))
            {
                curbPoint -= new float3(normal.x, 0f, normal.y) * inset;
                dist = math.distance(cursor.xz, curbPoint.xz);
            }
            if (dist >= bestDist) return;
            if (math.lengthsq(facing) > 0.5f
                && (math.dot(facing, -normal) < 0.95f
                    || math.abs(cursor.y - curbPoint.y) > 2f))
                return;
            if (buildingFront && footprintWidth > 0f) offset += 0.25f;
            float2 centreXZ = curbPoint.xz + normal * offset;
            bestDist = dist;
            found = true;
            bestCentre = new float3(centreXZ.x, curbPoint.y, centreXZ.y);
            // Heading convention: 0 deg = +X, along = (cos, -sin) in xz.
            bestAngle = Core.PlatformPlan.NormalizeAngle(
                -Math.Atan2(tangent.y, tangent.x) * 180.0 / Math.PI);
        }

        private bool TryFindStreetCurb(Entity road, float3 outerPoint, float2 outward, out float inset)
        {
            inset = 0f;
            if (!_em.HasBuffer<Game.Net.SubLane>(road)) return false;
            float nearestCarBoundary = float.PositiveInfinity;
            float sidewalk = float.PositiveInfinity;
            var lanes = _em.GetBuffer<Game.Net.SubLane>(road, true);
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i].m_SubLane;
                bool car = _em.HasComponent<Game.Net.CarLane>(lane);
                bool walk = _em.HasComponent<Game.Net.PedestrianLane>(lane);
                if ((!car && !walk) || !_em.HasComponent<Curve>(lane)) continue;
                var curve = _em.GetComponentData<Curve>(lane).m_Bezier;
                MathUtils.Distance(curve.xz, outerPoint.xz, out float t);
                // Near a junction, lane and pavement profiles can taper.
                if (t <= 0.08f || t >= 0.92f) continue;
                var delta = outerPoint.xz - MathUtils.Position(curve, t).xz;
                float depth = math.dot(delta, outward);
                if (depth < 0f || math.lengthsq(delta - depth * outward) > 1f) continue;
                if (walk) sidewalk = math.min(sidewalk, depth);
                if (!car || !_em.HasComponent<PrefabRef>(lane)) continue;
                var prefab = _em.GetComponentData<PrefabRef>(lane).m_Prefab;
                if (!_em.HasComponent<NetLaneData>(prefab)) continue;
                float width = _em.GetComponentData<NetLaneData>(prefab).m_Width;
                if (!math.isfinite(width) || width <= 0f) continue;
                nearestCarBoundary = math.min(nearestCarBoundary, depth - width * 0.5f);
            }
            // Only inset on measured ordinary sidewalks, not medians,
            // wide verges, highways or roads with no parallel footway.
            if (nearestCarBoundary < 0.5f || nearestCarBoundary > 5f
                || sidewalk >= nearestCarBoundary) return false;
            inset = nearestCarBoundary;
            return true;
        }

    }
}
