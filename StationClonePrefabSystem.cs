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
    /// and a clone is used only some frames after registration,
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
        // 2026-12-15), so the pruned platform was invisible except
        // for track/stops. Borrow the small surface station's mesh
        // (SubwayStation03, 151.6x31.6, track at its local y=0,
        // z=-4) as the underground platform visual, sunk to the
        // built-in track level y=-20 and shifted z+4 so its track
        // centreline aligns with SubwayStation01's (z=0).
        private const string PlatformMeshSourceName = "SubwayStation03";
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
            if (_failed || _attempts > 600) return;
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
                var meshSource = FindSource(PlatformMeshSourceName);
                if (meshSource == null) return;

                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = Register(MakePlatformClone(source, meshSource));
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

        /// <summary>Underground body only: no entrance, no surface parts.</summary>
        private static BuildingPrefab MakePlatformClone(
            BuildingPrefab source, BuildingPrefab meshSource)
        {
            var clone = (BuildingPrefab)source.Clone(PlatformPrefabName);
            // Entrance mesh out, borrowed platform mesh in (see
            // PlatformMeshSourceName). Mesh index stays 0, so
            // sub-objects parented to mesh 0 keep their anchor.
            if (meshSource.m_Meshes != null && meshSource.m_Meshes.Length > 0)
            {
                var mesh = meshSource.m_Meshes[0];
                mesh.m_Position = new float3(0f, -20f, 4f);
                clone.m_Meshes = new[] { mesh };
                Mod.log.Info("Metro Studio: platform clone mesh = "
                    + NameOf(mesh.m_Mesh) + " at local (0,-20,4).");
            }
            else
            {
                clone.m_Meshes = new ObjectMeshInfo[0];
                Mod.log.Warn("Metro Studio: SubwayStation03 has no mesh; "
                    + "underground platform will be invisible.");
            }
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
