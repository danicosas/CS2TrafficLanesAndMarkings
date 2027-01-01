// Small top-down previews of marking styles for dropdown options and row headers.
//
// cohtml SVG constraints:
//   - Only literal fill/stroke values: currentColor resolves to black whatever the CSS
//     color, and var() does not resolve in presentation attributes.
//   - No stroke-dasharray (untested in cohtml); dashes are separate rects.
//   - The svg viewport clips content outside the viewBox, which the hatch lines rely on.

//
// Sizes are in pixels at the interface scale 1.

import { useInterfaceScale } from "../styles/interfaceStyle";

// Same near-white as the game's text.
const PAINT = "rgba(240, 251, 255, 0.92)";

// Area fill colours, close to how the fills look on the road.
const CONCRETE = "#97a0a8";
const YELLOW = "#f2c94c";
const BIKE_GREEN = "#4aa054";
const BUS_RED = "#b04a38";

// MarkingStyle values: 0 Solid, 1 Dashed, 2/3 TLM's own white (solid, dashed), 4 Double Solid,
// 5 Dashed short, 6/7 TLM's own yellow (solid, dashed), 8 Dashed long, 9 Curb, 10-13 vanilla
// yellow (solid, dashed, double, solid+dashed), 14 Solid thick, 15/16 TLM's own blue (solid,
// dashed), 17 Stop line, 18 Shark teeth, 19 Solid + dashed, 20 Double dashed, 21 Double dashed
// uneven, 22 Zigzag, 23 Pavement, 24 Props, 25 Trees, 26 Decals, 27 Network. TLM's own white and yellow draw the same preview as
// the vanilla ones; their names tell them apart.
const PAINT_BLUE = "#5b9be6";

// Line colour of a style, for previews that draw it as a pattern (line fills).
export const lineStylePaint = (style: number): string =>
  style === 15 || style === 16 ? PAINT_BLUE : style === 6 || style === 7 || (style >= 10 && style <= 13) ? PAINT_YELLOW : PAINT;

// Slightly brighter than YELLOW, so a 2px line still reads as yellow on the dark panel.
const PAINT_YELLOW = "#f5d05e";

