using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Routes;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using PedLane = Game.Net.PedestrianLane;
using Curve = Game.Net.Curve;

namespace MetroStudio
{
    // Track a station-owned access marker, or a legacy experimental landing.
    public struct MetroExitStreetLink : IComponentData, IQueryTypeParameter, ISerializable
    {
        public Entity Root, Exit, Ramp, Street;
        public Entity Landing, StreetPortal;
        public bool StationOwned;
        public int Group, Number;
        public float3 Mouth, Sidewalk;
        public void Serialize<T>(T writer) where T : IWriter
        {
            writer.Write(3);
            writer.Write(Root); writer.Write(Exit); writer.Write(Ramp); writer.Write(Street);
            writer.Write(Group); writer.Write(Number);
            writer.Write(Mouth); writer.Write(Sidewalk);
            writer.Write(Landing); writer.Write(StreetPortal);
            writer.Write(StationOwned ? 1 : 0);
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
            StationOwned = false;
            if (version >= 3) { reader.Read(out int stationOwned); StationOwned = stationOwned != 0; }
        }
    }

    internal sealed partial class RoadAccessAuditSystem
    {
        private RoadSnap _streetSearch;
        private EntityQuery _accessLinks;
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

            if (!EntityManager.HasBuffer<Game.Objects.SubObject>(p.Exit)
                || !EntityManager.HasBuffer<Game.Objects.SubObject>(p.Root))
            {
                Mod.log.Info($"{tag} station access unavailable: missing building subobjects.");
                return;
            }

            // Use the existing authored marker, not a newly spawned freestanding
            // connector. Leave the object, its rotation and both curves in place.
            var subObjects = EntityManager.GetBuffer<Game.Objects.SubObject>(p.Exit, true);
            var prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            Entity nearest = Entity.Null;
            float best = 2f * 2f;
            float3 markerPosition = default;
            for (int i = 0; i < subObjects.Length; i++)
            {
                var e = subObjects[i].m_SubObject;
                if (!HasPortalLanes(e) || OwnerOf(e) != p.Exit
                    || EntityManager.HasComponent<MetroExitStreetLink>(e)
                    || !EntityManager.HasComponent<Game.Objects.Transform>(e)
                    || !EntityManager.HasComponent<PrefabRef>(e)) continue;
                var prefabRef = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                if (!prefabs.TryGetPrefab<PrefabBase>(prefabRef, out var prefab) || prefab == null
                    || prefab.name != "Pedestrian Access Location") continue;
                var point = EntityManager.GetComponentData<Game.Objects.Transform>(e).m_Position;
                float d = math.distancesq(point, mouth);
                if (!math.isfinite(d) || d >= best) continue;
                best = d;
                nearest = e;
                markerPosition = point;
            }

            if (!Live(nearest) || !MoveAccessMarker(nearest, p.Exit, p.Root))
            {
                Mod.log.Info($"{tag} station access unavailable: no authored marker within 2m of the ramp mouth.");
                return;
            }
            EntityManager.AddComponentData(nearest, new MetroExitStreetLink
            {
                Root = p.Root, Exit = p.Exit, Ramp = ramp, Street = street, Group = p.Group, Number = p.Number,
                Mouth = mouth, Sidewalk = sidewalk, StationOwned = true
            });
            Touch(nearest);
            _pendingStreet[nearest] = UnityEngine.Time.frameCount;
            Mod.log.Info($"{tag} station access submitted marker={nearest.Index} at={markerPosition} "
                + $"previousOwner={p.Exit.Index} owner={p.Root.Index} ramp={ramp.Index} street={street.Index}.");
        }

        private bool MoveAccessMarker(Entity marker, Entity from, Entity to)
        {
            if (!Live(from) || !Live(to) || OwnerOf(marker) != from
                || !EntityManager.HasBuffer<Game.Objects.SubObject>(from)
                || !EntityManager.HasBuffer<Game.Objects.SubObject>(to)) return false;
            var old = EntityManager.GetBuffer<Game.Objects.SubObject>(from);
            var next = EntityManager.GetBuffer<Game.Objects.SubObject>(to);
            int i = AccessIndex(old, marker);
            if (i < 0 || AccessIndex(next, marker) >= 0) return false;

            var child = old[i];
            next.Add(child);
            old.RemoveAt(i);
            EntityManager.SetComponentData(marker, new Owner(to));
            return true;
        }

