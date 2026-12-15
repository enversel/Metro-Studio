import { ModRegistrar } from "cs2/modding";
import { MetroStudioLauncher } from "./mods/launcher";
import { MetroStudioPanel } from "./mods/panel";

// GameTopLeft: toolbar button. Game: overlay above the play area.
const register: ModRegistrar = (moduleRegistry) => {
  moduleRegistry.append("GameTopLeft", MetroStudioLauncher);
  moduleRegistry.append("Game", MetroStudioPanel);
};

export default register;

// The game only loads this mod's .css file when the module exports
// hasCSS; without it the panel renders unstyled in document flow.
export const hasCSS = true;
