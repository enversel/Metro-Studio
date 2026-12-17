using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using MetroStudio.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using NetNode = Game.Net.Node;
using ObjectTransform = Game.Objects.Transform;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private struct IntakeSpur
        {
            public Entity Source, Host, Prefab;
            public float3 Start, End;
        }

        private IntakeSpur _intakeSpur;
        private int _intakeMembers;
        private const string IntakeTag = "Metro Studio [shaft utility]";
        private const string InvisibleIntakeRoad = "AP Invisible Road Path - 1xTwoway";

        // Only a second native tool transaction, after the station has survived Apply.
        // No fabricated road/consumer references and no mod changes to the public walking graph.
        private bool TryStartIntake(int members)
        {
            if (!_shaftC2 || Mod.Settings?.ShaftUtilitySpur != true) return false;
            try
            {
                if (!IntakeLive(_splitB1Root) || NativeExitRoad(_splitB1Root) != Entity.Null)
                {
                    Mod.log.Info($"{IntakeTag} skipped: station already has frontage or the core is missing.");
                    return false;
                }

                var prefab = PickIntakePrefab(out float width);
                if (prefab == Entity.Null || !TryPlanIntake(prefab, width, out _intakeSpur))
                {
                    Mod.log.Info($"{IntakeTag} skipped: no eligible road prefab or clear, supplied road end within {UtilitySpurGeometry.MaxLength:F0}m.");
                    return false;
                }

                var a = _intakeSpur.Start;
                var b = _intakeSpur.End;
                var delta = b - a;
                var start = CourseEnd(a, delta, 0f, CoursePosFlags.IsFirst);
                start.m_Entity = _intakeSpur.Source; // Existing junction node; never split a live segment.
                EmitOwnedStationCourse(new OwnedStationCourse
                {
                    Prefab = prefab,
                    Course = new NetCourse
                    {
                        m_Curve = new Bezier4x3(a, a + delta / 3f, b - delta / 3f, b),
                        m_Length = math.length(delta),
                        m_FixedIndex = -1,
                        m_StartPosition = start,
                        m_EndPosition = CourseEnd(b, delta, 1f, CoursePosFlags.IsLast),
                    }
                });
                _intakeMembers = members;
                _buildStep = BuildStep.IntakePreview;
                _buildFrame = UnityEngine.Time.frameCount;
                Mod.log.Info($"{IntakeTag} planned group={_groupId} prefab='{PrefabName(prefab)}' source={_intakeSpur.Source.Index} host={_intakeSpur.Host.Index} from={a} to={b} length={math.length(delta):F1}m");
                return true;
            }
            catch (Exception error)
            {
                ClearIntakeDefinitions();
                applyMode = ApplyMode.Clear;
                Mod.log.Warn($"{IntakeTag} planning skipped: {error.Message}");
                return false;
            }
        }

        private Entity PickIntakePrefab(out float width)
        {
            width = 0f;
            // An existing, initialized AP asset is optional. Do not mutate
            // or clone another mod's prefab, even if it still has clipping.
            foreach (var name in new[] { InvisibleIntakeRoad, "Alley", "Small Road" })
            {
                var prefab = FindPrefab(name);
                if (!HasIntakeUtilities(prefab) || !EntityManager.HasComponent<NetGeometryData>(prefab))
                    continue;
                var geometry = EntityManager.GetComponentData<NetGeometryData>(prefab);
                var road = EntityManager.GetComponentData<RoadData>(prefab);
                if ((geometry.m_MergeLayers & Layer.Road) == 0
                    || (road.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0) continue;
                if (name == InvisibleIntakeRoad
                    && ((road.m_Flags & Game.Prefabs.RoadFlags.EnableZoning) != 0
                        || (geometry.m_Flags & (Game.Net.GeometryFlags.ClipTerrain | Game.Net.GeometryFlags.Marker)) != 0))
                    continue;
                if (!math.isfinite(geometry.m_DefaultWidth) || geometry.m_DefaultWidth <= 0
                    || geometry.m_DefaultWidth > 20f) continue;
                width = geometry.m_DefaultWidth;
                return prefab;
            }
            return Entity.Null;
        }

        private bool HasIntakeUtilities(Entity prefab)
            => IntakeLive(prefab) && EntityManager.HasComponent<RoadData>(prefab)
                && EntityManager.HasComponent<ElectricityConnectionData>(prefab)
                && EntityManager.HasComponent<WaterPipeConnectionData>(prefab)
                && EntityManager.GetComponentData<ElectricityConnectionData>(prefab).m_Voltage
                    == Game.Prefabs.ElectricityConnection.Voltage.Low
                && EntityManager.GetComponentData<ElectricityConnectionData>(prefab).m_Capacity > 0
                && EntityManager.GetComponentData<WaterPipeConnectionData>(prefab).m_FreshCapacity > 0
                && EntityManager.GetComponentData<WaterPipeConnectionData>(prefab).m_SewageCapacity > 0;

        private bool IntakeLive(Entity entity)
            => entity != Entity.Null && EntityManager.Exists(entity)
                && !EntityManager.HasComponent<Deleted>(entity) && !EntityManager.HasComponent<Temp>(entity);

        private bool IsSuppliedRoad(Entity edge)
            => IntakeLive(edge) && EntityManager.HasComponent<Game.Net.Road>(edge)
                && EntityManager.HasComponent<PrefabRef>(edge)
                && HasIntakeUtilities(EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab)
                && EntityManager.HasComponent<ElectricityNodeConnection>(edge)
                && EntityManager.HasComponent<WaterPipeNodeConnection>(edge)
                && IntakeLive(EntityManager.GetComponentData<ElectricityNodeConnection>(edge).m_ElectricityNode)
                && IntakeLive(EntityManager.GetComponentData<WaterPipeNodeConnection>(edge).m_WaterPipeNode);

        // Positive real service on the same local road network is evidence of an
        // upstream supply, not a claim that it has spare capacity for the station.
        private bool HasSupplyWitness(Entity host)
        {
            var queue = new Queue<Entity>();
            var seen = new HashSet<Entity> { host };
            queue.Enqueue(host);
            bool hasPower = false, hasWater = false, hasSewage = false;
            int visited = 0;
            while (queue.Count > 0 && visited++ < 32)
            {
                var road = queue.Dequeue();
                if (!IsSuppliedRoad(road)) continue;
                if (EntityManager.HasBuffer<ConnectedBuilding>(road))
                    foreach (var item in EntityManager.GetBuffer<ConnectedBuilding>(road, true))
                    {
                        var building = item.m_Building;
                        if (!IntakeLive(building) || NativeExitRoad(building) != road) continue;
                        if (EntityManager.HasComponent<ElectricityConsumer>(building)
                            && !EntityManager.HasComponent<ElectricityBuildingConnection>(building))
                        {
                            var consumer = EntityManager.GetComponentData<ElectricityConsumer>(building);
                            hasPower |= consumer.m_WantedConsumption > 0 && consumer.m_FulfilledConsumption >= consumer.m_WantedConsumption;
                        }
                        if (EntityManager.HasComponent<WaterConsumer>(building)
                            && !EntityManager.HasComponent<WaterPipeBuildingConnection>(building))
                        {
                            var consumer = EntityManager.GetComponentData<WaterConsumer>(building);
                            hasWater |= consumer.m_WantedConsumption > 0 && consumer.m_FulfilledFresh >= consumer.m_WantedConsumption;
                            hasSewage |= consumer.m_WantedConsumption > 0 && consumer.m_FulfilledSewage >= consumer.m_WantedConsumption;
                        }
                        if (hasPower && hasWater && hasSewage) return true;
                    }
                var edge = EntityManager.GetComponentData<Edge>(road);
                Push(edge.m_Start);
                Push(edge.m_End);
            }
            return false;

            void Push(Entity node)
            {
                if (IntakeLive(node) && EntityManager.HasBuffer<ConnectedEdge>(node))
                    foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(node, true))
                        if (seen.Add(link.m_Edge)) queue.Enqueue(link.m_Edge);
            }
        }

        private bool TryPlanIntake(Entity prefab, float width, out IntakeSpur result)
        {
            result = default;
            var transform = EntityManager.GetComponentData<ObjectTransform>(_splitB1Root);
            var root = transform.m_Position;
            var facing = math.rotate(transform.m_Rotation, new float3(0f, 0f, 1f));
            var front = root + facing * 4f; // Independent core: one 8 m lot cell.
            var end = front + facing * (width * 0.5f + 1.5f);
            if (!TrySampleTerrainY(end.x, end.z, out end.y) || math.abs(end.y - root.y) > 2f)
                return false;

            var roadQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Net.Road>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            using var roads = roadQuery.ToEntityArray(Allocator.Temp);
            var candidates = new List<(float Distance, IntakeSpur Spur)>();
            foreach (var host in roads)
            {
                var edge = EntityManager.GetComponentData<Edge>(host);
                var bounds = EntityManager.GetComponentData<Curve>(host).m_Bezier;
                // Native road network: only reopen a real dead end, never create a T-split.
                Offer(edge.m_Start, bounds.a - bounds.b);
                Offer(edge.m_End, bounds.d - bounds.c);

                void Offer(Entity node, float3 outward)
                {
                    if (!IntakeLive(node) || !EntityManager.HasComponent<NetNode>(node)
                        || !EntityManager.HasBuffer<ConnectedEdge>(node)) return;
                    var from = EntityManager.GetComponentData<NetNode>(node).m_Position;
                    var distance = math.distance(from.xz, end.xz);
                    if (distance < UtilitySpurGeometry.MinLength || distance > UtilitySpurGeometry.MaxLength
                        || !math.all(math.isfinite(from))
                        || math.dot(from.xz - front.xz, facing.xz) < width * 0.5f + 1f
                        || math.dot(math.normalizesafe(outward.xz), (end.xz - from.xz) / distance) < 0.5f)
                        return;
                    var links = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                    if (links.Length != 1 || links[0].m_Edge != host || !IsSuppliedRoad(host)) return;
                    candidates.Add((distance, new IntakeSpur { Source = node, Host = host, Prefab = prefab, Start = from, End = end }));
                }
            }

            candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            if (candidates.Count == 0) return false;
            var buildings = GetEntityQuery(ComponentType.ReadOnly<Building>(),
                ComponentType.ReadOnly<ObjectTransform>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            var networks = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            using var obstacles = buildings.ToEntityArray(Allocator.Temp);
            using var edges = networks.ToEntityArray(Allocator.Temp);
            int examined = 0;
            foreach (var candidate in candidates)
            {
                if (examined++ == 12) break;
                var p = candidate.Spur;
                if (!FitsIntakeTerrain(p.Start, p.End, candidate.Distance)
                    || !HasSupplyWitness(p.Host) || !ClearIntakeCorridor(p, width, obstacles, edges))
                    continue;
                result = p;
                return true;
            }
            Mod.log.Info($"{IntakeTag} no usable route among {math.min(examined, 12)} inspected terminals (grade, supply or clearance).");
            return false;
        }

        private bool FitsIntakeTerrain(float3 start, float3 end, float length)
        {
            int steps = (int)math.ceil(length / 2f);
            if (!TrySampleTerrainY(start.x, start.z, out var previous)
                || math.abs(start.y - previous) > 0.45f) return false;
            for (int i = 1; i <= steps; i++)
            {
                var p = math.lerp(start, end, (float)i / steps);
                if (!TrySampleTerrainY(p.x, p.z, out var ground)
                    || !UtilitySpurGeometry.GradeFits(length / steps, previous, ground, p.y)) return false;
                previous = ground;
            }
            return true;
        }

        private bool ClearIntakeCorridor(IntakeSpur path, float width, NativeArray<Entity> buildings, NativeArray<Entity> edges)
        {
            float half = width * 0.5f + 0.75f;
            foreach (var building in buildings)
            {
                if (building == _splitB1Root || Array.IndexOf(_splitPlatforms, building) >= 0) continue;
                var centre = EntityManager.GetComponentData<ObjectTransform>(building).m_Position;
                var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
                if (!EntityManager.HasComponent<BuildingData>(prefab)) continue;
                var lot = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize;
                float radius = math.length(new float2(lot.x, lot.y)) * 4f;
                if (EntityManager.HasComponent<ObjectGeometryData>(prefab))
                {
                    var bounds = EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
                    radius = math.max(radius, math.length(math.max(math.abs(bounds.min.xz), math.abs(bounds.max.xz))));
                }
                if (NearCourse(centre, half + radius)) return false;
            }
            foreach (var entity in edges)
            {
                if (entity == path.Host) continue;
                var edge = EntityManager.GetComponentData<Curve>(entity);
                var c = edge.m_Bezier;
                var prefab = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                if (!EntityManager.HasComponent<NetGeometryData>(prefab)) continue;
                var geometry = EntityManager.GetComponentData<NetGeometryData>(prefab);
                // Cables/pipes can coexist with this ground road. Leave walking,
                // tracks and roads alone; underground ones are filtered by height.
                if ((geometry.m_MergeLayers & (Layer.Road | Layer.PublicTransportRoad | Layer.Pathway | Layer.TrainTrack | Layer.SubwayTrack)) == 0)
                    continue;
                var gap = half + geometry.m_DefaultWidth * 0.5f + 0.75f;
                var min = math.min(math.min(c.a, c.b), math.min(c.c, c.d));
                var max = math.max(math.max(c.a, c.b), math.max(c.c, c.d));
                if (math.any(max.xz + gap < math.min(path.Start.xz, path.End.xz))
                    || math.any(min.xz - gap > math.max(path.Start.xz, path.End.xz))) continue;
                int samples = math.clamp((int)math.ceil(edge.m_Length / 2f), 4, 128);
                var run = path.End.xz - path.Start.xz;
                for (int i = 0; i <= samples; i++)
                {
                    var p = MathUtils.Position(c, (float)i / samples);
                    if (!NearCourse(p, gap)) continue;
                    float t = math.saturate(math.dot(p.xz - path.Start.xz, run) / math.lengthsq(run));
                    if (math.abs(p.y - math.lerp(path.Start.y, path.End.y, t)) < 5f) return false;
                }
            }
            return true;

            bool NearCourse(float3 p, float clearance)
                => UtilitySpurGeometry.DistanceSquared(p.x, p.z, path.Start.x, path.Start.z, path.End.x, path.End.z)
                    < clearance * clearance;
        }

        private bool IntakePreviewSafe()
        {
            var query = GetEntityQuery(ComponentType.ReadOnly<Temp>());
            using var results = query.ToEntityArray(Allocator.Temp);
            int matching = 0;
            foreach (var entity in results)
            {
                var temp = EntityManager.GetComponentData<Temp>(entity);
                if (temp.m_Original != Entity.Null)
                {
                    // Never authorize bulldozing a pre-existing building, network or planted object.
                    if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Cancel)) != 0
                        || EntityManager.HasComponent<Deleted>(entity)) return false;
                }
                else if (MatchesIntake(entity) && (temp.m_Flags & (TempFlags.Delete | TempFlags.Cancel)) == 0
                    && !EntityManager.HasComponent<Deleted>(entity))
                    matching++;
            }
            return matching == 1 && IntakeLive(_intakeSpur.Source) && IntakeLive(_intakeSpur.Host);
        }

        private bool MatchesIntake(Entity entity)
        {
            if (!EntityManager.HasComponent<Edge>(entity) || !EntityManager.HasComponent<Curve>(entity)
                || !EntityManager.HasComponent<PrefabRef>(entity)
                || EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != _intakeSpur.Prefab) return false;
            var c = EntityManager.GetComponentData<Curve>(entity).m_Bezier;
            return math.distancesq(c.a, _intakeSpur.Start) <= 1f && math.distancesq(c.d, _intakeSpur.End) <= 1f;
        }

        private void AuditIntake()
        {
            var rootRoad = NativeExitRoad(_splitB1Root);
            Entity spur = Entity.Null;
            if (IntakeLive(_intakeSpur.Source) && EntityManager.HasBuffer<ConnectedEdge>(_intakeSpur.Source))
                foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(_intakeSpur.Source, true))
                    if (IntakeLive(link.m_Edge) && MatchesIntake(link.m_Edge)) { spur = link.m_Edge; break; }
            Mod.log.Info($"{IntakeTag} post-apply group={_groupId} spur={spur.Index} rootRoad={rootRoad.Index} " +
                $"frontage={spur != Entity.Null && rootRoad == spur} actualFlow=see-[exit supply]");
        }

        private void ClearIntakeDefinitions()
        {
            foreach (var def in _definitions)
                if (EntityManager.Exists(def)) EntityManager.DestroyEntity(def);
            _definitions.Clear();
        }
    }
}
