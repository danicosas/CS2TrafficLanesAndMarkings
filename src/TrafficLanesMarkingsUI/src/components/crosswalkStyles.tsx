// The crosswalk choices of a road at a junction: values, names and small previews.
// The previews keep to the cohtml limits listed in stylePreviews.tsx.
import type { ReactNode } from "react";
import type { StringKey } from "../i18n";
import { useInterfaceScale } from "../styles/interfaceStyle";

// Mirrors C# kCrosswalkNone (TLMUISystem.MarkingRules.cs) and CrosswalkStyle: 0 is the game's
// own paint, 1 and up are TLM's patterns.
export const CROSSWALK_NONE = -1;
export const CROSSWALK_GAME = 0;

const CROSSWALK_KEYS: Record<number, StringKey> = {
  [CROSSWALK_NONE]: "crosswalk.none",
  [CROSSWALK_GAME]: "crosswalk.game",
  1: "crosswalk.zebra",
  2: "crosswalk.zebraStuds",
  3: "crosswalk.doubleZebra",
  4: "crosswalk.ladder",
  5: "crosswalk.parallelLines",
  6: "crosswalk.solid",
  7: "crosswalk.chessBoard",
};

export const crosswalkKey = (choice: number): StringKey => CROSSWALK_KEYS[choice] ?? "style.unknown";

const PAINT = "rgba(240, 251, 255, 0.92)";

// Left edges of the bars, seen from above with the walking direction left to right.
const BARS = [1, 7, 13, 19, 25];

const row = (y: number, height: number) =>
  BARS.map((x) => <rect key={`${x}-${y}`} x={x} y={y} width="3" height={height} fill={PAINT} />);

const EDGE_LINES = (
  <>
    <rect x="0" y="0" width="28" height="1.2" fill={PAINT} />
    <rect x="0" y="10.8" width="28" height="1.2" fill={PAINT} />
  </>
);

const studs = (y: number) =>
  [1.5, 5, 8.5, 12, 15.5, 19, 22.5, 26].map((x) => <rect key={`${x}-${y}`} x={x} y={y} width="1" height="1" fill={PAINT} />);

const PATTERNS: Record<number, ReactNode> = {
  1: <>{row(1, 10)}</>,
  2: <>{studs(0)}{row(2.5, 7)}{studs(11)}</>,
  3: <>{row(0.5, 4.5)}{row(7, 4.5)}</>,
  4: <>{EDGE_LINES}{row(1, 10)}</>,
  5: EDGE_LINES,
  6: <rect x="0" y="1" width="28" height="10" fill={PAINT} />,
  7: (
    <>
      {[0, 10, 20].map((x) => <rect key={x} x={x} y="1" width="5" height="5" fill={PAINT} />)}
      {[5, 15, 25].map((x) => <rect key={x} x={x} y="6" width={x === 25 ? 3 : 5} height="5" fill={PAINT} />)}
    </>
  ),
};

export const CrosswalkPreview = ({ style }: { style: number }) => {
  const scale = useInterfaceScale();
  return (
    <svg width={28 * scale} height={12 * scale} viewBox="0 0 28 12" fill="none">
      {PATTERNS[style]}
    </svg>
  );
};
