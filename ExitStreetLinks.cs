using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using PedLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using Curve = Game.Net.Curve;
using Area = Game.Areas.Area;
using AreaNode = Game.Areas.Node;
using AreaFlags = Game.Areas.AreaFlags;

namespace MetroStudio
{
    // Track the independent native landing and both portals as one unit.
    public struct MetroExitStreetLink : IComponentData, IQueryTypeParameter, ISerializable
    {
        public Entity Root, Exit, Ramp, Street;
        public Entity Landing, StreetPortal;
        public int Group, Number;
        public float3 Mouth, Sidewalk;
        public void Serialize<T>(T writer) where T : IWriter
        {
            writer.Write(2);
            writer.Write(Root); writer.Write(Exit); writer.Write(Ramp); writer.Write(Street);
            writer.Write(Group); writer.Write(Number);
            writer.Write(Mouth); writer.Write(Sidewalk);
            writer.Write(Landing); writer.Write(StreetPortal);
        }
        public void Deserialize<T>(T reader) where T : IReader
        {
            reader.Read(out int version);
            reader.Read(out Root); reader.Read(out Exit); reader.Read(out Ramp); reader.Read(out Street);
            reader.Read(out Group); reader.Read(out Number);
            reader.Read(out Mouth); reader.Read(out Sidewalk);
            Landing = Entity.Null;
            StreetPortal = Entity.Null;
            if (version >= 2) { reader.Read(out Landing); reader.Read(out StreetPortal); }
        }
    }

    internal sealed partial class RoadAccessAuditSystem
    {
        private Entity _accessPrefab, _landingPrefab;
        private RoadSnap _streetSearch;
        private EntityQuery _accessLinks;
        private EntityQuery _accessPrefabQuery, _landingPrefabQuery;
        private bool _streetQueriesReady;
        private int _nextStreetCheck;
        private readonly System.Collections.Generic.Dictionary<Entity, int> _pendingStreet
            = new System.Collections.Generic.Dictionary<Entity, int>();

