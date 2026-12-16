using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;

namespace MetroStudio
{
    /// <summary>
    /// Short-lived observation for B/B′ only. Road access is assigned by
    /// the game; never hand-write the road edge, lanes or utility state.
    /// </summary>
    internal sealed partial class RoadAccessAuditSystem : GameSystemBase
    {
        private readonly List<(Entity Building, Entity Road, int Group, int Frame)> _pending
            = new List<(Entity, Entity, int, int)>();

        internal void CheckAfterApply(Entity building, Entity road, int group)
        {
            var actual = Log(EntityManager, building, road, group, "post-apply");
            if (actual == Entity.Null && EntityManager.HasComponent<Building>(building)
                && EntityManager.Exists(road) && EntityManager.HasBuffer<ConnectedBuilding>(road)
                && !EntityManager.HasComponent<Updated>(building))
            {
                // Ask the native system to re-evaluate after the preview
                // becomes a live building. Do not touch the shared road.
                EntityManager.AddComponent<Updated>(building);
            }
            _pending.Add((building, road, group, UnityEngine.Time.frameCount + 120));
        }

        protected override void OnUpdate()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var probe = _pending[i];
                if (UnityEngine.Time.frameCount < probe.Frame) continue;
                _pending.RemoveAt(i);
                if (!EntityManager.Exists(probe.Building)
                    || EntityManager.HasComponent<Deleted>(probe.Building)
                    || !EntityManager.HasComponent<MetroStationMember>(probe.Building)
                    || EntityManager.GetComponentData<MetroStationMember>(probe.Building).GroupId != probe.Group)
                    continue;
                Log(EntityManager, probe.Building, probe.Road, probe.Group, "settled");
            }
        }

        internal static Entity Log(EntityManager em, Entity building, Entity expected, int group, string phase)
        {
            bool hasBuilding = em.HasComponent<Building>(building);
            var data = hasBuilding ? em.GetComponentData<Building>(building) : default;
            var road = data.m_RoadEdge;
            bool live = road != Entity.Null && em.Exists(road) && em.HasComponent<Edge>(road)
                && !em.HasComponent<Deleted>(road) && !em.HasComponent<Temp>(road);
            bool backLink = false;
            if (live && em.HasBuffer<ConnectedBuilding>(road))
            {
                var connected = em.GetBuffer<ConnectedBuilding>(road, true);
                for (int i = 0; i < connected.Length && !backLink; i++)
                    backLink = connected[i].m_Building == building;
            }
            Mod.log.Info($"Metro Studio [road probe] {phase} group={group} building={building.Index} "
                + $"hasBuilding={hasBuilding} expected={expected.Index}:{expected.Version} "
                + $"road={road.Index}:{road.Version} live={live} match={live && road == expected} "
                + $"backLink={backLink} curve={data.m_CurvePosition:F3}.");
            return road;
        }
    }
}
