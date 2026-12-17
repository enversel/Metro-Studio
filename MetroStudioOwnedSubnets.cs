using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private struct OwnedStationCourse
        {
            public Entity Prefab;
            public OwnerDefinition Owner;
            public NetCourse Course;
            public CompositionFlags Upgrades;
        }

        // The ordinary object tool submits two definitions for different
        // jobs: ObjectDefinition creates the station body; the owner-linked
        // NetCourse definitions create its authored networks. Reading
        // Game.Prefabs.SubNet does not by itself instantiate those networks.
        private void PrepareOwnedSubnets(Entity ownerPrefab, float3 origin,
            quaternion rotation, List<OwnedStationCourse> output)
        {
            if (!EntityManager.HasBuffer<Game.Prefabs.SubNet>(ownerPrefab)) return;
            var nets = EntityManager.GetBuffer<Game.Prefabs.SubNet>(ownerPrefab, true);
            var geometryLookup = GetComponentLookup<NetGeometryData>(true);
            bool leftTraffic = World.GetOrCreateSystemManaged<Game.City.CityConfigurationSystem>()
                .leftHandTraffic;
            var owner = new OwnerDefinition
            {
                m_Prefab = ownerPrefab,
                m_Position = origin,
                m_Rotation = rotation,
            };

            // Resolve each shared prefab node from all its authored
            // endpoints; don't create separate end nodes at junctions.
            var shared = new Dictionary<int, float4>();
            void Record(int index, float3 position)
            {
                if (index < 0) return;
                shared.TryGetValue(index, out var sum);
                shared[index] = sum + new float4(position, 1f);
            }

            for (int i = 0; i < nets.Length; i++)
            {
                var authored = nets[i];
                Record(authored.m_NodeIndex.x, authored.m_Curve.a);
                Record(authored.m_NodeIndex.y, authored.m_Curve.d);
            }

            float3 WorldEndpoint(int index, float3 fallback)
                => shared.TryGetValue(index, out var node)
                    ? origin + math.rotate(rotation, node.xyz / node.w)
                    : fallback;

            var terrain = World.GetOrCreateSystemManaged<TerrainSystem>()
                .GetHeightData(true);
            for (int i = 0; i < nets.Length; i++)
            {
                var net = NetUtils.GetSubNet(nets, i, leftTraffic, ref geometryLookup);
                if (net.m_Prefab == Entity.Null || !geometryLookup.HasComponent(net.m_Prefab))
                    throw new InvalidOperationException($"Station {PrefabName(ownerPrefab)} has an invalid subnet prefab.");

                var geometry = geometryLookup[net.m_Prefab].m_Flags;
                if ((geometry & Game.Net.GeometryFlags.OnWater) != 0)
                    throw new InvalidOperationException("Water-based station subnets are not supported.");

                var local = net.m_Curve;
                var world = Game.Objects.ObjectUtils.LocalToWorld(origin, rotation, local);
                bool fixedA = net.m_ParentMesh.x >= 0;
                bool fixedB = net.m_ParentMesh.y >= 0;
                // A mesh-anchored subway track stays at its authored depth.
                // Unfixed entrance routes use the native land fitting path.
                if (!(fixedA && fixedB) && (geometry & Game.Net.GeometryFlags.FlattenTerrain) == 0)
                {
                    world = NetUtils.AdjustPosition(new Curve { m_Bezier = world },
                        fixedA, fixedA || fixedB, fixedB, ref terrain).m_Bezier;
                    world.a.y += local.a.y;
                    world.b.y += local.b.y;
                    world.c.y += local.c.y;
                    world.d.y += local.d.y;
                }

                var start = new CoursePos
                {
                    m_Position = WorldEndpoint(net.m_NodeIndex.x, world.a),
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.StartTangent(world), rotation),
                    m_CourseDelta = 0f,
                    m_Elevation = new float2(local.a.y),
                    m_ParentMesh = net.m_ParentMesh.x,
                    m_Flags = CoursePosFlags.IsFirst,
                };
                var end = new CoursePos
                {
                    m_Position = WorldEndpoint(net.m_NodeIndex.y, world.d),
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.EndTangent(world), rotation),
                    m_CourseDelta = 1f,
                    m_Elevation = new float2(local.d.y),
                    m_ParentMesh = net.m_ParentMesh.y,
                    m_Flags = CoursePosFlags.IsLast,
                };
                if (start.m_Position.Equals(end.m_Position))
                {
                    start.m_Flags |= CoursePosFlags.IsLast;
                    end.m_Flags |= CoursePosFlags.IsFirst;
                }

                float length = MathUtils.Length(world);
                if (!math.isfinite(length) || !math.all(math.isfinite(start.m_Position))
                    || !math.all(math.isfinite(end.m_Position)))
                    throw new InvalidOperationException("Station subnet geometry is not finite.");
                output.Add(new OwnedStationCourse
                {
                    Prefab = net.m_Prefab,
                    Owner = owner,
                    Upgrades = net.m_Upgrades,
                    Course = new NetCourse
                    {
                        m_Curve = world,
                        m_Length = length,
                        m_FixedIndex = -1,
                        m_StartPosition = start,
                        m_EndPosition = end,
                    },
                });
            }
        }

        private void EmitOwnedStationCourse(OwnedStationCourse plan)
        {
            var def = EntityManager.CreateEntity();
            _definitions.Add(def);
            EntityManager.AddComponentData(def, new CreationDefinition
            {
                m_Prefab = plan.Prefab,
                m_RandomSeed = _groupId,
            });
            if (plan.Owner.m_Prefab != Entity.Null) EntityManager.AddComponentData(def, plan.Owner);
            EntityManager.AddComponentData(def, plan.Course);
            if (!plan.Upgrades.Equals(default(CompositionFlags)))
                EntityManager.AddComponentData(def, new Upgraded { m_Flags = plan.Upgrades });
            EntityManager.AddComponent<Updated>(def);
            var a = plan.Course.m_StartPosition;
            var b = plan.Course.m_EndPosition;
            Mod.log.Info($"Metro Studio [probe] submitted owned subnet '{PrefabName(plan.Prefab)}' "
                + $"ownerPrefab='{(plan.Owner.m_Prefab == Entity.Null ? "public walk" : PrefabName(plan.Owner.m_Prefab))}' a={a.m_Position} b={b.m_Position} "
                + $"parentMesh={a.m_ParentMesh}/{b.m_ParentMesh} upgrades={plan.Upgrades.m_General}.");
        }
    }
}