        private void TryLinkStreet(SurfaceProbe p, Entity ramp, float3 mouth)
        {
            string tag = $"Metro Studio [exit street] group={p.Group} exit={p.Number}";
            _streetSearch ??= new RoadSnap(EntityManager, World);
            if (!_streetSearch.TryFindPublicWalk(mouth, out var street, out var sidewalk))
            {
                Mod.log.Info($"{tag} no nearby same-side sidewalk.");
                return;
            }

            if (!Live(_accessPrefab))
            {
                var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
                using var entities = _accessPrefabQuery.ToEntityArray(Allocator.Temp);
                foreach (var e in entities)
                {
                    if (!prefabs.TryGetPrefab<PrefabBase>(e, out var prefab) || prefab == null
                        || prefab.name != "Pedestrian Access Location") continue;
                    var types = EntityManager.GetComponentData<RouteConnectionData>(e);
                    if (types.m_AccessConnectionType != RouteConnectionType.Pedestrian
                        || types.m_RouteConnectionType != RouteConnectionType.Pedestrian) continue;
                    _accessPrefab = e;
                    break;
                }
            }
            if (!Live(_accessPrefab))
            {
                Mod.log.Info($"{tag} native pedestrian access prefab unavailable.");
                return;
            }

            if (!Live(_landingPrefab))
            {
                var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
                using var candidates = _landingPrefabQuery.ToEntityArray(Allocator.Temp);
                foreach (var e in candidates)
                {
                    if (!prefabs.TryGetPrefab<PrefabBase>(e, out var prefab) || prefab == null
                        || prefab.name != "Walking Area") continue;
                    _landingPrefab = e;
                    break;
                }
            }
            if (!Live(_landingPrefab))
            {
                Mod.log.Info($"{tag} Walking Area prefab unavailable.");
                return;
            }

            var flat = sidewalk - mouth;
            flat.y = 0;
            float span = math.length(flat);
            if (span < 0.10f)
            {
                Mod.log.Info($"{tag} landing skipped: endpoints are nearly coincident ({span:F2}m).");
                return;
            }
            var forward = flat / span;
            var across = new float3(forward.z, 0, -forward.x) * 0.6f;
            var rampPoint = mouth + new float3(0, 0.04f, 0);
            var streetPoint = sidewalk + new float3(0, 0.04f, 0);
            var from = rampPoint - forward * 0.25f;
            var to = streetPoint + forward * 0.12f;
            var terrain = World.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData(true);
            var rampElevation = rampPoint.y - TerrainUtils.SampleHeight(ref terrain, rampPoint);
            var streetElevation = streetPoint.y - TerrainUtils.SampleHeight(ref terrain, streetPoint);
            if (!NearSurface(rampElevation) || !NearSurface(streetElevation)
                || !NearSurface(from.y - TerrainUtils.SampleHeight(ref terrain, from + across))
                || !NearSurface(from.y - TerrainUtils.SampleHeight(ref terrain, from - across))
                || !NearSurface(to.y - TerrainUtils.SampleHeight(ref terrain, to + across))
                || !NearSurface(to.y - TerrainUtils.SampleHeight(ref terrain, to - across)))
            {
                Mod.log.Info($"{tag} landing skipped: footprint is not close to the terrain.");
                return;
            }

            using var areas = new NativeArray<Entity>(1, Allocator.Temp);
            using var markers = new NativeArray<Entity>(2, Allocator.Temp);
            EntityManager.CreateEntity(EntityManager.GetComponentData<AreaData>(_landingPrefab).m_Archetype, areas);
            var landing = areas[0];
            EntityManager.CreateEntity(EntityManager.GetComponentData<ObjectData>(_accessPrefab).m_Archetype, markers);
            var rampPortal = markers[0];
            var streetPortal = markers[1];
            if (!EntityManager.HasBuffer<AreaNode>(landing) || !HasPortalLanes(rampPortal) || !HasPortalLanes(streetPortal))
            {
                EntityManager.DestroyEntity(rampPortal);
                EntityManager.DestroyEntity(streetPortal);
                EntityManager.DestroyEntity(landing);
                Mod.log.Info($"{tag} landing/portal archetype is missing native components.");
                return;
            }

            Set(landing, new PrefabRef(_landingPrefab));
            Set(landing, new Area(AreaFlags.Complete));
            var outline = EntityManager.GetBuffer<AreaNode>(landing);
            outline.Clear();
            outline.Add(new AreaNode(from - across, 0));
            outline.Add(new AreaNode(to - across, 0));
            outline.Add(new AreaNode(to + across, 0));
            outline.Add(new AreaNode(from + across, 0));

            InitializePortal(rampPortal, rampPoint, rampElevation, forward);
            InitializePortal(streetPortal, streetPoint, streetElevation, -forward);
            Set(rampPortal, new MetroExitStreetLink
            {
                Root = p.Root, Exit = p.Exit, Ramp = ramp, Street = street, Group = p.Group, Number = p.Number,
                Mouth = mouth, Sidewalk = sidewalk, Landing = landing, StreetPortal = streetPortal
            });
            Touch(landing);
            Touch(rampPortal);
            Touch(streetPortal);
            _pendingStreet[rampPortal] = UnityEngine.Time.frameCount;
            Mod.log.Info($"{tag} landing submitted area={landing.Index} ramp={ramp.Index} street={street.Index} span={span:F2}m.");
        }

        private static bool NearSurface(float delta) => math.isfinite(delta) && math.abs(delta) <= 1.5f;

        private bool HasPortalLanes(Entity e) =>
            Live(e) && EntityManager.HasComponent<AccessLane>(e) && EntityManager.HasComponent<RouteLane>(e);

        private void InitializePortal(Entity entity, float3 position, float elevation, float3 direction)
        {
            Set(entity, new PrefabRef(_accessPrefab));
            Set(entity, new Game.Objects.Transform(position, quaternion.LookRotationSafe(direction, new float3(0, 1, 0))));
            Set(entity, new Game.Objects.Elevation(elevation, 0));
            if (EntityManager.HasComponent<PseudoRandomSeed>(entity))
                EntityManager.SetComponentData(entity, new PseudoRandomSeed((ushort)1));
        }

        private void Touch(Entity e)
        {
            if (!EntityManager.HasComponent<Updated>(e)) EntityManager.AddComponent<Updated>(e);
        }

        private void Set<T>(Entity e, T data) where T : unmanaged, IComponentData
        {
            if (EntityManager.HasComponent<T>(e)) EntityManager.SetComponentData(e, data);
            else EntityManager.AddComponentData(e, data);
        }

