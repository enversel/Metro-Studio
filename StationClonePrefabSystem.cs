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
    /// Registers both save-compatible platform names and new builds with
    /// an elevated-station mesh, the native underground rail course and
    /// stop pair, and a ground-level building origin. The entrance and
    /// the unchanged vanilla comparison clone are separate prefabs.
    /// Register in PrefabUpdate before PrefabInitializeSystem.
    /// </summary>
    public sealed partial class StationClonePrefabSystem : GameSystemBase
    {
        public const string PlatformPrefabName = "MetroStudio Underground Platform";
        public const string ExitPrefabName = "MetroStudio Station Exit";
        private const string AlignedExitName = "MetroStudio Station Exit Aligned";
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
        private const string StopPrefabName = "Integrated Subway Stop - Middle";
        private const string ShaftCoreName = "MetroStudio Independent Shaft Core";
        private const string AccessB1RootName = "MetroStudio B1 Street Access";
        private const string AccessB1PlatformName = "MetroStudio B1 Station Platform";
        private const string ShaftUpperName = "MetroStudio C2 Upper Platform";
        private const string ShaftLowerName = "MetroStudio C2 Lower Platform";
        private const string VanillaB1CloneName = "MetroStudio B1 Vanilla Comparison";

        private PrefabSystem _prefabs;
        private EntityQuery _buildings;
        private int _attempts;
        private bool _failed;

        /// <summary>Legacy sunk-origin clone, kept registered so
        /// stations built before depth clones still resolve.</summary>
        public Entity PlatformPrefab { get; private set; }
        public Entity ExitPrefab { get; private set; }
        public Entity AlignedExitPrefab { get; private set; }
        public Entity AccessB1Root { get; private set; }
        public Entity IndependentShaftCore { get; private set; }
        private static readonly int[] IndependentDepths = { -20, -30, -40, -50 };
        private readonly Dictionary<int, Entity> _independentModules = new Dictionary<int, Entity>();
        private static string IndependentModuleName(int depth) => "MetroStudio Independent Shaft Platform " + depth;
        public Entity IndependentModuleForDepth(int depth)
            => _independentModules.TryGetValue(depth, out var module) ? module : Entity.Null;
        public Entity StreetEntrancePrefab(int number) => number == 1 ? AccessB1Root : ExitPrefab;
        public Entity AccessB1Platform { get; private set; }
        public Entity VanillaB1Clone { get; private set; }
        public Entity ShaftUpperPlatform { get; private set; }
        public Entity ShaftLowerPlatform { get; private set; }
        private readonly Dictionary<int, Entity> _depthClones =
            new Dictionary<int, Entity>();
        private readonly Dictionary<int, Entity> _nativeDepthClones = new Dictionary<int, Entity>();
        private readonly Dictionary<int, Entity> _shaftModules = new Dictionary<int, Entity>();
        private static string ShaftModuleName(int depth) => "MetroStudio Shared Shaft Platform " + depth;
        public Entity ShaftModuleForDepth(int depth)
        {
            if (depth == -20) return ShaftUpperPlatform;
            if (depth == -30) return ShaftLowerPlatform;
            return _shaftModules.TryGetValue(depth, out var module) ? module : Entity.Null;
        }
        private bool _trackWaitLogged;
        private bool _missingNativeTrackLogged;

        private bool AllRegistered => PlatformPrefab != Entity.Null && ExitPrefab != Entity.Null
            && AlignedExitPrefab != Entity.Null && VanillaB1Clone != Entity.Null && _depthClones.Count >= CloneDepths.Length
            && _nativeDepthClones.Count >= CloneDepths.Length
            && AccessB1Root != Entity.Null && AccessB1Platform != Entity.Null
            && ShaftUpperPlatform != Entity.Null && ShaftLowerPlatform != Entity.Null
            && _shaftModules.Count == CloneDepths.Length - 2
            && IndependentShaftCore != Entity.Null
            && _independentModules.Count == IndependentDepths.Length;

        /// <summary>Depth clone whose track sits at the given
        /// depth with the building origin at ground level, or
        /// Null when the depth has no clone / is not ready.</summary>
        public Entity PlatformPrefabForDepth(double depth)
        {
            int key = (int)Math.Round(depth);
            if (Math.Abs(depth - key) > 0.01) return Entity.Null;
            return _nativeDepthClones.TryGetValue(key, out var e)
                && IsReady(e) ? e : Entity.Null;
        }

        private static string DepthCloneName(int depth)
            => PlatformPrefabName + " " + depth;
        private static string NativeDepthCloneName(int depth)
            => "MetroStudio Native Rail Platform " + depth;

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
            if (AllRegistered && RegisteredFrame >= 0) return;
            if (_buildings.IsEmptyIgnoreFilter) return;
            _attempts++;
            try
            {
                // Already registered (world reload): just map them.
                if (PlatformPrefab == Entity.Null)
                    PlatformPrefab = FindExisting(PlatformPrefabName);
                if (ExitPrefab == Entity.Null)
                    ExitPrefab = FindExisting(ExitPrefabName);
                if (AlignedExitPrefab == Entity.Null)
                {
                    AlignedExitPrefab = FindExisting(AlignedExitName);
                    if (AlignedExitPrefab != Entity.Null
                        && _prefabs.TryGetPrefab<BuildingPrefab>(AlignedExitPrefab, out var aligned)
                        && aligned != null)
                    {
                        var donorSource = FindSource(TypeOneName);
                        if (donorSource != null && TryMeasureLayout(donorSource, out var layout)
                            && aligned.m_Meshes != null && aligned.m_Meshes.Length > 0
                            && donorSource.m_Meshes.Length == aligned.m_Meshes.Length
                            && (aligned.m_Meshes[0].m_Mesh == donorSource.m_Meshes[0].m_Mesh
                                || NameOf(aligned.m_Meshes[0].m_Mesh) == DimmedExitRenderName(0)))
                            SetTypeOneLayout(donorSource, layout);
                    }
                }
                if (AccessB1Root == Entity.Null)
                    AccessB1Root = FindExisting(AccessB1RootName);
                if (AccessB1Platform == Entity.Null)
                    AccessB1Platform = FindExisting(AccessB1PlatformName);
                if (ShaftUpperPlatform == Entity.Null)
                    ShaftUpperPlatform = FindExisting(ShaftUpperName);
                if (ShaftLowerPlatform == Entity.Null)
                    ShaftLowerPlatform = FindExisting(ShaftLowerName);
                if (VanillaB1Clone == Entity.Null)
                    VanillaB1Clone = FindExisting(VanillaB1CloneName);
                foreach (int depth in CloneDepths)
                {
                    MapExistingDepth(_depthClones, depth, DepthCloneName(depth));
                    MapExistingDepth(_nativeDepthClones, depth, NativeDepthCloneName(depth));
                    if (depth != -20 && depth != -30)
                        MapExistingDepth(_shaftModules, depth, ShaftModuleName(depth));
                }
                if (IndependentShaftCore == Entity.Null)
                    IndependentShaftCore = FindExisting(ShaftCoreName);
                foreach (int depth in IndependentDepths)
                    MapExistingDepth(_independentModules, depth, IndependentModuleName(depth));
                if (AllRegistered)
                {
                    if (RegisteredFrame < 0)
                        RegisteredFrame = UnityEngine.Time.frameCount;
                    return;
                }

                var source = FindSource(SourceName);
                var platformSource = FindSource(PlatformSourceName);
                if (source == null || platformSource == null) return;
                if (VanillaB1Clone == Entity.Null)
                    VanillaB1Clone = Register((BuildingPrefab)source.Clone(VanillaB1CloneName));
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
                if (track == null && !_missingNativeTrackLogged)
                {
                    _missingNativeTrackLogged = true;
                    Mod.log.Warn($"Metro Studio [probe] native rail '{TrackPrefabName}' not ready; "
                        + "only compatibility clones can be registered until it is available.");
                }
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
                if (AlignedExitPrefab == Entity.Null)
                    AlignedExitPrefab = Register(MakeExitClone(source, align: true));

                // Keep the previous prefab names/definitions for saves, but
                // never use them for new platforms. Native clones take the
                // full authored rail and stop pair from SubwayStation01.
                var donor = FindNativeRail(source);
                if (track != null && donor != null)
                    foreach (int depth in CloneDepths)
                        if (!_nativeDepthClones.ContainsKey(depth))
                        {
                            var e = Register(MakePlatformClone(platformSource,
                                NativeDepthCloneName(depth), depth - 10f, track, source, donor));
                            if (e != Entity.Null) _nativeDepthClones[depth] = e;
                        }
                if (track != null && donor != null)
                {
                    RegisterSplitB1(source, platformSource, track, donor);
                    RegisterIndependentShaft(source, platformSource, track, donor);
                }

                if (RegisteredFrame < 0 && ExitPrefab != Entity.Null)
                {
                    RegisteredFrame = UnityEngine.Time.frameCount;
                    Mod.log.Info($"Metro Studio [probe] ready: {_nativeDepthClones.Count} native-rail depths, "
                        + $"{_depthClones.Count} compatibility depths, exit and vanilla comparison clone.");
                }
            }
            catch (Exception e)
            {
                Mod.log.Warn("Metro Studio: station clone registration failed: " + e.Message);
                _failed = true;
            }
        }

        private void MapExistingDepth(Dictionary<int, Entity> clones, int depth, string name)
        {
            if (clones.ContainsKey(depth)) return;
            var e = FindExisting(name);
            if (e != Entity.Null) clones[depth] = e;
        }

        private static ObjectSubNetInfo FindNativeRail(BuildingPrefab vanilla)
        {
            if (!vanilla.TryGet<ObjectSubNets>(out var nets) || nets.m_SubNets == null) return null;
            foreach (var net in nets.m_SubNets)
                if (NameOf(net.m_NetPrefab) == TrackPrefabName) return net;
            return null;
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
            NetPrefab plainTrack, BuildingPrefab vanilla = null, ObjectSubNetInfo donor = null)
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
                info.m_Position.y >= 10f && info.m_ParentMesh != 1
                && (donor == null || NameOf(info.m_Object) != StopPrefabName));
            ShiftSubObjects(clone, shiftY);
            if (donor != null)
            {
                // B1 is an exact copy of the vanilla rail. Other
                // depths offset each authored point exactly once.
                float delta = 10f + shiftY - donor.m_BezierCurve.a.y;
                CopyNativeRailAndStops(clone, vanilla, donor, delta);
            }
            else
            {
                // Historical geometry retained under the old names for saves.
                // New builds never take this forced-Tunnel branch.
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

        private static void CopyNativeRailAndStops(BuildingPrefab clone,
            BuildingPrefab vanilla, ObjectSubNetInfo donor, float delta)
        {
            if (!clone.TryGet<ObjectSubNets>(out var nets)
                || !vanilla.TryGet<ObjectSubNets>(out var vanillaNets)
                || !clone.TryGet<ObjectSubObjects>(out var objects)
                || !vanilla.TryGet<ObjectSubObjects>(out var vanillaObjects)
                || vanillaObjects.m_SubObjects == null)
                throw new InvalidOperationException("Missing vanilla rail/stop components.");
            var curve = donor.m_BezierCurve;
            curve.a.y += delta;
            curve.b.y += delta;
            curve.c.y += delta;
            curve.d.y += delta;
            nets.m_InvertWhen = vanillaNets.m_InvertWhen;
            nets.m_SubNets = new[] { new ObjectSubNetInfo
            {
                m_NetPrefab = donor.m_NetPrefab,
                m_BezierCurve = curve,
                m_NodeIndex = donor.m_NodeIndex,
                m_ParentMesh = donor.m_ParentMesh,
                // The working vanilla underground station needs no
                // forced Tunnel upgrade on this owned rail segment.
                m_Upgrades = donor.m_Upgrades == null ? null
                    : (NetPieceRequirements[])donor.m_Upgrades.Clone(),
            }};

            var children = new List<ObjectSubObjectInfo>(objects.m_SubObjects);
            int stops = 0;
            foreach (var child in vanillaObjects.m_SubObjects)
            {
                if (NameOf(child.m_Object) != StopPrefabName
                    || Math.Abs(child.m_Position.y - donor.m_BezierCurve.a.y) > 0.1f) continue;
                children.Add(CopySubObject(child, delta));
                stops++;
            }
            if (stops != 2)
                throw new InvalidOperationException($"Expected two vanilla integrated subway stops, found {stops}.");
            objects.m_SubObjects = children.ToArray();
        }

        private static ObjectSubObjectInfo CopySubObject(ObjectSubObjectInfo src, float shiftY)
            => new ObjectSubObjectInfo
            {
                m_Object = src.m_Object,
                m_Position = src.m_Position + new float3(0f, shiftY, 0f),
                m_Rotation = src.m_Rotation,
                m_ParentMesh = src.m_ParentMesh,
                m_GroupIndex = src.m_GroupIndex,
                m_Probability = src.m_Probability,
                m_Age = src.m_Age,
                m_PreserveAge = src.m_PreserveAge,
                m_ColorVariation = src.m_ColorVariation,
            };

        private static void ShiftSubObjects(
            BuildingPrefab clone, float shiftY)
        {
            if (!clone.TryGet<ObjectSubObjects>(out var subObjects)
                || subObjects.m_SubObjects == null) return;
            var copies = new ObjectSubObjectInfo[subObjects.m_SubObjects.Length];
            for (int i = 0; i < copies.Length; i++)
                copies[i] = CopySubObject(subObjects.m_SubObjects[i], shiftY);
            subObjects.m_SubObjects = copies;
        }

        /// <summary>Entrance only: no track, no stops, no station.</summary>
        private BuildingPrefab MakeExitClone(BuildingPrefab source, bool stationRoot = false, bool align = false)
        {
            var clone = (BuildingPrefab)source.Clone(stationRoot ? AccessB1RootName : align ? AlignedExitName : ExitPrefabName);
            PruneSubObjects(clone, keep: info =>
                info != null && info.m_Position.y > -10f
                && NameOf(info.m_Object) != "Integrated Subway Stop - Middle"
                && (!align || IsPedestrianExitMarker(info)));
            if (align) RemoveExitDecorativeSurfaces(clone);
            PruneSubNets(clone, keep: info =>
                NameOf(info.m_NetPrefab) == "Invisible Pedestrian Path");

            if (!stationRoot) clone.Remove<TransportStation>();
            clone.Remove<UIObject>();
            clone.Remove<Unlockable>();
            clone.Remove<UnlockOnBuild>();
            clone.Remove<ObsoleteIdentifiers>();
            clone.Remove<EffectSource>();
            RemoveStationPerimeterFences(clone);
            if (stationRoot) return clone;
            ApplyTypeOneVisual(clone, align);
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

        private void RegisterSplitB1(BuildingPrefab vanilla, BuildingPrefab elevated,
            NetPrefab track, ObjectSubNetInfo donor)
        {
            if (AccessB1Root == Entity.Null)
                AccessB1Root = Register(MakeExitClone(vanilla, stationRoot: true));
            if (AccessB1Root == Entity.Null
                || !_prefabs.TryGetPrefab<BuildingPrefab>(AccessB1Root, out var root)
                || root == null) return;
            if (AccessB1Platform == Entity.Null)
                AccessB1Platform = Register(MakeAccessModule(elevated, AccessB1PlatformName,
                    -20f, track, vanilla, donor, root, null));
            if (ShaftUpperPlatform == Entity.Null)
                ShaftUpperPlatform = Register(MakeAccessModule(elevated, ShaftUpperName,
                    -20f, track, vanilla, donor, root, 1));
            if (ShaftLowerPlatform == Entity.Null)
                ShaftLowerPlatform = Register(MakeAccessModule(elevated, ShaftLowerName,
                    -30f, track, vanilla, donor, root, 2));
            foreach (int depth in CloneDepths)
            {
                if (depth == -20 || depth == -30 || _shaftModules.ContainsKey(depth)) continue;
                var e = Register(MakeAccessModule(elevated, ShaftModuleName(depth),
                    depth, track, vanilla, donor, root, 10 + (-depth / 5)));
                if (e != Entity.Null) _shaftModules[depth] = e;
            }
        }

        private void RegisterIndependentShaft(BuildingPrefab vanilla, BuildingPrefab elevated,
            NetPrefab track, ObjectSubNetInfo donor)
        {
            if (IndependentShaftCore == Entity.Null)
            {
                var core = (BuildingPrefab)vanilla.Clone(ShaftCoreName);
                core.m_Meshes = Array.Empty<ObjectMeshInfo>();
                core.m_LotWidth = core.m_LotDepth = 1;
                core.Remove<ObjectSubObjects>();
                core.Remove<ObjectSubNets>();
                core.Remove<ObjectSubAreas>();
                RemoveStationPerimeterFences(core);
                core.Remove<UIObject>();
                core.Remove<Unlockable>();
                core.Remove<UnlockOnBuild>();
                core.Remove<ObsoleteIdentifiers>();
                core.Remove<EffectSource>();
                core.Remove<BuildingTerraformOverride>();
                var terraform = core.AddComponent<BuildingTerraformOverride>();
                terraform.m_DontRaise = true;
                terraform.m_DontLower = true;
                terraform.m_AdditionalSmoothAreas = Array.Empty<BuildingTerraformOverride.SubLot>();
                IndependentShaftCore = Register(core);
            }
            if (IndependentShaftCore == Entity.Null
                || !_prefabs.TryGetPrefab<BuildingPrefab>(IndependentShaftCore, out var root)
                || root == null) return;
            foreach (int depth in IndependentDepths)
                if (!_independentModules.ContainsKey(depth))
                {
                    var module = Register(MakeAccessModule(elevated, IndependentModuleName(depth),
                        depth, track, vanilla, donor, root, 20 + (-depth / 5)));
                    if (module != Entity.Null) _independentModules.Add(depth, module);
                }
        }

        private static BuildingPrefab MakeAccessModule(BuildingPrefab source, string name,
            float depth, NetPrefab track, BuildingPrefab vanilla, ObjectSubNetInfo donor,
            BuildingPrefab root, int? walkGroup)
        {
            var platform = MakePlatformClone(source, name, depth - 10f, track, vanilla, donor);
            if (walkGroup.HasValue && platform.TryGet<ObjectSubObjects>(out var objects))
            {
                // Inside auto-links only pair equal groups. Keep the street
                // entrance and each floor separate; a real path joins them.
                for (int i = 0; i < objects.m_SubObjects.Length; i++)
                {
                    var info = objects.m_SubObjects[i];
                    if (info.m_Object == null
                        || !info.m_Object.TryGet<Game.Prefabs.SpawnLocation>(out var spawn)
                        || spawn.m_ConnectionType != Game.Prefabs.RouteConnectionType.Pedestrian) continue;
                    var child = CopySubObject(info, 0f);
                    child.m_GroupIndex = walkGroup.Value;
                    objects.m_SubObjects[i] = child;
                }
            }
            // The surface root is the only serviced building. ServiceUpgrade
            // makes the native prefab initializer mark this child NoRoadConnection.
            platform.Remove<Workplace>();
            platform.Remove<ServiceConsumption>();
            if (platform.TryGet<PlaceableObject>(out var placeable))
            {
                placeable.m_ConstructionCost = 0;
                placeable.m_XPReward = 0;
            }
            var upgrade = platform.AddComponent<ServiceUpgrade>();
            upgrade.m_Buildings = new[] { root };
            upgrade.m_UpgradeCost = 0;
            upgrade.m_XPReward = 0;
            return platform;
        }

        private static bool IsPedestrianExitMarker(ObjectSubObjectInfo child)
        {
            var prefab = child.m_Object;
            if (prefab == null) return false;
            var name = NameOf(prefab);
            return name == "Pedestrian Spawn Location" || name == "Pedestrian Access Location"
                || (prefab.TryGet<Game.Prefabs.SpawnLocation>(out var marker)
                    && marker.m_ConnectionType == Game.Prefabs.RouteConnectionType.Pedestrian);
        }

        private static void RemoveExitDecorativeSurfaces(BuildingPrefab clone)
        {
            if (!clone.TryGet<ObjectSubAreas>(out var spec) || spec.m_SubAreas == null) return;
            var kept = new List<ObjectSubAreaInfo>(spec.m_SubAreas.Length);
            foreach (var area in spec.m_SubAreas)
            {
                var name = NameOf(area?.m_AreaPrefab);
                if (name == "Tiles Surface Placeholder" || name == "Pavement Surface 01"
                    || name == "Grass Surface 01") continue;
                kept.Add(area);
            }
            Mod.log.Info($"[station decor] {clone.name}: kept {kept.Count}/{spec.m_SubAreas.Length} authored areas.");
            spec.m_SubAreas = kept.ToArray();
        }

        // These ground-level geometry lanes are separate from the
        // invisible pedestrian SubNets and from modelled stair handrails.
        private static void RemoveStationPerimeterFences(BuildingPrefab clone)
        {
            if (!clone.TryGet<ObjectSubLanes>(out var spec) || spec.m_SubLanes == null) return;
            var kept = new List<ObjectSubLaneInfo>(spec.m_SubLanes.Length);
            foreach (var lane in spec.m_SubLanes)
                if (NameOf(lane?.m_LanePrefab) != "FenceResidentialLow02") kept.Add(lane);
            int removed = spec.m_SubLanes.Length - kept.Count;
            if (removed == 0) return;
            if (kept.Count == 0) clone.Remove<ObjectSubLanes>();
            else spec.m_SubLanes = kept.ToArray();
            Mod.log.Info($"[station decor] {clone.name}: removed {removed} stock perimeter fence lanes.");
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
