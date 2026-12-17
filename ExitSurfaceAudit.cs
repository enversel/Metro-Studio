using System.Collections.Generic;
using Game.Buildings;
using Game.Common;
using Game.Net;
using PathNode = Game.Pathfind.PathNode;
using Game.Tools;
using Unity.Entities;
using Unity.Collections;
using Unity.Mathematics;
using Sim = Game.Simulation;

namespace MetroStudio
{
    internal sealed partial class RoadAccessAuditSystem
    {
        // Inspect new builds without editing existing roads, lanes or utilities.
        private struct SurfaceProbe
        {
            public Entity Root, Exit, Prefab;
            public int Group, Number, Frame;
            public CoursePos Mouth, Bottom;
            public Entity TargetStreet;
            public bool PublicWalk;
            public NetCourse StreetCourse;
        }

        private const int SupplySamples = 31;
        private readonly List<SurfaceProbe> _mouths = new List<SurfaceProbe>();
        private readonly List<(Entity Root, int Group, int Next, int Remaining)> _supply
            = new List<(Entity, int, int, int)>();

        internal void CheckMouth(Entity root, Entity exit, int group, int number, Entity prefab, NetCourse course,
            Entity targetStreet, NetCourse streetCourse, bool publicWalk)
        {
            var a = course.m_StartPosition;
            var b = course.m_EndPosition;
            bool first = a.m_Position.y > b.m_Position.y;
            int frame = UnityEngine.Time.frameCount + 120;
            _mouths.Add(new SurfaceProbe
            {
                Root = root, Exit = exit, Group = group, Number = number, Frame = frame,
                Prefab = prefab, Mouth = first ? a : b, Bottom = first ? b : a,
                TargetStreet = targetStreet, StreetCourse = streetCourse, PublicWalk = publicWalk
            });
            if (number == 1) _supply.Add((root, group, frame, SupplySamples));
        }

        private void UpdateSurfaceProbes()
        {
            int now = UnityEngine.Time.frameCount;
            for (int i = _mouths.Count - 1; i >= 0; i--)
            {
                var p = _mouths[i];
                if (now < p.Frame) continue;
                _mouths.RemoveAt(i);
                if (IsMember(p.Root, p.Group) && IsMember(p.Exit, p.Group))
                    TraceMouth(p);
            }
            // Bounded window for manual cut and restore tests. UI frames are
            // not simulation ticks. Pause or zero demand can mask a change.
            for (int i = _supply.Count - 1; i >= 0; i--)
            {
                var p = _supply[i];
                if (now < p.Next) continue;
                _supply.RemoveAt(i);
                if (!IsMember(p.Root, p.Group) || !EntityManager.HasComponent<Building>(p.Root)) continue;
                if (p.Remaining == SupplySamples) LogRootMarkers(p.Root, p.Group);
                LogSupply(p.Root, p.Group, now);
                if (p.Remaining > 1) _supply.Add((p.Root, p.Group, now + 600, p.Remaining - 1));
            }
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);

        private Entity OwnerOf(Entity e) => Live(e) && EntityManager.HasComponent<Owner>(e)
            ? EntityManager.GetComponentData<Owner>(e).m_Owner : Entity.Null;

        private bool IsRoadEdge(Entity e) => Live(e) && EntityManager.HasComponent<Edge>(e)
            && EntityManager.HasComponent<Road>(e);

        private string DescribeLane(Entity e)
        {
            if (!IsLiveLane(e)) return "none";
            var owner = OwnerOf(e);
            return $"{e.Index}/owner={owner.Index}/parent={OwnerOf(owner).Index}"
                + $"/road={IsRoadEdge(owner)}/ped={EntityManager.HasComponent<PedestrianLane>(e)}";
        }

