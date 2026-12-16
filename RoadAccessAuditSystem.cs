using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Routes;
using Game.Tools;
using Unity.Entities;

namespace MetroStudio
{
    /// <summary>
    /// Short-lived observation for the B1 probes. Road access is assigned by
    /// the game; never hand-write the road edge, lanes or utility state.
    /// </summary>
    internal sealed partial class RoadAccessAuditSystem : GameSystemBase
    {
        private readonly List<(Entity Building, Entity Road, int Group, int Frame)> _pending
            = new List<(Entity, Entity, int, int)>();

        private readonly List<(Entity Root, Entity Platform, int Group, int Frame)> _splitPending
            = new List<(Entity, Entity, int, int)>();

        internal void CheckSplitAfterApply(Entity root, Entity platform, int group)
            => _splitPending.Add((root, platform, group, UnityEngine.Time.frameCount + 120));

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
            for (int i = _splitPending.Count - 1; i >= 0; i--)
            {
                var probe = _splitPending[i];
                if (UnityEngine.Time.frameCount < probe.Frame) continue;
                _splitPending.RemoveAt(i);
                if (IsMember(probe.Root, probe.Group) && IsMember(probe.Platform, probe.Group))
                    LogSplitLanes(probe.Root, probe.Platform, probe.Group);
            }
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

        private bool IsMember(Entity entity, int group)
            => entity != Entity.Null && EntityManager.Exists(entity)
                && !EntityManager.HasComponent<Deleted>(entity)
                && EntityManager.HasComponent<MetroStationMember>(entity)
                && EntityManager.GetComponentData<MetroStationMember>(entity).GroupId == group;

        private bool IsLiveLane(Entity entity)
            => entity != Entity.Null && EntityManager.Exists(entity)
                && EntityManager.HasComponent<Lane>(entity)
                && !EntityManager.HasComponent<Deleted>(entity)
                && !EntityManager.HasComponent<Temp>(entity);

        private void LogSplitLanes(Entity root, Entity platform, int group)
        {
            var streetMarkers = new HashSet<int>();
            var platformMarkers = new HashSet<int>();
            int platformOnRoot = 0;
            int streetLinked = 0;
            if (EntityManager.HasBuffer<SpawnLocationElement>(root))
            {
                var entries = EntityManager.GetBuffer<SpawnLocationElement>(root, true);
                for (int i = 0; i < entries.Length; i++)
                {
                    if (entries[i].m_Type != SpawnLocationType.SpawnLocation) continue;
                    var marker = entries[i].m_SpawnLocation;
                    if (!EntityManager.HasComponent<Game.Objects.SpawnLocation>(marker)
                        || !EntityManager.HasComponent<Owner>(marker)) continue;
                    var owner = EntityManager.GetComponentData<Owner>(marker).m_Owner;
                    if (owner == platform)
                    {
                        if (platformMarkers.Add(marker.Index)) platformOnRoot++;
                    }
                    else if (owner == root && streetMarkers.Add(marker.Index))
                    {
                        var spawn = EntityManager.GetComponentData<Game.Objects.SpawnLocation>(marker);
                        if (IsLiveLane(spawn.m_ConnectedLane1) || IsLiveLane(spawn.m_ConnectedLane2))
                            streetLinked++;
                    }
                }
            }

            int insideLinks = 0;
            if (EntityManager.HasBuffer<SubLane>(root))
            {
                var lanes = EntityManager.GetBuffer<SubLane>(root, true);
                for (int i = 0; i < lanes.Length; i++)
                {
                    var e = lanes[i].m_SubLane;
                    if (!IsLiveLane(e) || !EntityManager.HasComponent<ConnectionLane>(e)) continue;
                    var flags = EntityManager.GetComponentData<ConnectionLane>(e).m_Flags;
                    var mask = ConnectionLaneFlags.Pedestrian | ConnectionLaneFlags.Inside;
                    if ((flags & mask) != mask) continue;
                    var lane = EntityManager.GetComponentData<Lane>(e);
                    int a = lane.m_StartNode.GetOwnerIndex();
                    int b = lane.m_EndNode.GetOwnerIndex();
                    if ((streetMarkers.Contains(a) && platformMarkers.Contains(b))
                        || (streetMarkers.Contains(b) && platformMarkers.Contains(a)))
                        insideLinks++;
                }
            }

            int stops = 0;
            int stopAccess = 0;
            if (EntityManager.HasBuffer<Game.Objects.SubObject>(platform))
            {
                var children = EntityManager.GetBuffer<Game.Objects.SubObject>(platform, true);
                for (int i = 0; i < children.Length; i++)
                {
                    var child = children[i].m_SubObject;
                    if (!EntityManager.HasComponent<TransportStop>(child)) continue;
                    stops++;
                    if (EntityManager.HasComponent<AccessLane>(child)
                        && IsLiveLane(EntityManager.GetComponentData<AccessLane>(child).m_Lane))
                        stopAccess++;
                }
            }
            Mod.log.Info($"Metro Studio [split B1] settled group={group} "
                + $"entranceMarkers={streetMarkers.Count} withLane={streetLinked} "
                + $"platformMarkersOnRoot={platformOnRoot} insideWalkLinks={insideLinks} "
                + $"stops={stops} stopAccess={stopAccess}.");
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
