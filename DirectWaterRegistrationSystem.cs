using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Collections;

namespace MetroStudio
{
    // Older game versions only schedule their water-building job for water
    // facilities or for a building already enrolled in that job. Request
    // enrollment only for the new core, after verifying an owned wet port.
    // The native graph job, not Metro Studio, creates the consumer flow edge.
    public sealed partial class DirectWaterRegistrationSystem : GameSystemBase
    {
        private readonly List<Entity> _verify = new List<Entity>();
        private readonly Dictionary<Entity, int> _attempts = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, Entity> _seenPipe = new Dictionary<Entity, Entity>();
        private readonly Dictionary<Entity, Entity> _seenPhysical = new Dictionary<Entity, Entity>();
        private EntityQuery _stationCores;
        private PrefabSystem _prefabs;
        private int _nextSurvey;

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _stationCores = GetEntityQuery(ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<WaterConsumer>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Net.SubNet>(),
                ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
        }

        protected override void OnUpdate()
        {
            int frame = UnityEngine.Time.frameCount;
            if (frame < _nextSurvey) return;
            _nextSurvey = frame + 90;
            using var cores = _stationCores.ToEntityArray(Allocator.Temp);
            foreach (var root in cores)
            {
                var p = EntityManager.GetComponentData<PrefabRef>(root).m_Prefab;
                if (!_prefabs.TryGetPrefab<BuildingPrefab>(p, out var asset) || asset == null
                    || asset.name != "MetroStudio Independent Shaft Core") continue;

                Entity port = Entity.Null;
                bool ambiguous = false;
                foreach (var subnet in EntityManager.GetBuffer<Game.Net.SubNet>(root, true))
                {
                    var node = subnet.m_SubNet;
                    if (!IsOwnedCombinedPort(root, node)) continue;
                    if (port != Entity.Null && port != node) { ambiguous = true; break; }
                    port = node;
                }
                if (ambiguous || port == Entity.Null) continue;
                if (!EntityManager.HasComponent<MetroDirectIntakeCore>(root))
                    EntityManager.AddComponent<MetroDirectIntakeCore>(root);
                var pipe = ConnectedPipe(port, out var physical);
                if (!_seenPhysical.TryGetValue(root, out var previousPhysical) || previousPhysical != physical)
                {
                    var pos = EntityManager.GetComponentData<Node>(port).m_Position;
                    Mod.log.Info($"Metro Studio [water port] root={root.Index} port={port.Index} pos={pos} physicalPipe={physical.Index}");
                    _seenPhysical[root] = physical;
                }
                if (!_seenPipe.TryGetValue(root, out var previous) || previous != pipe)
                {
                    Mod.log.Info($"Metro Studio [direct intake] owned pipe socket root={root.Index} port={port.Index} livePipe={pipe.Index}");
                    _seenPipe[root] = pipe;
                    _attempts.Remove(root);
                }
                if (pipe != Entity.Null) TryRegister(root, port, pipe);
            }
        }

        private bool IsOwnedCombinedPort(Entity root, Entity port)
        {
            if (!Live(port) || !EntityManager.HasComponent<Node>(port)
                || !EntityManager.HasComponent<PrefabRef>(port)
                || (EntityManager.HasComponent<Owner>(port)
                    && EntityManager.GetComponentData<Owner>(port).m_Owner != root)) return false;
            var prefab = EntityManager.GetComponentData<PrefabRef>(port).m_Prefab;
            if (!Live(prefab) || !EntityManager.HasComponent<WaterPipeConnectionData>(prefab)) return false;
            var data = EntityManager.GetComponentData<WaterPipeConnectionData>(prefab);
            return data.m_FreshCapacity > 0 && data.m_SewageCapacity > 0;
        }

        private Entity ConnectedPipe(Entity port, out Entity physical)
        {
            physical = Entity.Null;
            if (!Live(port) || !EntityManager.HasBuffer<ConnectedEdge>(port)) return Entity.Null;
            foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(port, true))
            {
                var pipe = link.m_Edge;
                if (!Live(pipe) || !EntityManager.HasComponent<Edge>(pipe)
                    || !EntityManager.HasComponent<PrefabRef>(pipe)) continue;
                var ends = EntityManager.GetComponentData<Edge>(pipe);
                if (ends.m_Start != port && ends.m_End != port) continue;
                var prefab = EntityManager.GetComponentData<PrefabRef>(pipe).m_Prefab;
                bool nativeWater = EntityManager.HasComponent<Game.Net.WaterPipeConnection>(pipe);
                if (!nativeWater && !(Live(prefab) && EntityManager.HasComponent<PipelineData>(prefab))) continue;
                physical = pipe;
                if (nativeWater
                    && EntityManager.HasComponent<WaterPipeNodeConnection>(pipe)
                    && Live(EntityManager.GetComponentData<WaterPipeNodeConnection>(pipe).m_WaterPipeNode))
                    return pipe;
            }
            return Entity.Null;
        }

