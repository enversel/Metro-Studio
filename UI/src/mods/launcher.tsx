import { useValue } from "cs2/api";
import { FloatingButton } from "cs2/ui";
import { panelOpen$, togglePanel } from "./bindings";
import { useText } from "./text";
import { toolbarIcon } from "./toolbar-icon";

/**
 * Toolbar button (top-left bar). FloatingButton is the game's own
 * component, so it matches the surrounding buttons; the icon is a
 * white subway front on transparency over the game's blue tile.
 */
export const MetroStudioLauncher = () => {
  const t = useText();
  const open = useValue(panelOpen$);
  return (
    <FloatingButton
      style={{ flexShrink: 0 }}
      src={toolbarIcon}
      selected={open}
      onSelect={togglePanel}
      tooltipLabel={t("toolbar.tooltip", "Metro Studio")}
    />
  );
};
