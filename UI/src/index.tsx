import { ModRegistrar } from "cs2/modding";
import { MetroStudioLauncher } from "./mods/launcher";
import { MetroStudioPanel } from "./mods/panel";

// GameTopLeft: toolbar button. Game: overlay above the play area.
const register: ModRegistrar = (moduleRegistry) => {
  moduleRegistry.append("GameTopLeft", MetroStudioLauncher);
  moduleRegistry.append("Game", MetroStudioPanel);
};

export default register;
