using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using MetroStudio.Core;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;

namespace MetroStudio
{
    public sealed partial class MetroStudioToolSystem
    {
        private const string DirectTag = "Metro Studio [direct intake]";
        private const float TapRadius = 12f;
        private Entity _utilityTap, _tapHost;
        private float3 _tapPosition;
        private string _intakeState = "pick";
        private bool _directBuild;
        private int _directMembers;
        private Entity _electricCable, _combinedPipe, _powerMarker, _pipeMarker;
        private Entity _powerPort, _pipePort;

        internal const string IntakeGateRevision = "r7";
        internal static bool RequiresIntake => DirectUtilityGeometry.RequiresTap(
            Mod.Settings?.VanillaB1Probe == true, IsSplitB1Layout());
        internal bool PickingIntake => RequiresIntake && BuilderState.Phase == MetroStudioUISystem.PhaseConfirm;

        internal bool IntakeSelectionReady => _intakeState == "picked" && DirectLive(_utilityTap);

        internal string IntakeState => !PickingIntake ? "" :
            _intakeState == "picked" && !IntakeSelectionReady ? "invalid" : _intakeState;

        internal void LogIntakeGate(string action)
            => Mod.log.Info($"{DirectTag} gate={IntakeGateRevision} action={action} required={RequiresIntake} "
                + $"phase={BuilderState.Phase} floors={BuilderState.Plan.UndergroundCount} "
                + $"exits={BuilderState.Exits.Count} selected={IntakeSelectionReady} roadNode={_utilityTap.Index}");

        internal void ClearIntakeSelection()
        {
            _utilityTap = Entity.Null;
            _tapHost = Entity.Null;
            _intakeState = "pick";
        }

        internal bool TryGetIntakePreview(out float3 start, out float3 core)
        {
            start = _tapPosition;
            core = default;
            if (!PickingIntake || !DirectLive(_utilityTap)) return false;
            var station = BuilderState.Station;
            if (!station.HasShaft) return false;
            core.xz = new float2((float)station.Shaft.X, (float)station.Shaft.Z);
            return TrySampleTerrainY(core.x, core.z, out core.y);
        }

        private void ReadIntakeClick()
        {
            var input = InputManager.instance;
            if (input == null || !input.controlOverWorld || input.hasInputFieldFocus) return;
            var mouse = Mouse.current;
            if (mouse?.rightButton.wasPressedThisFrame == true || SafePressed(secondaryApplyAction))
            {
                ClearIntakeSelection();
                return;
            }
            if (mouse?.leftButton.wasPressedThisFrame != true && !SafePressed(applyAction)) return;
            if (!GetRaycastResult(out Entity hitEntity, out var hit) || !math.all(math.isfinite(hit.m_HitPosition))) return;
            ClearIntakeSelection();
            if (!TryPickUtilityTap(hit.m_HitPosition, hitEntity) || !FitsDirectReach(BuilderState.Station))
            {
                _utilityTap = Entity.Null;
                _intakeState = "invalid";
                return;
            }
            _intakeState = "picked";
            BuilderState.BuildStatus = "";
            Mod.log.Info($"{DirectTag} selected roadNode={_utilityTap.Index} host={_tapHost.Index} at={_tapPosition}");
        }

