using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;

namespace MetroStudio
{
    // Older game versions only schedule their water-building job for water
    // facilities or for a building already enrolled in that job. Request
    // enrollment only for the new core, after verifying an owned wet port.
    // The native graph job, not Metro Studio, creates the consumer flow edge.
    public sealed partial class DirectWaterRegistrationSystem : GameSystemBase
    {
        private readonly List<(Entity Root, Entity Port)> _pending = new List<(Entity, Entity)>();
        private readonly List<Entity> _verify = new List<Entity>();

        internal void Register(Entity root, Entity port) => _pending.Add((root, port));

        protected override void OnUpdate()
        {
            foreach (var item in _pending)
            {
                var root = item.Root;
                var port = item.Port;
                if (!Live(root) || !Live(port) || !EntityManager.HasComponent<WaterConsumer>(root)
                    || !EntityManager.HasComponent<Node>(port)
                    || !EntityManager.HasComponent<Owner>(port)
                    || EntityManager.GetComponentData<Owner>(port).m_Owner != root
                    || !EntityManager.HasBuffer<Game.Net.SubNet>(root)
                    || !EntityManager.HasBuffer<ConnectedEdge>(port))
                    continue;
                bool owned = false;
                foreach (var subnet in EntityManager.GetBuffer<Game.Net.SubNet>(root, true))
                    owned |= subnet.m_SubNet == port;
                bool plumbed = false;
                foreach (var edge in EntityManager.GetBuffer<ConnectedEdge>(port, true))
                    plumbed |= Live(edge.m_Edge) && EntityManager.HasComponent<Game.Net.WaterPipeConnection>(edge.m_Edge);
                if (!owned || !plumbed) continue;

                if (!EntityManager.HasComponent<WaterPipeBuildingConnection>(root))
                    EntityManager.AddComponentData(root, default(WaterPipeBuildingConnection));
                if (!EntityManager.HasComponent<Updated>(root)) EntityManager.AddComponent<Updated>(root);
                _verify.Add(root);
            }
            _pending.Clear();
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
