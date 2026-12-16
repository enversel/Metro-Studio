using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// Pruned runtime clones of the vanilla underground station
    /// (SubwayStation01: entrance building at the origin, double
    /// track + island stops built in at y=-20, pedestrian slope
    /// from y=0 down to y=-6.3; survey 2026-12-15).
    ///
    /// Two variants, registered under fixed names every load so
    /// saves that reference them resolve (saves store prefab names):
    ///  - Platform: entrance mesh and every surface sub-object
    ///    removed; track subnet, stops and underground pedestrian
    ///    spawns kept. One pedestrian access location is moved
    ///    underground next to the spawns so the building still has
    ///    a pedestrian connection point for our invisible paths
    ///    (without it the game flags "no pedestrian access").
    ///  - Exit: entrance mesh, access locations and the pedestrian
    ///    slope kept; track subnet, stops and underground spawns
    ///    removed, TransportStation dropped, so an exit no longer
    ///    drags a ghost station along.
    ///
    /// Engine rules (Placemaker/ParkingLotTool research notes):
    /// AddPrefab only in PrefabUpdate BEFORE PrefabInitializeSystem,
    /// and a clone is used only some frames after registration.
    /// Registration waits until the station track net prefab is
    /// loaded (buildings load first), retrying each PrefabUpdate
    /// up to 600 attempts before falling back to the plain track,
    /// once its archetype exists. Registration is unconditional so
    /// existing saves always resolve the names. Any failure leaves
    /// the entities null and the build falls back to vanilla
    /// SubwayStation01 with a log line.
    /// </summary>
    public sealed partial class StationClonePrefabSystem : GameSystemBase
    {
        public const string PlatformPrefabName = "MetroStudio Underground Platform";
        public const string ExitPrefabName = "MetroStudio Station Exit";
        private const string SourceName = "SubwayStation01";
        // Platform body source: the elevated station. Survey
        // 2026-12-15 proved SubwayStation01 has NO platform mesh
        // (entrance only, track subnet parented to that mesh), so
        // a mesh-less clone renders nothing underground even with
        // the station track swapped in. Elevated01 IS a platform
        // body: mesh 151.6x7.6, Station Middle track at local
        // y=10, island stops/spawns/access at y=11, NetObject
        // setting MiddlePlatform composition state. Sunk so its
        // track lands on the planned depth, it is exactly the
        // grade-separated platform visual the mod exists for.
        private const string PlatformSourceName = "SubwayStationElevated01";
        private const int ReadyDelayFrames = 3;
        // Depth clones every 5 m: origin stays at ground level
        // (lot/terraform at the surface, like vanilla
        // SubwayStation01) and the platform body is shifted down
        // inside the prefab. Sinking the building origin instead
        // made the lot carve a pit to the origin height despite
        // DontRaise/DontLower (in-game 2026-12-15).
        private static readonly int[] CloneDepths =
            { -10, -15, -20, -25, -30, -35, -40, -45, -50 };
        private const string TrackPrefabName = "Double Subway Track";

        private PrefabSystem _prefabs;
        private EntityQuery _buildings;
        private int _attempts;
        private bool _failed;

        /// <summary>Legacy sunk-origin clone, kept registered so
        /// stations built before depth clones still resolve.</summary>
        public Entity PlatformPrefab { get; private set; }
        public Entity ExitPrefab { get; private set; }
        private readonly Dictionary<int, Entity> _depthClones =
            new Dictionary<int, Entity>();
        private bool _trackWaitLogged;

        /// <summary>Depth clone whose track sits at the given
        /// depth with the building origin at ground level, or
        /// Null when the depth has no clone / is not ready.</summary>
        public Entity PlatformPrefabForDepth(double depth)
        {
            int key = (int)Math.Round(depth);
            if (Math.Abs(depth - key) > 0.01) return Entity.Null;
            return _depthClones.TryGetValue(key, out var e)
                && IsReady(e) ? e : Entity.Null;
        }

        private static string DepthCloneName(int depth)
            => PlatformPrefabName + " " + depth;
        public int RegisteredFrame { get; private set; } = -1;

        /// <summary>Clone ready to build with (registered + archetype exists).</summary>
        public bool IsReady(Entity prefab)
            => prefab != Entity.Null && EntityManager.Exists(prefab)
               && RegisteredFrame >= 0
               && UnityEngine.Time.frameCount - RegisteredFrame >= ReadyDelayFrames
               && EntityManager.HasComponent<ObjectData>(prefab)
               && EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _buildings = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<BuildingData>());
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (_failed) return;
            if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null
                && _depthClones.Count >= CloneDepths.Length) return;
            if (_buildings.IsEmptyIgnoreFilter) return;
            _attempts++;
            try
            {
                // Already registered (world reload): just map them.
                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = FindExisting(PlatformPrefabName);
                if (ExitPrefab == Entity.Null)
                    ExitPrefab = FindExisting(ExitPrefabName);
                foreach (int depth in CloneDepths)
                    if (!_depthClones.ContainsKey(depth))
                    {
                        var existing = FindExisting(DepthCloneName(depth));
                        if (existing != Entity.Null)
                            _depthClones[depth] = existing;
                    }
                if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null
                    && _depthClones.Count >= CloneDepths.Length)
                {
                    if (RegisteredFrame < 0)
                        RegisteredFrame = UnityEngine.Time.frameCount;
                    return;
                }

                var source = FindSource(SourceName);
                var platformSource = FindSource(PlatformSourceName);
                if (source == null || platformSource == null) return;
                // The plain track prefab loads after buildings;
                // registering before it exists would bake the
                // elevated Station Middle track into the clones
                // for the whole session (its Elevated composition
                // nodes do not snap to underground tunnel track).
                var track = FindTrackPrefab(source);
                if (track == null && _attempts <= 600)
                {
                    if (!_trackWaitLogged)
                    {
                        _trackWaitLogged = true;
                        Mod.log.Info("Metro Studio: waiting for net "
                            + "prefabs before registering station clones.");
                    }
                    return;
                }
                if (track == null)
                    Mod.log.Warn("Metro Studio: plain track prefab '"
                        + TrackPrefabName + "' not found; platform "
                        + "clones keep the elevated station track.");
                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = Register(MakePlatformClone(
                        platformSource, PlatformPrefabName, 0f, track));
                foreach (int depth in CloneDepths)
                    if (!_depthClones.ContainsKey(depth))
                    {
                        // Track local y=+10 in the source; shift
                        // the whole body so the track lands on
                        // the clone depth, origin at ground.
                        var e = Register(MakePlatformClone(
                            platformSource, DepthCloneName(depth),
                            depth - 10f, track));
                        if (e != Entity.Null) _depthClones[depth] = e;
                    }
                if (ExitPrefab == Entity.Null)
                    ExitPrefab = Register(MakeExitClone(source));
                if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null)
                {
                    RegisteredFrame = UnityEngine.Time.frameCount;
                    Mod.log.Info("Metro Studio: pruned station clones registered "
                        + $"({PlatformPrefabName} + {_depthClones.Count} depth "
                        + $"clones, {ExitPrefabName}).");
                }
            }
            catch (Exception e)
            {
                Mod.log.Warn("Metro Studio: station clone registration failed, "
                    + "builds fall back to vanilla SubwayStation01: " + e.Message);
                _failed = true;
            }
        }

        private Entity FindExisting(string name)
        {
            if (_prefabs.TryGetPrefab(
                    new PrefabID(nameof(BuildingPrefab), name), out var prefab)
                && prefab != null
                && _prefabs.TryGetEntity(prefab, out var entity))
                return entity;
            return Entity.Null;
        }

        private BuildingPrefab FindSource(string name)
        {
            using var list = _buildings.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < list.Length; i++)
                if (_prefabs.TryGetPrefab<BuildingPrefab>(list[i], out var b)
                    && b != null && b.name == name)
                    return b;
            return null;
        }

        /// <summary>Plain double subway track (the track vanilla
        /// SubwayStation01 carries), by exact name scan.</summary>
        private NetPrefab FindTrackPrefab(BuildingPrefab vanillaUnderground)
        {
            // Prefer the exact network prefab referenced by the game's
            // working underground station rather than a catalog guess.
            if (vanillaUnderground.TryGet<ObjectSubNets>(out var subNets)
                && subNets.m_SubNets != null)
            {
                foreach (var subnet in subNets.m_SubNets)
                {
                    if (subnet.m_NetPrefab is NetPrefab net
                        && net.name == TrackPrefabName
                        && _prefabs.TryGetEntity(net, out var entity)
                        && EntityManager.HasComponent<NetData>(entity))
                        return net;
                }
            }
            var query = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<NetData>());
            using var list = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < list.Length; i++)
                if (_prefabs.TryGetPrefab<NetPrefab>(list[i], out var n)
                    && n != null && n.name == TrackPrefabName)
                    return n;
            return null;
        }

        private Entity Register(BuildingPrefab clone)
        {
            if (clone == null) return Entity.Null;
            if (!_prefabs.AddPrefab(clone))
            {
                UnityEngine.Object.Destroy(clone);
                Mod.log.Warn($"Metro Studio: AddPrefab refused '{clone.name}'.");
                return Entity.Null;
            }
            return _prefabs.GetEntity(clone);
        }

        /// <summary>
        /// Platform body only, from the elevated station sunk
        /// underground: platform mesh (not the pillar mesh),
        /// platform-level sub-objects (stops, spawns, access,
        /// fences, lights at local y&gt;=10), station track subnet.
        /// Ground-level parts (entrance spawns, rocks, virtual
        /// pillars, pavement) are pruned so nothing surfaces.
        /// </summary>
        private static BuildingPrefab MakePlatformClone(
            BuildingPrefab source, string name, float shiftY,
            NetPrefab plainTrack)
        {
            var clone = (BuildingPrefab)source.Clone(name);
            // Mesh 0 is the platform structure; mesh 1 is the
            // pillar/legs down to the ground, which must not poke
            // through the surface from underground.
            if (clone.m_Meshes != null && clone.m_Meshes.Length > 0)
            {
                // Copy, never mutate: Clone may share info
                // objects with the source and sibling clones, and
                // nine depth clones shifting shared infos would
                // accumulate.
                var src = clone.m_Meshes[0];
                clone.m_Meshes = new[]
                {
                    new ObjectMeshInfo
                    {
                        m_Mesh = src.m_Mesh,
                        m_Position = src.m_Position
                            + new float3(0f, shiftY, 0f),
                        m_Rotation = src.m_Rotation,
                        m_RequireState = src.m_RequireState,
                        m_IsPlaceholder = src.m_IsPlaceholder,
                    },
                };
            }
            clone.m_LotWidth = 1;
            clone.m_LotDepth = 1;
            // Zero every terraform offset: the source carries
            // level offsets sized for its 19-cell lot
            // (m_LevelMinOffset.x=49.25, m_LevelMaxOffset.x=-53.3),
            // which against a 1x1 lot inverts the level area.
            clone.Remove<BuildingTerraformOverride>();
            var terraform = clone.AddComponent<BuildingTerraformOverride>();
            terraform.m_LevelMinOffset = float2.zero;
            terraform.m_LevelMaxOffset = float2.zero;
            terraform.m_LevelFrontLeft = float2.zero;
            terraform.m_LevelFrontRight = float2.zero;
            terraform.m_LevelBackLeft = float2.zero;
            terraform.m_LevelBackRight = float2.zero;
            terraform.m_SmoothMinOffset = float2.zero;
            terraform.m_SmoothMaxOffset = float2.zero;
            terraform.m_HeightOffset = 0f;
            terraform.m_AdditionalSmoothAreas =
                new BuildingTerraformOverride.SubLot[0];
            terraform.m_DontRaise = true;
            terraform.m_DontLower = true;

            PruneSubObjects(clone, keep: info =>
                info.m_Position.y >= 10f && info.m_ParentMesh != 1);
            ShiftSubObjects(clone, shiftY);
            // Track subnet: swap the elevated Station Middle
            // track for the plain Double Subway Track with the
            // Tunnel upgrade, exactly what vanilla SubwayStation01
            // carries underground. The platform visual comes from
            // the building mesh now, and plain-track tunnel nodes
            // are what the underground track tool snaps to; the
            // Elevated composition nodes did not connect
            // (in-game 2026-12-15). Ends extended to x=+-100 like
            // SubwayStation01 (source ends at +-92).
            PruneSubNets(clone, keep: info =>
                NameOf(info.m_NetPrefab).Contains("Subway Track"));
            if (clone.TryGet<ObjectSubNets>(out var subNets)
                && subNets.m_SubNets != null)
            {
                var copies = new ObjectSubNetInfo[subNets.m_SubNets.Length];
                for (int i = 0; i < copies.Length; i++)
                {
                    var src = subNets.m_SubNets[i];
                    copies[i] = new ObjectSubNetInfo
                    {
                        m_NetPrefab = src.m_NetPrefab,
                        m_BezierCurve = src.m_BezierCurve,
                        m_NodeIndex = src.m_NodeIndex,
                        m_ParentMesh = src.m_ParentMesh,
                        m_Upgrades = src.m_Upgrades,
                    };
                }
                subNets.m_SubNets = copies;
                foreach (var info in subNets.m_SubNets)
                {
                    if (plainTrack != null) info.m_NetPrefab = plainTrack;
                    info.m_Upgrades = new[]
                        { NetPieceRequirements.Tunnel };
                    var curve = info.m_BezierCurve;
                    curve.a = new float3(Math.Sign(curve.a.x) * 100f,
                        curve.a.y + shiftY, curve.a.z);
                    curve.b.y += shiftY;
                    curve.c.y += shiftY;
                    curve.d = new float3(Math.Sign(curve.d.x) * 100f,
                        curve.d.y + shiftY, curve.d.z);
                    info.m_BezierCurve = curve;
                }
            }

            clone.Remove<ObjectSubAreas>();
            clone.Remove<ObjectSubLanes>();
            clone.Remove<StandingObject>();
            // NetObject (Attached, Overhead, sets WideMedian +
            // MiddlePlatform composition state) belongs to the
            // elevated station attaching to its track; underground
            // it can only fight the tunnel composition.
            clone.Remove<NetObject>();
            clone.Remove<UIObject>();
            clone.Remove<Unlockable>();
            clone.Remove<UnlockOnBuild>();
            clone.Remove<ObsoleteIdentifiers>();
            clone.Remove<EffectSource>();
            return clone;
        }

        private static void ShiftSubObjects(
            BuildingPrefab clone, float shiftY)
        {
            if (!clone.TryGet<ObjectSubObjects>(out var subObjects)
                || subObjects.m_SubObjects == null) return;
            var copies = new ObjectSubObjectInfo[subObjects.m_SubObjects.Length];
            for (int i = 0; i < copies.Length; i++)
            {
                var src = subObjects.m_SubObjects[i];
                copies[i] = new ObjectSubObjectInfo
                {
                    m_Object = src.m_Object,
                    m_Position = src.m_Position
                        + new float3(0f, shiftY, 0f),
                    m_Rotation = src.m_Rotation,
                    m_ParentMesh = src.m_ParentMesh,
                    m_GroupIndex = src.m_GroupIndex,
                    m_Probability = src.m_Probability,
                    m_Age = src.m_Age,
                    m_PreserveAge = src.m_PreserveAge,
                    m_ColorVariation = src.m_ColorVariation,
                };
            }
            subObjects.m_SubObjects = copies;
        }

        /// <summary>Entrance only: no track, no stops, no station.</summary>
        private static BuildingPrefab MakeExitClone(BuildingPrefab source)
        {
            var clone = (BuildingPrefab)source.Clone(ExitPrefabName);
            PruneSubObjects(clone, keep: info =>
                info.m_Position.y > -10f
                && NameOf(info.m_Object) != "Integrated Subway Stop - Middle");
            PruneSubNets(clone, keep: info =>
                NameOf(info.m_NetPrefab) == "Invisible Pedestrian Path");

            clone.Remove<TransportStation>();
            clone.Remove<UIObject>();
            clone.Remove<Unlockable>();
            clone.Remove<UnlockOnBuild>();
            clone.Remove<ObsoleteIdentifiers>();
            clone.Remove<EffectSource>();
            // The platform carries cost/upkeep; exits are free parts
            // of the same station.
            if (clone.TryGet<PlaceableObject>(out var placeable))
            {
                placeable.m_ConstructionCost = 0;
                placeable.m_XPReward = 0;
            }
            if (clone.TryGet<ServiceConsumption>(out var consumption))
            {
                consumption.m_Upkeep = 0;
                consumption.m_ElectricityConsumption = 0;
                consumption.m_WaterConsumption = 0;
                consumption.m_GarbageAccumulation = 0;
                consumption.m_TelecomNeed = 0f;
            }
            if (clone.TryGet<Workplace>(out var workplace))
                workplace.m_Workplaces = 0;
            return clone;
        }

        private static string NameOf(PrefabBase prefab)
            => prefab != null ? prefab.name : "";

        private static void PruneSubObjects(
            BuildingPrefab clone, Func<ObjectSubObjectInfo, bool> keep)
        {
            if (!clone.TryGet<ObjectSubObjects>(out var subObjects)
                || subObjects.m_SubObjects == null) return;
            var kept = new List<ObjectSubObjectInfo>();
            foreach (var info in subObjects.m_SubObjects)
                if (keep(info)) kept.Add(info);
            Mod.log.Info($"Metro Studio: clone '{clone.name}' sub-objects "
                + $"{kept.Count}/{subObjects.m_SubObjects.Length} kept.");
            subObjects.m_SubObjects = kept.ToArray();
        }

        private static void PruneSubNets(
            BuildingPrefab clone, Func<ObjectSubNetInfo, bool> keep)
        {
            if (!clone.TryGet<ObjectSubNets>(out var subNets)
                || subNets.m_SubNets == null) return;
            var kept = new List<ObjectSubNetInfo>();
            foreach (var info in subNets.m_SubNets)
                if (keep(info)) kept.Add(info);
            subNets.m_SubNets = kept.ToArray();
        }

    }
}
