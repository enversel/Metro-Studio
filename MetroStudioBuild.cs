using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using MetroStudio.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    /// <summary>
    /// Phase-4 confirm/build, as a partial of the placement tool
    /// because only the active tool's applyMode can apply temporaries.
    ///
    /// Flow (frame-stepped): emit CreationDefinitions for platforms,
    /// exits and pedestrian-path net courses -> wait for the game to
    /// materialise Temp entities -> tag them as station members ->
    /// applyMode = Apply for one frame -> count survivors, write the
    /// receipt entity, report.
    ///
    /// Prefabs (survey re-read 2026-12-15): SubwayStation01 is the
    /// vanilla UNDERGROUND station -- entrance building at its
    /// origin, double track + island stops built in at y=-20,
    /// pedestrian slope to y=-6.3. Underground platforms use the
    /// Modular Transport Station [Subway Freedom] dependency
    /// assets (FreedomSubwayStraitPlatformLevel20/30/40/50,
    /// editor-baked depth platforms, origin at ground level),
    /// mapped to the nearest available depth; if that mod is
    /// missing they fall back to the pruned clones from
    /// StationClonePrefabSystem, then to vanilla SubwayStation01.
    /// Exits use the pruned entrance clone. Surface platform
    /// SubwayStation02, connections Invisible Pedestrian Path.
    /// Anarchy is a hard dependency, so overlap errors are logged but
    /// do not block Apply in this first version.
    /// </summary>
    public sealed partial class MetroStudioToolSystem
    {
        private enum BuildStep { Idle, Materializing, Applying, Settling }

        private BuildStep _buildStep = BuildStep.Idle;
        private int _buildFrame;
        private int _groupId;
        private readonly List<Entity> _definitions = new List<Entity>();
        private readonly Dictionary<string, Entity> _prefabCache =
            new Dictionary<string, Entity>();
        private EntityQuery _tempQuery;
        private bool _tempQueryReady;
        private int _emittedPedSegments;
        private int _emittedObjects;
        // Per-build platform resolution: which platforms got a
        // Freedom dependency asset, and the depth actually built
        // (mapped to -20/-30/-40/-50, may differ from the plan).
        // Connections, shaft levels and the walk-diagnosis
        // snapshot must all use the built depth, not the planned.
        private readonly HashSet<PlatformRecord> _freedomPlatforms =
            new HashSet<PlatformRecord>();
        private readonly Dictionary<PlatformRecord, double> _builtDepths =
            new Dictionary<PlatformRecord, double>();
        private readonly HashSet<string> _missingFreedom =
            new HashSet<string>();

        private const float PedPieceLength = 40f;
        // Platform walking level relative to track depth:
        // SubwayStation01 pedestrian spawn points sit at y=-19 with
        // the track at y=-20, i.e. 1 m above track level.
        private const float PlatformWalkOffset = 1f;
        // Platform clone (from SubwayStationElevated01) track
        // height above its origin; vanilla fallback track depth.
        private const float PlatformTrackLocalY = 10f;
        private const float UndergroundTrackDepth = -20f;
        // Bottom of SubwayStation01's internal pedestrian slope.
        private const float ExitWalkOffset = -6.3f;
        // Modular Transport Station [Subway Freedom] platform
        // assets exist only at these depths (note the asset
        // name's "Strait" spelling is the author's).
        private static readonly int[] FreedomDepths = { -20, -30, -40, -50 };

        private static int NearestFreedomDepth(double depth)
        {
            int best = FreedomDepths[0];
            foreach (int d in FreedomDepths)
                if (Math.Abs(depth - d) < Math.Abs(depth - best))
                    best = d;
            return best;
        }

        private static string FreedomPlatformName(int depth)
            => "FreedomSubwayStraitPlatformLevel" + (-depth);

        /// <summary>Depth the platform was actually built at.</summary>
        private double BuiltDepth(PlatformRecord p)
            => _builtDepths.TryGetValue(p, out double d) ? d : p.Depth;

        /// <summary>Called from OnUpdate while panel open on phase 3/4.</summary>
        private void UpdateBuild()
        {
            int frame = UnityEngine.Time.frameCount;
            switch (_buildStep)
            {
                case BuildStep.Idle:
                    applyMode = ApplyMode.None;
                    if (BuilderState.BuildRequested)
                    {
                        BuilderState.BuildRequested = false;
                        StartBuild(frame);
                    }
                    break;
                case BuildStep.Materializing:
                    applyMode = ApplyMode.None;
                    if (frame - _buildFrame >= 6)
                    {
                        int tagged = TagTemporaries();
                        Mod.log.Info($"Metro Studio: build group {_groupId}, "
                            + $"{tagged} temporaries tagged, allowApply={GetAllowApply()}.");
                        _buildStep = BuildStep.Applying;
                        _buildFrame = frame;
                    }
                    break;
                case BuildStep.Applying:
                    applyMode = ApplyMode.Apply;
                    _buildStep = BuildStep.Settling;
                    _buildFrame = frame;
                    break;
                case BuildStep.Settling:
                    applyMode = ApplyMode.None;
                    if (frame - _buildFrame >= 12)
                        FinishBuild();
                    break;
            }
        }

        private void StartBuild(int frame)
        {
            var station = BuilderState.Station;
            if (!station.IsValid)
            {
                BuilderState.BuildStatus = "invalid";
                Mod.log.Warn("Metro Studio: build refused, plan invalid.");
                return;
            }
            _groupId = (int)(DateTime.UtcNow.Ticks & 0x7fffffff);
            _definitions.Clear();
            BuilderState.Building = true;
            BuilderState.BuildDone = false;
            BuilderState.BuildStatus = "building";

            var clones = World.GetOrCreateSystemManaged<StationClonePrefabSystem>();
            int objects = 0, nets = 0;
            _emittedPedSegments = 0;
            _emittedObjects = 0;
            _freedomPlatforms.Clear();
            _builtDepths.Clear();
            foreach (var p in BuilderState.Plan.Platforms)
            {
                Entity prefab;
                float trackLocalY = PlatformTrackLocalY;
                // Freedom asset / depth clone: body pre-shifted
                // inside the prefab, origin at ground level (no
                // lot pit). Legacy clone / vanilla fallback:
                // origin sunk so the built-in track lands on the
                // planned depth.
                bool depthClone = false;
                if (p.Surface)
                    prefab = FindPrefab("SubwayStation02");
                else if ((prefab = FindFreedomPlatform(p)) != Entity.Null)
                    depthClone = true;
                else if ((prefab = clones.PlatformPrefabForDepth(p.Depth))
                    != Entity.Null)
                    depthClone = true;
                else if (clones.IsReady(clones.PlatformPrefab))
                    prefab = clones.PlatformPrefab;
                else
                {
                    Mod.log.Warn("Metro Studio: platform clone not ready, "
                        + "falling back to vanilla SubwayStation01.");
                    prefab = FindPrefab("SubwayStation01");
                    trackLocalY = UndergroundTrackDepth;
                }
                if (prefab == Entity.Null) continue;
                // Surface station (SubwayStation02: bounds y 0..11.8,
                // track at local y=0, survey 2026-12-15) must sit on
                // the terrain at its centre. The planned GroundY is
                // the cursor raycast height, which can be a road-edge
                // or slope height and left the station half-buried;
                // re-sample the terrain here and trust that instead.
                double groundY = p.GroundY;
                if (p.Surface)
                {
                    float sampled = SampleTerrainY((float)p.X, (float)p.Z);
                    Mod.log.Info("Metro Studio: surface platform height "
                        + $"planned={p.GroundY:F2} terrain={sampled:F2}, "
                        + "using terrain.");
                    groundY = sampled;
                }
                double originOffset = p.Surface || depthClone
                    ? 0 : p.Depth - trackLocalY;
                var pos = new float3((float)p.X,
                    (float)(groundY + originOffset), (float)p.Z);
                EmitObject(prefab, pos, (float)p.AngleDeg,
                    (float)originOffset);
                objects++;
            }
            foreach (var e in BuilderState.Exits.Exits)
            {
                Entity prefab;
                if (clones.IsReady(clones.ExitPrefab))
                    prefab = clones.ExitPrefab;
                else
                {
                    Mod.log.Warn("Metro Studio: exit clone not ready, "
                        + "falling back to vanilla SubwayStation01.");
                    prefab = FindPrefab("SubwayStation01");
                }
                if (prefab == Entity.Null) continue;
                EmitObject(prefab,
                    new float3((float)e.X, (float)e.GroundY, (float)e.Z),
                    (float)e.AngleDeg, 0f);
                objects++;
            }

            var path = FindPrefab("Invisible Pedestrian Path");
            if (path != Entity.Null)
            {
                nets += EmitConnections(path, station);
            }
            else
            {
                Mod.log.Warn("Metro Studio: Invisible Pedestrian Path prefab not found; "
                    + "station built without pedestrian connections.");
            }

            _emittedObjects = objects;
            _emittedPedSegments = nets;
            Mod.log.Info($"Metro Studio: build emitted {objects} objects, "
                + $"{nets} pedestrian segments (group {_groupId}). "
                + "Pedestrian paths use Invisible Pedestrian Path, so "
                + "they are not visible in game by design.");
            _buildStep = BuildStep.Materializing;
            _buildFrame = frame;
        }

        /// <summary>
        /// Exit -> nearest platform, and platform -> shaft -> platform
        /// (only when 2+ platforms: a single platform needs no shaft).
        /// Each link is a straight sloped course split into pieces.
        /// </summary>
        private int EmitConnections(Entity path, StationPlan station)
        {
            int count = 0;
            var platforms = BuilderState.Plan.Platforms;

            foreach (var e in BuilderState.Exits.Exits)
            {
                if (!station.ExitPlatform.TryGetValue(e.Number, out int idx)
                    || idx < 0 || idx >= platforms.Count) continue;
                var p = platforms[idx];
                // Bottom of the exit clone's internal slope,
                // local (-9.2, -6.3, 0) in the survey.
                var from = LocalToWorld(e.X, e.Z, e.AngleDeg,
                    -9.2f, (float)e.GroundY + ExitWalkOffset, 0f);
                var to = PlatformWalkPoint(p);
                count += EmitPath(path, from, to);
            }

            if (BuilderState.Plan.UndergroundCount >= 2 && station.HasShaft)
            {
                var shaftLevels = new List<float3>();
                foreach (var p in platforms)
                {
                    if (p.Surface) continue;
                    var shaftPoint = new float3((float)station.Shaft.X,
                        (float)(p.GroundY + BuiltDepth(p)) + PlatformWalkOffset,
                        (float)station.Shaft.Z);
                    shaftLevels.Add(shaftPoint);
                    count += EmitPath(path, PlatformWalkPoint(p), shaftPoint);
                }
                // Vertical shaft: connect consecutive levels, else
                // each platform reaches only its own shaft point and
                // transfer between levels is impossible (diagnosis
                // showed every exit reaching exactly one platform).
                shaftLevels.Sort((a, b) => b.y.CompareTo(a.y));
                for (int i = 0; i + 1 < shaftLevels.Count; i++)
                    count += EmitPath(path, shaftLevels[i], shaftLevels[i + 1]);
            }
            return count;
        }

        // Platform walk point. Clone: access point local
        // (-9.26, 11, -2.65) in the survey (track at local y=10,
        // platform level +1). Freedom dependency asset: internal
        // access location unknown, so estimate the platform
        // centre at built depth +1; the invisible path endpoint
        // just needs to land on the platform's pedestrian area.
        // If citizens do not board, this estimate is the first
        // thing to measure in game (see build log asset names).
        private float3 PlatformWalkPoint(PlatformRecord p)
            => _freedomPlatforms.Contains(p)
                ? LocalToWorld(p.X, p.Z, p.AngleDeg, 0f,
                    (float)(p.GroundY + BuiltDepth(p)) + PlatformWalkOffset, 0f)
                : LocalToWorld(p.X, p.Z, p.AngleDeg, -9.26f,
                    (float)(p.GroundY + BuiltDepth(p)) + PlatformWalkOffset, -2.65f);

        /// <summary>Local offset rotated by the placement angle (RotateY).</summary>
        private static float3 LocalToWorld(double x, double z,
            double angleDeg, float localX, float y, float localZ)
        {
            double rad = angleDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            return new float3(
                (float)(x + localX * cos + localZ * sin), y,
                (float)(z - localX * sin + localZ * cos));
        }

        private void EmitObject(Entity prefab, float3 position,
            float angleDeg, float elevation)
        {
            var rotation = quaternion.RotateY(math.radians(angleDeg));
            var def = EntityManager.CreateEntity();
            _definitions.Add(def);
            EntityManager.AddComponentData(def, new CreationDefinition
            {
                m_Prefab = prefab,
                m_RandomSeed = _groupId,
            });
            EntityManager.AddComponent<Updated>(def);
            EntityManager.AddComponentData(def, new ObjectDefinition
            {
                m_Position = position,
                m_LocalPosition = position,
                m_Rotation = rotation,
                m_LocalRotation = rotation,
                m_Scale = new float3(1f),
                m_Intensity = 1f,
                m_Age = 0.425f,
                m_Probability = 100,
                m_PrefabSubIndex = -1,
                m_ParentMesh = -1,
                m_Elevation = elevation,
            });
        }

        /// <summary>Straight pedestrian course, split so no piece is long.</summary>
        private int EmitPath(Entity prefab, float3 from, float3 to)
        {
            float length = math.distance(from, to);
            if (length < 2f) return 0;
            int pieces = Math.Max(1, (int)Math.Ceiling(length / PedPieceLength));
            for (int i = 0; i < pieces; i++)
            {
                float3 a = math.lerp(from, to, (float)i / pieces);
                float3 b = math.lerp(from, to, (float)(i + 1) / pieces);
                EmitPathPiece(prefab, a, b);
            }
            return pieces;
        }

        private void EmitPathPiece(Entity prefab, float3 a, float3 b)
        {
            var curve = new Bezier4x3(a,
                math.lerp(a, b, 1f / 3f), math.lerp(a, b, 2f / 3f), b);
            var def = EntityManager.CreateEntity();
            _definitions.Add(def);
            EntityManager.AddComponentData(def, new CreationDefinition
            {
                m_Prefab = prefab,
                m_RandomSeed = _groupId,
            });
            EntityManager.AddComponent<Updated>(def);
            // Underground pieces are tunnel composition so the game
            // does not re-fit them to the terrain.
            bool underground = a.y < -1f && b.y < -1f;
            if (underground)
                EntityManager.AddComponentData(def, new Upgraded
                {
                    m_Flags = new CompositionFlags
                    {
                        m_General = CompositionFlags.General.Tunnel,
                    },
                });
            EntityManager.AddComponentData(def, new NetCourse
            {
                m_Curve = curve,
                m_Length = MathUtils.Length(curve),
                m_FixedIndex = -1,
                m_Elevation = float2.zero,
                m_StartPosition = CourseEnd(a, b - a, 0f, CoursePosFlags.IsFirst),
                m_EndPosition = CourseEnd(b, a - b, 1f, CoursePosFlags.IsLast),
            });
        }

        private static CoursePos CourseEnd(
            float3 position, float3 tangent, float delta, CoursePosFlags flags)
            => new CoursePos
            {
                m_Entity = Entity.Null,
                m_Position = position,
                m_Rotation = NetUtils.GetNodeRotation(tangent),
                m_CourseDelta = delta,
                m_Elevation = float2.zero,
                m_Flags = flags,
                m_ParentMesh = -1,
                m_SplitPosition = 0f,
            };

        /// <summary>
        /// Tag every new temporary (no original) as a station member.
        /// While our tool is active and the panel is on phase 4, new
        /// temporaries are ours. Apply converts them in place, so the
        /// tag survives onto the permanent entities.
        /// </summary>
        private int TagTemporaries()
        {
            if (!_tempQueryReady)
            {
                _tempQuery = GetEntityQuery(
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.Exclude<Deleted>());
                _tempQueryReady = true;
            }
            int tagged = 0;
            using var temps = _tempQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < temps.Length; i++)
            {
                var e = temps[i];
                if (!EntityManager.Exists(e)) continue;
                var temp = EntityManager.GetComponentData<Temp>(e);
                if (temp.m_Original != Entity.Null) continue;
                if ((temp.m_Flags & (TempFlags.Delete | TempFlags.Cancel)) != 0)
                    continue;
                byte role = EntityManager.HasComponent<Edge>(e) ? (byte)2
                    : EntityManager.HasComponent<Game.Net.Node>(e) ? (byte)3
                    : (byte)0;
                var member = new MetroStationMember
                {
                    GroupId = _groupId,
                    Role = role,
                };
                if (EntityManager.HasComponent<MetroStationMember>(e))
                    EntityManager.SetComponentData(e, member);
                else
                    EntityManager.AddComponentData(e, member);
                tagged++;
            }
            return tagged;
        }

        private void FinishBuild()
        {
            _buildStep = BuildStep.Idle;
            foreach (var def in _definitions)
                if (EntityManager.Exists(def))
                    EntityManager.DestroyEntity(def);
            _definitions.Clear();

            int members = 0;
            var query = GetEntityQuery(
                ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            using (var found = query.ToEntityArray(Allocator.Temp))
            {
                int objects = 0, pedEdges = 0, pedNodes = 0;
                int isolatedNodes = 0, danglingEnds = 0;
                float pedLength = 0f;
                var nodeDegree = new Dictionary<Entity, int>();
                for (int i = 0; i < found.Length; i++)
                {
                    var e = found[i];
                    if (EntityManager.GetComponentData<MetroStationMember>(e).GroupId != _groupId)
                        continue;
                    members++;
                    if (EntityManager.HasComponent<Edge>(e))
                    {
                        pedEdges++;
                        var edge = EntityManager.GetComponentData<Edge>(e);
                        foreach (var node in new[] { edge.m_Start, edge.m_End })
                        {
                            if (node == Entity.Null || !EntityManager.Exists(node))
                                danglingEnds++;
                            else
                                nodeDegree[node] = nodeDegree.TryGetValue(node, out int d) ? d + 1 : 1;
                        }
                        if (EntityManager.HasComponent<Curve>(e))
                            pedLength += EntityManager.GetComponentData<Curve>(e).m_Length;
                    }
                    else if (EntityManager.HasComponent<Game.Net.Node>(e))
                        pedNodes++;
                    else
                        objects++;
                }
                foreach (var kv in nodeDegree)
                    if (kv.Value < 2) isolatedNodes++;
                Mod.log.Info("Metro Studio: build diagnostics group "
                    + $"{_groupId}: objects {objects}/{_emittedObjects}, "
                    + $"pedestrian edges {pedEdges}/{_emittedPedSegments} "
                    + $"({pedLength:F0} m total), tagged nodes {pedNodes}, "
                    + $"distinct end nodes {nodeDegree.Count}, "
                    + $"degree<2 ends {isolatedNodes}, "
                    + $"missing end nodes {danglingEnds}. "
                    + "Degree<2 ends are expected at exit/platform "
                    + "terminals; missing ends or edges << emitted "
                    + "means connections failed to materialise.");
                if (_emittedPedSegments > 0 && pedEdges == 0)
                    Mod.log.Warn("Metro Studio: NO pedestrian segments "
                        + "survived Apply; exits are not connected.");
            }

            if (members > 0) SnapshotBuiltStation();
            WriteReceipt(members);
            BuilderState.Building = false;
            BuilderState.BuildDone = members > 0;
            BuilderState.BuildStatus = members > 0 ? "done" : "failed";
            if (members > 0)
            {
                // Auto-reset: the built station is in the world, so
                // clear the plan and return to phase 1 for the next
                // station. BuildStatus stays "done" until the next
                // plan edit so the user sees the confirmation.
                BuilderState.Plan.Clear();
                BuilderState.Exits.Clear();
                BuilderState.InvalidateStation();
                BuilderState.Phase = MetroStudioUISystem.PhasePlatform;
                BuilderState.SurfaceMode = false;
                BuilderState.AngleDeg = 0;
                BuilderState.GhostExitDistance = -1;
                BuilderState.BuildDone = false;
            }
            Mod.log.Info($"Metro Studio: build finished, group {_groupId}, "
                + $"{members} members survived Apply.");
        }

        /// <summary>
        /// Remember access points before the plan is cleared, so
        /// WalkDiagnosticSystem can verify exit -> platform walking
        /// on the live network after the build.
        /// </summary>
        private void SnapshotBuiltStation()
        {
            var station = BuilderState.Station;
            var platforms = BuilderState.Plan.Platforms;
            BuilderState.ClearBuilt();
            BuilderState.BuiltGroupId = _groupId;
            foreach (var p in platforms)
            {
                if (p.Surface) continue;
                var walk = PlatformWalkPoint(p);
                BuilderState.BuiltPlatforms.Add(new BuilderState.BuiltAccess
                {
                    Number = p.UndergroundIndex,
                    X = walk.x, Y = walk.y, Z = walk.z,
                    CentreX = (float)p.X,
                    CentreY = (float)(p.GroundY + BuiltDepth(p)),
                    CentreZ = (float)p.Z,
                });
            }
            foreach (var e in BuilderState.Exits.Exits)
            {
                var from = LocalToWorld(e.X, e.Z, e.AngleDeg,
                    -9.2f, (float)e.GroundY + ExitWalkOffset, 0f);
                int target = 0;
                if (station.ExitPlatform.TryGetValue(e.Number, out int idx)
                    && idx >= 0 && idx < platforms.Count)
                    target = platforms[idx].UndergroundIndex;
                BuilderState.BuiltExits.Add(new BuilderState.BuiltAccess
                {
                    Number = e.Number,
                    TargetPlatform = target,
                    X = from.x, Y = from.y, Z = from.z,
                    CentreX = (float)e.X, CentreY = (float)e.GroundY,
                    CentreZ = (float)e.Z,
                });
            }
            BuilderState.BuiltHasShaft = station.HasShaft
                && BuilderState.Plan.UndergroundCount >= 2;
            if (station.HasShaft)
            {
                BuilderState.BuiltShaftX = (float)station.Shaft.X;
                BuilderState.BuiltShaftZ = (float)station.Shaft.Z;
                float top = float.MinValue, bottom = float.MaxValue;
                foreach (var p in platforms)
                {
                    top = math.max(top, (float)p.GroundY + 2f);
                    bottom = math.min(bottom,
                        (float)(p.GroundY + BuiltDepth(p)) - 4f);
                }
                BuilderState.BuiltShaftTopY = top;
                BuilderState.BuiltShaftBottomY = bottom;
            }
        }

        private void WriteReceipt(int members)
        {
            var sb = new StringBuilder();
            sb.Append("{\"version\":1,\"group\":").Append(_groupId)
              .Append(",\"platforms\":[");
            bool first = true;
            foreach (var p in BuilderState.Plan.Platforms)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"surface\":").Append(p.Surface ? "true" : "false")
                  .Append(",\"x\":").Append(p.X.ToString("F2", Inv))
                  .Append(",\"z\":").Append(p.Z.ToString("F2", Inv))
                  .Append(",\"groundY\":").Append(p.GroundY.ToString("F2", Inv))
                  .Append(",\"angle\":").Append(p.AngleDeg.ToString("F1", Inv))
                  .Append(",\"depth\":").Append(p.Depth.ToString("F1", Inv))
                  .Append(",\"builtDepth\":")
                  .Append(BuiltDepth(p).ToString("F1", Inv))
                  .Append(",\"freedom\":")
                  .Append(_freedomPlatforms.Contains(p) ? "true" : "false")
                  .Append('}');
            }
            sb.Append("],\"exits\":[");
            first = true;
            foreach (var e in BuilderState.Exits.Exits)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"number\":").Append(e.Number)
                  .Append(",\"x\":").Append(e.X.ToString("F2", Inv))
                  .Append(",\"z\":").Append(e.Z.ToString("F2", Inv))
                  .Append(",\"groundY\":").Append(e.GroundY.ToString("F2", Inv))
                  .Append(",\"angle\":").Append(e.AngleDeg.ToString("F1", Inv))
                  .Append('}');
            }
            sb.Append("]}");

            var record = EntityManager.CreateEntity();
            EntityManager.AddComponentData(record, new MetroStationReceipt
            {
                GroupId = _groupId,
                BuiltMembers = members,
            });
            var blob = EntityManager.AddBuffer<MetroStationReceiptBlob>(record);
            foreach (byte b in Encoding.UTF8.GetBytes(sb.ToString()))
                blob.Add(new MetroStationReceiptBlob { Value = b });
        }

        private static readonly System.Globalization.CultureInfo Inv =
            System.Globalization.CultureInfo.InvariantCulture;

        private float SampleTerrainY(float x, float z)
        {
            try
            {
                var terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
                var heights = terrain.GetHeightData(true);
                float h = TerrainUtils.SampleHeight(ref heights,
                    new float3(x, 0f, z));
                return math.isfinite(h) ? h : 0f;
            }
            catch (Exception e)
            {
                Mod.log.Warn("Metro Studio: terrain sample failed: " + e.Message);
                return 0f;
            }
        }

        /// <summary>
        /// Modular Transport Station platform asset for the
        /// nearest available depth, or Null (with one warning per
        /// missing asset) so the caller falls back to our clones.
        /// Records the built depth and marks the platform so the
        /// walk point uses the asset's estimated centre access.
        /// The asset is a ServiceUpgrade in its own mod; whether
        /// standalone placement works is an in-game check -- the
        /// log line names exactly what was placed.
        /// </summary>
        private Entity FindFreedomPlatform(PlatformRecord p)
        {
            int depth = NearestFreedomDepth(p.Depth);
            string name = FreedomPlatformName(depth);
            if (_missingFreedom.Contains(name)) return Entity.Null;
            var prefab = FindPrefab(name);
            if (prefab == Entity.Null)
            {
                _missingFreedom.Add(name);
                Mod.log.Warn($"Metro Studio: dependency asset '{name}' "
                    + "not found (Modular Transport Station missing?); "
                    + "falling back to the built-in platform clone.");
                return Entity.Null;
            }
            _freedomPlatforms.Add(p);
            _builtDepths[p] = depth;
            Mod.log.Info($"Metro Studio: underground platform "
                + $"{p.UndergroundIndex} uses dependency asset "
                + $"'{name}' (planned depth {p.Depth:F0} m, "
                + $"built depth {depth} m).");
            return prefab;
        }

        /// <summary>Prefab entity by exact name, cached (survey approach).</summary>
        private Entity FindPrefab(string name)
        {
            if (_prefabCache.TryGetValue(name, out var cached)
                && cached != Entity.Null && EntityManager.Exists(cached))
                return cached;
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            var query = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.Exclude<Deleted>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (prefabs.TryGetPrefab<PrefabBase>(entities[i], out var prefab)
                    && prefab != null && prefab.name == name)
                {
                    _prefabCache[name] = entities[i];
                    return entities[i];
                }
            }
            Mod.log.Warn($"Metro Studio: prefab '{name}' not found.");
            return Entity.Null;
        }
    }
}
