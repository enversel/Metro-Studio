import { bindValue, trigger } from "cs2/api";

/**
 * Every value the overlay reads from C# and every action it can
 * trigger. Names must match MetroStudioUISystem.cs exactly; a typo
 * fails silently in game.
 */
const MOD = "MetroStudio";

export const panelOpen$ = bindValue<boolean>(MOD, "PanelOpen", false);
export const phase$ = bindValue<number>(MOD, "Phase", 1);
export const platformCount$ = bindValue<number>(MOD, "PlatformCount", 0);
export const exitCount$ = bindValue<number>(MOD, "ExitCount", 0);
export const canAdvance$ = bindValue<boolean>(MOD, "CanAdvance", false);
export const undergroundCount$ = bindValue<number>(MOD, "UndergroundCount", 0);
export const nextDepth$ = bindValue<number>(MOD, "NextDepth", -20);
export const angleDeg$ = bindValue<number>(MOD, "AngleDeg", 0);
export const nextExitNumber$ = bindValue<number>(MOD, "NextExitNumber", 1);
export const exitDistance$ = bindValue<number>(MOD, "ExitDistance", -1);
export const exitAsset$ = bindValue<number>(MOD, "ExitAsset", 0);
export const stockStairsAvailable$ = bindValue<boolean>(MOD, "StockStairsAvailable", false);
export const typeTwoAvailable$ = bindValue<boolean>(MOD, "TypeTwoAvailable", false);
export const setExitAsset = (asset: number) => trigger(MOD, "SetExitAsset", asset);
export const maxExits$ = bindValue<number>(MOD, "MaxExits", 12);
export const exitMaxDistance$ = bindValue<number>(MOD, "ExitMaxDistance", 200);

export const togglePanel = () => trigger(MOD, "TogglePanel");
export const setPanelOpen = (open: boolean) =>
  trigger(MOD, "SetPanelOpen", open);
export const nextPhase = () => trigger(MOD, "NextPhase");
export const previousPhase = () => trigger(MOD, "PreviousPhase");
export const resetPlan = () => trigger(MOD, "ResetPlan");
export const validationOk$ = bindValue<boolean>(MOD, "ValidationOk", false);
export const validationCode$ = bindValue<string>(MOD, "ValidationCode", "minimum");
export const validationNumber$ = bindValue<number>(MOD, "ValidationNumber", 0);
export const buildStatus$ = bindValue<string>(MOD, "BuildStatus", "");
export const confirmBuild = () => trigger(MOD, "ConfirmBuild");
// Pedestrian diagnosis, encoded "exit:platform=0/1,...;exit:..."
// (exit and underground-platform numbers). Empty = nothing to show.
export const walkDiag$ = bindValue<string>(MOD, "WalkDiag", "");
export const builtWalkDiag$ = bindValue<string>(MOD, "BuiltWalkDiag", "");