        private bool At(Entity lane, float t, float3 target)
        {
            if (!IsLiveLane(lane) || !EntityManager.HasComponent<Curve>(lane)
                || !math.isfinite(t) || t < 0 || t > 1) return false;
            var at = MathUtils.Position(EntityManager.GetComponentData<Curve>(lane).m_Bezier, t);
            return math.distancesq(at, target) <= 1.5f * 1.5f;
        }

        private bool JoinsLanding(Entity portal, Entity landing, Entity target, float3 endpoint, out Entity landingLane)
        {
            landingLane = Entity.Null;
            if (!HasPortalLanes(portal)) return false;
            var access = EntityManager.GetComponentData<AccessLane>(portal);
            var route = EntityManager.GetComponentData<RouteLane>(portal);
            var a = access.m_Lane;
            var b = route.m_EndLane;
            if (!At(a, access.m_CurvePos, endpoint) || !At(b, route.m_EndCurvePos, endpoint)) return false;
            if (OwnerOf(a) == landing && OwnerOf(b) == target && EntityManager.HasComponent<PedLane>(b))
                landingLane = a;
            else if (OwnerOf(b) == landing && OwnerOf(a) == target && EntityManager.HasComponent<PedLane>(a))
                landingLane = b;
            return landingLane != Entity.Null;
        }

        private void AuditStreetLinks()
        {
            int frame = UnityEngine.Time.frameCount;
            if (frame < _nextStreetCheck) return;
            _nextStreetCheck = frame + 60;
            if (!_streetQueriesReady)
            {
                _accessLinks = GetEntityQuery(ComponentType.ReadOnly<MetroExitStreetLink>(),
                    ComponentType.Exclude<Deleted>());
                _accessPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<ObjectData>(),
                    ComponentType.ReadOnly<RouteConnectionData>());
                _landingPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<AreaData>());
                _streetQueriesReady = true;
            }
            using var entities = _accessLinks.ToEntityArray(Allocator.Temp);
            foreach (var marker in entities)
            {
                var link = EntityManager.GetComponentData<MetroExitStreetLink>(marker);
                string tag = $"Metro Studio [exit street] group={link.Group} exit={link.Number}";
                if (!IsMember(link.Root, link.Group) || !IsMember(link.Exit, link.Group)
                    || !Live(link.Ramp) || !Live(link.Street) || !Live(link.Landing) || !Live(link.StreetPortal))
                {
                    RemoveLanding(marker, link);
                    Mod.log.Info($"{tag} landing removed: missing or obsolete endpoint.");
                    continue;
                }

                bool ramp = JoinsLanding(marker, link.Landing, link.Ramp, link.Mouth, out var rampLane);
                bool street = JoinsLanding(link.StreetPortal, link.Landing, link.Street, link.Sidewalk, out var streetLane);
                if (ramp && street)
                {
                    if (_pendingStreet.Remove(marker))
                        Mod.log.Info($"{tag} landing endpoints linked area={link.Landing.Index} lanes={rampLane.Index}/{streetLane.Index}.");
                    continue;
                }
                if (!_pendingStreet.TryGetValue(marker, out var since))
                    _pendingStreet.Add(marker, frame);
                else if (frame - since >= 600)
                {
                    Mod.log.Info($"{tag} landing unresolved ramp={ramp} sidewalk={street} "
                        + $"rampPortal={PortalReport(marker)} sidewalkPortal={PortalReport(link.StreetPortal)}.");
                    RemoveLanding(marker, link);
                }
            }
        }

        private string PortalReport(Entity portal)
        {
            if (!HasPortalLanes(portal)) return "missing";
            var access = EntityManager.GetComponentData<AccessLane>(portal);
            var route = EntityManager.GetComponentData<RouteLane>(portal);
            return DescribeLane(access.m_Lane) + "->" + DescribeLane(route.m_EndLane);
        }

        private void RemoveLanding(Entity marker, MetroExitStreetLink link)
        {
            _pendingStreet.Remove(marker);
            if (Live(marker)) EntityManager.AddComponent<Deleted>(marker);
            if (Live(link.StreetPortal)) EntityManager.AddComponent<Deleted>(link.StreetPortal);
            if (Live(link.Landing)) EntityManager.AddComponent<Deleted>(link.Landing);
        }
    }
}
