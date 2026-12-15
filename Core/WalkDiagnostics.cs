using System.Collections.Generic;

namespace MetroStudio.Core
{
    /// <summary>One planned pedestrian link and whether it connects.</summary>
    public sealed class WalkLink
    {
        public bool ExitLink;          // true: exit->platform, false: platform->shaft
        public int ExitNumber;         // exit links only, else 0
        public int PlatformIndex;      // index into PlatformPlan.Platforms
        public int UndergroundIndex;   // 1..4, 0 for surface
        public bool Connected;
        public string Reason = "";     // "", "unconnected", "tooFar", "noShaft"
    }

    /// <summary>Can a citizen starting at one exit reach one platform?</summary>
    public sealed class WalkReach
    {
        public int ExitNumber;
        public int PlatformIndex;
        public int UndergroundIndex;
        public bool Reachable;
    }

    /// <summary>
    /// Phase-3 pedestrian connectivity diagnosis over the planned
    /// graph: exit -> nearest platform -> shaft -> every other
    /// underground platform. Pure core, no game types, so the same
    /// result drives the overlay colours and the panel text.
    /// Surface platforms are excluded: they have street-level access
    /// and are not part of the exit/shaft network (design decision
    /// 2026-12-15). A single underground platform needs no shaft.
    /// </summary>
    public sealed class WalkDiagnostics
    {
        public List<WalkLink> Links { get; } = new List<WalkLink>();
        public List<WalkReach> Reach { get; } = new List<WalkReach>();

        public bool AllConnected
        {
            get
            {
                if (Reach.Count == 0) return false;
                foreach (var r in Reach) if (!r.Reachable) return false;
                return true;
            }
        }

        public int BrokenLinks
        {
            get
            {
                int n = 0;
                foreach (var l in Links) if (!l.Connected) n++;
                return n;
            }
        }

        public WalkLink ExitLink(int exitNumber)
        {
            foreach (var l in Links)
                if (l.ExitLink && l.ExitNumber == exitNumber) return l;
            return null;
        }

        public WalkLink ShaftLink(int platformIndex)
        {
            foreach (var l in Links)
                if (!l.ExitLink && l.PlatformIndex == platformIndex) return l;
            return null;
        }

        public static WalkDiagnostics Compute(
            PlatformPlan plan, ExitPlan exits, StationPlan station)
        {
            var result = new WalkDiagnostics();
            var platforms = plan.Platforms;
            bool needShaft = plan.UndergroundCount >= 2;

            // Graph node ids: exits 0..E-1, platforms E..E+P-1, shaft last.
            int eCount = exits.Count;
            int shaftId = eCount + platforms.Count;
            var adj = new Dictionary<int, List<int>>();
            void AddEdge(int a, int b)
            {
                if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<int>();
                if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<int>();
                la.Add(b);
                lb.Add(a);
            }

            for (int i = 0; i < eCount; i++)
            {
                var e = exits.Exits[i];
                var link = new WalkLink
                {
                    ExitLink = true,
                    ExitNumber = e.Number,
                    PlatformIndex = -1,
                };
                if (station.ExitPlatform.TryGetValue(e.Number, out int idx)
                    && idx >= 0 && idx < platforms.Count)
                {
                    link.PlatformIndex = idx;
                    link.UndergroundIndex = platforms[idx].UndergroundIndex;
                    double d = ExitPlan.NearestPlatformDistance(
                        e.X, e.Z, plan,
                        StationPlan.UndergroundLength, StationPlan.UndergroundWidth,
                        StationPlan.SurfaceLength, StationPlan.SurfaceWidth,
                        out _);
                    if (d > exits.MaxDistance)
                    {
                        link.Connected = false;
                        link.Reason = "tooFar";
                    }
                    else
                    {
                        link.Connected = true;
                        AddEdge(i, eCount + idx);
                    }
                }
                else
                {
                    link.Connected = false;
                    link.Reason = "unconnected";
                }
                result.Links.Add(link);
            }

            for (int j = 0; j < platforms.Count; j++)
            {
                var p = platforms[j];
                if (p.Surface || !needShaft) continue;
                var link = new WalkLink
                {
                    ExitLink = false,
                    PlatformIndex = j,
                    UndergroundIndex = p.UndergroundIndex,
                    Connected = station.HasShaft,
                    Reason = station.HasShaft ? "" : "noShaft",
                };
                if (link.Connected) AddEdge(eCount + j, shaftId);
                result.Links.Add(link);
            }

            for (int i = 0; i < eCount; i++)
            {
                var seen = Bfs(adj, i);
                for (int j = 0; j < platforms.Count; j++)
                {
                    if (platforms[j].Surface) continue;
                    result.Reach.Add(new WalkReach
                    {
                        ExitNumber = exits.Exits[i].Number,
                        PlatformIndex = j,
                        UndergroundIndex = platforms[j].UndergroundIndex,
                        Reachable = seen.Contains(eCount + j),
                    });
                }
            }
            return result;
        }

        private static HashSet<int> Bfs(Dictionary<int, List<int>> adj, int start)
        {
            var seen = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                if (!adj.TryGetValue(cur, out var next)) continue;
                foreach (int n in next)
                    if (seen.Add(n)) queue.Enqueue(n);
            }
            return seen;
        }

        /// <summary>
        /// Compact encoding for the UI binding:
        /// "exit:platform=0/1,platform=0/1;exit:..." using exit and
        /// underground-platform numbers. Empty when nothing to show.
        /// </summary>
        public string Encode()
        {
            if (Reach.Count == 0) return "";
            var byExit = new Dictionary<int, List<WalkReach>>();
            foreach (var r in Reach)
            {
                if (!byExit.TryGetValue(r.ExitNumber, out var list))
                    byExit[r.ExitNumber] = list = new List<WalkReach>();
                list.Add(r);
            }
            var parts = new List<string>();
            foreach (var kv in byExit)
            {
                var cells = new List<string>();
                foreach (var r in kv.Value)
                    cells.Add(r.UndergroundIndex + "=" + (r.Reachable ? "1" : "0"));
                parts.Add(kv.Key + ":" + string.Join(",", cells));
            }
            return string.Join(";", parts);
        }
    }
}
