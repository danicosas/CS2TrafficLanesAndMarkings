// Styled components for what only the Adjust Roads panel has. The cohtml constraints listed at the
// top of components/controls.ts apply here too.

import { NoteLine, rowLook } from "../components/controls";
import { styled } from "../styles/styled";
import { tokens as T } from "../styles/tokens";

export const RouteName = styled.div`
  margin-bottom: 2rem;
  font-weight: ${T.fontWeightBold};
  color: ${T.colorTextPrimary};
`;

export const ReportBox = styled.div`
  ${rowLook}
  margin-top: ${T.space2};
  padding: ${T.space1} ${T.space2};
  border-left: 3rem solid ${T.colorSuccess};
`;

export const ReportLine = styled(NoteLine)<{ $muted?: boolean }>`
  color: ${(p) => (p.$muted ? T.colorTextMuted : T.colorTextPrimary)};
`;