        private bool TryPickUtilityTap(float3 click, Entity hit)
        {
            float best = TapRadius * TapRadius;
            Entity clickedRoad = hit;
            for (int i = 0; i < 3 && DirectLive(clickedRoad); i++)
            {
                if (EntityManager.HasComponent<Game.Net.Road>(clickedRoad)
                    && EntityManager.HasComponent<Edge>(clickedRoad))
                {
                    var tapped = EntityManager.GetComponentData<Edge>(clickedRoad);
                    Check(tapped.m_Start, clickedRoad);
                    Check(tapped.m_End, clickedRoad);
                    return _utilityTap != Entity.Null;
                }
                if (!EntityManager.HasComponent<Owner>(clickedRoad)) break;
                clickedRoad = EntityManager.GetComponentData<Owner>(clickedRoad).m_Owner;
            }

            var query = GetEntityQuery(ComponentType.ReadOnly<Game.Net.Road>(), ComponentType.ReadOnly<Edge>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<ElectricityNodeConnection>(),
                ComponentType.ReadOnly<WaterPipeNodeConnection>(), ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            using var roads = query.ToEntityArray(Allocator.Temp);
            foreach (var e in roads)
            {
                var edge = EntityManager.GetComponentData<Edge>(e);
                Check(edge.m_Start, e);
                Check(edge.m_End, e);
            }
            return _utilityTap != Entity.Null;

            void Check(Entity node, Entity host)
            {
                if (!DirectLive(node) || !EntityManager.HasComponent<Node>(node)) return;
                var p = EntityManager.GetComponentData<Node>(node).m_Position;
                float distanceSq = math.distancesq(p.xz, click.xz);
                if (distanceSq >= best || math.abs(p.y - click.y) > 2f || !ValidTap(node, host)) return;
                best = distanceSq;
                _utilityTap = node;
                _tapHost = host;
                _tapPosition = p;
            }
        }

        private bool ValidTap(Entity node, Entity host)
        {
            if (!DirectLive(node) || !DirectLive(host) || !EntityManager.HasComponent<Edge>(host)
                || !EntityManager.HasComponent<Node>(node) || !EntityManager.HasComponent<Game.Net.Road>(host)
                || !EntityManager.HasComponent<PrefabRef>(host)
                || !EntityManager.HasComponent<ElectricityNodeConnection>(host)
                || !EntityManager.HasComponent<WaterPipeNodeConnection>(host)) return false;
            var e = EntityManager.GetComponentData<Edge>(host);
            if (e.m_Start != node && e.m_End != node) return false;
            var prefab = EntityManager.GetComponentData<PrefabRef>(host).m_Prefab;
            var p = EntityManager.GetComponentData<Node>(node).m_Position;
            return LowVoltage(prefab) && CombinedWater(prefab)
                && DirectLive(EntityManager.GetComponentData<ElectricityNodeConnection>(host).m_ElectricityNode)
                && DirectLive(EntityManager.GetComponentData<WaterPipeNodeConnection>(host).m_WaterPipeNode)
                && TrySampleTerrainY(p.x, p.z, out var y) && math.abs(p.y - y) <= 2f;
        }

        private bool FitsDirectReach(StationPlan station)
        {
            if (!station.HasShaft || !ValidTap(_utilityTap, _tapHost)) return false;
            var p = EntityManager.GetComponentData<Node>(_utilityTap).m_Position;
            var shaft = new float2((float)station.Shaft.X, (float)station.Shaft.Z);
            return DirectUtilityGeometry.FitsReach(math.distance(p.xz, shaft))
                && math.distancesq(p, _tapPosition) < 1f;
        }

        private bool TryPrepareDirectIntake(StationPlan station, out string failure)
        {
            failure = "directMissing";
            _directMembers = 0;
            if (!FitsDirectReach(station)) return false;
            _electricCable = Entity.Null;
            _combinedPipe = Entity.Null;
            _powerMarker = Entity.Null;
            _pipeMarker = Entity.Null;
            var query = GetEntityQuery(ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<NetGeometryData>(),
                ComponentType.ReadOnly<PrefabData>(), ComponentType.Exclude<Deleted>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var e in entities)
            {
                var g = EntityManager.GetComponentData<NetGeometryData>(e);
                var net = EntityManager.GetComponentData<NetData>(e);
                if ((g.m_Flags & (Game.Net.GeometryFlags.OnWater | Game.Net.GeometryFlags.RequireElevated)) != 0
                    || !net.m_NodeArchetype.Valid || EntityManager.HasComponent<RoadData>(e)) continue;
                bool marked = (g.m_Flags & Game.Net.GeometryFlags.Marker) != 0;
                if (LowVoltage(e))
                {
                    if (marked && _powerMarker == Entity.Null) _powerMarker = e;
                    if (!marked && net.m_EdgeArchetype.Valid && EntityManager.HasComponent<PowerLineData>(e)
                        && PreferUtilityAsset(e, _electricCable, "Low-voltage Ground Cable", "cable"))
                        _electricCable = e;
                }
                if (CombinedWater(e))
                {
                    if (marked && _pipeMarker == Entity.Null) _pipeMarker = e;
                    if (!marked && net.m_EdgeArchetype.Valid && EntityManager.HasComponent<PipelineData>(e)
                        && PreferUtilityAsset(e, _combinedPipe, "Combined Large Pipe", "combined"))
                        _combinedPipe = e;
                }
            }
            // Stock owned-node definitions can also use a utility prefab as a
            // zero-length subnet. Never fabricate a flow edge or grant capacity.
            if (_powerMarker == Entity.Null) _powerMarker = _electricCable;
            if (_pipeMarker == Entity.Null) _pipeMarker = _combinedPipe;
            if (_electricCable == Entity.Null || _combinedPipe == Entity.Null)
            {
                failure = "directAssets";
                Mod.log.Warn($"{DirectTag} missing eligible native low-voltage cable or combined pipe.");
                return false;
            }
            var shaft = new float3((float)station.Shaft.X, 0f, (float)station.Shaft.Z);
            if (!TrySampleTerrainY(shaft.x, shaft.z, out shaft.y)
                || !TryDirectCurve(_tapPosition, PortPosition(shaft, true), "power plan", out _)
                || !TryDirectCurve(_tapPosition, PortPosition(shaft, false), "water plan", out _))
            {
                failure = "directTerrain";
                Mod.log.Warn($"{DirectTag} terrain profile cannot keep the two proposed lines buried.");
                return false;
            }
            Mod.log.Info($"{DirectTag} cable='{PrefabName(_electricCable)}' pipe='{PrefabName(_combinedPipe)}' markerPower='{PrefabName(_powerMarker)}' markerPipe='{PrefabName(_pipeMarker)}'");
            failure = "";
            return true;
        }

        private bool PreferUtilityAsset(Entity candidate, Entity incumbent, string preferred, string keyword)
        {
            if (incumbent == Entity.Null) return true;
            var a = PrefabName(candidate);
            var b = PrefabName(incumbent);
            int Score(string name) => string.Equals(name, preferred, System.StringComparison.OrdinalIgnoreCase)
                ? 2 : name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
            return Score(a) > Score(b) || (Score(a) == Score(b) && string.CompareOrdinal(a, b) < 0);
        }

        private bool LowVoltage(Entity prefab)
        {
            if (!DirectLive(prefab) || !EntityManager.HasComponent<ElectricityConnectionData>(prefab)) return false;
            var p = EntityManager.GetComponentData<ElectricityConnectionData>(prefab);
            return p.m_Capacity > 0 && p.m_Voltage == Game.Prefabs.ElectricityConnection.Voltage.Low;
        }

        private bool CombinedWater(Entity prefab)
        {
            if (!DirectLive(prefab) || !EntityManager.HasComponent<WaterPipeConnectionData>(prefab)) return false;
            var p = EntityManager.GetComponentData<WaterPipeConnectionData>(prefab);
            return p.m_FreshCapacity > 0 && p.m_SewageCapacity > 0;
        }

        private static float3 PortPosition(float3 core, bool power) => core
            + (power ? new float3(-1.5f, DirectUtilityGeometry.PowerDepth, 0f)
                : new float3(1.5f, DirectUtilityGeometry.PipeDepth, 0f));

        private void AddCoreIntakePorts(Entity prefab, float3 origin, List<OwnedStationCourse> courses)
        {
            var owner = new OwnerDefinition { m_Prefab = prefab, m_Position = origin, m_Rotation = quaternion.identity };
            Add(_powerMarker, true);
            Add(_pipeMarker, false);
            void Add(Entity marker, bool power)
            {
                var p = PortPosition(origin, power);
                var a = CourseEnd(p, new float3(0f, 0f, 1f), 0f, CoursePosFlags.IsFirst | CoursePosFlags.IsLast);
                var b = a;
                b.m_CourseDelta = 1f;
                a.m_Elevation = b.m_Elevation = new float2(p.y - origin.y);
                courses.Add(new OwnedStationCourse
                {
                    Prefab = marker, Owner = owner,
                    Course = new NetCourse
                    {
                        m_FixedIndex = -1, m_Curve = new Bezier4x3(p, p, p, p),
                        m_StartPosition = a, m_EndPosition = b,
                    }
                });
            }
        }

        private Entity FindCorePort(Entity expectedPrefab, float3 position, bool power)
        {
            if (!DirectLive(_splitB1Root) || !EntityManager.HasBuffer<Game.Net.SubNet>(_splitB1Root))
                return Entity.Null;
            Entity match = Entity.Null;
            foreach (var subnet in EntityManager.GetBuffer<Game.Net.SubNet>(_splitB1Root, true))
            {
                var node = subnet.m_SubNet;
                if (!DirectLive(node) || !EntityManager.HasComponent<Node>(node)
                    || !EntityManager.HasComponent<PrefabRef>(node)
                    || (EntityManager.HasComponent<Owner>(node)
                        && EntityManager.GetComponentData<Owner>(node).m_Owner != _splitB1Root))
                    continue;
                var prefab = EntityManager.GetComponentData<PrefabRef>(node).m_Prefab;
                if (!(power ? LowVoltage(prefab) : CombinedWater(prefab))) continue;
                var live = EntityManager.GetComponentData<Node>(node).m_Position;
                Mod.log.Info($"{DirectTag} live port kind={(power ? "power" : "pipe")} node={node.Index} prefab='{PrefabName(prefab)}' authoredPrefab={prefab == expectedPrefab} planned={position} live={live}");
                // The engine is allowed to normalize the height or choose a
                // compatible node prefab. The owner's unique working port
                // is authoritative; never grab a nearby unowned city node.
                if (!DirectUtilityGeometry.NearCorePort(math.distancesq(live.xz, position.xz))) continue;
                if (match != Entity.Null && match != node)
                {
                    Mod.log.Warn($"{DirectTag} ambiguous {(power ? "power" : "pipe")} core ports: {match.Index}/{node.Index}");
                    return Entity.Null;
                }
                match = node;
            }
            return match;
        }

        private bool TryStartDirectCourses(int members)
        {
            var core = _expectedObjects[StationRootIndex].Origin;
            _powerPort = FindCorePort(_powerMarker, PortPosition(core, true), true);
            _pipePort = FindCorePort(_pipeMarker, PortPosition(core, false), false);
            if (!ValidTap(_utilityTap, _tapHost) || !DirectLive(_powerPort) || !DirectLive(_pipePort)
                || !MakeDirectCourse(_electricCable, _powerPort, out var power)
                || !MakeDirectCourse(_combinedPipe, _pipePort, out var pipe))
            {
                Mod.log.Warn($"{DirectTag} did not apply: missing/twisted tap, missing core ports or insufficient underground clearance. powerPort={_powerPort.Index} pipePort={_pipePort.Index}");
                return false;
            }
            EmitOwnedStationCourse(power);
            EmitOwnedStationCourse(pipe);
            _directMembers = members;
            _buildStep = BuildStep.IntakePreview;
            _buildFrame = UnityEngine.Time.frameCount;
            Mod.log.Info($"{DirectTag} submitted group={_groupId} tap={_utilityTap.Index} powerPort={_powerPort.Index} pipePort={_pipePort.Index}");
            return true;
        }

        private bool MakeDirectCourse(Entity prefab, Entity destination, out OwnedStationCourse segment)
        {
            segment = default;
            var a = EntityManager.GetComponentData<Node>(_utilityTap).m_Position;
            var b = EntityManager.GetComponentData<Node>(destination).m_Position;
            if (!TrySampleTerrainY(a.x, a.z, out var ay) || !TrySampleTerrainY(b.x, b.z, out var by)) return false;
            if (!TryDirectCurve(a, b, prefab == _electricCable ? "power live" : "water live", out var c)) return false;
            var start = CourseEnd(a, c.b - a, 0f, CoursePosFlags.IsFirst | CoursePosFlags.FreeHeight);
            start.m_Entity = _utilityTap;
            start.m_Elevation = new float2(a.y - ay);
            var end = CourseEnd(b, b - c.c, 1f, CoursePosFlags.IsLast | CoursePosFlags.FreeHeight);
            end.m_Entity = destination;
            end.m_Elevation = new float2(b.y - by);
            segment = new OwnedStationCourse
            {
                Prefab = prefab,
                Course = new NetCourse
                {
                    m_Curve = c, m_Length = MathUtils.Length(c), m_FixedIndex = -1,
                    m_StartPosition = start, m_EndPosition = end,
                }
            };
            return true;
        }

        private bool TryDirectCurve(float3 a, float3 b, string label, out Bezier4x3 c)
        {
            c = default;
            if (!TrySampleTerrainY(a.x, a.z, out var tapGround)
                || !TrySampleTerrainY(b.x, b.z, out var portGround)) return false;
            float tapRise = a.y - tapGround;
            float portCover = portGround - b.y;
            if (!DirectUtilityGeometry.SafeCorePortCover(portCover))
            {
                Mod.log.Warn($"{DirectTag} {label} live port is too high: cover={portCover:F2}m");
                return false;
            }
            float length = math.distance(a.xz, b.xz);
            float lastControl = DirectUtilityGeometry.LastControlFraction(length, portCover);
            var control1 = math.lerp(a, b, 0.22f);
            var control2 = math.lerp(a, b, lastControl);
            control1.y = control2.y = math.min(a.y - 5f, b.y);
            c = new Bezier4x3(a, control1, control2, b);
            int steps = math.max(16, (int)math.ceil(length));
            var groundSamples = new float[steps + 1];
            float drop = 0f;
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                var p = MathUtils.Position(c, t);
                if (!TrySampleTerrainY(p.x, p.z, out groundSamples[i])) return false;
                float cover = groundSamples[i] - p.y;
                float required = DirectUtilityGeometry.RequiredCover(t, math.distance(p.xz, a.xz), tapRise,
                    math.distance(p.xz, b.xz), portCover);
                float correction = DirectUtilityGeometry.RequiredControlDrop(t, required - cover);
                if (correction > DirectUtilityGeometry.MaxControlDrop)
                {
                    Mod.log.Warn($"{DirectTag} {label} clearance blocked at {p}: cover={cover:F2}m required={required:F2}m controlDrop={correction:F2}m");
                    return false;
                }
                drop = math.max(drop, correction);
            }
            control1.y -= drop;
            control2.y -= drop;
            c = new Bezier4x3(a, control1, control2, b);
            // Verify the actual course using the same terrain samples. Only
            // inner control heights changed; horizontal sample points are unchanged.
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                var p = MathUtils.Position(c, t);
                float required = DirectUtilityGeometry.RequiredCover(t, math.distance(p.xz, a.xz), tapRise,
                    math.distance(p.xz, b.xz), portCover);
                if (groundSamples[i] - p.y < required - 0.001f) return false;
            }
            Mod.log.Info($"{DirectTag} {label} clearance accepted controlDrop={drop:F2}m tapRise={tapRise:F2}m livePortCover={portCover:F2}m endControlDistance={length * (1f - lastControl):F2}m");
            return true;
        }

