// A list that scrolls from `$maxHeight` on, with the game's own scroll bar. Without `$width` (in
// rem) it is as wide as what is around it. `ref` is the element with the content, the one that
// scrolls.

import { ComponentType, PropsWithChildren, RefAttributes } from "react";
import { Scrollable, ScrollableProps } from "cs2/ui";
import { styled } from "../styles/styled";
import { textSize } from "../styles/mixins";

// && : the game's own class has a height too.
export const ScrollList = styled(Scrollable as ComponentType<PropsWithChildren<ScrollableProps> & RefAttributes<HTMLDivElement>>)<{ $maxHeight: string; $width?: number }>`
  && {
    max-height: ${(p) => p.$maxHeight};
    ${(p) => p.$width && `width: ${textSize(p.$width)};`}
  }
`;
