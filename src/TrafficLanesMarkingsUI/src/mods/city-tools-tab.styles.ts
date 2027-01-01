// The tick lists of the City tools tab. The cohtml constraints listed at the top of
// components/controls.ts apply here too.

import { styled } from "../styles/styled";
import { border, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

export const TickList = styled.div`
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  margin-bottom: ${T.space2};
`;

// Two to a line.
export const TickItem = styled.button<{ $disabled?: boolean }>`
  width: 50%;
  min-height: 26rem;
  padding: 3rem ${T.space1};
  display: flex;
  flex-direction: row;
  align-items: center;
  justify-content: flex-start;
  background-color: rgba(255, 255, 255, 0);
  border: none;
  border-radius: ${T.radiusMd};
  color: ${T.colorTextPrimary};
  font-size: ${T.fontSizeSm};
  text-align: left;
  opacity: ${(p) => (p.$disabled ? 0.45 : 1)};
  cursor: ${(p) => (p.$disabled ? "default" : "pointer")};
  pointer-events: auto;

  ${(p) => !p.$disabled && `&:hover { background-color: ${T.colorRowBgHover}; }`}
`;

// The game's checkbox, smaller.
export const TickBox = styled.div`
  width: ${textSize(18)};
  height: ${textSize(18)};
  margin-right: ${T.space2};
  padding: 1rem;
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  ${border(T.colorAccentLight)}
  border-radius: ${T.radiusSm};
`;
