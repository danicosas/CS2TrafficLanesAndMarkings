import { CSSProperties, MouseEvent as ReactMouseEvent, useCallback, useEffect, useState } from "react";
import { useInterfaceScale } from "../styles/interfaceStyle";
import type { ToolboxLayoutVM } from "./useToolbar";

// Dragging of TLM's windows. useDrag follows the mouse for any gesture (the tool box moves
// and resizes with it); useWindowPlace is a window that is moved by its title bar and
// remembers its place. Mouse handling follows the game's own draggable panel: mousedown on
// the handle, then mousemove / mouseup on the document while the button is held.

// How much of a window must stay on screen, so the title bar can always be grabbed again.
const KEEP_ON_SCREEN = 40;

export interface WindowPos {
  x: number;
  y: number;
}

export const clamp = (v: number, lo: number, hi: number) => Math.min(Math.max(v, lo), Math.max(lo, hi));

export const clampToScreen = ({ x, y }: WindowPos): WindowPos => ({
  x: clamp(x, 0, window.innerWidth - KEEP_ON_SCREEN),
  y: clamp(y, 0, window.innerHeight - KEEP_ON_SCREEN),
});

interface Gesture<P> {
  startX: number;
  startY: number;
  at: (dx: number, dy: number) => P;
}

export interface Drag<P> {
  // The place the player set in this session, null before the first drag. It wins over the
  // saved one from the moment the drag starts moving, so the window doesn't jump back while
  // the save round-trips through C#.
  live: P | null;
  // Starts a gesture; `at` gives the place for a distance from where the button went down.
  begin: (e: ReactMouseEvent, at: (dx: number, dy: number) => P) => void;
  // Ends a gesture that is under way and keeps the place it reached.
  end: () => void;
  // Puts the window somewhere else without saving that.
  place: (place: P) => void;
}

// `save` is called once when a gesture ends. It has to be the same function on every
// render: a new one would cut the gesture short.
export const useDrag = <P>(save: (place: P) => void): Drag<P> => {
  const [live, setLive] = useState<P | null>(null);
  const [gesture, setGesture] = useState<Gesture<P> | null>(null);

  useEffect(() => {
    if (!gesture) return;
    // Last place this gesture produced; null until the mouse actually moves.
    let last: { place: P } | null = null;
    let finished = false;

    const onMove = (e: MouseEvent) => {
      e.preventDefault();
      const place = gesture.at(e.clientX - gesture.startX, e.clientY - gesture.startY);
      last = { place };
      // Wrapped: a place could be a function to setState, and never is.
      setLive(() => place);
    };
    const onUp = (e: MouseEvent) => {
      e.preventDefault();
      finished = true;
      setGesture(null);
      // A click without movement changes nothing and is not saved.
      if (last) save(last.place);
    };

    document.addEventListener("mousemove", onMove);
    document.addEventListener("mouseup", onUp);
    // Saves for a gesture that was cut short another way (the tool box locked, or the window
    // closed, mid-drag), so the window stays where it was left.
    return () => {
      document.removeEventListener("mousemove", onMove);
      document.removeEventListener("mouseup", onUp);
      if (!finished && last) save(last.place);
    };
  }, [gesture, save]);

  const begin = useCallback((e: ReactMouseEvent, at: (dx: number, dy: number) => P) => {
    e.preventDefault();
    e.stopPropagation();
    setGesture({ startX: e.clientX, startY: e.clientY, at });
  }, []);
  const end = useCallback(() => setGesture(null), []);
  const place = useCallback((next: P) => setLive(() => next), []);

  return { live, begin, end, place };
};

// How long a window gets to take its new size before it is measured, in ms.
const MEASURE_DELAY_MS = 50;

// The interface scale in whole percent, as the settings have it.
export const useScalePercent = (): number => Math.round(useInterfaceScale() * 100);

// Brings a window back onto the screen that was placed at another interface scale
// (`placedScale`, in percent) than the one now: it can have outgrown the place. Looked at when
// the window opens and when the scale changes; `moveTo` gets the place where all of it shows, or
// its top left part when it is larger than the screen. Returns the ref for the Window.
export const useKeepOnScreen = (
  placedScale: number,
  moveTo: (pos: WindowPos) => void,
): ((el: HTMLElement | null) => void) => {
  const scale = useScalePercent();
  const [el, ref] = useState<HTMLElement | null>(null);

  useEffect(() => {
    if (!el || placedScale === scale) return;
    const id = window.setTimeout(() => {
      const r = el.getBoundingClientRect();
      moveTo({
        x: clamp(r.left, 0, window.innerWidth - r.width),
        y: clamp(r.top, 0, window.innerHeight - r.height),
      });
    }, MEASURE_DELAY_MS);
    return () => window.clearTimeout(id);
  }, [el, scale, placedScale, moveTo]);

  return ref;
};

interface PlacedWindow extends WindowPos {
  scale: number; // the interface scale it was placed at, in percent
}

// A window of its own size: `ref`, `style` and `startDrag` go to its Window (`startDrag` as
// onDrag). `saved` has x = -1 until the player first moves the window, which then opens at
// `defaultPos`; `save` as for useDrag.
export const useWindowPlace = (
  saved: ToolboxLayoutVM,
  defaultPos: WindowPos,
  save: (x: number, y: number) => void,
): { ref: (el: HTMLElement | null) => void; style: CSSProperties; startDrag: (e: ReactMouseEvent) => void } => {
  const scale = useScalePercent();
  const savePos = useCallback((pos: WindowPos) => save(pos.x, pos.y), [save]);
  const { live, begin, place } = useDrag<PlacedWindow>(savePos);
  // defaultPos leaves room for the tool box on its left, which grows with the scale.
  const pos = live ?? (saved.x >= 0 && saved.y >= 0 ? saved : { x: (defaultPos.x * scale) / 100, y: defaultPos.y });
  const moveTo = useCallback((next: WindowPos) => place({ ...next, scale }), [place, scale]);
  const ref = useKeepOnScreen(live?.scale ?? saved.scale, moveTo);
  // Clamped again, in case the resolution or UI scale changed since it was saved.
  const shown = clampToScreen(pos);

  return {
    ref,
    // min-width / min-height 0: the tool box's minimums do not apply to the other windows. A
    // scaled one can be taller than the screen: it scrolls then.
    style: {
      left: shown.x,
      top: shown.y,
      minWidth: 0,
      minHeight: 0,
      ...(scale !== 100 && { maxHeight: window.innerHeight, overflowY: "auto" }),
    },
    startDrag: (e) => begin(e, (dx, dy) => ({ ...clampToScreen({ x: pos.x + dx, y: pos.y + dy }), scale })),
  };
};
