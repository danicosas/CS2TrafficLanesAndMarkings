// Styled components for what only the Speed Limits window has. The cohtml constraints listed at
// the top of components/controls.ts apply here too.

import { styled } from "../styles/styled";
import { tokens as T } from "../styles/tokens";

// Pushes what follows to the right end of a row.
export const RowSpacer = styled.div`
  flex: 1;
  min-width: ${T.space3};
`;

// The speeds wrap into rows; the width keeps seven round signs on a row.
export const SpeedGrid = styled.div`
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  width: 280rem;
`;

// The ring around the picked speed, which is also a little larger than the others.
export const SpeedRing = styled.div<{ $active?: boolean; $naSign?: boolean }>`
  margin: 0 ${(p) => (p.$naSign ? "2rem" : "0")};
  padding: 3rem;
  background-color: ${(p) => (p.$active ? T.colorAccent : "rgba(255, 255, 255, 0)")};
  border-radius: ${(p) => (p.$naSign ? "8rem" : "20rem")};
  opacity: ${(p) => (p.$active ? 1 : 0.78)};
  transform: scale(${(p) => (p.$active ? 1.14 : 1)});
  transition: opacity ${T.transitionFast}, transform ${T.transitionFast};

  &:hover {
    opacity: 1;
  }
`;

// One speed, drawn as the sign it stands for: round with a red rim in a European city,
// upright in a North American one. Its number keeps its size at every text scale: the sign does.
export const SpeedBtn = styled.button<{ $naSign?: boolean }>`
  width: ${(p) => (p.$naSign ? "30rem" : "34rem")};
  height: 34rem;
  padding: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  background-color: #ffffff;
  color: #15191f;
  border: 3rem solid #d92b2b;
  border-radius: ${(p) => (p.$naSign ? "5rem" : "17rem")};
  font-size: 13rem;
  font-weight: ${T.fontWeightBold};
  cursor: pointer;
  pointer-events: auto;
`;
