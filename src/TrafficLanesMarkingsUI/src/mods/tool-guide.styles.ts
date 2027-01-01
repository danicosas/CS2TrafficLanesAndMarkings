// Styled components for the guide of a tool. The cohtml constraints listed at the top of
// components/controls.ts apply here too.

import { styled } from "../styles/styled";
import { panelCorners, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

// left / top: where the tool box opens, for a tool opened by its key with the box closed; beside
// an open tool box an inline style overrides them. Never see-through by TLM's own setting, unlike
// the windows: it is there to be read while the pointer is on the map.
export const GuideCard = styled.div`
  position: fixed;
  left: 10rem;
  top: 110rem;
  width: ${textSize(290)};
  display: flex;
  flex-direction: column;
  align-items: stretch;
  ${panelCorners}
  font-size: ${T.fontSizeMd};
  line-height: ${T.lineHeightBase};
  pointer-events: auto;
  // Above the windows (Window.tsx), below the menus and tooltips.
  z-index: 999995;
`;

export const GuideLine = styled.div`
  margin-bottom: ${T.space2};
`;

export const GuideButtons = styled.div`
  display: flex;
  flex-direction: row;
  justify-content: flex-end;
`;
