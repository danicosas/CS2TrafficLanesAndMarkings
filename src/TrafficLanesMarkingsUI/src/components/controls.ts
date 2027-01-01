// The controls and rows all of TLM's windows are made of, in the look of the game's own (the
// sources are named in tokens.ts). A window's own *.styles.ts only has what no other window has.
//
// Plain elements instead of the game's Button: that one ends every click at itself
// (stopPropagation), and TLM's open menus close on the clicks that reach the document.
//
// cohtml constraints that apply to every styled rule of TLM:
//   - No `gap`: cohtml's flexbox does not always honour it, especially when nested. Use margins.
//   - var() only for variables the game defines, and only in longhands (tokens.ts, mixins.ts).
//   - No `position: sticky`: Player.log reports "Unable to parse declaration".
//   - Icons (IconBase) do not take their colour from the parent: it is a prop.

import { css, styled } from "../styles/styled";
import { border, borderColor, statusGround, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

// Buttons.

interface BtnProps {
  // The choice that is on, or a switch that is.
  $active?: boolean;
  // Waiting for the second press of a two-press action.
  $armed?: boolean;
  $danger?: boolean;
  // Nothing to do now; the click handler checks that itself.
  $disabled?: boolean;
}

const buttonLook = css<BtnProps>`
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  background-color: ${(p) => (p.$armed ? T.colorDangerSoft : p.$active ? T.colorActive : T.colorBtnBg)};
  color: ${(p) => (p.$danger ? T.colorDanger : p.$active && !p.$armed ? T.colorTextOnActive : T.colorTextPrimary)};
  border: 1rem solid ${(p) => (p.$armed ? T.colorDanger : "transparent")};
  border-radius: ${T.radiusMd};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightTight};
  opacity: ${(p) => (p.$disabled ? 0.45 : 1)};
  cursor: ${(p) => (p.$disabled ? "default" : "pointer")};
  pointer-events: auto;
  transition: background-color ${T.transitionFast};

  ${(p) =>
    !p.$disabled &&
    `&:hover {
      background-color: ${p.$danger || p.$armed ? T.colorDangerSoft : p.$active ? T.colorActiveHover : T.colorBtnBgHover};
    }
    ${!p.$danger && !p.$armed && !p.$active ? `&:active { background-color: ${T.colorBtnBgPressed}; }` : ""}`}
`;

// A button with a text, an icon before it, or both.
export const Btn = styled.button<BtnProps & { $full?: boolean }>`
  ${buttonLook}
  min-height: 26rem;
  padding: 3rem ${T.space2};
  white-space: nowrap;
  ${(p) => p.$full && `width: 100%; margin-top: ${T.space2};`}

  > svg {
    flex-shrink: 0;
    display: block;
    margin-right: ${T.space1};
  }
  > svg:only-child {
    margin-right: 0;
  }
`;

// A button of a group: with the room around it that keeps the rows of a wrapped group apart.
export const GroupBtn = styled(Btn)`
  margin: 2rem;
`;

// Buttons that share the width of their row.
export const ModeRow = styled.div`
  display: flex;
  width: 100%;
  margin: ${T.space2} 0 0;

  > * {
    flex: 1;
    margin-right: ${T.space1};
  }
  > *:last-child {
    margin-right: 0;
  }
`;

export const ModeBtn = styled(Btn)`
  flex: 1;
  padding: 3rem ${T.space1};
  text-align: center;
  white-space: normal;
`;

// A square button with an icon or one sign.
export const IconBtn = styled.button<BtnProps>`
  ${buttonLook}
  width: ${textSize(24)};
  height: ${textSize(24)};
  flex-shrink: 0;
  margin: 0 2rem;
  font-size: ${T.fontSizeMd};
  line-height: 1;
`;

// The round button of a title bar.
export const HeaderBtn = styled.button<{ $dim?: boolean }>`
  width: ${textSize(24)};
  height: ${textSize(24)};
  flex-shrink: 0;
  margin-left: 2rem;
  padding: 2rem;
  display: flex;
  align-items: center;
  justify-content: center;
  background-color: rgba(255, 255, 255, 0);
  color: ${(p) => (p.$dim ? T.colorTextDim : T.colorTextPrimary)};
  border: none;
  border-radius: 50%;
  font-size: ${T.fontSizeMd};
  font-weight: ${T.fontWeightBold};
  line-height: 1;
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    background-color: rgba(255, 255, 255, 0.2);
  }
  &:active {
    background-color: rgba(255, 255, 255, 0.4);
  }
`;

// Tabs, as in the game's panels.

export const TabRow = styled.div`
  display: flex;
  flex-direction: row;
  flex-shrink: 0;
  padding: ${T.space2} ${T.space2} 0 ${T.space2};
  border-bottom: 2rem solid transparent;
  border-bottom-color: ${T.colorActive};
`;

export const TabBtn = styled.button<{ $active?: boolean }>`
  flex: 0 1 auto;
  min-width: 0;
  margin-right: ${T.space1};
  padding: 6rem ${T.space2} 4rem ${T.space2};
  background-color: rgba(255, 255, 255, ${(p) => (p.$active ? 0 : 0.1)});
  ${(p) => p.$active && `background-image: linear-gradient(${T.colorAccent}, ${T.colorActive});`}
  color: ${(p) => (p.$active ? T.colorTextOnActive : "rgba(255, 255, 255, 0.8)")};
  border: none;
  border-top-left-radius: 9rem;
  border-top-right-radius: 9rem;
  font-size: ${T.fontSizeSm};
  text-align: center;
  text-transform: uppercase;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  cursor: pointer;
  pointer-events: auto;

  ${(p) => !p.$active && "&:hover { background-color: rgba(255, 255, 255, 0.15); }"}
`;

// Fields.

// The ground of text fields and of the dropdowns' toggles.
export const fieldLook = css`
  background-color: ${T.colorFieldBg};
  color: ${T.colorFieldText};
  ${border(T.colorFieldBorder)}
  border-radius: ${T.radiusSm};
  font-size: ${T.fontSizeSm};
  pointer-events: auto;
`;

// Fills its row. Always type="text": type="number" is unreliable in cohtml, and the thumb of an
// <input type="range"> never moves.
export const TextField = styled.input`
  ${fieldLook}
  flex: 1;
  min-width: 0;
  padding: ${T.space1} 6rem;
`;

export const NumberInput = styled(TextField)`
  flex: none;
  width: ${textSize(46)};
  margin: 0 2rem;
  padding: ${T.space1} 2rem;
  text-align: center;
  font-variant-numeric: tabular-nums;
`;

// Text.

// The heading of a group.
export const SectionTitle = styled.div`
  margin: ${T.space3} 0 ${T.space1} 0;
  font-size: ${T.fontSizeSm};
  font-weight: ${T.fontWeightBold};
  color: ${T.colorTextMuted};
  text-transform: uppercase;
`;

export const Note = styled.div`
  margin-bottom: ${T.space2};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightBase};
  color: ${T.colorTextMuted};
`;

// A note among others, or one that needs no room below it.
export const NoteLine = styled(Note)`
  margin-bottom: 0;
`;

// Why a click was refused.
export const Message = styled.div`
  ${statusGround}
  margin-top: ${T.space1};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightBase};
  color: ${T.colorWarning};
`;

// Under a button that waits for its second press: says what that press will do.
export const ConfirmLine = styled(Message)`
  margin: 0 0 ${T.space1} 0;
  color: ${T.colorDanger};
`;

// A heading that folds its group: a chevron (Chevron) and the title.
export const FoldoutHeader = styled.div`
  display: flex;
  align-items: center;
  cursor: pointer;
  user-select: none;
  margin: ${T.space2} 0 ${T.space1};
  padding: 3rem 0;
  border-radius: ${T.radiusSm};
  font-size: ${T.fontSizeSm};
  font-weight: ${T.fontWeightBold};
  color: ${T.colorTextMuted};
  text-transform: uppercase;

  > *:first-child {
    margin-right: ${T.space1};
  }

  &:hover {
    background-color: ${T.colorRowBgHover};
    color: ${T.colorTextPrimary};
  }
`;

export const Chevron = styled.span<{ $open?: boolean }>`
  display: flex;
  align-items: center;
  transition: transform 0.15s ease;
  transform-origin: center;
  transform: ${(p) => (p.$open ? "rotate(90deg)" : "rotate(0deg)")};
`;

// Rows.

// Controls one after the other, on as many lines as they need.
export const ButtonRow = styled.div`
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  align-items: center;
  margin-bottom: ${T.space1};
`;

// The same on one line, for a window as wide as its rows.
export const ControlRow = styled(ButtonRow)`
  flex-wrap: nowrap;
`;

// A setting with a number or another small field: its name, then the field at the right end.
export const NumberRow = styled.div`
  display: flex;
  align-items: center;
  margin: ${T.space1} 0;

  > *:first-child {
    flex: 1;
    min-width: 0;
  }
`;

// The name of a setting before its control, which takes the rest of the row.
export const FieldRow = styled.div`
  display: flex;
  align-items: center;
  margin: ${T.space2} 0 0;

  > *:last-child {
    flex: 1;
  }
`;

export const FieldLabel = styled.span`
  flex-shrink: 0;
  margin-right: ${T.space2};
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextMuted};
`;

// The name of a setting whose controls stand at the right end of the row.
export const WideLabel = styled.span`
  flex: 1;
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextMuted};
`;

// Small text between the controls of a row.
export const SmallLabel = styled.span`
  margin: 0 2rem;
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextMuted};
`;

// A name (a button or a text field) that fills the row, then buttons as wide as their text.
export const NameRow = styled.div`
  display: flex;
  align-items: center;
  margin-top: ${T.space1};

  > * {
    margin-right: ${T.space1};
    flex-shrink: 0;
    white-space: nowrap;
  }
  > *:first-child {
    flex: 1;
    min-width: 0;
  }
  > *:last-child {
    margin-right: 0;
  }
`;

// A name that is cut short where it does not fit.
export const Name = styled.span`
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  text-align: left;
`;

// A row on the ground of a group.
export const rowLook = css`
  background-color: ${T.colorRowBg};
  border-radius: ${T.radiusMd};
`;

// A row that can be picked.
export const pickableRow = css<{ $active?: boolean }>`
  background-color: ${(p) => (p.$active ? T.colorActive : T.colorRowBg)};
  border-radius: ${T.radiusMd};
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    background-color: ${(p) => (p.$active ? T.colorActiveHover : T.colorRowBgHover)};
  }
`;

// A group on its own ground with an accent edge, for what wants to be seen.
export const Callout = styled.div`
  background-color: ${T.colorRowBg};
  border: 1rem solid transparent;
  ${borderColor(T.colorActive)}
  border-radius: ${T.radiusMd};
  padding: ${T.space2};
  margin: ${T.space2} 0 0;
`;

// A small picture of a style, on the dark ground it is drawn for.
export const Swatch = styled.span`
  display: flex;
  align-items: center;
  flex-shrink: 0;
  padding: 2rem;
  background-color: ${T.colorSwatchBg};
  border-radius: ${T.radiusSm};

  > svg {
    display: block;
  }
`;
