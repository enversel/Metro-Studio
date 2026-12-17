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

namespace MetroStudio
{
    // Native access points must remain independent objects so the game searches
    // the public pedestrian network as well as the station's private ramp.
    public struct MetroExitStreetLink : IComponentData, IQueryTypeParameter, ISerializable
    {
        public Entity Root, Exit, Ramp, Street;
        public int Group, Number;
        public float3 Mouth, Sidewalk;
        public void Serialize<T>(T writer) where T : IWriter
        {
            writer.Write(1);
            writer.Write(Root); writer.Write(Exit); writer.Write(Ramp); writer.Write(Street);
            writer.Write(Group); writer.Write(Number);
            writer.Write(Mouth); writer.Write(Sidewalk);
        }
        public void Deserialize<T>(T reader) where T : IReader
        {
            reader.Read(out int _);
            reader.Read(out Root); reader.Read(out Exit); reader.Read(out Ramp); reader.Read(out Street);
            reader.Read(out Group); reader.Read(out Number);
            reader.Read(out Mouth); reader.Read(out Sidewalk);
        }
    }

    internal sealed partial class RoadAccessAuditSystem
    {
        private Entity _accessPrefab;
        private RoadSnap _streetSearch;
        private EntityQuery _accessLinks;
        private EntityQuery _accessPrefabQuery;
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

            var at = math.lerp(mouth, sidewalk, 0.5f);
            var terrain = World.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData(true);
            var y = TerrainUtils.SampleHeight(ref terrain, at);
            if (!math.isfinite(y) || math.abs(at.y - y) > 1.5f)
            {
                Mod.log.Info($"{tag} midpoint is not close to the terrain.");
                return;
            }
            var archetype = EntityManager.GetComponentData<ObjectData>(_accessPrefab).m_Archetype;
            // Use the bulk overload to avoid resolving the single-argument ReadOnlySpan overload
            // against the game's mod reference assemblies.
            using var markers = new NativeArray<Entity>(1, Allocator.Temp);
            EntityManager.CreateEntity(archetype, markers);
            var marker = markers[0];
            if (!EntityManager.HasComponent<AccessLane>(marker)
                || !EntityManager.HasComponent<RouteLane>(marker))
            {
                EntityManager.DestroyEntity(marker);
                Mod.log.Info($"{tag} native access archetype has no route lanes.");
                return;
            }
            var forward = sidewalk - mouth;
            forward.y = 0;
            var rotation = quaternion.LookRotationSafe(math.normalizesafe(forward, new float3(0, 0, 1)),
                new float3(0, 1, 0));
            Set(marker, new PrefabRef(_accessPrefab));
            Set(marker, new Game.Objects.Transform(at, rotation));
            Set(marker, new Game.Objects.Elevation(at.y - y, 0));
            if (EntityManager.HasComponent<PseudoRandomSeed>(marker))
                EntityManager.SetComponentData(marker, new PseudoRandomSeed((ushort)1));
            Set(marker, new MetroExitStreetLink
            {
                Root = p.Root, Exit = p.Exit, Ramp = ramp, Street = street, Group = p.Group, Number = p.Number,
                Mouth = mouth, Sidewalk = sidewalk
            });
            if (!EntityManager.HasComponent<Updated>(marker)) EntityManager.AddComponent<Updated>(marker);
            _pendingStreet[marker] = UnityEngine.Time.frameCount;
            Mod.log.Info($"{tag} submitted marker={marker.Index} ramp={ramp.Index} street={street.Index} at={at}.");
        }

        private void Set<T>(Entity e, T data) where T : unmanaged, IComponentData
        {
            if (EntityManager.HasComponent<T>(e)) EntityManager.SetComponentData(e, data);
            else EntityManager.AddComponentData(e, data);
        }

        private bool At(Entity lane, float t, float3 target)
        {
            if (!EntityManager.HasComponent<PedLane>(lane) || !EntityManager.HasComponent<Curve>(lane)
                || !math.isfinite(t) || t < 0 || t > 1) return false;
            var at = MathUtils.Position(EntityManager.GetComponentData<Curve>(lane).m_Bezier, t);
            return math.distancesq(at, target) <= 2.5f * 2.5f;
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
                _streetQueriesReady = true;
            }
            using var entities = _accessLinks.ToEntityArray(Allocator.Temp);
            foreach (var marker in entities)
            {
                var link = EntityManager.GetComponentData<MetroExitStreetLink>(marker);
                string tag = $"Metro Studio [exit street] group={link.Group} exit={link.Number}";
                if (!IsMember(link.Root, link.Group) || !IsMember(link.Exit, link.Group)
                    || !Live(link.Ramp) || !Live(link.Street))
                {
                    _pendingStreet.Remove(marker);
                    EntityManager.AddComponent<Deleted>(marker);
                    Mod.log.Info($"{tag} removed: endpoint no longer exists.");
                    continue;
                }

                var access = EntityManager.GetComponentData<AccessLane>(marker);
                var route = EntityManager.GetComponentData<RouteLane>(marker);
                var a = access.m_Lane;
                var b = route.m_EndLane;
                if (IsLiveLane(a) && IsLiveLane(b))
                {
                    var oa = OwnerOf(a);
                    var ob = OwnerOf(b);
                    bool matchA = oa == link.Ramp && ob == link.Street
                        && At(a, access.m_CurvePos, link.Mouth) && At(b, route.m_EndCurvePos, link.Sidewalk);
                    bool matchB = ob == link.Ramp && oa == link.Street
                        && At(b, route.m_EndCurvePos, link.Mouth) && At(a, access.m_CurvePos, link.Sidewalk);
                    if (matchA || matchB)
                    {
                        if (_pendingStreet.Remove(marker))
                            Mod.log.Info($"{tag} linked ramp={link.Ramp.Index} street={link.Street.Index} lanes={a.Index}/{b.Index}.");
                        continue;
                    }
                    // Do not keep an access point the engine routed to some other path.
                    _pendingStreet.Remove(marker);
                    EntityManager.AddComponent<Deleted>(marker);
                    Mod.log.Info($"{tag} rejected unexpected lanes={a.Index}/{b.Index} owners={oa.Index}/{ob.Index}.");
                }
                else if (!_pendingStreet.TryGetValue(marker, out var since))
                    _pendingStreet.Add(marker, frame);
                else if (frame - since >= 360)
                {
                    _pendingStreet.Remove(marker);
                    EntityManager.AddComponent<Deleted>(marker);
                    Mod.log.Info($"{tag} native pedestrian link did not resolve.");
                }
            }
        }
    }
}