export const LineStylePreview = ({
  style,
  width: baseWidth = 36,
  height: baseHeight = 10,
  colour,
}: {
  style: number;
  width?: number;
  height?: number;
  // Colour of a line that has one of its own (lookTextColour).
  colour?: string;
}) => {
  const scale = useInterfaceScale();
  const width = baseWidth * scale;
  const height = baseHeight * scale;
  if (style === 17) {
    // Stop line: one broad bar.
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        <rect x="1" y="2" width="34" height="6" fill={colour ?? PAINT} />
      </svg>
    );
  }
  if (style === 18) {
    // Shark teeth: a row of triangles.
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        {[1, 8, 15, 22, 29].map((x) => (
          <polygon key={x} points={`${x},2 ${x + 6},2 ${x + 3},8`} fill={colour ?? PAINT} />
        ))}
      </svg>
    );
  }
  if (style === 20 || style === 21) {
    // Double dashed; uneven: longer dashes in one of the two lines.
    const lower = style === 21 ? 9 : 6;
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        {[1, 13, 25].map((x) => (
          <rect key={`a${x}`} x={x + (9 - 6) / 2} y="2.5" width="6" height="2" fill={colour ?? PAINT} />
        ))}
        {[1, 13, 25].map((x) => (
          <rect key={`b${x}`} x={x + (9 - lower) / 2} y="5.5" width={lower} height="2" fill={colour ?? PAINT} />
        ))}
      </svg>
    );
  }
  if (style === 22) {
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        <polyline points="1,8 6.7,2 12.3,8 18,2 23.7,8 29.3,2 35,8" stroke={colour ?? PAINT} strokeWidth={1.6} fill="none" />
      </svg>
    );
  }
  if (style === 23) {
    // Pavement: a raised strip, lit on top and dark at its foot.
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        <rect x="1" y="2" width="34" height="4" fill={colour ?? CONCRETE} />
        <rect x="1" y="6" width="34" height="2" fill="#5a6068" />
      </svg>
    );
  }
  if (style >= 24 && style <= 27) {
    // Objects along the line: props, trees, decals, and a fence.
    return (
      <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
        {style === 27 && <rect x="1" y="3.5" width="34" height="1.5" fill={CONCRETE} />}
        {style === 27 && <rect x="1" y="6" width="34" height="1.5" fill={CONCRETE} />}
        {[4, 13, 22, 31].map((x) =>
          style === 24 ? <rect key={x} x={x - 1.5} y="1" width="3" height="8" fill={CONCRETE} />
          : style === 25 ? <circle key={x} cx={x} cy="5" r="4" fill={BIKE_GREEN} />
          : style === 26 ? <rect key={x} x={x - 3} y="2" width="6" height="6" fill={PAINT} />
          : <rect key={x} x={x - 1} y="1" width="2" height="8" fill={CONCRETE} />,
        )}
      </svg>
    );
  }
  const dashed = style === 1 || style === 3 || style === 7 || style === 16;
  const dashedShort = style === 5;
  const dashedLong = style === 8 || style === 11;
  const double = style === 4 || style === 12;
  const border = style === 9;
  const solidDashed = style === 13 || style === 19;
  const paint = colour ?? lineStylePaint(style);
  const thick = style === 14;
  return (
    <svg width={width} height={height} viewBox="0 0 36 10" fill="none">
      {solidDashed ? (
        // US passing-zone centre line: solid on one side, dashed on the other.
        <>
          <rect x="1" y="2.5" width="34" height="2" fill={paint} />
          <rect x="1" y="5.5" width="8" height="2" fill={paint} />
          <rect x="14" y="5.5" width="8" height="2" fill={paint} />
          <rect x="27" y="5.5" width="8" height="2" fill={paint} />
        </>
      ) : border ? (
        // Curb: concrete band with a shadow edge, not paint.
        <>
          <rect x="1" y="3" width="34" height="4" rx="1" fill={colour ?? "#97a0a8"} />
          <rect x="1" y="6" width="34" height="1" fill="#5a6068" />
        </>
      ) : double ? (
        <>
          <rect x="1" y="2.5" width="34" height="2" fill={paint} />
          <rect x="1" y="5.5" width="34" height="2" fill={paint} />
        </>
      ) : dashedLong ? (
        <>
          <rect x="1" y="4" width="13" height="2" fill={paint} />
          <rect x="18" y="4" width="13" height="2" fill={paint} />
          <rect x="35" y="4" width="1" height="2" fill={paint} />
        </>
      ) : dashedShort ? (
        <>
          <rect x="1" y="4" width="3" height="2" fill={paint} />
          <rect x="6.5" y="4" width="3" height="2" fill={paint} />
          <rect x="12" y="4" width="3" height="2" fill={paint} />
          <rect x="17.5" y="4" width="3" height="2" fill={paint} />
          <rect x="23" y="4" width="3" height="2" fill={paint} />
          <rect x="28.5" y="4" width="3" height="2" fill={paint} />
          <rect x="34" y="4" width="1" height="2" fill={paint} />
        </>
      ) : dashed ? (
        <>
          <rect x="1" y="4" width="6" height="2" fill={paint} />
          <rect x="10.5" y="4" width="6" height="2" fill={paint} />
          <rect x="20" y="4" width="6" height="2" fill={paint} />
          <rect x="29.5" y="4" width="5.5" height="2" fill={paint} />
        </>
      ) : thick ? (
        <rect x="1" y="3" width="34" height="4" fill={paint} />
      ) : (
        <rect x="1" y="4" width="34" height="2" fill={paint} />
      )}
    </svg>
  );
};

