import { useEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";
import {
  canAdvance$,
  exitCount$,
  exitDistance$,
  exitAsset$,
  setExitAsset,
  typeTwoAvailable$,
  stockStairsAvailable$,
  exitMaxDistance$,
  maxExits$,
  nextExitNumber$,
  nextDepth$,
  nextPhase,
  panelOpen$,
  phase$,
  platformCount$,
  previousPhase,
  resetPlan,
  setPanelOpen,
  undergroundCount$,
  validationOk$,
  validationCode$,
  validationNumber$,
  buildStatus$,
  confirmBuild,
  builtWalkDiag$,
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
 * Station builder overlay. Phase 1 placement is live: counts and
 * the next-platform status come from the tool through bindings.
 *
 * Click isolation: every mouse event on the panel stops here, so
 * clicks on the overlay never reach the placement tool underneath
 * (docs/DESIGN.md overlay rule). Only the panel's own buttons act.
 */
/**
 * Pedestrian diagnosis lines from the encoded binding
 * ("exit:platform=0/1,...;exit:..."): one line per exit listing
 * which underground platforms citizens can walk to from it.
 */
const WalkDiagLines = ({ encoded }: { encoded: string }) => {
  const t = useText();
  if (!encoded) return null;
  const rows = encoded.split(";").map((part) => {
    const [exit, cells] = part.split(":");
    const targets = (cells ?? "").split(",").filter(Boolean).map((cell) => {
      const [platform, ok] = cell.split("=");
      return { platform, ok: ok === "1" };
    });
    return { exit, targets };
  });
  const allOk = rows.every((r) => r.targets.every((x) => x.ok));
  return (
    <div className={styles.diag}>
      <div className={allOk ? styles.diagOk : styles.diagBad}>
        {allOk
          ? t("diag.allConnected", "Walking: every exit reaches every platform.")
          : t("diag.someBroken", "Walking: some exit/platform links are broken (red in 3D).")}
      </div>
      {rows.map((r) => (
        <div key={r.exit} className={styles.diagRow}>
          {`${t("exit.numbered", "Exit {0}", Number(r.exit))}: `}
          {r.targets.map((x, i) => (
            <span key={x.platform} className={x.ok ? styles.diagOk : styles.diagBad}>
              {`${i > 0 ? " · " : ""}${t("platform.underground", "Underground platform {0}", Number(x.platform))} ${x.ok ? "✓" : "✗"}`}
            </span>
          ))}
        </div>
      ))}
    </div>
  );
};

const ExitAssetDropdown = () => {
  const t = useText();
  const current = useValue(exitAsset$);
  const typeTwo = useValue(typeTwoAvailable$);
  const stockStairs = useValue(stockStairsAvailable$);
  const [expanded, setExpanded] = useState(false);
  const title = t("exit.asset", "Entrance asset");
  const options = [
    { id: 0, label: t("exit.assetType1", "Type 1 · Stairs"), available: true },
    { id: 1, label: t("exit.assetType2", "Type 2 · Canopy"), available: typeTwo },
    { id: 2, label: t("exit.assetVanilla", "Default · Stairs"), available: stockStairs },
  ];
  const selected = options.find(({ id }) => id === current) ?? options[0];
  return (
    <div className={styles.assetPicker} onBlur={(event) => {
      if (!event.currentTarget.contains(event.relatedTarget as Node)) setExpanded(false);
    }}>
      <div className={styles.assetLabel}>{title}</div>
      <button type="button" className={styles.assetToggle}
        aria-label={title + ": " + selected.label}
        aria-expanded={expanded}
        onClick={() => setExpanded(!expanded)}>
        <span>{selected.label}</span><span aria-hidden="true">{expanded ? "▴" : "▾"}</span>
      </button>
      {expanded && (
        <div className={styles.assetOptions}>
          {options.map(({ id, label, available }) => (
            <button type="button" key={id} className={styles.assetOption}
              disabled={!available} aria-pressed={id === current}
              onClick={() => { setExitAsset(id); setExpanded(false); }}>
              {label}{id === current ? " ✓" : ""}
              {!available && (
                <span className={styles.assetUnavailable}>
                  {t("exit.assetUnavailable", "Asset not loaded")}
                </span>
              )}
            </button>
          ))}
        </div>
      )}
    </div>
  );
};

export const MetroStudioPanel = () => {
  const t = useText();
  const open = useValue(panelOpen$);
  const phase = useValue(phase$);
  const platforms = useValue(platformCount$);
  const exits = useValue(exitCount$);
  const canAdvance = useValue(canAdvance$);
  const underground = useValue(undergroundCount$);
  const nextDepth = useValue(nextDepth$);
  const nextExit = useValue(nextExitNumber$);
  const exitDistance = useValue(exitDistance$);
  const maxExits = useValue(maxExits$);
  const exitMaxDistance = useValue(exitMaxDistance$);
  const validationOk = useValue(validationOk$);
  const validationCode = useValue(validationCode$);
  const validationNumber = useValue(validationNumber$);
  const buildStatus = useValue(buildStatus$);
  const canConfirmBuild = !["building", "done", "probeDone", "partial"].includes(buildStatus);
  const builtWalkDiag = useValue(builtWalkDiag$);

  // Draggable window: position in px, kept in state so it survives
  // close/reopen. Default: upper right, clear of the toolbar.
  const [pos, setPos] = useState<{ x: number; y: number } | null>(null);
  const drag = useRef<{ dx: number; dy: number } | null>(null);
  const dragCleanup = useRef<(() => void) | null>(null);
  const panelW = 372 * (window.innerHeight / 1080);
  const cur = pos ?? { x: Math.max(8, window.innerWidth - panelW - 16), y: 64 };

  const clamp = (x: number, y: number) => ({
    x: Math.min(Math.max(0, x), Math.max(0, window.innerWidth - panelW)),
    y: Math.min(Math.max(0, y), Math.max(0, window.innerHeight - 48)),
  });

  // Dragging starts ONLY on the title bar (left button, not on the
  // close button) and must end on mouseup. In cohtml the window-level
  // mouseup can be swallowed by the game, which left the window glued
  // to the cursor forever; so the move handler also ends the drag
  // when no button is held anymore, and the panel itself ends it on
  // mouseup/mouseleave/mousedown outside the title bar.
  const endDrag = () => {
    drag.current = null;
    if (dragCleanup.current) {
      dragCleanup.current();
      dragCleanup.current = null;
    }
  };

  const startDrag = (e: React.MouseEvent) => {
    e.stopPropagation();
    e.preventDefault();
    if (e.button !== 0) return;
    endDrag();
    drag.current = { dx: e.clientX - cur.x, dy: e.clientY - cur.y };
    const move = (ev: MouseEvent) => {
      if (!drag.current) return;
      if (ev.buttons !== undefined && (ev.buttons & 1) === 0) {
        endDrag();
        return;
      }
      setPos(clamp(ev.clientX - drag.current.dx, ev.clientY - drag.current.dy));
    };
    const up = () => endDrag();
    window.addEventListener("mousemove", move);
    window.addEventListener("mouseup", up);
    window.addEventListener("blur", up);
    dragCleanup.current = () => {
      window.removeEventListener("mousemove", move);
      window.removeEventListener("mouseup", up);
      window.removeEventListener("blur", up);
    };
  };

  // Never leave a drag running when the panel closes/unmounts.
  useEffect(() => {
    if (!open) endDrag();
  }, [open ]);
  useEffect(() => endDrag, []);

  if (!open) return null;

  const swallow = (e: React.MouseEvent) => {
    e.stopPropagation();
    e.preventDefault();
  };

  return (
    <div
      className={styles.panel}
      style={{ left: `${cur.x}px`, top: `${cur.y}px` }}
      onMouseDown={(e) => { endDrag(); swallow(e); }}
      onMouseUp={(e) => { endDrag(); swallow(e); }}
      onMouseLeave={endDrag}
      onClick={swallow}
      onContextMenu={swallow}
    >
      <div className={styles.header} onMouseDown={startDrag}>
        <div className={styles.title}>
          {t("overlay.title", "Metro Studio")}
        </div>
        <button
          className={styles.closeButton}
          aria-label={t("overlay.close", "Close")}
          onMouseDown={(e) => { e.stopPropagation(); endDrag(); }}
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

      {phase === 1 && platforms === 0 && buildStatus === "doneNoRoad" && (
        <div className={styles.hint}>
          {t("overlay.doneNoRoad", "Station built. The game has not linked the main entrance to a road yet. Check services and passenger access.")}
        </div>
      )}

      {phase === 1 && platforms === 0 && buildStatus === "doneManualUtilities" && (
        <div className={styles.hint}>
          {t("overlay.doneManualUtilities", "Station built. Connect the shaft core to the city using a low-voltage ground cable and a combined water and sewage pipe.")}
        </div>
      )}

      {phase === 1 && (
        <div className={styles.hint}>
          {underground >= 4 || nextDepth < -50
            ? t("overlay.undergroundFull", "No more underground platforms fit at these depths. Right-click to undo.")
            : t("overlay.nextUnderground", "Placing: underground platform {0} ({1} m). Click to place, right-click to undo.", underground + 1, nextDepth)}
        </div>
      )}

      {phase === 2 && <ExitAssetDropdown />}

      {phase === 2 && (
        <div className={styles.hint}>
          {exits >= maxExits
            ? t("overlay.exitsFull", "Exits full ({0}). Right-click to undo.", maxExits)
            : exitDistance > exitMaxDistance
              ? t("overlay.exitTooFar", "Exit {0}: {1} m from nearest platform (max {2} m). Move closer.", nextExit, exitDistance, exitMaxDistance)
              : t("overlay.nextExit", "Exit {0} ({1} m to nearest platform). Click to place, right-click to undo.", nextExit, Math.max(0, exitDistance))}
        </div>
      )}

      {(phase === 1 || phase === 2) && (
        <div className={styles.rotationHints}>
          <div>{t("overlay.rotationCoarse", "Q / E  ·  45° counterclockwise / clockwise")}</div>
          <div>{t("overlay.rotationFine", "Shift + scroll  ·  ↑ {0}° counterclockwise / ↓ {0}° clockwise", 2.5)}</div>
        </div>
      )}

      {phase === 3 && (
        <div className={styles.hint}>
          {validationOk
            ? t("overlay.planOk", "Plan valid: {0} platforms, {1} exits.", platforms, exits)
            : `${t("overlay.planBad", "Cannot build yet:")} ${t(
                `validation.${validationCode}`,
                validationCode,
                validationNumber,
                exitMaxDistance,
              )}`}
        </div>
      )}

      {phase === 4 && (
        <div className={styles.hint}>
          {buildStatus === "building"
            ? t("overlay.building", "Building...")
            : buildStatus === "probeDone"
              ? t("overlay.probeDone", "Vanilla B1 placed. Check road services and actual boarding.")
              : buildStatus === "done"
                ? t("overlay.buildDone", "Station parts placed. Check track and passenger connections in game.")
                : buildStatus === "partial"
                  ? t("overlay.buildPartial", "Some parts were built. Check the log and reload your test save before retrying.")
                  : buildStatus === "assetUnavailable"
                    ? t("overlay.assetUnavailable", "Build blocked: a required prefab or terrain sample is unavailable. Check the log.")
                    : buildStatus === "probePlan"
                      ? t("overlay.probePlan", "The B1 probe needs exactly one underground platform at −20 m.")
                      : buildStatus === "probeRoad"
                        ? t("overlay.probeRoad", "Place the B1 platform again with its entrance snapped to a ground road.")
                        : buildStatus.startsWith("exitSpacing:")
                          ? t("overlay.exitSpacing", "Exit {0} is too close to another exit. Go back to step 2 and right-click to undo through that exit.", Number(buildStatus.split(":")[1]))
                          : buildStatus === "placementRejected"
                            ? t("overlay.placementRejected", "The game’s placement checks blocked construction. No parts were built. See [placement check] in the mod log.")
                          : buildStatus === "splitB1Preview"
                            ? t("overlay.splitB1Preview", "The game did not connect the exit or platform. No parts were built. Check the log.")
                            : buildStatus === "shaftRoute"
                              ? t("overlay.shaftRoute", "No buried shaft route fits here. Check the terrain and planned entrance.")
                              : buildStatus === "failed" || buildStatus === "invalid"
                                ? t("overlay.buildFailed", "Build failed. Check the log.")
                                : t("overlay.confirmHint", "Confirm to build the station.")}
        </div>
      )}

      {phase < 3 && platforms === 0 && builtWalkDiag && (
        <>
          <div className={styles.diagTitle}>
            {t("diag.builtTitle", "Built station: pedestrian check")}
          </div>
          <WalkDiagLines encoded={builtWalkDiag} />
        </>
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
          onMouseDown={(e) => { e.stopPropagation(); endDrag(); }}
          onClick={(e) => {
            e.stopPropagation();
            if (phase > 1) previousPhase();
          }}
        >
          {t("overlay.back", "Back")}
        </button>
        <button
          className={styles.resetButton}
          onMouseDown={(e) => { e.stopPropagation(); endDrag(); }}
          onClick={(e) => {
            e.stopPropagation();
            resetPlan();
          }}
        >
          {t("overlay.reset", "Reset plan")}
        </button>
        <button
          className={
            (phase < 4 && canAdvance) ||
            (phase === 4 && validationOk && canConfirmBuild)
              ? `${styles.navButton} ${styles.nextButton}`
              : `${styles.navButton} ${styles.nextButton} ${styles.disabled}`
          }
          onMouseDown={(e) => { e.stopPropagation(); endDrag(); }}
          onClick={(e) => {
            e.stopPropagation();
            if (phase < 4 && canAdvance) nextPhase();
            else if (phase === 4 && validationOk && canConfirmBuild) confirmBuild();
          }}
        >
          {phase === 4
            ? t("overlay.build", "Build station")
            : t("overlay.next", "Next")}
        </button>
      </div>
    </div>
  );
};
