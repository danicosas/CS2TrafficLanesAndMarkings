// One of the game's own glyphs (Media/Glyphs), in white and as large as the button around it unless
// it gets a `$color` or a `$size` (in rem).

import { Icon } from "cs2/ui";
import { styled } from "../styles/styled";

export const GLYPH = {
  close: "Media/Glyphs/Close.svg",
  check: "Media/Glyphs/Checkmark.svg",
  down: "Media/Glyphs/StrokeArrowDown.svg",
  up: "Media/Glyphs/StrokeArrowUp.svg",
} as const;

// && : the game's own class for the icon has a size and a colour too.
export const Glyph = styled(Icon).attrs({ tinted: true })<{ $size?: number; $color?: string }>`
  && {
    width: ${(p) => (p.$size ? `${p.$size}rem` : "100%")};
    height: ${(p) => (p.$size ? `${p.$size}rem` : "100%")};
    flex-shrink: 0;
    ${(p) => p.$color && `background-color: ${p.$color};`}
  }
`;
