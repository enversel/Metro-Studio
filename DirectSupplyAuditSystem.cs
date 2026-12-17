using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace MetroStudio
{
    // Saved tag identifies independent shaft cores with an owned wet socket.
    public struct MetroDirectIntakeCore : IComponentData, IQueryTypeParameter, IEmptySerializable { }

    public sealed partial class DirectSupplyAuditSystem : GameSystemBase
    {
        private EntityQuery _cores;
        private int _next;
        private readonly Dictionary<Entity, string> _last = new Dictionary<Entity, string>();
        private readonly HashSet<Entity> _seen = new HashSet<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _cores = GetEntityQuery(ComponentType.ReadOnly<MetroDirectIntakeCore>(),
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<ElectricityConsumer>(),
                ComponentType.ReadOnly<WaterConsumer>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
        }

        protected override void OnUpdate()
        {
            int frame = UnityEngine.Time.frameCount;
            if (frame < _next) return;
            _next = frame + 180;
            _seen.Clear();
            using var cores = _cores.ToEntityArray(Allocator.Temp);
            foreach (var root in cores)
            {
                _seen.Add(root);
                var power = EntityManager.GetComponentData<ElectricityConsumer>(root);
                var water = EntityManager.GetComponentData<WaterConsumer>(root);
                var road = EntityManager.GetComponentData<Building>(root).m_RoadEdge;
                var electricEdge = EntityManager.HasComponent<ElectricityBuildingConnection>(root)
                    ? EntityManager.GetComponentData<ElectricityBuildingConnection>(root).m_ConsumerEdge : Entity.Null;
                var waterEdge = EntityManager.HasComponent<WaterPipeBuildingConnection>(root)
                    ? EntityManager.GetComponentData<WaterPipeBuildingConnection>(root).m_ConsumerEdge : Entity.Null;
                bool electric = HasFlow<ElectricityFlowEdge>(electricEdge);
                bool pipe = HasFlow<WaterPipeEdge>(waterEdge);
                var wet = pipe ? EntityManager.GetComponentData<WaterPipeEdge>(waterEdge) : default;
                bool powerMet = power.m_WantedConsumption > 0 && power.m_FulfilledConsumption >= power.m_WantedConsumption;
                bool freshMet = water.m_WantedConsumption > 0 && water.m_FulfilledFresh >= water.m_WantedConsumption;
                bool sewageMet = water.m_WantedConsumption > 0 && water.m_FulfilledSewage >= water.m_WantedConsumption;
                string key = $"{road}:{electricEdge}:{waterEdge}:{electric}:{pipe}:{powerMet}:{freshMet}:{sewageMet}:{wet.m_FreshCapacity}:{wet.m_SewageCapacity}";
                if (_last.TryGetValue(root, out string before) && before == key) continue;
                _last[root] = key;
                int group = EntityManager.HasComponent<MetroStationMember>(root)
                    ? EntityManager.GetComponentData<MetroStationMember>(root).GroupId : 0;
                Mod.log.Info($"Metro Studio [direct supply] root={root.Index} group={group} road={road.Index} "
                    + $"powerEdge={(electric ? electricEdge.Index : 0)} pipeEdge={(pipe ? waterEdge.Index : 0)} "
                    + $"power={power.m_FulfilledConsumption}/{power.m_WantedConsumption} "
                    + $"fresh={water.m_FulfilledFresh}/{water.m_WantedConsumption} sewage={water.m_FulfilledSewage}/{water.m_WantedConsumption} "
                    + $"pipeCapacity={wet.m_FreshCapacity}/{wet.m_SewageCapacity} "
                    + $"pipeFlow={wet.m_FreshFlow}/{wet.m_SewageFlow} "
                    + $"directFull={road == Entity.Null && electric && pipe && powerMet && freshMet && sewageMet}");
            }
            if (_last.Count != _seen.Count)
            {
                var stale = new List<Entity>();
                foreach (var root in _last.Keys)
                    if (!_seen.Contains(root)) stale.Add(root);
                foreach (var root in stale) _last.Remove(root);
            }
        }

        private bool HasFlow<T>(Entity e) where T : unmanaged, IComponentData
            => e != Entity.Null && EntityManager.Exists(e) && !EntityManager.HasComponent<Deleted>(e)
                && EntityManager.HasComponent<T>(e);
    }
}
