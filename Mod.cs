using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace MetroStudio
{
    /// <summary>
    /// Metro Studio entry point. Registers the options page, the
    /// language files, and the overlay UI system. The placement tool
    /// itself comes in a later step.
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
            AssetDatabase.global.LoadSettings(
                nameof(MetroStudio), _setting, new Setting(this));

            Localization.Register(_setting);

            updateSystem.UpdateAt<MetroStudioUISystem>(SystemUpdatePhase.UIUpdate);

            log.Info("Metro Studio loaded.");
        }

        public void OnDispose()
        {
            log.Info("Metro Studio disposed.");
        }
    }
}
