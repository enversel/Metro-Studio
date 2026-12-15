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

        private PrefabSystem _prefabs;
        private EntityQuery _buildings;
        private int _attempts;
        private bool _failed;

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
                var platformSource = FindSource(PlatformSourceName);
                if (source == null || platformSource == null) return;
                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = Register(
                        MakePlatformClone(platformSource));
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

        /// <summary>
        /// Platform body only, from the elevated station sunk
        /// underground: platform mesh (not the pillar mesh),
        /// platform-level sub-objects (stops, spawns, access,
        /// fences, lights at local y&gt;=10), station track subnet.
        /// Ground-level parts (entrance spawns, rocks, virtual
        /// pillars, pavement) are pruned so nothing surfaces.
        /// </summary>
        private static BuildingPrefab MakePlatformClone(
            BuildingPrefab source)
        {
            var clone = (BuildingPrefab)source.Clone(PlatformPrefabName);
            // Mesh 0 is the platform structure; mesh 1 is the
            // pillar/legs down to the ground, which must not poke
            // through the surface from underground.
            if (clone.m_Meshes != null && clone.m_Meshes.Length > 1)
                clone.m_Meshes = new[] { clone.m_Meshes[0] };
            clone.m_LotWidth = 1;
            clone.m_LotDepth = 1;
            var terraform = clone.AddOrGetComponent<BuildingTerraformOverride>();
            terraform.m_DontRaise = true;
            terraform.m_DontLower = true;

            PruneSubObjects(clone, keep: info =>
                info.m_Position.y >= 10f && info.m_ParentMesh != 1);
            // Track subnet already is Station Middle with the
            // Elevated upgrade (survey); keep it untouched so the
            // platform composition pieces render. ParentMesh=0
            // stays valid because mesh 0 is kept.
            PruneSubNets(clone, keep: info =>
                NameOf(info.m_NetPrefab).Contains("Subway Track"));

            clone.Remove<ObjectSubAreas>();
            clone.Remove<ObjectSubLanes>();
            clone.Remove<StandingObject>();
            clone.Remove<UIObject>();
            clone.Remove<Unlockable>();
            clone.Remove<UnlockOnBuild>();
            clone.Remove<ObsoleteIdentifiers>();
            clone.Remove<EffectSource>();
            Mod.log.Info("Metro Studio: platform clone from "
                + PlatformSourceName + " (platform mesh + station track).");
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

    }
}
