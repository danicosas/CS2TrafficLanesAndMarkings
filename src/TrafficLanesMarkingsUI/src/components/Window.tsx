// The window all of TLM's tools use, in the look of the game's panels: a dark title bar with the
// title and the buttons, and the content below it.
//
// Built from the game's variables and metrics instead of the Panel of cs2/ui. That one puts its
// header into a title bar that cannot be a drag handle with buttons of its own, gives no ref to
// measure and place it by, and reacts to the game's Close and Back keys, which belong to the
// tools here. The scrolling is the game's (ScrollList).

import { CSSProperties, forwardRef, MouseEvent as ReactMouseEvent, ReactNode } from "react";
import { createPortal } from "react-dom";
import { asWindow, windowFade } from "../styles/interfaceStyle";
import { panelBody, panelCorners, panelHeader, textSize } from "../styles/mixins";
import { css, styled } from "../styles/styled";
import { tokens as T } from "../styles/tokens";
import { HeaderBtn } from "./controls";
import { Glyph, GLYPH } from "./Glyph";
import { ScrollList } from "./ScrollList";
import { Tooltip, TooltipProvider } from "./Tooltip";

// Below the dropdown menus and tooltips (999999 and up), above the game's HUD. The guide card
// (tool-guide.styles.ts) lies between.
const WINDOW_LAYER = 999990;

const surface = css`
  display: flex;
  flex-direction: column;
  align-items: stretch;
  ${panelCorners}
  overflow: hidden;
  font-size: ${T.fontSizeMd};
  line-height: ${T.lineHeightBase};
  pointer-events: auto;
  ${windowFade}
`;

// Portalled to document.body and positioned with `position: fixed`. left / top here are the
// tool box's default spot, below the game's top-left button row; once a window is placed, an
// inline style overrides them (and width / height after a resize of the tool box). The minimum
// size keeps the buttons of the title bar and one tool button visible and wins over a smaller saved
// size; the part for the title bar grows with the text scale, as its buttons do. The other windows
// set it back to 0 (useWindowPlace).
const FloatingSurface = asWindow(styled.div`
  position: fixed;
  left: 10rem;
  top: 110rem;
  min-width: calc(40rem + 80rem * var(--fontScale));
  min-height: calc(70rem + 30rem * var(--fontScale));
  z-index: ${WINDOW_LAYER};
  ${surface}
`);

// In the game's top right corner. 56rem clears the game's buttons there (advisor, settings),
// which sit outside the GameTopRight slot.
const DockedSurface = asWindow(styled.div`
  position: absolute;
  top: 56rem;
  right: ${T.space2};
  width: ${textSize(350)};
  ${surface}
`);

const TitleBar = styled.div<{ $drag: boolean }>`
  display: flex;
  flex-direction: row;
  align-items: center;
  flex-shrink: 0;
  min-height: 36rem;
  padding: 6rem 10rem;
  cursor: ${(p) => (p.$drag ? "move" : "default")};
  pointer-events: auto;
  ${panelHeader}
`;

// As wide as the close button, so the title stands in the middle as in the game's panels.
const TitleSpace = styled.div`
  flex: 0 1 auto;
  width: ${textSize(26)};
`;

const Title = styled.div`
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  text-align: center;
  text-transform: uppercase;
  font-size: ${T.fontSizeLg};
  line-height: ${T.lineHeightTight};
`;

const TitleButtons = styled.div`
  display: flex;
  flex-direction: row;
  flex-shrink: 0;
`;

const Content = styled.div`
  position: relative;
  display: flex;
  flex-direction: column;
  flex: 1 0 auto;
  ${panelBody}
`;

interface FrameProps {
  title: string;
  // The mousedown of the title bar, for a window that can be dragged.
  onDrag?: (e: ReactMouseEvent<HTMLDivElement>) => void;
  onClose?: () => void;
  closeTooltip?: string;
  // HeaderBtns before the close button.
  buttons?: ReactNode;
  children?: ReactNode;
}

// Title bar and content, for a surface of the caller's own. Has to be inside a TooltipProvider
// when there are buttons.
export const Frame = ({ title, onDrag, onClose, closeTooltip, buttons, children }: FrameProps) => (
  <>
    <TitleBar $drag={onDrag !== undefined} onMouseDown={onDrag}>
      {onClose && !buttons && <TitleSpace />}
      <Title>{title}</Title>
      {(buttons || onClose) && (
        // A mousedown on the buttons must not start a drag of the window.
        <TitleButtons onMouseDown={(e: ReactMouseEvent<HTMLDivElement>) => e.stopPropagation()}>
          {buttons}
          {onClose && (
            <Tooltip content={closeTooltip}>
              <HeaderBtn onClick={onClose}>
                <Glyph src={GLYPH.close} />
              </HeaderBtn>
            </Tooltip>
          )}
        </TitleButtons>
      )}
    </TitleBar>
    <Content>{children}</Content>
  </>
);

interface WindowProps extends FrameProps {
  style?: CSSProperties;
  // On top of the window's corner (the tool box's resize grip).
  overlay?: ReactNode;
}

// A window of its own; `ref`, `style` and `onDrag` come from useWindowPlace.
export const Window = forwardRef<HTMLElement, WindowProps>(({ style, overlay, ...frame }, ref) =>
  createPortal(
    <TooltipProvider>
      <FloatingSurface ref={ref} style={style}>
        <Frame {...frame} />
        {overlay}
      </FloatingSurface>
    </TooltipProvider>,
    document.body,
  ),
);

// The marking panel's, mounted into the game's GameTopRight slot.
export const DockedWindow = (frame: FrameProps) => (
  <DockedSurface>
    <Frame {...frame} />
  </DockedSurface>
);

const Padding = styled.div`
  display: flex;
  flex-direction: column;
  padding: ${T.space2} ${T.space2} ${T.space3} ${T.space3};
`;

// The content of a window that scrolls when it is long. `width` (in rem) keeps the text columns
// steady; without it the body is as wide as its window.
export const WindowBody = ({ width, maxHeight = T.bodyMaxHeight, children }: { width?: number; maxHeight?: string; children: ReactNode }) => (
  <ScrollList vertical $width={width} $maxHeight={maxHeight}>
    <Padding>{children}</Padding>
  </ScrollList>
);

// The content of a window that is as large as what is in it.
export const FitBody = styled(Padding)`
  padding: ${T.space2};
`;