        private void TraceMouth(SurfaceProbe p)
        {
            string tag = $"Metro Studio [exit surface] group={p.Group} exit={p.Number} building={p.Exit.Index}";
            // Require the submitted prefab and BOTH endpoints. A nearby node
            // on another entrance or on a shaft leg is not sufficient.
            Entity ramp = Entity.Null, mouth = Entity.Null;
            int matches = 0;
            if (p.PublicWalk)
            {
                var query = GetEntityQuery(ComponentType.ReadOnly<MetroStationMember>(),
                    ComponentType.ReadOnly<Edge>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
                using var edges = query.ToEntityArray(Allocator.Temp);
                foreach (var e in edges)
                    if (IsMember(e, p.Group) && OwnerOf(e) == Entity.Null) MatchRamp(e);
            }
            else if (EntityManager.HasBuffer<SubNet>(p.Root))
            {
                var nets = EntityManager.GetBuffer<SubNet>(p.Root, true);
                for (int i = 0; i < nets.Length; i++) MatchRamp(nets[i].m_SubNet);
            }

            void MatchRamp(Entity e)
            {
                if (!Live(e) || !EntityManager.HasComponent<Edge>(e)
                    || !EntityManager.HasComponent<Game.Prefabs.PrefabRef>(e)
                    || EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab != p.Prefab) return;
                var d = EntityManager.GetComponentData<Edge>(e);
                if (Near(d.m_Start, p.Mouth) && LeadsToBottom(e, d.m_End)) mouth = d.m_Start;
                else if (Near(d.m_End, p.Mouth) && LeadsToBottom(e, d.m_Start)) mouth = d.m_End;
                else return;
                ramp = e;
                matches++;
            }
            // A native split can turn a single submitted ramp into a chain.
            // Trace only an unambiguous, ownerless, same-prefab station chain.
            // Never infer a join merely because another path comes close.
            bool LeadsToBottom(Entity previous, Entity node)
            {
                if (Near(node, p.Bottom)) return true;
                if (!p.PublicWalk) return false;
                for (int hop = 0; hop < 8; hop++)
                {
                    if (!Live(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
                    var links = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                    Entity next = Entity.Null, dest = Entity.Null;
                    for (int j = 0; j < links.Length; j++)
                    {
                        var e = links[j].m_Edge;
                        if (e == previous || !Live(e) || !IsMember(e, p.Group)
                            || OwnerOf(e) != Entity.Null || !EntityManager.HasComponent<Edge>(e)
                            || !EntityManager.HasComponent<Game.Prefabs.PrefabRef>(e)
                            || EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(e).m_Prefab != p.Prefab) continue;
                        var d = EntityManager.GetComponentData<Edge>(e);
                        if (d.m_Start != node && d.m_End != node) continue;
                        if (next != Entity.Null) return false;
                        next = e;
                        dest = d.m_Start == node ? d.m_End : d.m_Start;
                    }
                    if (next == Entity.Null || !Live(dest) || !EntityManager.HasComponent<Node>(dest)) return false;
                    if (Near(dest, p.Bottom)) return true;
                    if (!EntityManager.HasComponent<Node>(node) ||
                        math.distancesq(EntityManager.GetComponentData<Node>(dest).m_Position, p.Bottom.m_Position)
                        >= math.distancesq(EntityManager.GetComponentData<Node>(node).m_Position, p.Bottom.m_Position))
                        return false;
                    previous = next;
                    node = dest;
                }
                return false;
            }
            if (matches != 1)
            {
                Mod.log.Info($"{tag} planned={p.Mouth.m_Position} rampMatches={matches} result=unknown.");
                return;
            }
            var actual = EntityManager.GetComponentData<Node>(mouth).m_Position;
            var elevation = EntityManager.HasComponent<Elevation>(mouth)
                ? EntityManager.GetComponentData<Elevation>(mouth).m_Elevation : default;
            var composition = EntityManager.HasComponent<Composition>(ramp)
                ? EntityManager.GetComponentData<Composition>(ramp).m_Edge : Entity.Null;
            string flags = Live(composition) && EntityManager.HasComponent<Game.Prefabs.NetCompositionData>(composition)
                ? EntityManager.GetComponentData<Game.Prefabs.NetCompositionData>(composition).m_Flags.m_General.ToString()
                : "unknown";
            string limit = Live(p.Prefab) && EntityManager.HasComponent<Game.Prefabs.NetGeometryData>(p.Prefab)
                ? EntityManager.GetComponentData<Game.Prefabs.NetGeometryData>(p.Prefab).m_ElevationLimit.ToString()
                : "unknown";
            int external = 0, joins = 0;
            if (EntityManager.HasBuffer<ConnectedEdge>(mouth))
            {
                var edges = EntityManager.GetBuffer<ConnectedEdge>(mouth, true);
                for (int i = 0; i < edges.Length; i++)
                {
                    var e = edges[i].m_Edge;
                    if (!Live(e) || e == ramp || !EntityManager.HasComponent<Edge>(e)
                        || EntityManager.HasComponent<Owner>(e) || IsMember(e, p.Group)) continue;
                    var edge = EntityManager.GetComponentData<Edge>(e);
                    bool shared = edge.m_Start == mouth || edge.m_End == mouth;
                    float t = -1;
                    if (EntityManager.HasBuffer<ConnectedNode>(e))
                    {
                        var nodes = EntityManager.GetBuffer<ConnectedNode>(e, true);
                        for (int j = 0; j < nodes.Length; j++)
                            if (nodes[j].m_Node == mouth) t = nodes[j].m_CurvePosition;
                    }
                    external++;
                    var link = FindSideLink(ramp, e, EntityManager.GetComponentData<Edge>(ramp).m_Start == mouth);
                    if (t >= 0 && link.Side != Entity.Null) joins++;
                    Mod.log.Info($"{tag} edge={e.Index} road={IsRoadEdge(e)} sharedNode={shared} "
                        + $"connectedNodeT={t:F4} rampLane={link.Ramp.Index} sideLane={link.Side.Index} "
                        + $"externalWalkLane={link.Walk.Index}.");
                }
            }
            Mod.log.Info($"{tag} ramp={ramp.Index} node={mouth.Index} owner={OwnerOf(mouth).Index} "
                + $"planned={p.Mouth.m_Position} actual={actual} parentMesh={p.Mouth.m_ParentMesh} "
                + $"submittedElevation={p.Mouth.m_Elevation} liveElevation={elevation} "
                + $"elevationLimit={limit} composition={flags} externalEdges={external} verifiedSideLinks={joins}.");

            if (p.TargetStreet != Entity.Null) AuditStreetCourse(p, ramp, mouth);

            bool Near(Entity node, CoursePos end) => Live(node) && EntityManager.HasComponent<Node>(node)
                && math.distancesq(EntityManager.GetComponentData<Node>(node).m_Position, end.m_Position) < 1.25f * 1.25f;
        }

        private void AuditStreetCourse(SurfaceProbe p, Entity ramp, Entity mouth)
        {
            bool shared = false, targetLive = Live(p.TargetStreet), backLink = false, sideLane = false;
            Entity join = Entity.Null, end = Entity.Null;
            if (EntityManager.HasBuffer<ConnectedEdge>(mouth))
            {
                var links = EntityManager.GetBuffer<ConnectedEdge>(mouth, true);
                for (int i = 0; i < links.Length; i++)
                {
                    var edge = links[i].m_Edge;
                    if (!Live(edge) || edge == ramp || (p.PublicWalk
                        ? OwnerOf(edge) != Entity.Null || !IsMember(edge, p.Group) : OwnerOf(edge) != p.Root)
                        || !EntityManager.HasComponent<Edge>(edge)
                        || !EntityManager.HasComponent<Game.Prefabs.PrefabRef>(edge)
                        || EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(edge).m_Prefab != p.Prefab) continue;
                    var data = EntityManager.GetComponentData<Edge>(edge);
                    var other = data.m_Start == mouth ? data.m_End : data.m_End == mouth ? data.m_Start : Entity.Null;
                    if (!Live(other) || !EntityManager.HasComponent<Node>(other)) continue;
                    if (math.distancesq(EntityManager.GetComponentData<Node>(other).m_Position,
                        p.StreetCourse.m_EndPosition.m_Position) > 1.25f * 1.25f) continue;
                    shared = true;
                    join = edge;
                    end = other;
                    if (!targetLive) continue;
                    if (EntityManager.HasBuffer<ConnectedNode>(p.TargetStreet))
                    {
                        var nodes = EntityManager.GetBuffer<ConnectedNode>(p.TargetStreet, true);
                        for (int j = 0; j < nodes.Length; j++)
                            if (nodes[j].m_Node == other) backLink = true;
                    }
                    sideLane = FindSideLink(edge, p.TargetStreet, data.m_Start == other).Side != Entity.Null;
                    break;
                }
            }
            Mod.log.Info($"Metro Studio [exit course] group={p.Group} exit={p.Number} road={p.TargetStreet.Index} "
                + $"course={join.Index} end={end.Index} sharedRampNode={shared} streetLive={targetLive} "
                + $"streetBackLink={backLink} streetSideLane={sideLane}.");
        }

        // A side lane joins an exact ramp PathNode to a position along an
        // external walk lane. Strip curve position only on the latter side.
        private (Entity Ramp, Entity Side, Entity Walk) FindSideLink(Entity ramp, Entity edge, bool atStart)
        {
            if (!EntityManager.HasBuffer<SubLane>(edge) || !EntityManager.HasBuffer<SubLane>(ramp)) return default;
            var outside = EntityManager.GetBuffer<SubLane>(edge, true);
            var inside = EntityManager.GetBuffer<SubLane>(ramp, true);
            for (int i = 0; i < outside.Length; i++)
            {
                var side = outside[i].m_SubLane;
                if (!IsWalk(side, edge, true)) continue;
                var lane = EntityManager.GetComponentData<Lane>(side);
                for (int j = 0; j < inside.Length; j++)
                {
                    var source = inside[j].m_SubLane;
                    if (!IsWalk(source, ramp, false) || !EntityManager.HasComponent<EdgeLane>(source)) continue;
                    var path = EntityManager.GetComponentData<Lane>(source);
                    var delta = EntityManager.GetComponentData<EdgeLane>(source).m_EdgeDelta;
                    float end = atStart ? 0f : 1f;
                    PathNode terminal;
                    if (delta.x == end) terminal = path.m_StartNode;
                    else if (delta.y == end) terminal = path.m_EndNode;
                    else continue;
                    if (terminal.GetOwnerIndex() != ramp.Index) continue;
                    PathNode target;
                    if (terminal.Equals(lane.m_StartNode)) target = lane.m_EndNode;
                    else if (terminal.Equals(lane.m_EndNode)) target = lane.m_StartNode;
                    else continue;
                    for (int k = 0; k < outside.Length; k++)
                    {
                        var walk = outside[k].m_SubLane;
                        if (!IsWalk(walk, edge, false)) continue;
                        var other = EntityManager.GetComponentData<Lane>(walk);
                        if (target.GetOwnerIndex() == edge.Index && other.m_MiddleNode.EqualsIgnoreCurvePos(target))
                            return (source, side, walk);
                    }
                }
            }
            return default;

            bool IsWalk(Entity e, Entity owner, bool side) => IsLiveLane(e) && OwnerOf(e) == owner
                && EntityManager.HasComponent<PedestrianLane>(e)
                && ((EntityManager.GetComponentData<PedestrianLane>(e).m_Flags & PedestrianLaneFlags.SideConnection) != 0) == side;
        }

        private void LogRootMarkers(Entity root, int group)
        {
            if (!EntityManager.HasBuffer<SubNet>(root)) return;
            string tag = $"Metro Studio [exit intake] group={group} root={root.Index}";
            int power = 0, pipes = 0;
            var nets = EntityManager.GetBuffer<SubNet>(root, true);
            for (int i = 0; i < nets.Length; i++)
            {
                var n = nets[i].m_SubNet;
                if (!Live(n) || !EntityManager.HasComponent<Node>(n)
                    || !EntityManager.HasComponent<Game.Prefabs.PrefabRef>(n)) continue;
                var prefab = EntityManager.GetComponentData<Game.Prefabs.PrefabRef>(n).m_Prefab;
                if (EntityManager.HasComponent<Game.Prefabs.ElectricityConnectionData>(prefab))
                {
                    var data = EntityManager.GetComponentData<Game.Prefabs.ElectricityConnectionData>(prefab);
                    power++;
                    Mod.log.Info($"{tag} node={n.Index} voltage={data.m_Voltage} direction={data.m_Direction} capacity={data.m_Capacity}.");
                }
                if (EntityManager.HasComponent<Game.Prefabs.WaterPipeConnectionData>(prefab))
                {
                    var data = EntityManager.GetComponentData<Game.Prefabs.WaterPipeConnectionData>(prefab);
                    pipes++;
                    Mod.log.Info($"{tag} node={n.Index} freshCapacity={data.m_FreshCapacity} sewageCapacity={data.m_SewageCapacity}.");
                }
            }
            Mod.log.Info($"{tag} rootPowerMarkers={power} rootPipeMarkers={pipes}.");
        }

        private void LogSupply(Entity root, int group, int frame)
        {
            bool power = EntityManager.HasComponent<ElectricityConsumer>(root);
            bool water = EntityManager.HasComponent<WaterConsumer>(root);
            var ec = power ? EntityManager.GetComponentData<ElectricityConsumer>(root) : default;
            var wc = water ? EntityManager.GetComponentData<WaterConsumer>(root) : default;
            bool eb = EntityManager.HasComponent<Sim.ElectricityBuildingConnection>(root);
            bool wb = EntityManager.HasComponent<Sim.WaterPipeBuildingConnection>(root);
            var ee = eb ? EntityManager.GetComponentData<Sim.ElectricityBuildingConnection>(root).m_ConsumerEdge : Entity.Null;
            var we = wb ? EntityManager.GetComponentData<Sim.WaterPipeBuildingConnection>(root).m_ConsumerEdge : Entity.Null;
            string electric = Live(ee) && EntityManager.HasComponent<Sim.ElectricityFlowEdge>(ee)
                ? EntityManager.GetComponentData<Sim.ElectricityFlowEdge>(ee).m_Flow.ToString() : "n/a";
            string pipe = "n/a";
            if (Live(we) && EntityManager.HasComponent<Sim.WaterPipeEdge>(we))
            {
                var flow = EntityManager.GetComponentData<Sim.WaterPipeEdge>(we);
                pipe = $"{flow.m_FreshFlow}/{flow.m_SewageFlow}";
            }
            var road = EntityManager.GetComponentData<Building>(root).m_RoadEdge;
            Mod.log.Info($"Metro Studio [exit supply] group={group} root={root.Index} frame={frame} road={road.Index} "
                + $"electricConsumer={power} powerWanted={ec.m_WantedConsumption} powerFulfilled={ec.m_FulfilledConsumption} "
                + $"powerConnection={eb} powerEdge={ee.Index} powerFlow={electric} "
                + $"waterConsumer={water} waterWanted={wc.m_WantedConsumption} freshFulfilled={wc.m_FulfilledFresh} "
                + $"sewageFulfilled={wc.m_FulfilledSewage} pipeConnection={wb} pipeEdge={we.Index} freshSewageFlow={pipe}.");
        }
    }
}