        private void TryRegister(Entity root, Entity port, Entity pipe)
        {
            if (pipe == Entity.Null || !Live(root) || !IsOwnedCombinedPort(root, port)
                || !EntityManager.HasComponent<WaterConsumer>(root)
                || !EntityManager.HasBuffer<Game.Net.SubNet>(root)
                || _verify.Contains(root)) return;
            if (EntityManager.HasComponent<WaterPipeBuildingConnection>(root))
            {
                var edge = EntityManager.GetComponentData<WaterPipeBuildingConnection>(root).m_ConsumerEdge;
                if (Live(edge) && EntityManager.HasComponent<WaterPipeEdge>(edge))
                {
                    InitializeDemandCapacity(root, edge);
                    return;
                }
                // Only enroll an ordinary consumer that has no existing flow handle.
                if (edge != Entity.Null) return;
            }
            // A newly snapped pipe can precede its native graph by one
            // modification barrier. Allow two retries on subsequent surveys.
            _attempts.TryGetValue(root, out int attempts);
            if (attempts >= 3) return;
            bool owned = false;
            foreach (var subnet in EntityManager.GetBuffer<Game.Net.SubNet>(root, true))
                owned |= subnet.m_SubNet == port;
            if (!owned) return;

            _attempts[root] = attempts + 1;
            if (!EntityManager.HasComponent<WaterPipeBuildingConnection>(root))
                EntityManager.AddComponentData(root, default(WaterPipeBuildingConnection));
            if (!EntityManager.HasComponent<Updated>(root)) EntityManager.AddComponent<Updated>(root);
            _verify.Add(root);
            Mod.log.Info($"Metro Studio [direct intake] enqueue native water registration attempt={attempts + 1} root={root.Index} port={port.Index} livePipe={pipe.Index}");
        }

        private void InitializeDemandCapacity(Entity root, Entity edge)
        {
            int wanted = EntityManager.GetComponentData<WaterConsumer>(root).m_WantedConsumption;
            if (wanted <= 0) return;
            var flowEdge = EntityManager.GetComponentData<WaterPipeEdge>(edge);
            // The native graph starts a new consumer edge at 0/0. A building
            // with unchanged demand can skip the native capacity update.
            // Seed the existing demand only on an uninitialized edge, not
            // actual flows, service levels, or the capacity of any pipe.
            if (flowEdge.m_FreshCapacity != 0 || flowEdge.m_SewageCapacity != 0
                || !Live(flowEdge.m_Start) || !Live(flowEdge.m_End)
                || !EntityManager.HasComponent<WaterPipeNode>(flowEdge.m_Start)
                || !EntityManager.HasComponent<WaterPipeNode>(flowEdge.m_End)) return;
            flowEdge.m_FreshCapacity = wanted;
            flowEdge.m_SewageCapacity = wanted;
            EntityManager.SetComponentData(edge, flowEdge);
            Mod.log.Info($"Metro Studio [direct intake] initialize water demand root={root.Index} consumerEdge={edge.Index} capacity=0/0->{wanted}/{wanted}");
        }

        internal void VerifyAfterNativeBarrier()
        {
            foreach (var root in _verify)
            {
                if (!Live(root)) continue;
                Entity edge = Entity.Null;
                if (EntityManager.HasComponent<WaterPipeBuildingConnection>(root))
                {
                    edge = EntityManager.GetComponentData<WaterPipeBuildingConnection>(root).m_ConsumerEdge;
                    if (!Live(edge) || !EntityManager.HasComponent<WaterPipeEdge>(edge))
                    {
                        // Do not leave an empty connection to mask the native
                        // fallback or make the dispatcher dereference bad data.
                        EntityManager.RemoveComponent<WaterPipeBuildingConnection>(root);
                        edge = Entity.Null;
                    }
                }
                if (edge != Entity.Null && _seenPipe.TryGetValue(root, out var pipe) && Live(pipe))
                    InitializeDemandCapacity(root, edge);
                Mod.log.Info($"Metro Studio [direct intake] water registration root={root.Index} consumerEdge={edge.Index}");
            }
            _verify.Clear();
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);
    }

    // Modification5 comes after the native water-building playback in 4B
    // and before the water dispatcher in GameSimulation.
    public sealed partial class DirectWaterRegistrationAuditSystem : GameSystemBase
    {
        protected override void OnUpdate()
            => World.GetOrCreateSystemManaged<DirectWaterRegistrationSystem>().VerifyAfterNativeBarrier();
    }
}
