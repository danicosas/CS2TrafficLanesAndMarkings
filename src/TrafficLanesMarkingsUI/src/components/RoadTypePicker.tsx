// Picks the road type a tool builds: a button with the current one, which opens the list of
// the game's roads below it, with a search box. The first row stands for "none picked".
//
// The list is part of the window, not a floating menu: it is long, and the window grows to
// take it. cohtml notes as in Dropdown.tsx.

import { ChangeEvent, MouseEvent as ReactMouseEvent, useEffect, useRef, useState } from "react";
import { styled } from "../styles/styled";
import { border, textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";
import type { RoadTypeVM } from "../hooks/useEditNetwork";
import { fieldLook, Name, TextField } from "./controls";
import { Glyph, GLYPH } from "./Glyph";
import { ScrollList } from "./ScrollList";

interface RoadTypePickerProps {
  roads: RoadTypeVM[];
  /** RoadTypeVM.id of the one picked; any other number for none. */
  value: number;
  /** The first row, which picks `noneId`. */
  noneLabel: string;
  noneId: number;
  searchPlaceholder: string;
  nothingFound: string;
  /** At most this many rows, for a list of thousands; `limitLabel` then stands below them. */
  limit?: number;
  limitLabel?: string;
  onChange: (id: number) => void;
}

const Current = styled.button`
  ${fieldLook}
  flex: 1;
  min-width: 0;
  min-height: 30rem;
  padding: 2rem ${T.space2};
  display: flex;
  align-items: center;
  cursor: pointer;

  &:hover {
    background-color: ${T.colorFieldBgHover};
  }
`;

const Picture = styled.img`
  width: 24rem;
  height: 24rem;
  flex-shrink: 0;
  margin-right: ${T.space2};
`;

const Arrow = styled.span`
  display: flex;
  align-items: center;
  flex-shrink: 0;
  margin-left: ${T.space2};
`;

// Also for the texts of a window that is as wide as its picker.
export const PICKER_WIDTH = textSize(280);

// Texts below the picker, as wide as it is, so that they wrap instead of widening the window.
export const PickerWideTexts = styled.div`
  width: ${PICKER_WIDTH};
  margin-top: ${T.space1};
`;

const Wrap = styled.div`
  width: ${PICKER_WIDTH};
  display: flex;
  flex-direction: column;
`;

const CurrentRow = styled.div`
  display: flex;
  flex-direction: row;
`;

const Search = styled(TextField)`
  flex: none;
  margin-top: ${T.space1};
`;

const List = styled.div`
  margin-top: ${T.space1};
  background-color: ${T.colorMenuBg};
  ${border(T.colorFieldBorder)}
  color: ${T.colorMenuText};
  font-size: ${T.fontSizeSm};
  pointer-events: auto;
`;

const Row = styled.div`
  display: flex;
  align-items: center;
  flex-shrink: 0;
  min-height: 28rem;
  padding: 2rem ${T.space2};
  cursor: pointer;

  &:hover {
    background-color: ${T.colorMenuHover};
  }
`;

const Nothing = styled.div`
  padding: ${T.space1} ${T.space2};
`;

const PICKED_STYLE = { backgroundColor: T.colorMenuHover };

export const RoadTypePicker = ({
  roads,
  value,
  noneLabel,
  noneId,
  searchPlaceholder,
  nothingFound,
  limit,
  limitLabel,
  onChange,
}: RoadTypePickerProps) => {
  const [open, setOpen] = useState(false);
  const [search, setSearch] = useState("");
  const current = roads.find((road) => road.id === value);
  const wanted = search.trim().toLowerCase();
  const found = wanted ? roads.filter((road) => road.name.toLowerCase().indexOf(wanted) >= 0) : roads;
  const isCut = limit !== undefined && found.length > limit;

  // Every scrolling list of the game turns with each wheel event that reaches it, so the marking
  // panel would scroll along with the list in it. A listener of the DOM: React's own come after
  // both lists. A list too short to scroll leaves the wheel to the panel.
  const listRef = useRef<HTMLDivElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const list = listRef.current;
    if (!open || !list) return;
    const keepWheel = (e: WheelEvent) => {
      const content = contentRef.current;
      if (content && content.scrollHeight > content.offsetHeight) e.stopPropagation();
    };
    list.addEventListener("wheel", keepWheel);
    return () => list.removeEventListener("wheel", keepWheel);
  }, [open]);

  const toggle = () => {
    setSearch("");
    setOpen(!open);
  };
  const pick = (id: number) => {
    onChange(id);
    setOpen(false);
  };

  return (
    <Wrap>
      <CurrentRow>
        <Current onClick={toggle}>
          {current && current.icon && <Picture src={current.icon} />}
          <Name>{current ? current.name : noneLabel}</Name>
          <Arrow>
            <Glyph src={open ? GLYPH.up : GLYPH.down} $size={10} $color={T.colorFieldBorder} />
          </Arrow>
        </Current>
      </CurrentRow>
      {open && (
        <>
          <Search
            type="text"
            value={search}
            placeholder={searchPlaceholder}
            onClick={(e: ReactMouseEvent<HTMLInputElement>) => e.stopPropagation()}
            onChange={(e: ChangeEvent<HTMLInputElement>) => setSearch(e.target.value)}
          />
          <List ref={listRef}>
            <ScrollList ref={contentRef} vertical $maxHeight="280rem">
              {!wanted && (
                <Row style={current ? undefined : PICKED_STYLE} onClick={() => pick(noneId)}>
                  <Name>{noneLabel}</Name>
                </Row>
              )}
              {(isCut ? found.slice(0, limit) : found).map((road) => (
                <Row key={road.id} style={road.id === value ? PICKED_STYLE : undefined} onClick={() => pick(road.id)}>
                  {road.icon && <Picture src={road.icon} />}
                  <Name>{road.name}</Name>
                </Row>
              ))}
              {found.length === 0 && <Nothing>{nothingFound}</Nothing>}
              {isCut && <Nothing>{limitLabel}</Nothing>}
            </ScrollList>
          </List>
        </>
      )}
    </Wrap>
  );
};
