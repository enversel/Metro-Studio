using Colossal.UI.Binding;
using Game.UI;
using UnityEngine.Scripting;

namespace MetroStudio
{
    /// <summary>
    /// UI state for the station builder overlay. Placement logic does
    /// not exist yet; this system only owns the overlay state machine
    /// (open/closed, phase, ground/underground mode, counts) and
    /// exposes it to the React UI through bindings.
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

            AddBinding(new TriggerBinding(Group, "TogglePanel", TogglePanel));
            AddBinding(new TriggerBinding<bool>(Group, "SetPanelOpen", SetPanelOpen));
            AddBinding(new TriggerBinding<bool>(Group, "SetSurfaceMode", SetSurfaceMode));
            AddBinding(new TriggerBinding(Group, "NextPhase", NextPhase));
            AddBinding(new TriggerBinding(Group, "PreviousPhase", PreviousPhase));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            // State changes are pushed from the trigger handlers;
            // nothing to poll per frame yet.
        }

        private void TogglePanel() => SetPanelOpen(!_panelOpen.value);

        private void SetPanelOpen(bool open)
        {
            if (_panelOpen.value == open) return;
            _panelOpen.Update(open);
            if (open)
            {
                // Every fresh session starts at platform placement.
                _phase.Update(PhasePlatform);
                _surfaceMode.Update(false);
                RefreshCanAdvance();
            }
        }

        private void SetSurfaceMode(bool surface)
        {
            if (_phase.value != PhasePlatform) return;
            if (_surfaceMode.value != surface) _surfaceMode.Update(surface);
        }

        private void NextPhase()
        {
            if (!_canAdvance.value) return;
            if (_phase.value < PhaseConfirm)
            {
                _phase.Update(_phase.value + 1);
                RefreshCanAdvance();
            }
        }

        private void PreviousPhase()
        {
            if (_phase.value > PhasePlatform)
            {
                _phase.Update(_phase.value - 1);
                RefreshCanAdvance();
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

        // Called by the placement tool once it exists.
        internal void SetCounts(int platforms, int exits)
        {
            if (_platformCount.value != platforms) _platformCount.Update(platforms);
            if (_exitCount.value != exits) _exitCount.Update(exits);
            RefreshCanAdvance();
        }
    }
}
