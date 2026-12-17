using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private const string ManualUtilitiesTag = "Metro Studio [manual utilities]";
        private bool _manualPortsPlanned;

        private bool TryPlanCoreUtilityPorts(Entity prefab, float3 origin, List<OwnedStationCourse> courses)
        {
            Entity power = Entity.Null, wet = Entity.Null;
            var query = GetEntityQuery(ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<NetGeometryData>(),
                ComponentType.ReadOnly<PrefabData>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                if (EntityManager.HasComponent<RoadData>(e)
                    || !EntityManager.GetComponentData<NetData>(e).m_NodeArchetype.Valid) continue;
                var flags = EntityManager.GetComponentData<NetGeometryData>(e).m_Flags;
                if ((flags & Game.Net.GeometryFlags.Marker) == 0
                    || (flags & (Game.Net.GeometryFlags.OnWater | Game.Net.GeometryFlags.RequireElevated)) != 0) continue;
                var name = PrefabName(e);
                if (name == "Low-voltage Marker" && EntityManager.HasComponent<ElectricityConnectionData>(e))
                {
                    var data = EntityManager.GetComponentData<ElectricityConnectionData>(e);
                    if (data.m_Capacity > 0 && data.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low)
                        power = e;
                }
                if (name == "Small Combined Marker" && EntityManager.HasComponent<WaterPipeConnectionData>(e))
                {
                    var data = EntityManager.GetComponentData<WaterPipeConnectionData>(e);
                    if (data.m_FreshCapacity > 0 && data.m_SewageCapacity > 0) wet = e;
                }
            }
            if (power == Entity.Null || wet == Entity.Null)
            {
                Mod.log.Warn($"{ManualUtilitiesTag} native socket assets unavailable; proceeding without manual sockets.");
                return false;
            }
            AddCoreUtilityPorts(prefab, origin, power, wet, courses);
            Mod.log.Info($"{ManualUtilitiesTag} planned core={origin} power='{PrefabName(power)}' water='{PrefabName(wet)}'; no utility lines submitted.");
            return true;
        }

        private static void AddCoreUtilityPorts(Entity prefab, float3 origin, Entity powerMarker, Entity pipeMarker, List<OwnedStationCourse> courses)
        {
            var owner = new OwnerDefinition { m_Prefab = prefab, m_Position = origin, m_Rotation = quaternion.identity };
            Add(powerMarker, true);
            Add(pipeMarker, false);
            void Add(Entity marker, bool power)
            {
                const float waterDepth = -10f;
                var p = origin + (power ? new float3(-1.5f, -6f, 0f) : new float3(1.5f, waterDepth, 0f));
                var a = CourseEnd(p, new float3(0f, 0f, 1f), 0f, CoursePosFlags.IsFirst | CoursePosFlags.IsLast);
                // The native course carries depth separately from each endpoint.
                // Leaving this at 0 made the single-point marker eligible for
                // surface fitting. Keep the power marker's proven path unchanged.
                if (!power) a.m_Flags |= CoursePosFlags.FreeHeight;
                var b = a;
                b.m_CourseDelta = 1f;
                a.m_Elevation = b.m_Elevation = new float2(p.y - origin.y);
                courses.Add(new OwnedStationCourse
                {
                    Prefab = marker, Owner = owner,
                    Course = new NetCourse
                    {
                        m_FixedIndex = -1, m_Elevation = power ? float2.zero : new float2(waterDepth),
                        m_Curve = new Bezier4x3(p, p, p, p),
                        m_StartPosition = a, m_EndPosition = b,
                    }
                });
            }
        }

    }
}
