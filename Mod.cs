using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace MetroStudio
{
    /// <summary>
    /// Metro Studio entry point. Registers the options page, the
    /// language files, the overlay UI, the phase-1 placement tool,
    /// and its footprint overlay.
    /// </summary>
    public class Mod : IMod
    {
        public static ILog log = LogManager
            .GetLogger($"{nameof(MetroStudio)}.{nameof(Mod)}")
            .SetShowsErrorsInUI(false);

        /// <summary>Options, readable from systems that have no Mod reference.</summary>
        internal static Setting Settings;

        private Setting _setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            string dllPath = null;
            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                dllPath = asset.path;

            Localization.Load(dllPath);

            _setting = new Setting(this);
            Settings = _setting;
            _setting.RegisterInOptionsUI();
            _setting.RegisterKeyBindings();
            AssetDatabase.global.LoadSettings(
                nameof(MetroStudio), _setting, new Setting(this));

            _setting.MigrateRotationDefault();
            Localization.Register(_setting);

            // Pruned station clones must register before prefab
            // initialization, every load, so saves resolve them.
            updateSystem.UpdateBefore<StationClonePrefabSystem,
                Game.Prefabs.PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateAt<MetroStudioToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<MetroStudioUISystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<MetroStudioOverlaySystem>(SystemUpdatePhase.Rendering);
            updateSystem.UpdateAt<RoadAccessAuditSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateAt<WalkDiagnosticSystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateBefore<ManualUtilitySnapSystem, Game.Tools.NetToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAfter<ManualUtilitySnapRestoreSystem, Game.Tools.NetToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateBefore<DirectWaterRegistrationSystem,
                Game.Simulation.WaterPipeBuildingGraphSystem>(SystemUpdatePhase.Modification4B);
            updateSystem.UpdateAt<DirectWaterRegistrationAuditSystem>(SystemUpdatePhase.Modification5);
            updateSystem.UpdateAt<DirectSupplyAuditSystem>(SystemUpdatePhase.UIUpdate);
            // One-shot vanilla station prefab survey (diagnostic).
            updateSystem.UpdateAt<PrefabSurveySystem>(SystemUpdatePhase.UIUpdate);

            log.Info("Metro Studio loaded. [station links] test-2; [water port] v2; [manual utilities] v1; no automatic intake placement.");
        }

        public void OnDispose()
        {
            log.Info("Metro Studio disposed.");
        }
    }
}
