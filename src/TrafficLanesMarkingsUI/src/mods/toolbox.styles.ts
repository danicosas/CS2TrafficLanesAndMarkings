// Styled components for what only the tool box has, the floating window with one button per TLM
// tool. The cohtml constraints listed at the top of components/controls.ts apply here too.

import { styled } from "../styles/styled";
import { borderColor } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

// Tool buttons flow left to right and wrap, so the box can be sized into a row, a column or
// a grid. The bottom padding leaves room for the resize grip.
export const BoxBody = styled.div`
  flex: 1 0 auto;
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  align-content: flex-start;
  padding: ${T.space1} ${T.space1} ${T.space3} ${T.space1};
`;

// A tool's button, as the game's tool buttons: filled while the tool is active.
export const ToolBtn = styled.button<{ $active?: boolean }>`
  width: 40rem;
  height: 40rem;
  margin: 2rem;
  padding: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  background-color: ${(p) => (p.$active ? T.colorActive : T.colorBtnBg)};
  border: none;
  border-radius: ${T.radiusMd};
  cursor: pointer;
  pointer-events: auto;
  transition: background-color ${T.transitionFast};

  &:hover {
    background-color: ${(p) => (p.$active ? T.colorActiveHover : T.colorBtnBgHover)};
  }
`;

// A tool's button with the eye on its corner.
export const ToolSlot = styled.div`
  position: relative;
`;

export const EyeSpot = styled.div`
  position: absolute;
  right: 1rem;
  bottom: 1rem;
`;

// Whether the tool's changes stay on the map. Its own dark ground, for the icon lies partly
// under it.
export const EyeBtn = styled.button<{ $active?: boolean }>`
  width: 16rem;
  height: 16rem;
  padding: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  background-color: rgba(20, 27, 34, ${(p) => (p.$active ? 1 : 0.6)});
  border: 1rem solid transparent;
  ${(p) => p.$active && borderColor(T.colorAccent)}
  border-radius: ${T.radiusSm};
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    ${borderColor(T.colorBorderStrong)}
  }
`;

export const ToolIcon = styled.img`
  width: 26rem;
  height: 26rem;
  pointer-events: none;
`;

// Hints panel under the tool buttons: the active tool's name, what the mouse and keys do in
// its current step, and a short message when a click was refused. The max-width keeps a
// long line from stretching a box that was never resized (the other windows open right of it);
// the bottom padding leaves room for the resize grip.
export const Hints = styled.div`
  flex-shrink: 0;
  max-width: 270rem;
  padding: ${T.space2} ${T.space2} ${T.space3} ${T.space2};
  border-top: 2rem solid transparent;
  border-top-color: ${T.colorDivider};
`;

export const HintTitle = styled.div`
  margin-bottom: 2rem;
  font-size: ${T.fontSizeMd};
  font-weight: ${T.fontWeightBold};
  color: ${T.colorTextPrimary};
`;

// Shown while the active tool looks underground.
export const HintUnderground = styled.div`
  margin-bottom: 2rem;
  padding: 2rem ${T.space1};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightBase};
  color: ${T.colorTextOnActive};
  background-color: ${T.colorActive};
  border-radius: ${T.radiusSm};
`;

// Bottom-right corner; drag to resize. Drawn as two edges of a square.
export const ResizeGrip = styled.div`
  position: absolute;
  right: 3rem;
  bottom: 3rem;
  width: 10rem;
  height: 10rem;
  border-right: 2rem solid ${T.colorBorderStrong};
  border-bottom: 2rem solid ${T.colorBorderStrong};
  border-bottom-right-radius: ${T.radiusSm};
  cursor: nwse-resize;
  pointer-events: auto;

  &:hover {
    border-right-color: ${T.colorTextPrimary};
    border-bottom-color: ${T.colorTextPrimary};
  }
`;
