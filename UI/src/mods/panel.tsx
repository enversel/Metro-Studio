import { useRef, useState } from "react";
import { useValue } from "cs2/api";
import {
  canAdvance$,
  exitCount$,
  nextPhase,
  panelOpen$,
  phase$,
  platformCount$,
  previousPhase,
  setPanelOpen,
  setSurfaceMode,
  surfaceMode$,
} from "./bindings";
import { useText } from "./text";
import styles from "./panel.module.css";

const PHASE_KEYS = [
  ["phase.platform", "Place platforms"],
  ["phase.exit", "Place exits"],
  ["phase.plan", "Plan preview"],
  ["phase.confirm", "Confirm and build"],
] as const;

/**
 * Station builder overlay. Placement does not exist yet, so counts
 * stay at zero and Next stays disabled until the tool reports real
 * numbers through the bindings.
 *
 * Click isolation: every mouse event on the panel stops here, so
 * clicks on the overlay never reach the placement tool underneath
 * (docs/DESIGN.md overlay rule). Only the panel's own buttons act.
 */
export const MetroStudioPanel = () => {
  const t = useText();
  const open = useValue(panelOpen$);
  const phase = useValue(phase$);
  const surface = useValue(surfaceMode$);
  const platforms = useValue(platformCount$);
  const exits = useValue(exitCount$);
  const canAdvance = useValue(canAdvance$);

  // Draggable window: position in px, kept in state so it survives
  // close/reopen. Default: upper right, clear of the toolbar.
  const [pos, setPos] = useState<{ x: number; y: number } | null>(null);
  const drag = useRef<{ dx: number; dy: number } | null>(null);
  const panelW = 372 * (window.innerHeight / 1080);
  const cur = pos ?? { x: Math.max(8, window.innerWidth - panelW - 16), y: 64 };

  const clamp = (x: number, y: number) => ({
    x: Math.min(Math.max(0, x), Math.max(0, window.innerWidth - panelW)),
    y: Math.min(Math.max(0, y), Math.max(0, window.innerHeight - 48)),
  });

  const startDrag = (e: React.MouseEvent) => {
    e.stopPropagation();
    e.preventDefault();
    drag.current = { dx: e.clientX - cur.x, dy: e.clientY - cur.y };
    const move = (ev: MouseEvent) => {
      if (drag.current)
        setPos(clamp(ev.clientX - drag.current.dx, ev.clientY - drag.current.dy));
    };
    const up = () => {
      drag.current = null;
      window.removeEventListener("mousemove", move);
      window.removeEventListener("mouseup", up);
    };
    window.addEventListener("mousemove", move);
    window.addEventListener("mouseup", up);
  };

  if (!open) return null;

  const swallow = (e: React.MouseEvent) => {
    e.stopPropagation();
    e.preventDefault();
  };

  return (
    <div
      className={styles.panel}
      style={{ left: `${cur.x}px`, top: `${cur.y}px` }}
      onMouseDown={swallow}
      onMouseUp={swallow}
      onClick={swallow}
      onContextMenu={swallow}
    >
      <div className={styles.header} onMouseDown={startDrag}>
        <div className={styles.title}>
          {t("overlay.title", "Metro Studio")}
        </div>
        <button
          className={styles.closeButton}
          onMouseDown={(e) => e.stopPropagation()}
          onClick={(e) => {
            e.stopPropagation();
            setPanelOpen(false);
          }}
        >
          {"✕"}
        </button>
      </div>

      <div className={styles.phases}>
        {PHASE_KEYS.map(([key, fallback], i) => {
          const n = i + 1;
          const cls =
            n === phase
              ? `${styles.phase} ${styles.phaseCurrent}`
              : n < phase
                ? `${styles.phase} ${styles.phaseDone}`
                : styles.phase;
          return (
            <div key={key} className={cls}>
              {`${n}. ${t(key, fallback)}`}
            </div>
          );
        })}
      </div>

      {phase === 1 && (
        <div className={styles.modeRow}>
          <button
            className={
              surface
                ? `${styles.modeButton} ${styles.modeSelected}`
                : styles.modeButton
            }
            onClick={(e) => {
              e.stopPropagation();
              setSurfaceMode(true);
            }}
          >
            {t("overlay.surface", "Surface")}
          </button>
          <button
            className={
              !surface
                ? `${styles.modeButton} ${styles.modeSelected}`
                : styles.modeButton
            }
            onClick={(e) => {
              e.stopPropagation();
              setSurfaceMode(false);
            }}
          >
            {t("overlay.underground", "Underground")}
          </button>
        </div>
      )}

      <div className={styles.counts}>
        <div>{t("overlay.platforms", "Platforms: {0}", platforms)}</div>
        <div>{t("overlay.exits", "Exits: {0}", exits)}</div>
      </div>

      {!canAdvance && phase < 3 && (
        <div className={styles.hint}>
          {t(
            "overlay.minimumHint",
            "Place at least one platform and one exit.",
          )}
        </div>
      )}

      <div className={styles.footer}>
        <button
          className={
            phase > 1
              ? styles.navButton
              : `${styles.navButton} ${styles.disabled}`
          }
          onClick={(e) => {
            e.stopPropagation();
            if (phase > 1) previousPhase();
          }}
        >
          {t("overlay.back", "Back")}
        </button>
        <button
          className={
            canAdvance && phase < 4
              ? `${styles.navButton} ${styles.nextButton}`
              : `${styles.navButton} ${styles.nextButton} ${styles.disabled}`
          }
          onClick={(e) => {
            e.stopPropagation();
            if (canAdvance && phase < 4) nextPhase();
          }}
        >
          {t("overlay.next", "Next")}
        </button>
      </div>
    </div>
  );
};
