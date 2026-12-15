using Colossal.UI.Binding;
using Game.UI;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// UI state for the station builder overlay. Owns the overlay
    /// state machine (open/closed, phase, ground/underground mode),
    /// mirrors it into BuilderState for the placement tool/overlay,
    /// activates the tool on phase 1, and exposes everything to the
    /// React UI through bindings. Counts are polled from the plan.
    ///
    /// Binding group is the mod id "MetroStudio"; the TypeScript side
    /// mirrors every name in UI/src/mods/bindings.ts. Rename both
    /// sides together or the UI silently stops reacting.
    /// </summary>
    public sealed partial class MetroStudioUISystem : UISystemBase
    {
        private const string Group = "MetroStudio";

        // Phases, in order. The overlay shows all four and highlights
        // the current one.
        internal const int PhasePlatform = 1;
        internal const int PhaseExit = 2;
        internal const int PhasePlan = 3;
        internal const int PhaseConfirm = 4;

        private ValueBinding<bool> _panelOpen;
        private ValueBinding<int> _phase;
        private ValueBinding<bool> _surfaceMode;
        private ValueBinding<int> _platformCount;
        private ValueBinding<int> _exitCount;
        private ValueBinding<bool> _canAdvance;
        private ValueBinding<int> _undergroundCount;
        private ValueBinding<bool> _hasSurface;
        private ValueBinding<int> _nextDepth;
        private ValueBinding<int> _angleDeg;
        private ValueBinding<int> _nextExitNumber;
        private ValueBinding<int> _exitDistance;
        private ValueBinding<bool> _exitSnapped;
        private ValueBinding<int> _maxExits;
        private ValueBinding<int> _exitMaxDistance;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();

            AddBinding(_panelOpen = new ValueBinding<bool>(Group, "PanelOpen", false));
            AddBinding(_phase = new ValueBinding<int>(Group, "Phase", PhasePlatform));
            AddBinding(_surfaceMode = new ValueBinding<bool>(Group, "SurfaceMode", false));
            AddBinding(_platformCount = new ValueBinding<int>(Group, "PlatformCount", 0));
            AddBinding(_exitCount = new ValueBinding<int>(Group, "ExitCount", 0));
            AddBinding(_canAdvance = new ValueBinding<bool>(Group, "CanAdvance", false));
            AddBinding(_undergroundCount = new ValueBinding<int>(Group, "UndergroundCount", 0));
            AddBinding(_hasSurface = new ValueBinding<bool>(Group, "HasSurface", false));
            AddBinding(_nextDepth = new ValueBinding<int>(Group, "NextDepth", -20));
            AddBinding(_angleDeg = new ValueBinding<int>(Group, "AngleDeg", 0));
            AddBinding(_nextExitNumber = new ValueBinding<int>(Group, "NextExitNumber", 1));
            AddBinding(_exitDistance = new ValueBinding<int>(Group, "ExitDistance", -1));
            AddBinding(_exitSnapped = new ValueBinding<bool>(Group, "ExitSnapped", false));
            AddBinding(_maxExits = new ValueBinding<int>(Group, "MaxExits", 12));
            AddBinding(_exitMaxDistance = new ValueBinding<int>(Group, "ExitMaxDistance", 200));

            AddBinding(new TriggerBinding(Group, "TogglePanel", TogglePanel));
            AddBinding(new TriggerBinding<bool>(Group, "SetPanelOpen", SetPanelOpen));
            AddBinding(new TriggerBinding<bool>(Group, "SetSurfaceMode", SetSurfaceMode));
            AddBinding(new TriggerBinding(Group, "NextPhase", NextPhase));
            AddBinding(new TriggerBinding(Group, "PreviousPhase", PreviousPhase));
            AddBinding(new TriggerBinding(Group, "ResetPlan", ResetPlan));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            // The tool writes BuilderState (placements, Esc-close);
            // poll it so bindings stay in sync without cross-system
            // calls from the tool.
            if (_panelOpen.value != BuilderState.PanelOpen)
                _panelOpen.Update(BuilderState.PanelOpen);
            SyncCounts();
        }

        private void SyncCounts()
        {
            BuilderState.SyncSettings();
            var plan = BuilderState.Plan;
            if (_platformCount.value != plan.TotalCount)
                _platformCount.Update(plan.TotalCount);
            if (_undergroundCount.value != plan.UndergroundCount)
                _undergroundCount.Update(plan.UndergroundCount);
            if (_hasSurface.value != plan.HasSurface)
                _hasSurface.Update(plan.HasSurface);
            int nextDepth = (int)System.Math.Round(plan.NextUndergroundDepth);
            if (_nextDepth.value != nextDepth) _nextDepth.Update(nextDepth);
            int angle = (int)System.Math.Round(BuilderState.AngleDeg);
            if (_angleDeg.value != angle) _angleDeg.Update(angle);
            if (_exitCount.value != BuilderState.Exits.Count)
                _exitCount.Update(BuilderState.Exits.Count);
            if (_nextExitNumber.value != BuilderState.Exits.NextNumber)
                _nextExitNumber.Update(BuilderState.Exits.NextNumber);
            int exitDistance = BuilderState.GhostExitDistance < 0
                ? -1
                : (int)System.Math.Round(BuilderState.GhostExitDistance);
            if (_exitDistance.value != exitDistance)
                _exitDistance.Update(exitDistance);
            if (_exitSnapped.value != BuilderState.GhostSnapped)
                _exitSnapped.Update(BuilderState.GhostSnapped);
            if (_maxExits.value != BuilderState.Exits.MaxExits)
                _maxExits.Update(BuilderState.Exits.MaxExits);
            int exitMax = (int)System.Math.Round(BuilderState.Exits.MaxDistance);
            if (_exitMaxDistance.value != exitMax)
                _exitMaxDistance.Update(exitMax);
            RefreshCanAdvance();
        }

        /// <summary>
        /// The placement tool owns input only while the overlay is
        /// open on phase 1 or 2. Resolved lazily here (not in OnCreate) to
        /// avoid system-creation cycles.
        /// </summary>
        private void SyncToolActivation()
        {
            var tool = World.GetExistingSystemManaged<MetroStudioToolSystem>();
            if (tool == null) return;
            if (BuilderState.PanelOpen
                && (BuilderState.Phase == PhasePlatform
                    || BuilderState.Phase == PhaseExit))
                tool.Activate();
            else
                tool.Deactivate();
        }

        private void TogglePanel() => SetPanelOpen(!_panelOpen.value);

        private void SetPanelOpen(bool open)
        {
            if (_panelOpen.value == open && BuilderState.PanelOpen == open) return;
            _panelOpen.Update(open);
            BuilderState.PanelOpen = open;
            if (open)
            {
                // Every fresh session starts at platform placement,
                // underground first. Placed records are kept so
                // closing the panel does not lose work.
                _phase.Update(PhasePlatform);
                BuilderState.Phase = PhasePlatform;
                _surfaceMode.Update(false);
                BuilderState.SurfaceMode = false;
                SyncCounts();
            }
            SyncToolActivation();
        }

        private void SetSurfaceMode(bool surface)
        {
            if (_phase.value != PhasePlatform) return;
            if (_surfaceMode.value != surface) _surfaceMode.Update(surface);
            BuilderState.SurfaceMode = surface;
            SyncToolActivation();
        }

        private void NextPhase()
        {
            if (!_canAdvance.value) return;
            if (_phase.value < PhaseConfirm)
            {
                _phase.Update(_phase.value + 1);
                BuilderState.Phase = _phase.value;
                RefreshCanAdvance();
                SyncToolActivation();
            }
        }

        /// <summary>
        /// Red reset button: clear all platform/exit records and
        /// start over at phase 1, underground first.
        /// </summary>
        private void ResetPlan()
        {
            BuilderState.Plan.Clear();
            BuilderState.Exits.Clear();
            BuilderState.AngleDeg = 0;
            _exitCount.Update(0);
            _phase.Update(PhasePlatform);
            BuilderState.Phase = PhasePlatform;
            _surfaceMode.Update(false);
            BuilderState.SurfaceMode = false;
            SyncCounts();
            SyncToolActivation();
            Mod.log.Info("Metro Studio: plan reset.");
        }

        private void PreviousPhase()
        {
            if (_phase.value > PhasePlatform)
            {
                _phase.Update(_phase.value - 1);
                BuilderState.Phase = _phase.value;
                RefreshCanAdvance();
                SyncToolActivation();
            }
        }

        /// <summary>
        /// Minimum requirements per phase (docs/DESIGN.md): at least
        /// one platform to leave phase 1, at least one exit to leave
        /// phase 2. Plan preview validation arrives with the builder.
        /// </summary>
        private void RefreshCanAdvance()
        {
            bool can = _phase.value switch
            {
                PhasePlatform => _platformCount.value >= 1,
                PhaseExit => _exitCount.value >= 1,
                PhasePlan => true,
                _ => false,
            };
            if (_canAdvance.value != can) _canAdvance.Update(can);
        }

    }
}
