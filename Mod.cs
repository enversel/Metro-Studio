using Colossal.Logging;
using Game;
using Game.Modding;

namespace MetroStudio
{
    /// <summary>
    /// Metro Studio entry point. Skeleton stage: only proves the mod
    /// builds, deploys, and loads. Tool/UI systems come later.
    /// </summary>
    public class Mod : IMod
    {
        public static ILog log = LogManager
            .GetLogger($"{nameof(MetroStudio)}.{nameof(Mod)}")
            .SetShowsErrorsInUI(false);

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info("Metro Studio loaded (skeleton build).");
        }

        public void OnDispose()
        {
            log.Info("Metro Studio disposed.");
        }
    }
}