        private static int AccessIndex(DynamicBuffer<Game.Objects.SubObject> children, Entity marker)
        {
            for (int i = 0; i < children.Length; i++)
                if (children[i].m_SubObject == marker) return i;
            return -1;
        }

        private bool HasPortalLanes(Entity e) =>
            Live(e) && EntityManager.HasComponent<AccessLane>(e) && EntityManager.HasComponent<RouteLane>(e);

        private void Touch(Entity e)
        {
            if (!EntityManager.HasComponent<Updated>(e)) EntityManager.AddComponent<Updated>(e);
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
                _streetQueriesReady = true;
            }
            using var entities = _accessLinks.ToEntityArray(Allocator.Temp);
            foreach (var marker in entities)
            {
                var link = EntityManager.GetComponentData<MetroExitStreetLink>(marker);
                string tag = $"Metro Studio [exit street] group={link.Group} exit={link.Number}";
                if (link.StationOwned)
                {
                    AuditOwnedAccess(marker, link, frame, tag);
                    continue;
                }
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

        private void AuditOwnedAccess(Entity marker, MetroExitStreetLink link, int frame, string tag)
        {
            if (!IsMember(link.Root, link.Group) || !IsMember(link.Exit, link.Group))
            {
                _pendingStreet.Remove(marker);
                if (OwnerOf(marker) == link.Root)
                {
                    if (Live(link.Root) && EntityManager.HasBuffer<Game.Objects.SubObject>(link.Root))
                    {
                        var children = EntityManager.GetBuffer<Game.Objects.SubObject>(link.Root);
                        int index = AccessIndex(children, marker);
                        if (index >= 0) children.RemoveAt(index);
                    }
                    EntityManager.AddComponent<Deleted>(marker);
                }
                else EntityManager.RemoveComponent<MetroExitStreetLink>(marker);
                return;
            }
            if (!Live(link.Ramp) || !Live(link.Street) || OwnerOf(marker) != link.Root)
            {
                RestoreAccessMarker(marker, link, tag);
                return;
            }
            if (HasPortalLanes(marker))
            {
                var access = EntityManager.GetComponentData<AccessLane>(marker);
                var route = EntityManager.GetComponentData<RouteLane>(marker);
                var a = access.m_Lane;
                var b = route.m_EndLane;
                if ((MatchesEndpoint(a, access.m_CurvePos, link.Ramp, link.Mouth)
                        && MatchesEndpoint(b, route.m_EndCurvePos, link.Street, link.Sidewalk))
                    || (MatchesEndpoint(b, route.m_EndCurvePos, link.Ramp, link.Mouth)
                        && MatchesEndpoint(a, access.m_CurvePos, link.Street, link.Sidewalk)))
                {
                    if (_pendingStreet.Remove(marker))
                        Mod.log.Info($"{tag} station access linked: {PortalReport(marker)}.");
                    return;
                }
            }
            if (!_pendingStreet.TryGetValue(marker, out var since))
                _pendingStreet.Add(marker, frame);
            else if (frame - since >= 600)
            {
                Mod.log.Info($"{tag} station access unresolved: {PortalReport(marker)}.");
                RestoreAccessMarker(marker, link, tag);
            }
        }

        private bool MatchesEndpoint(Entity lane, float t, Entity owner, float3 at)
            => At(lane, t, at) && OwnerOf(lane) == owner && EntityManager.HasComponent<PedLane>(lane);

        private void RestoreAccessMarker(Entity marker, MetroExitStreetLink link, string tag)
        {
            _pendingStreet.Remove(marker);
            var owner = OwnerOf(marker);
            // If something else took ownership, leave that object alone.
            if (owner == link.Root && !MoveAccessMarker(marker, link.Root, link.Exit))
            {
                Mod.log.Warn($"{tag} could not roll back native access marker ownership.");
                return;
            }
            EntityManager.RemoveComponent<MetroExitStreetLink>(marker);
            if (owner == link.Root) Touch(marker);
            Mod.log.Info($"{tag} station access experiment ended; owner={OwnerOf(marker).Index}.");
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
