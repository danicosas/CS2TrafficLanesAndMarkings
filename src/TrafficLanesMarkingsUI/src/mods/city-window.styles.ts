// Styled components shared by the City settings window and the Export and import window. The
// cohtml constraints listed at the top of components/controls.ts apply here too.

import { Btn, NoteLine, rowLook } from "../components/controls";
import { styled } from "../styles/styled";
import { statusGround, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";

// Width and highest height of the body of both windows, in rem.
export const CITY_BODY_WIDTH = 420;
export const CITY_BODY_HEIGHT = "600rem";

// A file path, one element per folder so that it wraps at the separators: a path has no
// spaces to break at, and word-break is not something cohtml is known to honour.
export const PathWrap = styled.div`
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  margin-bottom: ${T.space2};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightBase};
  color: ${T.colorTextDim};
`;

// Text on the left, its control on the right.
export const Row = styled.div`
  ${rowLook}
  display: flex;
  flex-direction: row;
  align-items: center;
  margin-bottom: ${T.space1};
  padding: ${T.space1} ${T.space2};
`;

export const RowText = styled.div`
  flex: 1;
  min-width: 0;
  margin-right: ${T.space2};
`;

export const RowLabel = styled.div`
  color: ${T.colorTextPrimary};
`;

export const RowDescription = NoteLine;

export const RowControl = styled.div`
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  flex-shrink: 0;
  max-width: ${textSize(200)};
`;

// On / off. Also the options of a choice and the two ends of a number stepper.
export const ValueBtn = styled(Btn)`
  min-width: 44rem;
  margin: 2rem;
`;

export const NumberValue = styled.div`
  min-width: 40rem;
  text-align: center;
  color: ${T.colorTextPrimary};
`;

// A maintenance action: its button above its description.
export const Action = styled.div`
  ${rowLook}
  margin-bottom: ${T.space2};
  padding: ${T.space2};
`;

export const ActionBtn = styled(Btn)`
  min-height: 28rem;
  margin-bottom: ${T.space1};
  padding: 3rem ${T.space3};
  font-size: ${T.fontSizeMd};
`;

// What the last action did.
export const Result = styled.div<{ $ok?: boolean }>`
  ${statusGround}
  margin-bottom: ${T.space2};
  padding: ${T.space1} ${T.space2};
  font-size: ${T.fontSizeSm};
  line-height: ${T.lineHeightBase};
  color: ${(p) => (p.$ok ? T.colorSuccess : T.colorWarning)};
`;
