// Styled components for what only the marking panel and its popovers have. The cohtml constraints
// listed at the top of components/controls.ts apply here too.

import { IconBtn, NoteLine, Swatch } from "../components/controls";
import { styled } from "../styles/styled";
import { borderColor, panelBody, panelCorners, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

// Status and drawing controls, divided from the lists below.
export const DrawingControls = styled.div`
  padding-bottom: ${T.space3};
  margin-bottom: ${T.space2};
  border-bottom: 2rem solid transparent;
  border-bottom-color: ${T.colorDivider};
`;

// Status line under the title: an accent dot and the next step for the current
// MarkingNodeToolSystem.State.
export const StatusRow = styled.div`
  display: flex;
  align-items: center;
  color: ${T.colorTextPrimary};
`;

export const StatusDot = styled.span`
  display: block;
  flex-shrink: 0;
  width: 6rem;
  height: 6rem;
  border-radius: 3rem;
  background-color: ${T.colorAccent};
  margin-right: ${T.space2};
`;

// Label and toggle row for node settings (hide vanilla markings).
export const ToggleRow = styled.div`
  display: flex;
  align-items: center;
  margin-top: ${T.space1};

  > *:first-child {
    flex: 1;
  }
`;

// Entity id at the bottom of the node block, for bug reports. Deliberately the least
// prominent text on the panel.
export const NodeIdText = styled(NoteLine)`
  margin-top: ${T.space2};
  color: ${T.colorTextDim};
  font-variant-numeric: tabular-nums;
`;

// A note with room above it, for it follows a control.
export const PanelHint = styled(NoteLine)`
  padding: ${T.space1} 0;
`;

export const PanelList = styled.div`
  display: flex;
  flex-direction: column;
`;

// Line accordion row. $gameHovered (cursor over the line in the world) looks the same as a
// panel hover; the expanded state wins with its accent border.
export const LineRowOuter = styled.div<{ $expanded?: boolean; $gameHovered?: boolean }>`
  background-color: ${(p) => (p.$gameHovered && !p.$expanded ? T.colorRowBgHover : T.colorRowBg)};
  border: 1rem solid transparent;
  ${(p) => p.$expanded && borderColor(T.colorAccent)}
  border-radius: ${T.radiusMd};
  overflow: hidden;
  margin-bottom: ${T.space1};
  transition: background-color ${T.transitionFast};

  ${(p) => !p.$expanded && `&:hover { background-color: ${T.colorRowBgHover}; }`}
`;

export const LineHeader = styled.div`
  display: flex;
  align-items: center;
  padding: ${T.space1} ${T.space2};
  cursor: pointer;
  user-select: none;

  > * {
    margin-right: ${T.space2};
  }
  > *:last-child {
    margin-right: 0;
  }
`;

export const LineTitle = styled.span`
  flex: 1;
`;

export const LineSegCount = styled.span`
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextMuted};
  min-width: 28rem;
  text-align: right;
  // Keeps "5/12" aligned without a monospace font, which cohtml does not have.
  font-variant-numeric: tabular-nums;
`;

// Always mounted so max-height can transition. The open max-height is a generous
// overshoot (content rarely exceeds ~1500rem, 50+ segments). Border and padding are drawn
// only when open, so no 1rem strip shows through when collapsed.
export const LineBody = styled.div<{ $open?: boolean }>`
  overflow: hidden;
  max-height: ${(p) => (p.$open ? "3000rem" : "0")};
  padding: ${(p) => (p.$open ? `${T.space1} ${T.space2} ${T.space2}` : `0 ${T.space2}`)};
  border-top: ${(p) => (p.$open ? "1rem solid transparent" : "0 solid transparent")};
  ${(p) => p.$open && `border-top-color: ${T.colorDivider};`}
  transition: max-height ${T.transitionNormal}, padding ${T.transitionNormal}, border-top-width ${T.transitionNormal};
`;

export const StyleRow = styled.div`
  display: flex;
  align-items: center;
  margin: ${T.space1} 0 ${T.space2};

  > * {
    flex: 1;
  }
`;

// World-space popovers, portalled to document.body.

// positionRegistry also writes the transform inline (translate plus distance scale); this
// declaration only covers the frame before the first sync. Keep the translate in both.
export const PopoverRoot = styled.div`
  position: fixed;
  transform: translate(-50%, -120%);
  display: flex;
  align-items: center;
  padding: 4rem;
  ${panelBody}
  ${panelCorners}
  font-size: ${T.fontSizeMd};
  pointer-events: auto;
  cursor: pointer;
  z-index: 999998;
`;

// Collapsed popover: a dot, white when visible and red when hidden (like the red ghost the
// overlay draws for hidden segments). Hovering the popover swaps it for the button row.
export const PopoverMarker = styled.span<{ $hidden?: boolean }>`
  display: block;
  width: 12rem;
  height: 12rem;
  border-radius: 6rem;
  background-color: ${(p) => (p.$hidden ? T.colorDanger : "rgba(240, 251, 255, 0.92)")};
  border: 1rem solid rgba(10, 14, 20, 0.85);
`;

export const PopoverBtn = styled(IconBtn)`
  width: ${textSize(30)};
  height: ${textSize(30)};
  margin: 0 3rem 0 0;

  &:last-child {
    margin-right: 0;
  }
`;

// Fixed-width slot for a Dropdown in the popover row. Dropdown is width: 100%, and in a flex
// row it would otherwise collapse to its content or stretch the row.
export const PopoverDropdownWrap = styled.div`
  width: ${textSize(190)};
  margin-right: 3rem;
`;

// Segment row in an expanded line. Hidden segments get a red left border and tint as well as
// dimming, which alone is easy to miss in a long list. Only the left border, so hidden and
// visible rows stay aligned.
export const SegmentRow = styled.div<{ $hidden?: boolean }>`
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: ${T.space1} ${T.space2};
  margin: 2rem 0;
  border-radius: ${T.radiusSm};
  border-left: 3rem solid ${(p) => (p.$hidden ? T.colorDanger : "transparent")};
  background-color: ${(p) => (p.$hidden ? T.colorDangerSoft : "rgba(255, 255, 255, 0)")};
  cursor: pointer;
  font-size: ${T.fontSizeSm};
  opacity: ${(p) => (p.$hidden ? 0.7 : 1)};
  transition: background-color ${T.transitionFast}, opacity ${T.transitionFast};

  ${(p) => !p.$hidden && `&:hover { background-color: ${T.colorRowBgHover}; }`}
`;

export const SegmentInfo = styled.span`
  flex: 1;
`;

// Segment length, right-aligned and separate from the name so the two don't run together.
export const SegmentLen = styled.span`
  flex-shrink: 0;
  margin-right: ${T.space2};
  color: ${T.colorTextMuted};
  font-variant-numeric: tabular-nums;
`;

export const SegmentIndicator = styled.span`
  width: 18rem;
  display: flex;
  align-items: center;
  justify-content: center;
`;

// Cancel and confirm for inline delete confirmation. Inline rather than a modal dialog
// because overlay positioning in cohtml is fiddly.
export const ConfirmRow = styled.div`
  display: flex;
  margin-top: ${T.space2};

  > * {
    flex: 1;
    margin-right: ${T.space1};
  }
  > *:last-child {
    margin-right: 0;
  }
`;

// The swatch before a template's name on its button.
export const TemplateSwatch = styled(Swatch)`
  margin-right: ${T.space1};
`;

// Hotkey hints.

export const HintsBox = styled.div`
  margin-top: ${T.space3};
  border-top: 2rem solid transparent;
  border-top-color: ${T.colorDivider};
`;

export const HintRow = styled.div`
  display: flex;
  align-items: center;
  margin-bottom: 3rem;
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextMuted};
`;

// Key chip, as the game draws keys. min-width keeps the descriptions aligned across rows.
// display: flex because cohtml can't parse inline-block.
export const HintKey = styled.span`
  display: flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  min-width: 44rem;
  padding: 1rem 5rem;
  margin-right: ${T.space2};
  border: 1rem solid ${T.colorBorderStrong};
  border-radius: ${T.radiusMd};
  color: ${T.colorTextPrimary};
  font-variant-numeric: tabular-nums;
`;
