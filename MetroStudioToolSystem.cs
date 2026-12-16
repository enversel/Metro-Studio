using System;
using Game.Common;
using Game.Input;
using Game.Prefabs;
using Game.Tools;
using MetroStudio.Core;
using Unity.Entities;
using Unity.Jobs;
using UnityEngine.InputSystem;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// Placement tool for phase 1 (platforms) and phase 2 (exits).
    ///
    /// Active only while the overlay is open on phase 1 or 2; the UI
    /// system activates/deactivates it. Left click places a record,
    /// right click undoes the last one of the current phase, Q/E
    /// rotate the heading by the configured step. Surface platforms
    /// snap their edge to the nearest road curb and exits snap
    /// parallel to the sidewalk (RoadSnap); pressing Q/E while
    /// snapped breaks the snap until the cursor moves away.
    /// Depths/limits live in the pure core; this system only
    /// translates input.
    ///
    /// No entities are created yet: placed platforms are records drawn
    /// by MetroStudioOverlaySystem as footprint markers. Spawning the
    /// vanilla station through CreationDefinition/Temp needs the exact
    /// vanilla prefab identified first (next step).
    /// </summary>
    public sealed partial class MetroStudioToolSystem : ToolBaseSystem
    {
        public const string ToolId = "Metro Studio";

        public override string toolID => ToolId;
        public override PrefabBase GetPrefab() => null;
        public override bool TrySetPrefab(PrefabBase prefab) => false;

        private ToolBaseSystem _previousTool;
        private int _errorCount;
        private ProxyAction _rotateLeftAction;
        private ProxyAction _rotateRightAction;
        private double _nextLeftRepeat;
        private double _nextRightRepeat;
        private const double RepeatIntervalSeconds = 0.12;

        private RoadSnap _snap;
        // Q/E while snapped suppresses snapping near that spot, so a
        // forced rotation is not immediately overridden.
        private bool _snapSuppressed;
        private float _suppressX;
        private float _suppressZ;
        private const float SnapSuppressRadius = 10f;
        private const float SurfaceSnapDistance = 36f;
        private const float ExitSnapDistance = 28f;

        private ProxyAction RotateAction(bool left)
        {
            var cached = left ? _rotateLeftAction : _rotateRightAction;
            if (cached != null) return cached;
            cached = Mod.Settings?.GetAction(
                left ? Setting.ActionRotateLeft : Setting.ActionRotateRight);
            if (cached != null) cached.shouldBeEnabled = true;
            if (left) _rotateLeftAction = cached; else _rotateRightAction = cached;
            return cached;
        }

        public bool IsActive => m_ToolSystem != null && m_ToolSystem.activeTool == this;

        /// <summary>
        /// Underground placement mode turns the game's underground
        /// view on automatically (UndergroundViewSystem reads the
        /// active tool's requireUnderground flag). Surface mode and
        /// panel close restore the normal view because the flag
        /// follows BuilderState every frame and deactivation hands
        /// the tool slot back to the previous tool.
        /// </summary>
        private void SyncUndergroundView()
        {
            allowUnderground = true;
            requireUnderground = BuilderState.PanelOpen
                && ((BuilderState.Phase == MetroStudioUISystem.PhasePlatform
                        && !BuilderState.SurfaceMode)
                    || BuilderState.Phase >= MetroStudioUISystem.PhasePlan);
        }

        public override void SetUnderground(bool underground)
        {
            // View follows the overlay ground/underground toggle,
            // not the game's elevation keys.
            SyncUndergroundView();
        }

        /// <summary>Take the tool slot, remembering what to restore.</summary>
        internal void Activate()
        {
            if (m_ToolSystem == null || IsActive) return;
            _previousTool = m_ToolSystem.activeTool;
            m_ToolSystem.activeTool = this;
        }

        /// <summary>Give the tool slot back (previous tool, else default).</summary>
        internal void Deactivate()
        {
            if (m_ToolSystem == null || !IsActive) return;
            var restore = _previousTool != null && _previousTool != this
                ? _previousTool
                : m_DefaultToolSystem;
            _previousTool = null;
            m_ToolSystem.activeTool = restore;
        }

        [Preserve]
        protected override void OnStartRunning()
        {
            base.OnStartRunning();
            SyncUndergroundView();
            EnableActions(true);
        }

        [Preserve]
        protected override void OnStopRunning()
        {
            EnableActions(false);
            requireUnderground = false;
            BuilderState.CursorValid = false;
            base.OnStopRunning();
        }

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            // Terrain only: underground platforms place freely, and the
            // surface platform's road snap is not wired yet (record only).
            m_ToolRaycastSystem.typeMask = TypeMask.Terrain;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround;
        }

        [Preserve]
        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            // We create no temporaries; None keeps other tools' ghosts
            // untouched (same cadence as Placemaker/Parking Lot Tool).
            applyMode = ApplyMode.None;
            try
            {
                if (!BuilderState.PanelOpen)
                {
                    BuilderState.CursorValid = false;
                    return inputDeps;
                }

                BuilderState.SyncSettings();
                SyncUndergroundView();
                if (BuilderState.Phase >= MetroStudioUISystem.PhasePlan)
                {
                    // Plan preview / confirm: no placement input, but
                    // the tool stays active so phase 4 can Apply.
                    BuilderState.CursorValid = false;
                    HandleKeys();
                    UpdateBuild();
                    return inputDeps;
                }
                HandleKeys();
                HandleMouse();
            }
            catch (Exception e)
            {
                // Never let a tool bug take the game down.
                if (_errorCount++ < 20)
                    Mod.log.Error(e, "Metro Studio: tool update failed");
            }
            return inputDeps;
        }

        private void HandleKeys()
        {
            var im = InputManager.instance;
            if (im != null && im.hasInputFieldFocus) return;

            // CS2's cancel action fires on right-click too, which is
            // our undo. Parking Lot Tool guards its escape the same
            // way: cancel only counts when secondary was not pressed,
            // so right-click undoes and the overlay stays open.
            bool secondaryPressed = SafePressed(secondaryApplyAction)
                || (Mouse.current != null
                    && Mouse.current.rightButton.wasPressedThisFrame);
            if (SafePressed(cancelAction) && !secondaryPressed
                && !BuilderState.Building)
            {
                // Esc closes the overlay; the UI system polls the state.
                BuilderState.PanelOpen = false;
                Deactivate();
                return;
            }

            double step = Mod.Settings?.RotationStep ?? 5;
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            // First press rotates immediately; holding repeats every
            // 0.12 s. Bindings are rebindable in the options page;
            // raw Q/E is only a fallback if the action is missing.
            bool rotated = false;
            if (RotateHeld(true, ref _nextLeftRepeat, now))
            {
                BuilderState.AngleDeg = PlatformPlan.Rotate(BuilderState.AngleDeg, -1, step);
                rotated = true;
            }
            if (RotateHeld(false, ref _nextRightRepeat, now))
            {
                BuilderState.AngleDeg = PlatformPlan.Rotate(BuilderState.AngleDeg, +1, step);
                rotated = true;
            }
            if (rotated && BuilderState.GhostSnapped)
            {
                // Forced rotation breaks the road snap here; moving
                // the cursor away re-arms it (see UpdateGhost).
                _snapSuppressed = true;
                _suppressX = BuilderState.CursorX;
                _suppressZ = BuilderState.CursorZ;
                BuilderState.AngleDeg = PlatformPlan.Rotate(
                    BuilderState.GhostAngleDeg, 0, step);
            }
        }

        private bool RotateHeld(bool left, ref double nextRepeat, double now)
        {
            var action = RotateAction(left);
            bool pressed, held;
            if (action != null)
            {
                pressed = SafePressed(action);
                held = SafeIsPressed(action);
            }
            else
            {
                var kb = Keyboard.current;
                if (kb == null) return false;
                var key = left ? kb.qKey : kb.eKey;
                pressed = key.wasPressedThisFrame;
                held = key.isPressed;
            }
            if (pressed)
            {
                nextRepeat = now + RepeatIntervalSeconds;
                return true;
            }
            if (held && now >= nextRepeat)
            {
                nextRepeat = now + RepeatIntervalSeconds;
                return true;
            }
            if (!held) nextRepeat = 0;
            return false;
        }

        private void HandleMouse()
        {
            var im = InputManager.instance;
            bool overWorld = im != null && im.controlOverWorld && !im.hasInputFieldFocus;

            bool hasHit = GetRaycastResult(out Entity _, out RaycastHit hit)
                          && IsFinite(hit.m_HitPosition);
            BuilderState.CursorValid = hasHit && overWorld;
            if (hasHit)
            {
                BuilderState.CursorX = hit.m_HitPosition.x;
                BuilderState.CursorY = hit.m_HitPosition.y;
                BuilderState.CursorZ = hit.m_HitPosition.z;
                UpdateGhost(hit.m_HitPosition);
            }

            var mouse = Mouse.current;
            // Game actions respect UI hover; raw mouse covers the case
            // where modifiers mask the proxy actions. Both are gated on
            // controlOverWorld so overlay clicks never place/undo.
            bool leftPressed = overWorld
                && ((mouse != null && mouse.leftButton.wasPressedThisFrame)
                    || SafePressed(applyAction));
            bool rightPressed = overWorld
                && ((mouse != null && mouse.rightButton.wasPressedThisFrame)
                    || SafePressed(secondaryApplyAction));

            if (leftPressed && hasHit)
            {
                if (BuilderState.Phase == MetroStudioUISystem.PhaseExit)
                    PlaceExit();
                else
                    PlacePlatform();
            }
            else if (rightPressed)
            {
                if (BuilderState.Phase == MetroStudioUISystem.PhaseExit)
                {
                    BuilderState.InvalidateStation();
                    var removedExit = BuilderState.Exits.UndoLast();
                    if (removedExit != null)
                        Mod.log.Info($"Metro Studio: exit {removedExit.Number} removed.");
                }
                else
                {
                    BuilderState.InvalidateStation();
                    var removed = BuilderState.Plan.UndoLast();
                    if (removed != null)
                        Mod.log.Info(removed.Surface
                            ? "Metro Studio: surface platform removed."
                            : $"Metro Studio: underground platform {removed.UndergroundIndex} removed.");
                }
            }
        }

        /// <summary>
        /// Ghost = where the next record would land. Surface platform
        /// and exits try the road-edge snap first; underground
        /// platforms and unsnapped placements follow the cursor and
        /// the Q/E heading.
        /// </summary>
        private void UpdateGhost(Unity.Mathematics.float3 cursor)
        {
            BuilderState.GhostX = cursor.x;
            BuilderState.GhostY = cursor.y;
            BuilderState.GhostZ = cursor.z;
            BuilderState.GhostAngleDeg = BuilderState.AngleDeg;
            BuilderState.GhostSnapped = false;
            BuilderState.GhostExitDistance = -1;

            if (_snapSuppressed)
            {
                float dx = cursor.x - _suppressX;
                float dz = cursor.z - _suppressZ;
                if (dx * dx + dz * dz > SnapSuppressRadius * SnapSuppressRadius)
                    _snapSuppressed = false;
            }

            bool probePlatform = BuilderState.Phase == MetroStudioUISystem.PhasePlatform
                && !BuilderState.SurfaceMode && Mod.Settings?.VanillaB1Probe == true;
            if (probePlatform && !_snapSuppressed)
            {
                var prefab = FindPrefab("SubwayStation01");
                if (prefab != Entity.Null && EntityManager.HasComponent<BuildingData>(prefab))
                {
                    _snap ??= new RoadSnap(EntityManager, World);
                    int lotDepth = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y;
                    if (_snap.TrySnapBuilding(cursor, lotDepth, ExitSnapDistance,
                            out var centre, out double angle, out _)
                        && TrySampleTerrainY(centre.x, centre.z, out var groundY))
                    {
                        BuilderState.GhostX = centre.x;
                        BuilderState.GhostY = groundY;
                        BuilderState.GhostZ = centre.z;
                        BuilderState.GhostAngleDeg = angle;
                        BuilderState.GhostSnapped = true;
                    }
                }
            }

            bool splitB1Exit = BuilderState.Phase == MetroStudioUISystem.PhaseExit
                && Mod.Settings?.VanillaB1Probe != true
                && (IsSplitB1PlatformPlan() || IsShaftC2PlatformPlan());
            if (splitB1Exit && !_snapSuppressed)
            {
                var prefab = World.GetOrCreateSystemManaged<StationClonePrefabSystem>().AccessB1Root;
                if (prefab != Entity.Null && EntityManager.HasComponent<BuildingData>(prefab))
                {
                    _snap ??= new RoadSnap(EntityManager, World);
                    int lotDepth = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y;
                    bool snapped = IsShaftC2PlatformPlan()
                        ? _snap.TrySnapC2Entrance(cursor, lotDepth, ExitSnapDistance,
                            out var centre, out double angle, out _)
                        : _snap.TrySnapBuilding(cursor, lotDepth, ExitSnapDistance,
                            out centre, out angle, out _);
                    if (snapped && TrySampleTerrainY(centre.x, centre.z, out var groundY))
                    {
                        BuilderState.GhostX = centre.x;
                        BuilderState.GhostY = groundY;
                        BuilderState.GhostZ = centre.z;
                        BuilderState.GhostAngleDeg = angle;
                        BuilderState.GhostSnapped = true;
                    }
                }
            }

            bool wantsSnap = !splitB1Exit && !_snapSuppressed
                && (BuilderState.Phase == MetroStudioUISystem.PhaseExit
                    || BuilderState.SurfaceMode);
            if (wantsSnap)
            {
                _snap ??= new RoadSnap(EntityManager, World);
                float width = BuilderState.Phase == MetroStudioUISystem.PhaseExit
                    ? (float)ExitRecord.Width
                    : MetroStudioOverlaySystem.SurfacePlatformWidth;
                float maxDist = BuilderState.Phase == MetroStudioUISystem.PhaseExit
                    ? ExitSnapDistance
                    : SurfaceSnapDistance;
                if (_snap.TrySnap(cursor, width, maxDist,
                        out var centre, out double angle))
                {
                    BuilderState.GhostX = centre.x;
                    BuilderState.GhostY = cursor.y;
                    BuilderState.GhostZ = centre.z;
                    BuilderState.GhostAngleDeg = angle;
                    BuilderState.GhostSnapped = true;
                }
            }

            if (BuilderState.Phase == MetroStudioUISystem.PhaseExit)
            {
                double d = ExitPlan.NearestPlatformDistance(
                    BuilderState.GhostX, BuilderState.GhostZ, BuilderState.Plan,
                    MetroStudioOverlaySystem.UndergroundPlatformLength,
                    MetroStudioOverlaySystem.UndergroundPlatformWidth,
                    MetroStudioOverlaySystem.SurfacePlatformLength,
                    MetroStudioOverlaySystem.SurfacePlatformWidth,
                    out _);
                BuilderState.GhostExitDistance =
                    double.IsInfinity(d) ? -1 : d;
            }
        }

        private void PlacePlatform()
        {
            BuilderState.InvalidateStation();
            var placed = BuilderState.Plan.TryAdd(
                BuilderState.SurfaceMode,
                BuilderState.GhostX, BuilderState.GhostZ,
                BuilderState.GhostY, BuilderState.GhostAngleDeg);
            if (placed != null)
                Mod.log.Info(placed.Surface
                    ? $"Metro Studio: surface platform placed at {placed.Centre}, {placed.AngleDeg:F0}°{(BuilderState.GhostSnapped ? " (road-snapped)" : "")}."
                    : $"Metro Studio: underground platform {placed.UndergroundIndex} placed at {placed.Centre}, {placed.AngleDeg:F0}°, depth {placed.Depth:F0} m.");
            else
                Mod.log.Info(BuilderState.SurfaceMode
                    ? "Metro Studio: surface platform already placed (right-click to undo)."
                    : "Metro Studio: underground platform limit reached (right-click to undo).");
        }

        private void PlaceExit()
        {
            double distance = BuilderState.GhostExitDistance < 0
                ? double.PositiveInfinity
                : BuilderState.GhostExitDistance;
            BuilderState.InvalidateStation();
            var placed = BuilderState.Exits.TryAdd(
                BuilderState.GhostX, BuilderState.GhostZ,
                BuilderState.GhostY, BuilderState.GhostAngleDeg,
                BuilderState.GhostSnapped, distance);
            if (placed != null)
                Mod.log.Info($"Metro Studio: exit {placed.Number} placed at {placed.Centre}, {placed.AngleDeg:F0}°{(placed.Snapped ? " (sidewalk-snapped)" : "")}, {distance:F0} m from nearest platform.");
            else if (BuilderState.Exits.IsFull)
                Mod.log.Info($"Metro Studio: exit limit reached ({BuilderState.Exits.MaxExits}). Right-click to undo.");
            else
                Mod.log.Info($"Metro Studio: exit too far from nearest platform ({distance:F0} m > {BuilderState.Exits.MaxDistance:F0} m).");
        }

        private static bool IsFinite(Unity.Mathematics.float3 v)
            => Unity.Mathematics.math.all(Unity.Mathematics.math.isfinite(v));

        private static bool SafePressed(IProxyAction action)
        {
            try { return action != null && action.WasPressedThisFrame(); }
            catch (Exception) { return false; }
        }

        private static bool SafeIsPressed(IProxyAction action)
        {
            try { return action != null && action.IsPressed(); }
            catch (Exception) { return false; }
        }

        private void EnableActions(bool on)
        {
            try
            {
                applyAction.shouldBeEnabled = on;
                secondaryApplyAction.shouldBeEnabled = on;
                cancelAction.shouldBeEnabled = on;
            }
            catch (Exception) { /* actions may not exist yet */ }
        }
    }
}
