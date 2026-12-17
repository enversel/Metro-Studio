using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using MetroStudio.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private ShaftWalkRoute _shaftRoute;

        private static float3 WorldPoint(WalkPoint point)
            => new float3((float)point.Xz.X, (float)point.Y, (float)point.Xz.Z);
        private static WalkPoint ReadPoint(float3 point)
            => new WalkPoint(new Vec2(point.x, point.z), point.y);

        private List<WalkPoint> ReadPlatformAccessPoints(int floor)
        {
            var o = _expectedObjects[floor];
            var result = new List<(float Along, WalkPoint Point)>();
            if (!EntityManager.HasBuffer<Game.Prefabs.SubObject>(o.Prefab))
                return new List<WalkPoint>();
            var objects = EntityManager.GetBuffer<Game.Prefabs.SubObject>(o.Prefab, true);
            var rotation = quaternion.RotateY(math.radians(o.Angle));
            for (int i = 0; i < objects.Length; i++)
            {
                var marker = objects[i];
                if (!EntityManager.HasComponent<SpawnLocationData>(marker.m_Prefab)) continue;
                var spawn = EntityManager.GetComponentData<SpawnLocationData>(marker.m_Prefab);
                if (spawn.m_ConnectionType != Game.Prefabs.RouteConnectionType.Pedestrian
                    || spawn.m_ActivityMask.m_Mask != 0) continue;
                // Prefab ECS SubObject positions include the clone depth shift.
                var world = o.Origin + math.rotate(rotation, marker.m_Position);
                if (math.abs(world.y - (_expectedPlatforms[floor].Origin.y
                    + _expectedPlatforms[floor].Depth + PlatformWalkOffset)) <= 1f)
                    result.Add((marker.m_Position.x, ReadPoint(world)));
            }
            result.Sort((a, b) => a.Along.CompareTo(b.Along));
            var ordered = new List<WalkPoint>();
            foreach (var access in result)
                if (ordered.Count == 0 || ordered[ordered.Count - 1].Xz.DistanceTo(access.Point.Xz) > 0.5)
                    ordered.Add(access.Point);
            return ordered;
        }

        private readonly List<WalkPoint> _shaftMouths = new List<WalkPoint>();

        private bool TryPrepareShaftC2(Entity path, StationPlan station,
            List<OwnedStationCourse> ramps, List<OwnedStationCourse> courses)
        {
            if (!station.HasShaft || ramps.Count != ExitEndIndex - StreetIndex || ramps.Count == 0) return false;
            var bottoms = new List<WalkPoint>();
            var floors = new List<List<WalkPoint>>();
            _shaftMouths.Clear();
            foreach (var ramp in ramps)
            {
                var a = ramp.Course.m_StartPosition.m_Position;
                var b = ramp.Course.m_EndPosition.m_Position;
                if (math.abs(a.y - b.y) < 0.5f) return false;
                bottoms.Add(ReadPoint(a.y < b.y ? a : b));
                _shaftMouths.Add(ReadPoint(a.y < b.y ? b : a));
            }
            for (int i = 0; i < StreetIndex; i++)
            {
                var markers = ReadPlatformAccessPoints(i);
                if (markers.Count == 0)
                {
                    Mod.log.Warn($"Metro Studio [shaft C2] no access markers for floor {i + 1}.");
                    return false;
                }
                floors.Add(markers);
            }

            // Try a small set of approach directions. Choose the shortest
            // buried layout; street-to-B2 always goes via both landings.
            double bestLength = double.PositiveInfinity;
            ShaftWalkRoute best = null;
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4;
                var candidate = ShaftWalkRoute.Create(bottoms, station.Shaft,
                    new Vec2(Math.Cos(angle), Math.Sin(angle)), floors);
                if (candidate == null) continue;
                double total = 0;
                bool buried = true;
                foreach (var leg in candidate.Legs)
                {
                    var p = WorldPoint(leg.A);
                    var q = WorldPoint(leg.B);
                    float length = math.distance(p, q);
                    total += length;
                    if (!math.isfinite(length) || length < 0.5f)
                    {
                        buried = false;
                        break;
                    }
                    int samples = Math.Max(2, (int)Math.Ceiling(length / 4));
                    for (int j = 0; j <= samples && buried; j++)
                        buried = BelowTerrain(math.lerp(p, q, (float)j / samples));
                    if (!buried) break;
                }
                if (buried && total < bestLength)
                {
                    best = candidate;
                    bestLength = total;
                }
            }

            if (best == null) return false;
            _shaftRoute = best;
            int count = 0;
            foreach (var leg in best.Legs)
            {
                var p = WorldPoint(leg.A);
                var q = WorldPoint(leg.B);
                int segments = Math.Max(1, (int)Math.Ceiling(math.distance(p, q) / PedPieceLength));
                for (int i = 0; i < segments; i++)
                    courses.Add(MakeShaftCourse(path, ramps[0].Owner,
                        i == 0 ? p : math.lerp(p, q, (float)i / segments),
                        i + 1 == segments ? q : math.lerp(p, q, (float)(i + 1) / segments)));
                count += segments;
            }
            Mod.log.Info($"Metro Studio [shaft C2] planned {count} shared walk pieces, "
                + $"entrances={best.Entries.Count} floors={best.Landings.Count}.");
            return true;
        }

        private static OwnedStationCourse MakeShaftCourse(Entity prefab, OwnerDefinition owner,
            float3 a, float3 b)
        {
            var d = b - a;
            var start = CourseEnd(a, d, 0f, CoursePosFlags.IsFirst);
            var end = CourseEnd(b, d, 1f, CoursePosFlags.IsLast);
            // Same owner and fixed parent as the buried end of the
            // vanilla ramp. Matching course endpoints can share nodes.
            start.m_ParentMesh = end.m_ParentMesh = 0;
            start.m_Elevation = new float2(a.y - owner.m_Position.y);
            end.m_Elevation = new float2(b.y - owner.m_Position.y);
            return new OwnedStationCourse
            {
                Prefab = prefab,
                Owner = owner,
                Upgrades = new CompositionFlags { m_General = CompositionFlags.General.Tunnel },
                Course = new NetCourse
                {
                    m_Curve = new Bezier4x3(a, a + d / 3f, b - d / 3f, b),
                    m_Length = math.length(d),
                    m_FixedIndex = -1,
                    m_StartPosition = start,
                    m_EndPosition = end,
                },
            };
        }

        private bool AuditShaftC2()
        {
            var graph = new Dictionary<Entity, List<Entity>>();
            var positions = new Dictionary<Entity, float3>();
            int links = 0;
            var query = GetEntityQuery(ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.ReadOnly<Edge>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            using (var edges = query.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                foreach (var e in edges)
                {
                    if (EntityManager.GetComponentData<MetroStationMember>(e).GroupId != _groupId
                        || !EntityManager.HasComponent<PrefabRef>(e)
                        || EntityManager.GetComponentData<PrefabRef>(e).m_Prefab != _expectedPedPrefab
                        || (EntityManager.HasComponent<Owner>(e)
                            && EntityManager.GetComponentData<Owner>(e).m_Owner != Entity.Null)) continue;
                    var edge = EntityManager.GetComponentData<Edge>(e);
                    if (!EntityManager.HasComponent<Node>(edge.m_Start)
                        || !EntityManager.HasComponent<Node>(edge.m_End)) continue;
                    Link(edge.m_Start, edge.m_End);
                    Link(edge.m_End, edge.m_Start);
                    links++;
                }
            }

            void Link(Entity a, Entity b)
            {
                if (!graph.TryGetValue(a, out var ends)) graph[a] = ends = new List<Entity>();
                ends.Add(b);
                positions[a] = EntityManager.GetComponentData<Node>(a).m_Position;
            }
            Entity Match(WalkPoint p)
            {
                var best = Entity.Null;
                float limit = 1.25f * 1.25f;
                foreach (var pair in positions)
                {
                    float d = math.distancesq(pair.Value, WorldPoint(p));
                    if (d >= limit) continue;
                    limit = d;
                    best = pair.Key;
                }
                return best;
            }
            bool Reaches(Entity from, Entity to)
            {
                if (from == Entity.Null || to == Entity.Null) return false;
                var seen = new HashSet<Entity> { from };
                var queue = new Queue<Entity>();
                queue.Enqueue(from);
                while (queue.Count != 0)
                {
                    var current = queue.Dequeue();
                    if (current == to) return true;
                    foreach (var node in graph[current])
                        if (seen.Add(node)) queue.Enqueue(node);
                }
                return false;
            }

            var route = _shaftRoute;
            if (route == null || route.Landings.Count == 0) return false;
            var hub = Match(route.Landings[0]);
            var visitedLandings = new HashSet<Entity>();
            int exits = 0, floors = 0;
            for (int i = 0; i < route.Entries.Count; i++)
            {
                var mouth = Match(_shaftMouths[i]);
                var bottom = Match(route.Entries[i]);
                bool good = mouth != bottom && Reaches(mouth, bottom) && Reaches(bottom, hub);
                if (good) exits++;
                Mod.log.Info($"Metro Studio [shaft C2] exit={i + 1} rampToHub={good}.");
            }
            for (int i = 0; i < route.Landings.Count; i++)
            {
                var landing = Match(route.Landings[i]);
                bool good = visitedLandings.Add(landing)
                    && Reaches(hub, landing) && Reaches(landing, Match(route.Accesses[i]));
                if (good) floors++;
                Mod.log.Info($"Metro Studio [shaft C2] floor={i + 1} hubToPlatform={good}.");
            }
            bool separateRail = AuditIndependentRail();
            Mod.log.Info($"Metro Studio [shaft C2] group={_groupId} publicWalkEdges={links} "
                + $"exitPaths={exits}/{route.Entries.Count} floorPaths={floors}/{route.Landings.Count} "
                + $"independentRail={separateRail}.");
            return exits == route.Entries.Count && floors == route.Landings.Count && separateRail;
        }

        private bool AuditIndependentRail()
        {
            var seen = new HashSet<Entity>();
            for (int floor = 0; floor < StreetIndex; floor++)
            {
                var platform = _splitPlatforms[floor];
                if (!EntityManager.HasBuffer<Game.Net.SubNet>(platform)) return false;
                var nets = EntityManager.GetBuffer<Game.Net.SubNet>(platform, true);
                int rails = 0;
                for (int i = 0; i < nets.Length; i++)
                {
                    var e = nets[i].m_SubNet;
                    if (!EntityManager.HasComponent<Edge>(e) || !EntityManager.HasComponent<PrefabRef>(e)
                        || EntityManager.HasComponent<Deleted>(e) || EntityManager.HasComponent<Temp>(e)
                        || PrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab) != "Double Subway Track")
                        continue;
                    var edge = EntityManager.GetComponentData<Edge>(e);
                    if (edge.m_Start == Entity.Null || edge.m_End == Entity.Null
                        || !seen.Add(edge.m_Start) || !seen.Add(edge.m_End)) return false;
                    rails++;
                }
                if (rails != 1) return false;
            }
            return true;
        }
    }
}