// Line fills (FILL_KIND 1 stripes, 2 grid, 3 chevron) in the colour of their line style.
export const FillPreview = ({ kind, lineStyle, size: baseSize = 14 }: { kind: number; lineStyle: number; size?: number }) => {
  const size = baseSize * useInterfaceScale();
  const paint = lineStylePaint(lineStyle);
  const lines = [];
  if (kind === 1 || kind === 2) lines.push(...hatch(paint, 4.5, 1.3));
  if (kind === 2) {
    for (const x of [-9, -4.5, 0, 4.5, 9]) {
      lines.push(<line key={`g${x}`} x1={x} y1={0} x2={x + 14} y2={14} stroke={paint} strokeWidth={1.3} />);
    }
  }
  if (kind === 3) {
    for (const y of [1, 5.5, 10]) {
      lines.push(<polyline key={`c${y}`} points={`1,${y + 4} 7,${y} 13,${y + 4}`} stroke={paint} strokeWidth={1.3} fill="none" />);
    }
  }
  return (
    <svg width={size} height={size} viewBox="0 0 14 14" fill="none">
      <rect x="0.5" y="0.5" width="13" height="13" rx="2" fill="rgba(255, 255, 255, 0.06)" />
      {lines}
      <rect x="0.5" y="0.5" width="13" height="13" rx="2" stroke="rgba(255, 255, 255, 0.28)" strokeWidth="1" />
    </svg>
  );
};

// Diagonal hatch lines across the square; the svg viewport clips the overhang. step sets
// the stripe density.
const hatch = (color: string, step: number, strokeWidth = 1.6) => {
  const lines = [];
  for (let x = -14 + step; x < 28; x += step) {
    lines.push(
      <line key={x} x1={x} y1={14} x2={x + 14} y2={0} stroke={color} strokeWidth={strokeWidth} />,
    );
  }
  return lines;
};

// Keyed by styleId (kStyleSurfaceNames and the areaStyle.* i18n keys): 0 Concrete,
// 1 Junction box, 2 White stripes, 3 White stripes sparse, 4 Yellow stripes, 5 Green
// bike lane, 6 Red bus lane, 7-13 unused, 14 Asphalt, 15+ vanilla surfaces.
const SOLID_FILLS: Record<number, string> = {
  0: CONCRETE,
  5: BIKE_GREEN,
  6: BUS_RED,
  14: "#3f444a",  // asphalt
  15: "#4d7a3a",  // grass
  17: "#3d5c2e",  // grass, dark
  18: "#c9a961",  // sand
  19: "#8f8f89",  // pavement
  20: "#a39682",  // tiles 1
  21: "#93857a",  // tiles 2
  22: "#7e8291",  // tiles 3
};

export const AreaStylePreview = ({ styleId, size: baseSize = 14 }: { styleId: number; size?: number }) => {
  const size = baseSize * useInterfaceScale();
  const solidFill = SOLID_FILLS[styleId] ?? null;
  return (
    <svg width={size} height={size} viewBox="0 0 14 14" fill="none">
      {solidFill ? (
        <rect x="0.5" y="0.5" width="13" height="13" rx="2" fill={solidFill} />
      ) : (
        <>
          <rect x="0.5" y="0.5" width="13" height="13" rx="2" fill="rgba(255, 255, 255, 0.06)" />
          {styleId === 1 && (
            <>
              {hatch(YELLOW, 4.5, 1.3)}
              {/* waffle = hatching both ways */}
              {[-9, -4.5, 0, 4.5, 9].map((x) => (
                <line key={`b${x}`} x1={x} y1={0} x2={x + 14} y2={14} stroke={YELLOW} strokeWidth={1.3} />
              ))}
            </>
          )}
          {styleId === 2 && hatch(PAINT, 4)}
          {styleId === 3 && hatch(PAINT, 7)}
          {styleId === 4 && hatch(YELLOW, 4)}
        </>
      )}
      <rect
        x="0.5"
        y="0.5"
        width="13"
        height="13"
        rx="2"
        stroke="rgba(255, 255, 255, 0.28)"
        strokeWidth="1"
      />
    </svg>
  );
};
