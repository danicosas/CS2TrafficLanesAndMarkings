// Pieces of CSS for values that are variables of the game: cohtml takes var() only in longhands
// (see tokens.ts).

import { css } from "./styled";
import { tokens as T } from "./tokens";

export const borderColor = (color: string): string =>
  `border-top-color: ${color}; border-right-color: ${color}; border-bottom-color: ${color}; border-left-color: ${color};`;

export const border = (color: string): string => `border: 1rem solid transparent; ${borderColor(color)}`;

// A size that holds text: it grows with the player's text scale, as the game's side panels do.
export const textSize = (rem: number): string => `calc(${rem}rem * var(--fontScale))`;

const topCorners = `border-top-left-radius: ${T.panelRadius}; border-top-right-radius: ${T.panelRadius};`;
const bottomCorners = `border-bottom-left-radius: ${T.panelRadius}; border-bottom-right-radius: ${T.panelRadius};`;

export const panelCorners = `${topCorners} ${bottomCorners}`;

// The dark header of the game's panels.
export const panelHeader = css`
  background-color: ${T.colorPanelHeader};
  backdrop-filter: ${T.panelBlur};
  color: ${T.colorPanelTitle};
  ${topCorners}
`;

// The content of the game's panels. The game draws a gradient over it, but not in its older
// interface style ("legacy-interface" on the body, "overwrite-legacy" otherwise).
export const panelBody = css`
  background-color: ${T.colorPanelBody};
  backdrop-filter: ${T.panelBlur};
  color: ${T.colorTextPrimary};
  ${bottomCorners}

  .overwrite-legacy & {
    background-image: ${T.panelGradient};
  }
`;

// The ground of a text whose colour has a meaning: the panel of the bright style is too light for
// orange and green.
export const statusGround = css`
  padding: 2rem 6rem;
  background-color: ${T.colorStatusBg};
  border-radius: ${T.radiusSm};
`;
