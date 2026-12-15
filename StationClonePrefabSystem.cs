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
        // SubwayStation01 has NO underground platform mesh: its only
        // mesh is the entrance building (bounds y -6.3..5, survey
        // 2026-12-15); underground sub-objects are only spawns
        // (y=-19) and stops (y=-20, z=+-3.5), and sub-areas are all
        // surface (y=0). The vanilla underground platform visual
        // therefore comes from the track subnet's composition, not
        // a building mesh. Transplanting SubwayStation03's mesh at
        // (0,-20,4) broke that: the track subnet and stops are
        // parented to mesh 0 (m_ParentMesh/m_ParentIndex=0 in the
        // survey), so moving mesh 0 shifted track+stops another
        // -20 m (invisible, unconnectable) and the borrowed surface
        // mesh rendered as flat slabs. Instead: no building mesh,
        // and swap the track subnet to the station track prefab
        // whose composition carries the platform visual (the same
        // prefab the elevated station uses, survey 2026-12-15).
        private const string StationTrackName =
            "Double Subway Track - Station Middle";
        private const int ReadyDelayFrames = 3;

        private PrefabSystem _prefabs;
        private EntityQuery _buildings;
        private EntityQuery _netPrefabs;
        private int _attempts;
        private bool _failed;
        private bool _waitingLogged;

        public Entity PlatformPrefab { get; private set; }
        public Entity ExitPrefab { get; private set; }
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
            _netPrefabs = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<NetData>());
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (_failed) return;
            if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null) return;
            if (_buildings.IsEmptyIgnoreFilter) return;
            _attempts++;
            try
            {
                // Already registered (world reload): just map them.
                PlatformPrefab = FindExisting(PlatformPrefabName);
                ExitPrefab = FindExisting(ExitPrefabName);
                if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null)
                {
                    if (RegisteredFrame < 0)
                        RegisteredFrame = UnityEngine.Time.frameCount;
                    return;
                }

                var source = FindSource(SourceName);
                if (source == null) return; // prefabs not loaded yet
                NetPrefab stationTrack = null;
                if (_prefabs.TryGetPrefab(
                        new PrefabID("TrackPrefab", StationTrackName),
                        out var trackPrefab))
                    stationTrack = trackPrefab as NetPrefab;
                if (stationTrack == null)
                    stationTrack = FindNetPrefabByName(StationTrackName);
                if (stationTrack == null && _attempts <= 600)
                {
                    // Building prefabs load before net prefabs: the
                    // source station is visible while the station
                    // track is not (log 2026-12-15: not-found at
                    // clone registration, name present 5 s later in
                    // the survey). Registering now would bake the
                    // plain track into the clone for the whole
                    // session, so wait and retry next PrefabUpdate
                    // (still before PrefabInitializeSystem that
                    // frame, per Placemaker's registration rule).
                    if (!_waitingLogged)
                    {
                        _waitingLogged = true;
                        Mod.log.Info("Metro Studio: waiting for net "
                            + "prefabs before registering station clones.");
                    }
                    return;
                }
                if (stationTrack == null)
                    Mod.log.Warn("Metro Studio: station track prefab '"
                        + StationTrackName + "' not found after "
                        + _attempts + " attempts; platform "
                        + "keeps plain Double Subway Track.");

                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = Register(
                        MakePlatformClone(source, stationTrack));
                if (ExitPrefab == Entity.Null)
                    ExitPrefab = Register(MakeExitClone(source));
                if (PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null)
                {
                    RegisteredFrame = UnityEngine.Time.frameCount;
                    Mod.log.Info("Metro Studio: pruned station clones registered "
                        + $"({PlatformPrefabName}, {ExitPrefabName}).");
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

        // PrefabID lookup failed in game for the station track
        // although the name exists on a vanilla subnet; scan net
        // prefab entities by exact name as a fallback.
        private NetPrefab FindNetPrefabByName(string name)
        {
            using var list = _netPrefabs.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < list.Length; i++)
                if (_prefabs.TryGetPrefab<NetPrefab>(list[i], out var n)
                    && n != null && n.name == name)
                {
                    Mod.log.Info("Metro Studio: station track found by "
                        + "scan: " + n.name + " (" + n.GetType().Name + ").");
                    return n;
                }
            return null;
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

        /// <summary>Underground body only: no entrance, no surface parts.</summary>
        private static BuildingPrefab MakePlatformClone(
            BuildingPrefab source, NetPrefab stationTrack)
        {
            var clone = (BuildingPrefab)source.Clone(PlatformPrefabName);
            // No building mesh at all (see StationTrackName note):
            // an empty mesh list leaves track/stops at their survey
            // positions, and the platform visual comes from the
            // station track composition.
            clone.m_Meshes = new ObjectMeshInfo[0];
            clone.m_LotWidth = 1;
            clone.m_LotDepth = 1;
            var terraform = clone.AddOrGetComponent<BuildingTerraformOverride>();
            terraform.m_DontRaise = true;
            terraform.m_DontLower = true;

            PruneSubObjects(clone, keep: info =>
                info.m_Position.y <= -10f
                && NameOf(info.m_Object) != "Pedestrian Access Location");
            // One access point, moved underground beside the spawns
            // (local -9.8, -19) so invisible paths can connect and
            // the building is not flagged as having no pedestrian
            // access. Reuses the vanilla access sub-object prefab.
            AddUndergroundAccess(clone, source);
            PruneSubNets(clone, keep: info =>
                NameOf(info.m_NetPrefab) == "Double Subway Track");
            // Platform visual: station track composition instead of
            // plain track (curve/nodes unchanged, y=-20, x=+-100).
            if (stationTrack != null
                && clone.TryGet<ObjectSubNets>(out var subNets)
                && subNets.m_SubNets != null)
            {
                for (int i = 0; i < subNets.m_SubNets.Length; i++)
                {
                    var info = subNets.m_SubNets[i];
                    info.m_NetPrefab = stationTrack;
                    subNets.m_SubNets[i] = info;
                }
                Mod.log.Info("Metro Studio: platform clone track = "
                    + stationTrack.name + ".");
            }

            clone.Remove<ObjectSubAreas>();
            clone.Remove<ObjectSubLanes>();
            clone.Remove<UIObject>();
            clone.Remove<Unlockable>();
            clone.Remove<UnlockOnBuild>();
            clone.Remove<ObsoleteIdentifiers>();
            clone.Remove<EffectSource>();
            return clone;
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

        private static void AddUndergroundAccess(
            BuildingPrefab clone, BuildingPrefab source)
        {
            if (!source.TryGet<ObjectSubObjects>(out var sourceSubs)
                || sourceSubs.m_SubObjects == null) return;
            foreach (var info in sourceSubs.m_SubObjects)
            {
                if (NameOf(info.m_Object) != "Pedestrian Access Location")
                    continue;
                var access = info;
                access.m_Position = new float3(-9.8f, -19f, 0f);
                if (!clone.TryGet<ObjectSubObjects>(out var subs)
                    || subs.m_SubObjects == null) return;
                var list = new List<ObjectSubObjectInfo>(subs.m_SubObjects)
                    { access };
                subs.m_SubObjects = list.ToArray();
                return;
            }
        }
    }
}
