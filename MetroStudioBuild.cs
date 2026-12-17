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
    /// Preflight resolves every requested part before emitting anything.
    /// A platform building origin stays on terrain; only a prefab with
    /// track endpoints already authored at the requested local depth
    /// may be placed. The B1 probe uses the unmodified vanilla station.
    /// </summary>
    public sealed partial class MetroStudioToolSystem
    {
        private enum BuildStep { Idle, Materializing, Applying, Settling, IntakePreview, IntakeApplying, IntakeSettling }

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
        private readonly HashSet<PlatformRecord> _ownAssetPlatforms = new HashSet<PlatformRecord>();
        private readonly Dictionary<PlatformRecord, float> _builtGroundYs = new Dictionary<PlatformRecord, float>();
        private readonly List<(Entity Prefab, float3 Origin, float Depth, bool Surface)> _expectedPlatforms
            = new List<(Entity, float3, float, bool)>();
        private readonly List<(Entity Prefab, float3 Origin, float Angle)> _expectedObjects
            = new List<(Entity, float3, float)>();
        private Entity _expectedPedPrefab;
        private bool _vanillaProbe;
        private Entity _probeRoad;
        private bool _splitB1;
        private Entity _splitB1Root;
        private readonly Entity[] _splitPlatforms = new Entity[PlatformPlan.MaxUnderground];
        private readonly Entity[] _sharedExits = new Entity[ExitPlan.HardLimit];
        private readonly List<OwnedStationCourse> _exitRamps = new List<OwnedStationCourse>();
        private bool _shaftC2;
        private bool SharedStation => _splitB1 || _shaftC2;
        private int StreetIndex => _expectedPlatforms.Count;
        private int ExitEndIndex => _shaftC2 ? _expectedObjects.Count - 1 : _expectedObjects.Count;
        private int StationRootIndex => _shaftC2 ? ExitEndIndex : StreetIndex;

        private const float PedPieceLength = 40f;
        private const float PlatformWalkOffset = 1f;
        private const float UndergroundTrackDepth = -20f;
        private const float ExitWalkOffset = -6.3f;
        private const float TrackHeightTolerance = 0.25f;

        private double BuiltDepth(PlatformRecord p) => p.Depth;
        private float BuiltGround(PlatformRecord p)
            => _builtGroundYs.TryGetValue(p, out var y) ? y : (float)p.GroundY;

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
                    if (frame - _buildFrame >= (_emittedObjects > 5 ? 12 : 6))
                    {
                        int tagged = TagTemporaries();
                        AuditGeneratedRails(temporaries: true);
                        bool allowApply = GetAllowApply();
                        Mod.log.Info($"Metro Studio: build group {_groupId}, "
                            + $"{tagged} temporaries tagged, allowApply={allowApply}.");
                        if (SharedStation)
                        {
                            bool ownedPreview = ValidateSplitB1Preview();
                            if (!ownedPreview || !allowApply)
                            {
                                if (!allowApply) LogPlacementErrors();
                                AbortSplitB1Preview(!allowApply);
                                break;
                            }
                        }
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
                case BuildStep.IntakePreview:
                    if (frame - _buildFrame < 12) break;
                    _buildStep = BuildStep.IntakeApplying;
                    break;
                case BuildStep.IntakeApplying:
                    if (!ValidateIntakePreview() || !GetAllowApply())
                    {
                        LogPlacementErrors();
                        ClearDefinitions();
                        applyMode = ApplyMode.Clear;
                        Mod.log.Warn($"{DirectTag} utility preview blocked; station retained.");
                        CompleteStationBuild(true, _directMembers, "directRejected");
                        break;
                    }
                    applyMode = ApplyMode.Apply;
                    _buildStep = BuildStep.IntakeSettling;
                    _buildFrame = frame;
                    break;
                case BuildStep.IntakeSettling:
                    if (frame - _buildFrame < 24) break;
                    ClearDefinitions();
                    bool connected = AuditDirectEndpoints();
                    CompleteStationBuild(true, _directMembers, connected ? "directUnverified" : "directRejected");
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

            var clones = World.GetOrCreateSystemManaged<StationClonePrefabSystem>();
            _vanillaProbe = Mod.Settings?.VanillaB1Probe == true;
            var platforms = BuilderState.Plan.Platforms;
            if (_vanillaProbe && (platforms.Count != 1 || platforms[0].Surface
                || Math.Abs(platforms[0].Depth - UndergroundTrackDepth) > 0.01))
            {
                RefuseBuild("probePlan", "B1 probe needs one underground platform at -20 m.");
                return;
            }

            _ownAssetPlatforms.Clear();
            _builtGroundYs.Clear();
            _expectedPlatforms.Clear();
            _expectedObjects.Clear();
            _probeRoad = Entity.Null;
            _splitB1Root = Entity.Null;
            Array.Clear(_splitPlatforms, 0, _splitPlatforms.Length);
            Array.Clear(_sharedExits, 0, _sharedExits.Length);
            _shaftRoute = null;
            _splitB1 = !_vanillaProbe && IsSplitB1Layout();
            _shaftC2 = !_vanillaProbe && !_splitB1;
            // No silent fallback for multi-floor / multi-exit layouts on the
            // dedicated test branch, even if a stale UI fired the build trigger.
            _directBuild = _shaftC2;
            if (_directBuild)
            {
                LogIntakeGate("start-build");
                if (!PickingIntake || !IntakeSelectionReady)
                {
                    RefuseBuild("directMissing", "A valid road intake must be selected before any station parts are emitted.");
                    return;
                }
            }
            if (_directBuild && !TryPrepareDirectIntake(station, out string intakeFailure))
            {
                RefuseBuild(intakeFailure, $"Direct intake preflight rejected: {intakeFailure}.");
                return;
            }
            foreach (var p in platforms)
            {
                Entity prefab = Entity.Null;
                string mode;
                if (_vanillaProbe)
                {
                    if (Mod.Settings?.VanillaB1CloneProbe == true)
                    {
                        prefab = clones.IsReady(clones.VanillaB1Clone) ? clones.VanillaB1Clone : Entity.Null;
                        mode = "vanilla-b1-clone";
                    }
                    else
                    {
                        prefab = FindPrefab("SubwayStation01");
                        mode = "vanilla-b1";
                    }
                }
                else if (_splitB1)
                {
                    prefab = clones.IsReady(clones.AccessB1Platform)
                        ? clones.AccessB1Platform : Entity.Null;
                    mode = "split-b1";
                }
                else
                {
                    int depth = (int)Math.Round(p.Depth);
                    var module = clones.IndependentModuleForDepth(depth);
                    prefab = clones.IsReady(module) ? module : Entity.Null;
                    mode = "shared-shaft";
                }

                if (!IsPlaceable(prefab) || !HasAuthoredRail(prefab, p.Depth, true))
                {
                    RefuseBuild("assetUnavailable", $"platform {p.UndergroundIndex} at {p.Depth:F1} m: "
                        + $"no ready {mode} prefab with native double subway track at the requested depth.");
                    return;
                }
                if (!TrySampleTerrainY((float)p.X, (float)p.Z, out float groundY))
                {
                    RefuseBuild("assetUnavailable", "could not read terrain at platform origin.");
                    return;
                }
                var origin = new float3((float)p.X, groundY, (float)p.Z);
                var angle = (float)p.AngleDeg;
                if (_vanillaProbe && !TryCheckProbeRoad(prefab, origin, angle))
                {
                    RefuseBuild("probeRoad", "B1 lot front is not snapped to a valid ground road.");
                    return;
                }
                _builtGroundYs[p] = groundY;
                _expectedPlatforms.Add((prefab, origin, (float)p.Depth, p.Surface));
                _expectedObjects.Add((prefab, origin, angle));
                Mod.log.Info($"Metro Studio [probe] plan: mode={mode} platform={p.UndergroundIndex} "
                    + $"prefab='{PrefabName(prefab)}' origin={origin} terrainY={groundY:F2} "
                    + $"trackY={groundY + p.Depth:F2} angle={angle:F1}.");
            }

            Entity path = Entity.Null;
            if (SharedStation)
            {
                foreach (var exit in BuilderState.Exits.Exits)
                {
                    // The primary entrance is the only serviced station.
                    // Other entrances do not duplicate station services.
                    // Do not move the selected position to satisfy a road snap.
                    var prefab = _shaftC2 ? clones.ExitPrefab : clones.StreetEntrancePrefab(exit.Number);
                    var origin = new float3((float)exit.X, (float)exit.GroundY, (float)exit.Z);
                    if (!clones.IsReady(prefab) || !math.all(math.isfinite(origin)))
                    {
                        RefuseBuild("assetUnavailable", $"Exit {exit.Number}: prefab or surface hit unavailable.");
                        return;
                    }
                    for (int i = StreetIndex; i < _expectedObjects.Count; i++)
                    {
                        if (math.distancesq(origin.xz, _expectedObjects[i].Origin.xz) < 4f * 4f)
                        {
                            RefuseBuild($"exitSpacing:{exit.Number}", $"Exit {exit.Number}: too close to another exit.");
                            return;
                        }
                    }
                    Mod.log.Info($"Metro Studio [exit placement] exit={exit.Number} "
                        + $"surface={origin} angle={exit.AngleDeg:F1}.");
                    _expectedObjects.Add((prefab, origin, (float)exit.AngleDeg));
                }
                if (_shaftC2)
                {
                    var shaft = new float3((float)station.Shaft.X, 0f, (float)station.Shaft.Z);
                    if (!station.HasShaft || !clones.IsReady(clones.IndependentShaftCore)
                        || !TrySampleTerrainY(shaft.x, shaft.z, out shaft.y))
                    {
                        RefuseBuild("assetUnavailable", "Independent shaft core is not ready.");
                        return;
                    }
                    // Ground-level origin for the engine's lot bookkeeping only.
                    // This data-only core has no street mesh, stairs or stops.
                    _expectedObjects.Add((clones.IndependentShaftCore, shaft, 0f));
                    Mod.log.Info($"Metro Studio [shaft core] planned at {shaft}; equal entrances={BuilderState.Exits.Count}.");
                    path = FindPrefab("Invisible Pedestrian Path");
                    if (path == Entity.Null || !EntityManager.HasComponent<NetData>(path))
                    {
                        RefuseBuild("assetUnavailable", "Shared-shaft pedestrian path prefab is unavailable.");
                        return;
                    }
                }
            }
            else
                Mod.log.Info("Metro Studio [probe] baseline: one vanilla B1 station only; the station's own rail and access path are included, extra planned exits and free paths are not.");

            var ownedCourses = new List<OwnedStationCourse>();
            _exitRamps.Clear();
            _streetCourses.Clear();
            var publicWalk = new List<OwnedStationCourse>();
            try
            {
                for (int i = 0; i < _expectedObjects.Count; i++)
                {
                    if (_shaftC2 && i == StationRootIndex) continue;
                    var o = _expectedObjects[i];
                    var destination = _shaftC2 && i >= StreetIndex ? publicWalk : ownedCourses;
                    int start = destination.Count;
                    PrepareOwnedSubnets(o.Prefab, o.Origin,
                        quaternion.RotateY(math.radians(o.Angle)), destination);
                    if (destination.Count == start)
                        throw new InvalidOperationException($"No authored networks for '{PrefabName(o.Prefab)}'.");
                    if (_shaftC2 && i >= StreetIndex)
                    {
                        if (publicWalk.Count != start + 1 || publicWalk[start].Prefab != path)
                            throw new InvalidOperationException($"Exit {i - StreetIndex + 1} requires one pedestrian ramp.");
                        _exitRamps.Add(publicWalk[start]);
                    }
                    else if (_splitB1 && i == StreetIndex && ownedCourses.Count == start + 1)
                    {
                        // The C1 access clone retains only its authored walk path.
                        _exitRamps.Add(ownedCourses[start]);
                    }
                }
                if (_directBuild)
                {
                    var core = _expectedObjects[StationRootIndex];
                    AddCoreIntakePorts(core.Prefab, core.Origin, ownedCourses);
                }
                if (_shaftC2 && !TryPrepareShaftC2(path, station, _exitRamps, publicWalk))
                {
                    RefuseBuild("shaftRoute", "Cannot keep the C2 corridors underground at these elevations.");
                    return;
                }
                if (_shaftC2)
                {
                    AppendStreetCourses(publicWalk);
                    PrepareIndependentWalk(publicWalk);
                }
            }
            catch (Exception e)
            {
                RefuseBuild("assetUnavailable", "could not prepare station subnets: " + e.Message);
                return;
            }

            _groupId = (int)(DateTime.UtcNow.Ticks & 0x7fffffff);
            _definitions.Clear();
            BuilderState.ClearBuilt();
            BuilderState.Building = true;
            BuilderState.BuildDone = false;
            BuilderState.BuildStatus = "building";
            if (SharedStation)
            {
                var root = _expectedObjects[StationRootIndex];
                if (_shaftC2) EmitObject(root.Prefab, root.Origin, root.Angle);
                for (int i = StreetIndex; i < ExitEndIndex; i++)
                {
                    var exit = _expectedObjects[i];
                    EmitObject(exit.Prefab, exit.Origin, exit.Angle);
                }
                var ownership = new OwnerDefinition
                {
                    m_Prefab = root.Prefab,
                    m_Position = root.Origin,
                    m_Rotation = quaternion.RotateY(math.radians(root.Angle)),
                };
                for (int i = 0; i < StreetIndex; i++)
                {
                    var module = _expectedObjects[i];
                    EmitObject(module.Prefab, module.Origin, module.Angle, ownership);
                }
            }
            else
                foreach (var o in _expectedObjects)
                    EmitObject(o.Prefab, o.Origin, o.Angle);
            foreach (var course in ownedCourses)
                EmitOwnedStationCourse(course);
            foreach (var segment in publicWalk)
                EmitOwnedStationCourse(segment);
            _emittedObjects = _expectedObjects.Count;
            _expectedPedPrefab = path;
            _emittedPedSegments = publicWalk.Count;
            Mod.log.Info($"Metro Studio [probe] emitted {_emittedObjects} objects, "
                + $"{ownedCourses.Count} owned subnets and "
                + $"{_emittedPedSegments} free pedestrian segments (group {_groupId}).");
            _buildStep = BuildStep.Materializing;
            _buildFrame = frame;
        }

        private static void RebaseRamp(ref CoursePos end, float ownerDeltaY)
        {
            if (end.m_ParentMesh >= 0)
                end.m_Elevation += new float2(ownerDeltaY);
        }

        private static void RefuseBuild(string status, string reason)
        {
            BuilderState.BuildStatus = status;
            Mod.log.Warn("Metro Studio [probe] build blocked before emission: " + reason);
        }

        private bool IsPlaceable(Entity prefab)
            => prefab != Entity.Null && EntityManager.Exists(prefab)
                && EntityManager.HasComponent<ObjectData>(prefab)
                && EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;

        private string PrefabName(Entity entity)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity)) return "<none>";
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            return prefabs.TryGetPrefab<PrefabBase>(entity, out var prefab) && prefab != null
                ? prefab.name : "<unknown>";
        }

        private bool HasAuthoredRail(Entity prefab, double depth, bool log)
        {
            if (!EntityManager.HasBuffer<Game.Prefabs.SubNet>(prefab)) return false;
            var nets = EntityManager.GetBuffer<Game.Prefabs.SubNet>(prefab, true);
            for (int i = 0; i < nets.Length; i++)
            {
                var net = nets[i];
                string name = PrefabName(net.m_Prefab);
                if (log)
                    Mod.log.Info($"Metro Studio [probe] authored subnet '{name}': "
                        + $"localY={net.m_Curve.a.y:F2}/{net.m_Curve.d.y:F2} "
                        + $"upgrades={net.m_Upgrades.m_General} "
                        + $"parentMesh={net.m_ParentMesh} nodes={net.m_NodeIndex} snapping={net.m_Snapping}.");
                if (name == "Double Subway Track"
                    && Math.Abs(net.m_Curve.a.y - depth) <= TrackHeightTolerance
                    && Math.Abs(net.m_Curve.d.y - depth) <= TrackHeightTolerance)
                    return true;
            }
            return false;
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
                        (float)(BuiltGround(p) + BuiltDepth(p)) + PlatformWalkOffset,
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
        // platform level +1). Own editor asset: internal
        // access location unknown, so estimate the platform
        // centre at built depth +1; the invisible path endpoint
        // just needs to land on the platform's pedestrian area.
        // If citizens do not board, this estimate is the first
        // thing to measure in game (see build log asset names).
        private float3 PlatformWalkPoint(PlatformRecord p)
            => _ownAssetPlatforms.Contains(p)
                ? LocalToWorld(p.X, p.Z, p.AngleDeg, 0f,
                    (float)(BuiltGround(p) + BuiltDepth(p)) + PlatformWalkOffset, 0f)
                : LocalToWorld(p.X, p.Z, p.AngleDeg, -9.26f,
                    (float)(BuiltGround(p) + BuiltDepth(p)) + PlatformWalkOffset, -2.65f);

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

        private bool TryCheckProbeRoad(Entity prefab, float3 origin, float angle)
        {
            int lotDepth = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y;
            if (lotDepth <= 0) return false;
            var transform = new Game.Objects.Transform
            {
                m_Position = origin,
                m_Rotation = quaternion.RotateY(math.radians(angle)),
            };
            var front = Game.Buildings.BuildingUtils.CalculateFrontPosition(transform, lotDepth);
            _snap ??= new RoadSnap(EntityManager, World);
            bool snapped = _snap.TrySnapBuilding(front, 0, 2f, out var curb, out double curbAngle, out var road);
            if (!snapped) return false;

            // Require the frontage to face that curb, not an unrelated
            // road behind or across the entrance. Never move the confirmed plan.
            var forward = math.rotate(transform.m_Rotation, new float3(0, 0, 1));
            var curbForward = math.rotate(quaternion.RotateY(math.radians((float)curbAngle)),
                new float3(0, 0, 1));
            if (math.dot(forward, curbForward) < 0.95f
                || math.abs(front.y - curb.y) > 2f) return false;

            _probeRoad = road;
            Mod.log.Info($"Metro Studio [road probe] candidate={road.Index}:{road.Version} "
                + $"front={front} curb={curb} lotDepth={lotDepth}.");
            return true;
        }

        private void EmitObject(Entity prefab, float3 position,
            float angleDeg, OwnerDefinition owner = default)
        {
            var rotation = quaternion.RotateY(math.radians(angleDeg));
            var def = EntityManager.CreateEntity();
            _definitions.Add(def);
            EntityManager.AddComponentData(def, new CreationDefinition
            {
                m_Prefab = prefab,
                m_RandomSeed = _groupId,
            });
            if (owner.m_Prefab != Entity.Null)
                EntityManager.AddComponentData(def, owner);
            var inverse = owner.m_Prefab == Entity.Null
                ? quaternion.identity : math.inverse(owner.m_Rotation);
            EntityManager.AddComponent<Updated>(def);
            EntityManager.AddComponentData(def, new ObjectDefinition
            {
                m_Position = position,
                m_LocalPosition = owner.m_Prefab == Entity.Null
                    ? position : math.rotate(inverse, position - owner.m_Position),
                m_Rotation = rotation,
                m_LocalRotation = owner.m_Prefab == Entity.Null
                    ? rotation : math.mul(inverse, rotation),
                m_Scale = new float3(1f),
                m_Intensity = 1f,
                m_Age = 0.425f,
                m_Probability = 100,
                m_PrefabSubIndex = -1,
                m_ParentMesh = -1,
                m_Elevation = 0f,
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
            var mid = (a + b) * 0.5f;
            bool underground = BelowTerrain(a) && BelowTerrain(mid) && BelowTerrain(b);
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
                if ((_vanillaProbe || SharedStation) && EntityManager.HasComponent<Game.Objects.Transform>(e))
                {
                    int index = FindExpectedObject(e, new HashSet<int>());
                    if (SharedStation && index >= StreetIndex && index < ExitEndIndex)
                        RoadAccessAuditSystem.Log(EntityManager, e, Entity.Null, _groupId, "pre-apply");
                    else if (_vanillaProbe && index == 0)
                        RoadAccessAuditSystem.Log(EntityManager, e, _probeRoad, _groupId, "pre-apply");
                    ObserveSharedPart(index, e);
                }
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

            int members = 0, objects = 0, pedEdges = 0, platformsWithRail = 0;
            var query = GetEntityQuery(
                ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            using (var found = query.ToEntityArray(Allocator.Temp))
            {
                int pedNodes = 0;
                var matchedObjects = new HashSet<int>();
                int isolatedNodes = 0, danglingEnds = 0;
                float pedLength = 0f;
                var nodeDegree = new Dictionary<Entity, int>();
                for (int i = 0; i < found.Length; i++)
                {
                    var e = found[i];
                    if (EntityManager.GetComponentData<MetroStationMember>(e).GroupId != _groupId)
                        continue;
                    members++;
                    if (EntityManager.HasComponent<Edge>(e)
                        && EntityManager.HasComponent<PrefabRef>(e)
                        && EntityManager.GetComponentData<PrefabRef>(e).m_Prefab == _expectedPedPrefab
                        && (!EntityManager.HasComponent<Owner>(e)
                            || EntityManager.GetComponentData<Owner>(e).m_Owner == Entity.Null))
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
                    else if (EntityManager.HasComponent<Game.Objects.Transform>(e))
                    {
                        int index = FindExpectedObject(e, matchedObjects);
                        if (index >= 0)
                        {
                            matchedObjects.Add(index);
                            objects++;
                            if (SharedStation && index >= StreetIndex && index < ExitEndIndex)
                                World.GetOrCreateSystemManaged<RoadAccessAuditSystem>()
                                    .CheckAfterApply(e, NativeExitRoad(e), _groupId,
                                        index - StreetIndex + 1);
                            else if (_vanillaProbe && index == 0)
                                World.GetOrCreateSystemManaged<RoadAccessAuditSystem>()
                                    .CheckAfterApply(e, _probeRoad, _groupId);
                            ObserveSharedPart(index, e);
                            // Expected object indices put platforms before entrances.
                            if (index < _expectedPlatforms.Count && InspectPlatformRail(e, index))
                                platformsWithRail++;
                        }
                    }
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

            bool linkedSplit = !SharedStation || AuditSplitB1AfterApply();
            bool shaftOk = !_shaftC2 || AuditShaftC2();
            if (SharedStation)
                for (int i = 0; i < _exitRamps.Count; i++)
                {
                    _streetCourses.TryGetValue(i + 1, out var street);
                    World.GetOrCreateSystemManaged<RoadAccessAuditSystem>().CheckMouth(
                        _splitB1Root, _sharedExits[i], _groupId, i + 1,
                        _exitRamps[i].Prefab, _exitRamps[i].Course, street.Street, street.Course, _shaftC2);
                }
            bool complete = linkedSplit && shaftOk && objects == _emittedObjects
                && pedEdges >= _emittedPedSegments
                && platformsWithRail == _expectedPlatforms.Count;
            AuditGeneratedRails(temporaries: false);
            Mod.log.Info($"Metro Studio [probe] result: platforms with rail nodes "
                + $"{platformsWithRail}/{_expectedPlatforms.Count}; complete={complete}.");
            if (members > 0)
            {
                // The legacy overlay traverses free net nodes only; it
                // cannot certify this pilot's building-owned inside lanes.
                if (!_vanillaProbe && !SharedStation) SnapshotBuiltStation();
                WriteReceipt(members);
            }
            if (complete && _directBuild)
            {
                try
                {
                    if (TryStartDirectCourses(members)) return;
                }
                catch (Exception error)
                {
                    ClearDefinitions();
                    applyMode = ApplyMode.Clear;
                    Mod.log.Warn($"{DirectTag} utility emission aborted; station kept: {error.Message}");
                }
                CompleteStationBuild(true, members, "directRejected");
                return;
            }
            CompleteStationBuild(complete, members);
        }

        private void ClearDefinitions()
        {
            foreach (var def in _definitions)
                if (EntityManager.Exists(def)) EntityManager.DestroyEntity(def);
            _definitions.Clear();
        }

        private void CompleteStationBuild(bool complete, int members, string direct = null)
        {
            _buildStep = BuildStep.Idle;
            BuilderState.Building = false;
            // A partial Apply leaves live parts: do not auto-retry and duplicate them.
            BuilderState.BuildDone = members > 0;
            BuilderState.BuildStatus = direct ?? (complete
                ? (_vanillaProbe ? "probeDone"
                    : SharedStation && NativeExitRoad(_splitB1Root) == Entity.Null ? "doneNoRoad" : "done")
                : members > 0 ? "partial" : "failed");
            if (complete && !_vanillaProbe)
            {
                // Auto-reset: the built station is in the world, so
                // clear the plan and return to phase 1 for the next
                // station. BuildStatus stays "done" until the next
                // plan edit so the user sees the confirmation.
                ClearIntakeSelection();
                BuilderState.Plan.Clear();
                BuilderState.Exits.Clear();
                BuilderState.InvalidateStation();
                BuilderState.Phase = MetroStudioUISystem.PhasePlatform;
                BuilderState.AngleDeg = 0;
                BuilderState.GhostExitDistance = -1;
                BuilderState.BuildDone = false;
            }
            Mod.log.Info($"Metro Studio: build finished, group {_groupId}, "
                + $"{members} members survived Apply.");
        }

        private int FindExpectedObject(Entity building, HashSet<int> matched)
        {
            if (!EntityManager.HasComponent<PrefabRef>(building)) return -1;
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var pos = EntityManager.GetComponentData<Game.Objects.Transform>(building).m_Position;
            for (int i = 0; i < _expectedObjects.Count; i++)
            {
                var expected = _expectedObjects[i];
                if (!matched.Contains(i) && prefab == expected.Prefab
                    && math.distancesq(pos.xz, expected.Origin.xz) <= 1f)
                    return i;
            }
            return -1;
        }

        private bool InspectPlatformRail(Entity building, int platform)
        {
            var expected = _expectedPlatforms[platform];
            var position = EntityManager.GetComponentData<Game.Objects.Transform>(building).m_Position;
            bool sampled = TrySampleTerrainY(position.x, position.z, out var terrainY);
            float targetY = expected.Origin.y + expected.Depth;
            bool originOk = math.abs(position.y - expected.Origin.y) <= 0.5f;
            Mod.log.Info($"Metro Studio [probe] live platform: entity={building.Index} origin={position} "
                + $"terrainY={(sampled ? terrainY.ToString("F2", Inv) : "unknown")} "
                + $"targetTrackY={targetY:F2} originOk={originOk}.");
            if (!EntityManager.HasBuffer<Game.Net.SubNet>(building))
            {
                Mod.log.Warn("Metro Studio [probe] live platform has no SubNet buffer.");
                return false;
            }
            bool rail = false;
            var children = EntityManager.GetBuffer<Game.Net.SubNet>(building, true);
            Mod.log.Info($"Metro Studio [probe] live platform child subnets={children.Length}.");
            for (int i = 0; i < children.Length; i++)
            {
                Entity child = children[i].m_SubNet;
                bool exists = EntityManager.Exists(child) && !EntityManager.HasComponent<Deleted>(child);
                bool hasEdge = exists && EntityManager.HasComponent<Edge>(child);
                bool hasPrefab = exists && EntityManager.HasComponent<PrefabRef>(child);
                Mod.log.Info($"Metro Studio [probe] child subnet={child.Index} live={exists}"
                    + $" edge={hasEdge} prefab={(hasPrefab ? PrefabName(EntityManager.GetComponentData<PrefabRef>(child).m_Prefab) : "<none>")}.");
                if (!hasEdge || !hasPrefab) continue;
                string name = PrefabName(EntityManager.GetComponentData<PrefabRef>(child).m_Prefab);
                if (name.IndexOf("Subway Track", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var edge = EntityManager.GetComponentData<Edge>(child);
                bool a = LogRailNode(edge.m_Start, child, "start", targetY, !expected.Surface);
                bool b = LogRailNode(edge.m_End, child, "end", targetY, !expected.Surface);
                string flags = "<none>";
                if (EntityManager.HasComponent<Composition>(child))
                {
                    var composition = EntityManager.GetComponentData<Composition>(child).m_Edge;
                    if (composition != Entity.Null && EntityManager.HasComponent<NetCompositionData>(composition))
                        flags = EntityManager.GetComponentData<NetCompositionData>(composition).m_Flags.m_General.ToString();
                }
                Mod.log.Info($"Metro Studio [probe] rail '{name}' edge={child.Index} "
                    + $"composition={flags} bothEnds={a && b}.");
                rail |= a && b;
            }
            return rail && (expected.Surface || originOk);
        }

        // An edge might materialize without being attached to the
        // station's SubNet buffer. Report that separately, not as success.
        private void AuditGeneratedRails(bool temporaries)
        {
            var query = GetEntityQuery(
                ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.Exclude<Deleted>());
            using var edges = query.ToEntityArray(Allocator.Temp);
            int count = 0;
            string phase = temporaries ? "before Apply" : "after Apply";
            foreach (var e in edges)
            {
                if (EntityManager.HasComponent<Temp>(e) != temporaries
                    || EntityManager.GetComponentData<MetroStationMember>(e).GroupId != _groupId) continue;
                string name = PrefabName(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab);
                if (name.IndexOf("Subway Track", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var edge = EntityManager.GetComponentData<Edge>(e);
                var owner = EntityManager.HasComponent<Owner>(e)
                    ? EntityManager.GetComponentData<Owner>(e).m_Owner : Entity.Null;
                Mod.log.Info($"Metro Studio [probe] {phase} rail candidate '{name}' edge={e.Index}"
                    + $" owner={(owner == Entity.Null ? "none" : owner.Index.ToString())}"
                    + $" start={edge.m_Start.Index} end={edge.m_End.Index}.");
                count++;
            }
            Mod.log.Info($"Metro Studio [probe] {phase} tagged rail edges={count}.");
        }

        private bool LogRailNode(Entity node, Entity rail, string end, float targetY, bool checkDepth)
        {
            if (!EntityManager.Exists(node) || !EntityManager.HasComponent<Game.Net.Node>(node)) return false;
            var pos = EntityManager.GetComponentData<Game.Net.Node>(node).m_Position;
            bool linked = false;
            int degree = 0;
            if (EntityManager.HasBuffer<ConnectedEdge>(node))
            {
                var connections = EntityManager.GetBuffer<ConnectedEdge>(node, true);
                degree = connections.Length;
                for (int i = 0; i < degree; i++) linked |= connections[i].m_Edge == rail;
            }
            float depthError = pos.y - targetY;
            bool depthOk = !checkDepth || math.abs(depthError) <= 0.5f;
            Mod.log.Info($"Metro Studio [probe] rail {end} node={node.Index} position={pos} "
                + $"degree={degree} backLink={linked} depthError={depthError:F2} depthOk={depthOk}.");
            return linked && depthOk;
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
                    CentreY = (float)(BuiltGround(p) + BuiltDepth(p)),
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
                        (float)(BuiltGround(p) + BuiltDepth(p)) - 4f);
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
                  .Append(",\"groundY\":").Append(BuiltGround(p).ToString("F2", Inv))
                  .Append(",\"angle\":").Append(p.AngleDeg.ToString("F1", Inv))
                  .Append(",\"depth\":").Append(p.Depth.ToString("F1", Inv))
                  .Append(",\"builtDepth\":")
                  .Append(BuiltDepth(p).ToString("F1", Inv))
                  .Append(",\"ownAsset\":")
                  .Append(_ownAssetPlatforms.Contains(p) ? "true" : "false")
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

        private bool BelowTerrain(float3 point)
            => TrySampleTerrainY(point.x, point.z, out var y) && point.y < y - 1f;

        private bool TrySampleTerrainY(float x, float z, out float y)
        {
            y = 0f;
            try
            {
                var terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
                var heights = terrain.GetHeightData(true);
                y = TerrainUtils.SampleHeight(ref heights, new float3(x, 0f, z));
                return math.isfinite(y);
            }
            catch (Exception e)
            {
                Mod.log.Warn("Metro Studio [probe] terrain sample failed: " + e.Message);
                return false;
            }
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
