using Game;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace MetroStudio
{
    // A normal underground utility ray does not pick the station's marker
    // nodes. Offer one exact hit to the native tool, never a created edge.
    // Leave all non-terrain hits, other tools and global raycast flags alone.
    public sealed partial class ManualUtilitySnapSystem : GameSystemBase
    {
        private ToolSystem _tools;
        private ToolRaycastSystem _toolRay;
        private RaycastSystem _rays;
        private PrefabSystem _prefabs;
        private EntityQuery _cores;
        private RaycastResult _original;
        private Entity _pending, _last;
        private bool _disabled;
        private readonly System.Collections.Generic.HashSet<string> _wetReasons = new System.Collections.Generic.HashSet<string>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _tools = World.GetOrCreateSystemManaged<ToolSystem>();
            _toolRay = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            _rays = World.GetOrCreateSystemManaged<RaycastSystem>();
            _prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _cores = GetEntityQuery(ComponentType.ReadOnly<MetroStationMember>(),
                ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Net.SubNet>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
        }

        protected override void OnUpdate()
        {
            _pending = Entity.Null;
            if (_disabled) return;
            try
            {
                if (!Offer()) _last = Entity.Null;
            }
            catch (System.Exception ex) { Disable(ex); }
        }

        private bool Offer()
        {
            if (!(_tools.activeTool is NetToolSystem tool) || tool.actualMode != NetToolSystem.Mode.Straight
                || tool.prefab == null || _cores.IsEmptyIgnoreFilter
                || !_prefabs.TryGetEntity(tool.prefab, out var asset)) return false;
            var input = Game.Input.InputManager.instance;
            if (input == null || !input.controlOverWorld || input.hasInputFieldFocus) return false;
            // The pipe UI can hold a nominal elevation of 0 while the active
            // pipe is clamped to its prefab's underground-only range.
            bool hasPlacement = EntityManager.HasComponent<PlaceableNetData>(asset);
            var placement = hasPlacement ? EntityManager.GetComponentData<PlaceableNetData>(asset) : default;
            bool underground = tool.elevation < 0f || (hasPlacement && placement.m_ElevationRange.max < 0f);
            if (underground && placement.m_UndergroundPrefab != Entity.Null)
                asset = placement.m_UndergroundPrefab;
            if (!Live(asset) || !EntityManager.HasComponent<NetData>(asset)
                || EntityManager.HasComponent<RoadData>(asset)
                || !_prefabs.TryGetPrefab<NetPrefab>(asset, out var net) || net == null) return false;
            if (EntityManager.HasComponent<PlaceableNetData>(asset))
                underground |= EntityManager.GetComponentData<PlaceableNetData>(asset).m_ElevationRange.max < 0f;
            bool power = net.name == "Low-voltage Ground Cable";
            // Some game versions resolve the toolbar entry to a differently
            // named underground prefab. Select by native pipe capabilities.
            bool wet = EntityManager.HasComponent<PipelineData>(asset) && Supports(asset, false)
                && EntityManager.HasComponent<NetGeometryData>(asset)
                && (EntityManager.GetComponentData<NetGeometryData>(asset).m_Flags & Game.Net.GeometryFlags.Marker) == 0;
            if (!(power && tool.elevation < 0f && Supports(asset, true)) && !(wet && underground))
            {
                if (wet) TraceWet(net.name, tool.elevation, "not-buried");
                return false;
            }
            tool.GetAvailableSnapMask(out var on, out var off);
            if ((_toolRay.typeMask & TypeMask.Net) == 0
                || (ToolBaseSystem.GetActualSnap(tool.selectedSnap, on, off) & Snap.ExistingGeometry) == 0)
                return wet && TraceWet(net.name, tool.elevation, "existing-geometry-off");
            var results = _rays.GetResult(_toolRay);
            if (results.Length != 1) return wet && TraceWet(net.name, tool.elevation, "no-single-ray");
            var original = results[0];
            if (original.m_Owner == Entity.Null || original.m_Owner != original.m_Hit.m_HitEntity
                || !EntityManager.HasComponent<Game.Common.Terrain>(original.m_Owner))
                return wet && TraceWet(net.name, tool.elevation, "native-hit-preserved");
            var selected = EntityManager.GetComponentData<NetData>(asset);
            if (power && _toolRay.netLayerMask != selected.m_ConnectLayers) return false;
            Entity match = Entity.Null;
            using var cores = _cores.ToEntityArray(Allocator.Temp);
            foreach (var root in cores)
            {
                var prefab = EntityManager.GetComponentData<PrefabRef>(root).m_Prefab;
                if (!_prefabs.TryGetPrefab<BuildingPrefab>(prefab, out var station)
                    || station == null || station.name != "MetroStudio Independent Shaft Core") continue;
                foreach (var sub in EntityManager.GetBuffer<Game.Net.SubNet>(root, true))
                {
                    var node = sub.m_SubNet;
                    if (!Live(node) || !EntityManager.HasComponent<Node>(node)
                        || !EntityManager.HasComponent<PrefabRef>(node)
                        || (EntityManager.HasBuffer<ConnectedEdge>(node)
                            ? EntityManager.GetBuffer<ConnectedEdge>(node, true).Length != 0
                            : power)
                        || (EntityManager.HasComponent<Owner>(node)
                            && EntityManager.GetComponentData<Owner>(node).m_Owner != root)) continue;
                    var p = EntityManager.GetComponentData<Node>(node).m_Position;
                    var d = p - original.m_Hit.m_HitPosition;
                    if (!WithinReach(d.x, d.y, d.z)) continue;
                    var marker = EntityManager.GetComponentData<PrefabRef>(node).m_Prefab;
                    if (!Live(marker) || !EntityManager.HasComponent<NetData>(marker)
                        || !_prefabs.TryGetPrefab<NetPrefab>(marker, out var socket) || socket == null
                        || socket.name != (power ? "Low-voltage Marker" : "Small Combined Marker")
                        || !Supports(marker, power)
                        || !Game.Net.NetUtils.CanConnect(selected, EntityManager.GetComponentData<NetData>(marker))) continue;
                    if (match != Entity.Null && match != node) return false;
                    match = node;
                }
            }
            if (match == Entity.Null) return wet && TraceWet(net.name, tool.elevation, "no-compatible-free-port-in-reach");
            var point = EntityManager.GetComponentData<Node>(match).m_Position;
            var hit = new RaycastResult { m_Owner = match };
            hit.m_Hit.m_HitEntity = match;
            hit.m_Hit.m_Position = hit.m_Hit.m_HitPosition = point;
            hit.m_Hit.m_HitDirection = original.m_Hit.m_HitDirection;
            hit.m_Hit.m_NormalizedDistance = original.m_Hit.m_NormalizedDistance;
            _original = original;
            results[0] = hit;
            _pending = match;
            if (_last != match)
                Mod.log.Info($"Metro Studio [utility snap] offered '{net.name}' node={match.Index} pos={point}; preview only");
            _last = match;
            return true;
        }

        private static bool WithinReach(float dx, float dy, float dz)
        {
            // The terrain ray is offset by tool elevation; markers may
            // be surface-clamped. Limit horizontal reach to 3 m.
            return dx * dx + dz * dz <= 9f && dy >= -12f && dy <= 12f;
        }

        private bool Supports(Entity asset, bool power)
        {
            if (power)
            {
                if (!EntityManager.HasComponent<ElectricityConnectionData>(asset)) return false;
                var data = EntityManager.GetComponentData<ElectricityConnectionData>(asset);
                return data.m_Capacity > 0 && data.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low;
            }
            if (!EntityManager.HasComponent<WaterPipeConnectionData>(asset)) return false;
            var pipe = EntityManager.GetComponentData<WaterPipeConnectionData>(asset);
            return pipe.m_FreshCapacity > 0 && pipe.m_SewageCapacity > 0;
        }

        private bool TraceWet(string pipe, float depth, string reason)
        {
            // Each bounded outcome is reported once per session, not per frame.
            if (_wetReasons.Add(reason))
                Mod.log.Info($"Metro Studio [water targeting] {pipe} depth={depth:F1} result={reason}");
            return false;
        }

        private bool Live(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);

        internal void Restore()
        {
            if (_pending == Entity.Null) return;
            try
            {
                // Reacquire the tool's one-result slice, never retain a native
                // array across systems or overwrite a subsequent tool's hit.
                var results = _rays.GetResult(_toolRay);
                if (results.Length == 1 && results[0].m_Owner == _pending
                    && results[0].m_Hit.m_HitEntity == _pending) results[0] = _original;
            }
            catch (System.Exception ex) { Disable(ex); }
            finally { _pending = Entity.Null; }
        }

        private void Disable(System.Exception ex)
        {
            _disabled = true;
            Mod.log.Warn($"Metro Studio [utility snap] assist disabled: {ex.Message}");
        }
    }

    public sealed partial class ManualUtilitySnapRestoreSystem : GameSystemBase
    {
        protected override void OnUpdate()
            => World.GetOrCreateSystemManaged<ManualUtilitySnapSystem>().Restore();
    }
}
