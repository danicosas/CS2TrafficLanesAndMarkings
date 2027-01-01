// Small pictures of the symbols the marking editor paints, for its palette and list. Simple strokes
// on purpose: see the cohtml limits in stylePreviews.tsx.
import type { ReactNode } from "react";
import { IconBase, IconProps } from "./icons";
import { SYMBOL_KIND } from "../hooks/useMarkingSymbols";

const PICTURES: Record<number, ReactNode> = {
  [SYMBOL_KIND.Bicycle]: (
    <>
      <circle cx="4" cy="11" r="2.8" />
      <circle cx="12" cy="11" r="2.8" />
      <path d="M4 11 L7.2 11 L10.6 6 L6 6 L4 11" />
      <path d="M7.2 11 L5.4 4 M4.2 4 L6.6 4 M12 11 L10.2 3.5 L12 3.5" />
    </>
  ),
  [SYMBOL_KIND.Straight]: <path d="M8 15 L8 1.5 M4.8 5 L8 1.5 L11.2 5" />,
  [SYMBOL_KIND.Left]: <path d="M11 15 L11 8 C 11 6, 10 5, 8 5 L2 5 M5.2 1.8 L2 5 L5.2 8.2" />,
  [SYMBOL_KIND.Right]: <path d="M5 15 L5 8 C 5 6, 6 5, 8 5 L14 5 M10.8 1.8 L14 5 L10.8 8.2" />,
  [SYMBOL_KIND.StraightLeft]: <path d="M10 15 L10 1.5 M7.2 4.5 L10 1.5 L12.8 4.5 M10 12 C 10 10, 9 9, 7 9 L2 9 M4.6 6.4 L2 9 L4.6 11.6" />,
  [SYMBOL_KIND.StraightRight]: <path d="M6 15 L6 1.5 M3.2 4.5 L6 1.5 L8.8 4.5 M6 12 C 6 10, 7 9, 9 9 L14 9 M11.4 6.4 L14 9 L11.4 11.6" />,
  [SYMBOL_KIND.LeftRight]: <path d="M8 15 L8 5 M1.5 5 L14.5 5 M4.4 2.2 L1.5 5 L4.4 7.8 M11.6 2.2 L14.5 5 L11.6 7.8" />,
  [SYMBOL_KIND.UTurn]: <path d="M12 15 L12 6 C 12 2.5, 5 2.5, 5 6 L5 12 M2 9 L5 12.5 L8 9" />,
};

// In left-hand traffic.
const U_TURN_RIGHT = <path d="M4 15 L4 6 C 4 2.5, 11 2.5, 11 6 L11 12 M14 9 L11 12.5 L8 9" />;

// Nothing for a text, a number and BUS: those are shown as they read.
export const SymbolIcon = ({ kind, leftHandTraffic, ...rest }: { kind: number; leftHandTraffic: boolean } & IconProps) => {
  const picture = kind === SYMBOL_KIND.UTurn && leftHandTraffic ? U_TURN_RIGHT : PICTURES[kind];
  return picture ? <IconBase {...rest}>{picture}</IconBase> : null;
};