        private bool ValidateIntakePreview()
        {
            var query = GetEntityQuery(ComponentType.ReadOnly<Temp>());
            using var temps = query.ToEntityArray(Allocator.Temp);
            int electric = 0, water = 0;
            int rejected = 0, shownCandidates = 0;
            foreach (var e in temps)
            {
                var temp = EntityManager.GetComponentData<Temp>(e);
                bool deleted = (temp.m_Flags & TempFlags.Delete) != 0
                    || EntityManager.HasComponent<Deleted>(e);
                bool cancelled = (temp.m_Flags & TempFlags.Cancel) != 0;
                bool replaced = (temp.m_Flags & TempFlags.Replace) != 0;
                if (temp.m_Original != Entity.Null)
                {
                    var prior = temp.m_Original;
                    string reason = null;
                    if (deleted || cancelled || replaced) reason = "unusable-original";
                    else if (EntityManager.HasComponent<Game.Net.Road>(prior))
                    {
                        // The native preview can carry a copy of an unchanged
                        // junction as well as its road segments. A junction
                        // is a Node, so comparing it as an Edge always fails.
                        if (EntityManager.HasComponent<Edge>(prior))
                        {
                            if (!EntityManager.HasComponent<Edge>(e) || !SameEndpoints(e, prior))
                                reason = "road-endpoints-changed";
                        }
                        else if (!SameRoadNode(e, prior))
                            reason = "road-node-changed";
                    }
                    if (reason != null && ++rejected <= 8)
                        Mod.log.Warn($"{DirectTag} preview reject={reason} {DescribePreviewEdge(e)} original={prior.Index} flags={temp.m_Flags}");
                    continue;
                }
                bool powerMatch = Connects(e, _electricCable, _utilityTap, _powerPort);
                bool pipeMatch = Connects(e, _combinedPipe, _utilityTap, _pipePort);
                if (EntityManager.HasComponent<Edge>(e) && EntityManager.HasComponent<PrefabRef>(e))
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if ((prefab == _electricCable || prefab == _combinedPipe) && shownCandidates++ < 8)
                        Mod.log.Info($"{DirectTag} preview candidate {DescribePreviewEdge(e)} flags={temp.m_Flags} exactPower={powerMatch} exactWater={pipeMatch}");
                }
                if (deleted || cancelled || replaced) continue;
                if (powerMatch) electric++;
                if (pipeMatch) water++;
            }
            bool tapLive = ValidTap(_utilityTap, _tapHost);
            Mod.log.Info($"{DirectTag} preview power={electric} water={water} protectedRejects={rejected} tapLive={tapLive} (needs exactly one of each).");
            return rejected == 0 && electric == 1 && water == 1 && tapLive;
        }

        private bool SameRoadNode(Entity preview, Entity original)
        {
            if (!EntityManager.HasComponent<Node>(preview) || !EntityManager.HasComponent<Node>(original)
                || !EntityManager.HasComponent<PrefabRef>(preview) || !EntityManager.HasComponent<PrefabRef>(original))
                return false;
            return EntityManager.GetComponentData<PrefabRef>(preview).m_Prefab
                    == EntityManager.GetComponentData<PrefabRef>(original).m_Prefab
                && math.distancesq(EntityManager.GetComponentData<Node>(preview).m_Position,
                    EntityManager.GetComponentData<Node>(original).m_Position) <= 0.000001f;
        }

        private string DescribePreviewEdge(Entity e)
        {
            var prefab = EntityManager.HasComponent<PrefabRef>(e)
                ? EntityManager.GetComponentData<PrefabRef>(e).m_Prefab : Entity.Null;
            if (!EntityManager.HasComponent<Edge>(e))
                return $"temp={e.Index} prefab='{PrefabName(prefab)}' node={EntityManager.HasComponent<Node>(e)}";
            var edge = EntityManager.GetComponentData<Edge>(e);
            return $"temp={e.Index} prefab='{PrefabName(prefab)}' ends={edge.m_Start.Index}/{edge.m_End.Index} "
                + $"originalEnds={ResolveOriginal(edge.m_Start).Index}/{ResolveOriginal(edge.m_End).Index}";
        }

        private bool SameEndpoints(Entity e, Entity original)
        {
            if (!EntityManager.HasComponent<Edge>(original)) return false;
            var prior = EntityManager.GetComponentData<Edge>(original);
            var change = EntityManager.GetComponentData<Edge>(e);
            return ResolveOriginal(change.m_Start) == prior.m_Start && ResolveOriginal(change.m_End) == prior.m_End;
        }

        private Entity ResolveOriginal(Entity e)
        {
            if (e != Entity.Null && EntityManager.Exists(e) && EntityManager.HasComponent<Temp>(e))
            {
                var original = EntityManager.GetComponentData<Temp>(e).m_Original;
                if (original != Entity.Null) return original;
            }
            return e;
        }

        private bool Connects(Entity edge, Entity prefab, Entity a, Entity b)
        {
            if (!EntityManager.HasComponent<PrefabRef>(edge) || !EntityManager.HasComponent<Edge>(edge)
                || EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab != prefab) return false;
            var endpoints = EntityManager.GetComponentData<Edge>(edge);
            var start = ResolveOriginal(endpoints.m_Start);
            var end = ResolveOriginal(endpoints.m_End);
            return (start == a && end == b) || (start == b && end == a);
        }

        private bool AuditDirectEndpoints()
        {
            bool power = HasLiveLink(_electricCable, _powerPort);
            bool water = HasLiveLink(_combinedPipe, _pipePort);
            if (DirectLive(_splitB1Root))
            {
                if (!EntityManager.HasComponent<Updated>(_splitB1Root)) EntityManager.AddComponent<Updated>(_splitB1Root);
                if (water) World.GetOrCreateSystemManaged<DirectWaterRegistrationSystem>().Register(_splitB1Root, _pipePort);
                if (power && water && !EntityManager.HasComponent<MetroDirectIntakeCore>(_splitB1Root))
                    EntityManager.AddComponent<MetroDirectIntakeCore>(_splitB1Root);
            }
            Mod.log.Info($"{DirectTag} post-apply group={_groupId} powerLink={power} waterLink={water} road={NativeExitRoad(_splitB1Root).Index} actualSupply=see-[exit supply]");
            return power && water;
        }

        private bool HasLiveLink(Entity prefab, Entity port)
        {
            if (!DirectLive(port) || !EntityManager.HasBuffer<ConnectedEdge>(port)) return false;
            foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(port, true))
                if (DirectLive(link.m_Edge) && Connects(link.m_Edge, prefab, _utilityTap, port)) return true;
            return false;
        }

        private bool DirectLive(Entity e) => e != Entity.Null && EntityManager.Exists(e)
            && !EntityManager.HasComponent<Deleted>(e) && !EntityManager.HasComponent<Temp>(e);
    }
}
