using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Notifications;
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
        private readonly List<(Entity Building, Entity Road, int Group, int Frame, int Exit)> _pending
            = new List<(Entity, Entity, int, int, int)>();

        private readonly List<(Entity Root, Entity Platform, int Group, int Floor, int Frame)> _splitPending
            = new List<(Entity, Entity, int, int, int)>();

        internal void CheckSplitAfterApply(Entity root, Entity platform, int group, int floor)
            => _splitPending.Add((root, platform, group, floor, UnityEngine.Time.frameCount + 120));

        internal void CheckAfterApply(Entity building, Entity road, int group, int exit = 0)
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
            _pending.Add((building, road, group, UnityEngine.Time.frameCount + 120, exit));
        }

        protected override void OnUpdate()
        {
            AuditStreetLinks();
            UpdateSurfaceProbes();
            for (int i = _splitPending.Count - 1; i >= 0; i--)
            {
                var probe = _splitPending[i];
                if (UnityEngine.Time.frameCount < probe.Frame) continue;
                _splitPending.RemoveAt(i);
                if (IsMember(probe.Root, probe.Group) && IsMember(probe.Platform, probe.Group))
                    LogSplitLanes(probe.Root, probe.Platform, probe.Group, probe.Floor);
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
                if (probe.Exit > 0) LogExitAccess(probe.Building, probe.Group, probe.Exit);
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

        private void LogExitAccess(Entity exit, int group, int number)
        {
            int markers = 0, linked = 0, street = 0;
            if (EntityManager.HasBuffer<Game.Objects.SubObject>(exit))
            {
                var children = EntityManager.GetBuffer<Game.Objects.SubObject>(exit, true);
                for (int i = 0; i < children.Length; i++)
                {
                    var child = children[i].m_SubObject;
                    if (!EntityManager.HasComponent<Game.Objects.SpawnLocation>(child)) continue;
                    var marker = EntityManager.GetComponentData<Game.Objects.SpawnLocation>(child);
                    var position = EntityManager.HasComponent<Game.Objects.Transform>(child)
                        ? EntityManager.GetComponentData<Game.Objects.Transform>(child).m_Position.ToString() : "unknown";
                    Mod.log.Info($"Metro Studio [exit marker] group={group} exit={number} marker={child.Index} at={position} "
                        + $"lane1={DescribeLane(marker.m_ConnectedLane1)} lane2={DescribeLane(marker.m_ConnectedLane2)}.");
                    markers++;
                    if (IsLiveLane(marker.m_ConnectedLane1) || IsLiveLane(marker.m_ConnectedLane2)) linked++;
                    if (OnRoad(marker.m_ConnectedLane1) || OnRoad(marker.m_ConnectedLane2)) street++;
                }
            }
            Mod.log.Info($"Metro Studio [exit marker] settled group={group} exit={number} "
                + $"markers={markers} withLane={linked} directlyOnRoad={street}.");

            bool OnRoad(Entity lane)
                => IsLiveLane(lane) && IsRoadEdge(OwnerOf(lane));
        }

        private void LogSplitLanes(Entity root, Entity platform, int group, int floor)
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
                        if (floor > 0) LogMarker(root, marker, floor, group);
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
            string label = floor == 0 ? "split B1" : "shaft C2";
            Mod.log.Info($"Metro Studio [{label}] settled group={group} floor={floor} "
                + $"entranceMarkers={streetMarkers.Count} withLane={streetLinked} "
                + $"platformMarkersOnRoot={platformOnRoot} insideWalkLinks={insideLinks} "
                + $"stops={stops} stopAccess={stopAccess}.");
            if (floor > 0)
            {
                LogWarningTargets(platform, group, floor);
                if (floor == 1) LogWarningTargets(root, group, 0);
            }
        }

        private void LogMarker(Entity root, Entity entity, int floor, int group)
        {
            var marker = EntityManager.GetComponentData<Game.Objects.SpawnLocation>(entity);
            string Describe(Entity lane)
            {
                if (!IsLiveLane(lane) || !EntityManager.HasComponent<Owner>(lane)) return "none";
                var owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
                if (EntityManager.HasComponent<Road>(owner)) return $"street:{owner.Index}";
                if (owner == root) return $"inside:{owner.Index}";
                if (EntityManager.HasComponent<Owner>(owner)
                    && EntityManager.GetComponentData<Owner>(owner).m_Owner == root)
                    return $"owned-network:{owner.Index}";
                return $"other:{owner.Index}";
            }
            Mod.log.Info($"Metro Studio [shaft C2] marker group={group} floor={floor} "
                + $"entity={entity.Index} walkGroup={marker.m_GroupIndex} "
                + $"lane1={Describe(marker.m_ConnectedLane1)} lane2={Describe(marker.m_ConnectedLane2)}.");
        }

        private void LogWarningTargets(Entity owner, int group, int floor)
        {
            if (!EntityManager.HasBuffer<IconElement>(owner)) return;
            var icons = EntityManager.GetBuffer<IconElement>(owner, true);
            var prefabs = World.GetOrCreateSystemManaged<Game.Prefabs.PrefabSystem>();
            for (int i = 0; i < icons.Length; i++)
            {
                var icon = icons[i].m_Icon;
                if (!EntityManager.HasComponent<Game.Prefabs.PrefabRef>(icon)
                    || !EntityManager.HasComponent<Game.Common.Target>(icon)) continue;
                var prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(icon).m_Prefab;
                string name = prefabs.TryGetPrefab<Game.Prefabs.PrefabBase>(prefab, out var asset) && asset != null
                    ? asset.name : prefab.Index.ToString();
                var target = EntityManager.GetComponentData<Game.Common.Target>(icon).m_Target;
                Mod.log.Info($"Metro Studio [shaft C2] icon group={group} floor={floor} "
                    + $"owner={owner.Index} icon='{name}' target={target.Index}.");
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
