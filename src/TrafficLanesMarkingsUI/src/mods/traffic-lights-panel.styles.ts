// Styled components for what only the Timed Traffic Lights window has. The cohtml constraints
// listed at the top of components/controls.ts apply here too.

import { NoteLine, NumberInput, TextField, pickableRow } from "../components/controls";
import { css, styled } from "../styles/styled";
import { statusGround, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

export const Status = styled.div<{ $running?: boolean }>`
  ${statusGround}
  margin-bottom: ${T.space1};
  font-weight: ${T.fontWeightBold};
  color: ${(p) => (p.$running ? T.colorSuccess : T.colorTextPrimary)};
`;

export const Measure = styled(NoteLine)<{ $ending?: boolean }>`
  margin-bottom: ${T.space1};
  ${(p) => p.$ending && css`
    ${statusGround}
    color: ${T.colorWarning};
  `}
`;

// One step. The one being edited is filled; the one on show has a green bar on the left.
export const StepRow = styled.div<{ $active?: boolean; $shown?: boolean }>`
  ${pickableRow}
  display: flex;
  flex-direction: row;
  align-items: center;
  margin-bottom: ${T.space1};
  padding: 3rem ${T.space1};
  border-left: 3rem solid ${(p) => (p.$shown ? T.colorSuccess : "transparent")};
`;

// Under the row of the step being edited: what ends it early.
export const StepOptions = styled.div`
  margin: 0 0 ${T.space2} 0;
  padding: 0 ${T.space1} 0 ${T.space2};
`;

export const StepName = styled(TextField)`
  flex: none;
  width: ${textSize(116)};
  margin-right: ${T.space1};
`;

export const StepTime = styled(NumberInput)`
  width: ${textSize(36)};
`;

// On the filled row of the step being edited as readable as on the others.
export const StepLabel = styled.span`
  margin: 0 2rem;
  font-size: ${T.fontSizeSm};
  color: ${T.colorTextPrimary};
`;

export const StepSpacer = styled.div`
  flex: 1;
  min-width: ${T.space1};
`;
