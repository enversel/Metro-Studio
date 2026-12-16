using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// Post-build pedestrian diagnosis: rebuilds the walk graph from
    /// the live network (our tagged pedestrian edges plus the
    /// internal SubNet edges of the tagged station buildings, which
    /// carry the exit slope and platform access) and checks whether
    /// every exit access point can reach every platform access point.
    ///
    /// Recomputed about every two seconds while the panel is open so
    /// it settles after Apply and reacts if the player bulldozes a
    /// piece. Results land in BuilderState for the overlay (green /
    /// red links) and the panel text. Structure only was informed by
    /// StairBuilder's guide overlay (no licence; nothing copied).
    /// </summary>
    public sealed partial class WalkDiagnosticSystem : GameSystemBase
    {
        // Access points are design coordinates; the materialised
        // node may sit a few metres away after net snapping.
        private const float NodeMatchRadius = 14f;
        private int _lastCheckFrame = -1000;
        private int _errorCount;

        [Preserve]
        protected override void OnUpdate()
        {
            if (!BuilderState.PanelOpen || BuilderState.BuiltGroupId == 0
                || BuilderState.BuiltExits.Count == 0)
                return;
            int frame = UnityEngine.Time.frameCount;
            if (frame - _lastCheckFrame < 120) return;
            _lastCheckFrame = frame;
            try { Diagnose(); }
            catch (Exception e)
            {
                if (_errorCount++ < 5)
                    Mod.log.Error(e, "Metro Studio: walk diagnosis failed");
            }
        }

        private void Diagnose()
        {
            int group = BuilderState.BuiltGroupId;
            var adjacency = new Dictionary<Entity, List<Entity>>();
            var nodePos = new Dictionary<Entity, float3>();
            var seenEdges = new HashSet<Entity>();
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();

            void AddEdge(Entity edge)
            {
                if (edge == Entity.Null || !seenEdges.Add(edge)) return;
                if (!EntityManager.Exists(edge)
                    || EntityManager.HasComponent<Deleted>(edge)
                    || !EntityManager.HasComponent<Edge>(edge)
                    || !EntityManager.HasComponent<PrefabRef>(edge)) return;
                var prefabEntity = EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab;
                // Do not let subway rails (including building subnets)
                // stand in for a citizen-accessible walkway.
                if (!prefabs.TryGetPrefab<PrefabBase>(prefabEntity, out var prefab)
                    || prefab == null || prefab.name != "Invisible Pedestrian Path") return;
                var e = EntityManager.GetComponentData<Edge>(edge);
                if (e.m_Start == Entity.Null || e.m_End == Entity.Null) return;
                Link(adjacency, e.m_Start, e.m_End);
                if (EntityManager.HasComponent<Curve>(edge))
                {
                    var bezier = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
                    nodePos[e.m_Start] = bezier.a;
                    nodePos[e.m_End] = bezier.d;
                }
            }

            var query = GetEntityQuery(
                ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            using (var members = query.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < members.Length; i++)
                {
                    var m = members[i];
                    if (EntityManager.GetComponentData<MetroStationMember>(m).GroupId != group)
                        continue;
                    if (EntityManager.HasComponent<Edge>(m))
                        AddEdge(m);
                    // Internal building nets (exit slope, platform
                    // pedestrian paths) hang off the building entity.
                    if (EntityManager.HasBuffer<Game.Net.SubNet>(m))
                    {
                        var subNets = EntityManager.GetBuffer<Game.Net.SubNet>(m, true);
                        for (int k = 0; k < subNets.Length; k++)
                            AddEdge(subNets[k].m_SubNet);
                    }
                }
            }

            Entity NearestNode(BuilderState.BuiltAccess access)
            {
                var target = new float3(access.X, access.Y, access.Z);
                Entity best = Entity.Null;
                float bestDist = NodeMatchRadius;
                foreach (var kv in nodePos)
                {
                    float d = math.distance(kv.Value, target);
                    if (d < bestDist) { bestDist = d; best = kv.Key; }
                }
                return best;
            }

            var exitNodes = new List<Entity>();
            foreach (var e in BuilderState.BuiltExits) exitNodes.Add(NearestNode(e));
            var platformNodes = new List<Entity>();
            foreach (var p in BuilderState.BuiltPlatforms) platformNodes.Add(NearestNode(p));
            var shaftNodes = new List<Entity>();
            foreach (var p in BuilderState.BuiltPlatforms)
            {
                shaftNodes.Add(NearestNode(new BuilderState.BuiltAccess
                {
                    X = BuilderState.BuiltShaftX,
                    Y = p.Y,
                    Z = BuilderState.BuiltShaftZ,
                }));
            }

            // Reachability per exit over the actual graph.
            var parts = new List<string>();
            var reachByExit = new List<HashSet<Entity>>();
            for (int i = 0; i < BuilderState.BuiltExits.Count; i++)
            {
                var seen = Bfs(adjacency, exitNodes[i]);
                reachByExit.Add(seen);
                var cells = new List<string>();
                for (int j = 0; j < BuilderState.BuiltPlatforms.Count; j++)
                {
                    bool ok = platformNodes[j] != Entity.Null
                        && seen.Contains(platformNodes[j]);
                    cells.Add(BuilderState.BuiltPlatforms[j].Number
                        + "=" + (ok ? "1" : "0"));
                }
                parts.Add(BuilderState.BuiltExits[i].Number
                    + ":" + string.Join(",", cells));
            }
            BuilderState.BuiltDiagText = string.Join(";", parts);

            // Draw links: exit -> its platform, platform -> shaft.
            BuilderState.BuiltLinks.Clear();
            for (int i = 0; i < BuilderState.BuiltExits.Count; i++)
            {
                var e = BuilderState.BuiltExits[i];
                int target = -1;
                for (int j = 0; j < BuilderState.BuiltPlatforms.Count; j++)
                    if (BuilderState.BuiltPlatforms[j].Number == e.TargetPlatform)
                        target = j;
                if (target < 0) continue;
                var p = BuilderState.BuiltPlatforms[target];
                BuilderState.BuiltLinks.Add(new BuilderState.BuiltLinkDraw
                {
                    FromX = e.X, FromY = e.Y, FromZ = e.Z,
                    ToX = p.X, ToY = p.Y, ToZ = p.Z,
                    Connected = platformNodes[target] != Entity.Null
                        && reachByExit[i].Contains(platformNodes[target]),
                });
            }
            if (BuilderState.BuiltHasShaft
                && BuilderState.BuiltPlatforms.Count >= 2)
            {
                // A platform-shaft link counts as connected when the
                // platform node reaches the shaft node at its level.
                for (int j = 0; j < BuilderState.BuiltPlatforms.Count; j++)
                {
                    var p = BuilderState.BuiltPlatforms[j];
                    var seen = Bfs(adjacency, platformNodes[j]);
                    BuilderState.BuiltLinks.Add(new BuilderState.BuiltLinkDraw
                    {
                        FromX = p.X, FromY = p.Y, FromZ = p.Z,
                        ToX = BuilderState.BuiltShaftX, ToY = p.Y,
                        ToZ = BuilderState.BuiltShaftZ,
                        Connected = shaftNodes[j] != Entity.Null
                            && seen.Contains(shaftNodes[j]),
                    });
                }
            }
        }

        private static void Link(
            Dictionary<Entity, List<Entity>> adjacency, Entity a, Entity b)
        {
            if (!adjacency.TryGetValue(a, out var la))
                adjacency[a] = la = new List<Entity>();
            if (!adjacency.TryGetValue(b, out var lb))
                adjacency[b] = lb = new List<Entity>();
            la.Add(b);
            lb.Add(a);
        }

        private static HashSet<Entity> Bfs(
            Dictionary<Entity, List<Entity>> adjacency, Entity start)
        {
            var seen = new HashSet<Entity>();
            if (start == Entity.Null) return seen;
            seen.Add(start);
            var queue = new Queue<Entity>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!adjacency.TryGetValue(cur, out var next)) continue;
                foreach (var n in next)
                    if (seen.Add(n)) queue.Enqueue(n);
            }
            return seen;
        }
    }
}
