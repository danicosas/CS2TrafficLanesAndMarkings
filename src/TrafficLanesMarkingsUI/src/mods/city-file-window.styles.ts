// The Export and import window. The cohtml constraints listed at the top of
// components/controls.ts apply here too.

import { ButtonRow, FieldLabel, pickableRow } from "../components/controls";
import { styled } from "../styles/styled";
import { textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";
import { ActionBtn } from "./city-window.styles";

// Wide enough for both fields' names, so the fields stand below each other.
export const FileLabel = styled(FieldLabel)`
  width: ${textSize(64)};
`;

export const EndRow = styled(ButtonRow)`
  justify-content: flex-end;
  margin: ${T.space1} 0 ${T.space2} 0;
`;

export const OpenBtn = styled(ActionBtn)`
  margin-left: ${T.space1};
`;

// A file of the list: its name, and when it was written.
export const FileBtn = styled.button<{ $active?: boolean }>`
  ${pickableRow}
  width: 100%;
  margin-bottom: 2rem;
  padding: 5rem ${T.space2};
  display: flex;
  flex-direction: row;
  align-items: center;
  color: ${(p) => (p.$active ? T.colorTextOnActive : T.colorTextPrimary)};
  border: none;
  font-size: ${T.fontSizeSm};
  text-align: left;
`;

export const FileDate = styled.div`
  flex-shrink: 0;
  margin-left: ${T.space2};
  color: ${T.colorTextMuted};
`;
