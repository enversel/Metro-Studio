using Colossal.UI.Binding;
using Game.UI;
using UnityEngine.Scripting;
using MetroStudio.Core;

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
        private ValueBinding<int> _platformCount;
        private ValueBinding<int> _exitCount;
        private ValueBinding<bool> _canAdvance;
        private ValueBinding<int> _undergroundCount;
        private ValueBinding<int> _nextDepth;
        private ValueBinding<float> _angleDeg;
        private ValueBinding<int> _nextExitNumber;
        private ValueBinding<int> _exitDistance;
        private ValueBinding<int> _exitAsset;
        private ValueBinding<bool> _typeTwoAvailable;
        private ValueBinding<bool> _stockStairsAvailable;
        private ValueBinding<int> _maxExits;
        private ValueBinding<int> _exitMaxDistance;
        private ValueBinding<bool> _validationOk;
        private ValueBinding<string> _validationCode;
        private ValueBinding<int> _validationNumber;
        private ValueBinding<string> _buildStatus;
        private ValueBinding<string> _walkDiag;
        private ValueBinding<string> _builtWalkDiag;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();

            AddBinding(_panelOpen = new ValueBinding<bool>(Group, "PanelOpen", false));
            AddBinding(_phase = new ValueBinding<int>(Group, "Phase", PhasePlatform));
            AddBinding(_platformCount = new ValueBinding<int>(Group, "PlatformCount", 0));
            AddBinding(_exitCount = new ValueBinding<int>(Group, "ExitCount", 0));
            AddBinding(_canAdvance = new ValueBinding<bool>(Group, "CanAdvance", false));
            AddBinding(_undergroundCount = new ValueBinding<int>(Group, "UndergroundCount", 0));
            AddBinding(_nextDepth = new ValueBinding<int>(Group, "NextDepth", -20));
            AddBinding(_angleDeg = new ValueBinding<float>(Group, "AngleDeg", 0f));
            AddBinding(_nextExitNumber = new ValueBinding<int>(Group, "NextExitNumber", 1));
            AddBinding(_exitDistance = new ValueBinding<int>(Group, "ExitDistance", -1));
            AddBinding(_exitAsset = new ValueBinding<int>(Group, "ExitAsset", 0));
            AddBinding(_typeTwoAvailable = new ValueBinding<bool>(Group, "TypeTwoAvailable", false));
            AddBinding(_stockStairsAvailable = new ValueBinding<bool>(Group, "StockStairsAvailable", false));
            AddBinding(_maxExits = new ValueBinding<int>(Group, "MaxExits", 12));
            AddBinding(_exitMaxDistance = new ValueBinding<int>(Group, "ExitMaxDistance", 200));
            AddBinding(_validationOk = new ValueBinding<bool>(Group, "ValidationOk", false));
            AddBinding(_validationCode = new ValueBinding<string>(Group, "ValidationCode", "minimum"));
            AddBinding(_validationNumber = new ValueBinding<int>(Group, "ValidationNumber", 0));
            AddBinding(_buildStatus = new ValueBinding<string>(Group, "BuildStatus", ""));
            AddBinding(_walkDiag = new ValueBinding<string>(Group, "WalkDiag", ""));
            AddBinding(_builtWalkDiag = new ValueBinding<string>(Group, "BuiltWalkDiag", ""));

            AddBinding(new TriggerBinding(Group, "TogglePanel", TogglePanel));
            AddBinding(new TriggerBinding<bool>(Group, "SetPanelOpen", SetPanelOpen));
            AddBinding(new TriggerBinding(Group, "NextPhase", NextPhase));
            AddBinding(new TriggerBinding<int>(Group, "SetExitAsset", SetExitAsset));
            AddBinding(new TriggerBinding(Group, "PreviousPhase", PreviousPhase));
            AddBinding(new TriggerBinding(Group, "ResetPlan", ResetPlan));
            AddBinding(new TriggerBinding(Group, "ConfirmBuild", ConfirmBuild));
        }

        [Preserve]
        protected override void OnUpdate()
        {
            // The tool writes BuilderState (placements, Esc-close);
            // poll it so bindings stay in sync without cross-system
            // calls from the tool.
            if (_panelOpen.value != BuilderState.PanelOpen)
                _panelOpen.Update(BuilderState.PanelOpen);
            // The tool can reset the session after a build; mirror
            // phase/mode back into the bindings.
            if (_phase.value != BuilderState.Phase)
                _phase.Update(BuilderState.Phase);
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
            int nextDepth = (int)System.Math.Round(plan.NextUndergroundDepth);
            if (_nextDepth.value != nextDepth) _nextDepth.Update(nextDepth);
            float angle = (float)BuilderState.AngleDeg;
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
            if (_maxExits.value != BuilderState.Exits.MaxExits)
                _maxExits.Update(BuilderState.Exits.MaxExits);
            int exitMax = (int)System.Math.Round(BuilderState.Exits.MaxDistance);
            if (_exitMaxDistance.value != exitMax)
                _exitMaxDistance.Update(exitMax);
            SyncExitAsset();
            RefreshCanAdvance();
        }

        private void SyncExitAsset()
        {
            var clones = World.GetExistingSystemManaged<StationClonePrefabSystem>();
            bool canUseTypeTwo = !ReleaseDiagnostics.VanillaB1 && clones != null && clones.CanUseTypeTwo;
            if (_typeTwoAvailable.value != canUseTypeTwo) _typeTwoAvailable.Update(canUseTypeTwo);
            bool canUseStockStairs = !ReleaseDiagnostics.VanillaB1 && clones != null && clones.CanUseStockStairs;
            if (_stockStairsAvailable.value != canUseStockStairs) _stockStairsAvailable.Update(canUseStockStairs);
            if ((!canUseTypeTwo && BuilderState.ExitAsset == ExitAssetKind.Type2)
                || (!canUseStockStairs && BuilderState.ExitAsset == ExitAssetKind.VanillaStairs))
                BuilderState.ExitAsset = ExitAssetKind.Type1;
            if (_exitAsset.value != (int)BuilderState.ExitAsset)
                _exitAsset.Update((int)BuilderState.ExitAsset);
        }

        private void SetExitAsset(int value)
        {
            if (!BuilderState.PanelOpen || BuilderState.Phase != PhaseExit || BuilderState.Building)
                return;
            SyncExitAsset();
            if (value == (int)ExitAssetKind.Type1
                || (value == (int)ExitAssetKind.Type2 && _typeTwoAvailable.value)
                || (value == (int)ExitAssetKind.VanillaStairs && _stockStairsAvailable.value))
            {
                BuilderState.ExitAsset = (ExitAssetKind)value;
                _exitAsset.Update(value);
            }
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
            if (BuilderState.PanelOpen)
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
                SyncCounts();
            }
            SyncToolActivation();
        }

        private void NextPhase()
        {
            if (!_canAdvance.value) return;
            if (_phase.value < PhaseConfirm)
            {
                if (_phase.value == PhaseExit)
                    World.GetExistingSystemManaged<MetroStudioToolSystem>()?.PlanStreetCourses();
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
            if (BuilderState.Building) return;
            BuilderState.Plan.Clear();
            BuilderState.Exits.Clear();
            BuilderState.ExitAsset = ExitAssetKind.Type1;
            BuilderState.ClearBuilt();
            BuilderState.InvalidateStation();
            BuilderState.BuildDone = false;
            BuilderState.BuildStatus = "";
            BuilderState.AngleDeg = 0;
            _exitCount.Update(0);
            _phase.Update(PhasePlatform);
            BuilderState.Phase = PhasePlatform;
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

        /// <summary>Phase 4 confirm button: hand the build to the tool.</summary>
        private void ConfirmBuild()
        {
            if (_phase.value != PhaseConfirm || BuilderState.BuildRequested || BuilderState.Building
                || BuilderState.BuildDone) return;
            if (!BuilderState.Station.IsValid) return;
            BuilderState.BuildRequested = true;
            SyncToolActivation();
        }

        /// <summary>
        /// Minimum requirements per phase (docs/DESIGN.md): at least
        /// one platform to leave phase 1, at least one exit to leave
        /// phase 2. Plan preview validation arrives with the builder.
        /// </summary>
        private void RefreshCanAdvance()
        {
            var station = BuilderState.Station;
            if (_validationOk.value != station.IsValid)
                _validationOk.Update(station.IsValid);
            string code = station.IsValid ? "" : station.Issues[0].Code;
            if (_validationCode.value != code) _validationCode.Update(code);
            int number = station.IsValid ? 0 : station.Issues[0].Number;
            if (_validationNumber.value != number)
                _validationNumber.Update(number);
            if (_buildStatus.value != BuilderState.BuildStatus)
                _buildStatus.Update(BuilderState.BuildStatus);
            string walkDiag = Core.WalkDiagnostics.Compute(
                BuilderState.Plan, BuilderState.Exits, station).Encode();
            if (_walkDiag.value != walkDiag) _walkDiag.Update(walkDiag);
            if (_builtWalkDiag.value != BuilderState.BuiltDiagText)
                _builtWalkDiag.Update(BuilderState.BuiltDiagText);

            bool can = _phase.value switch
            {
                PhasePlatform => _platformCount.value >= 1,
                PhaseExit => _exitCount.value >= 1,
                PhasePlan => station.IsValid,
                _ => false,
            };
            if (_canAdvance.value != can) _canAdvance.Update(can);
        }

    }
}
