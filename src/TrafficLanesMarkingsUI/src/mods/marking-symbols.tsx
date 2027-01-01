// The marking panel's symbols and texts on the lanes: the palette of symbol mode, and the list of
// those on the selected junction or road. Mounted by tlm-panel.tsx.
import { ChangeEvent, KeyboardEvent as ReactKeyboardEvent, useState } from "react";
import {
  MarkingSymbolsVM,
  MarkingSymbolVM,
  SYMBOL_COLOUR,
  SYMBOL_KIND,
  SYMBOL_TEXT_MAX,
  symbolHasText,
  cmdChangeSymbolColour,
  cmdChangeSymbolDistance,
  cmdChangeSymbolKind,
  cmdChangeSymbolText,
  cmdDeleteSymbol,
  cmdSetHoveredSymbol,
  cmdSetSymbolColour,
  cmdSetSymbolKind,
  cmdSetSymbolText,
  cmdToggleSymbolMode,
} from "../hooks/useMarkingSymbols";
import { useConfirm } from "../hooks/useConfirm";
import { ChevronRight, Trash } from "../components/icons";
import { SymbolIcon } from "../components/symbolIcons";
import { NumberField } from "../components/NumberField";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { tokens as T } from "../styles/tokens";
import {
  Btn,
  Chevron,
  FieldLabel,
  FieldRow,
  FoldoutHeader,
  ModeBtn,
  ModeRow,
  NoteLine,
  Swatch,
  TextField,
} from "../components/controls";
import { LineBody, LineHeader, LineRowOuter, LineSegCount, LineTitle, PanelList } from "./panel.styles";

// The palette, row by row.
const PALETTE: number[][] = [
  [SYMBOL_KIND.Number, SYMBOL_KIND.Bus, SYMBOL_KIND.Text],
  [SYMBOL_KIND.Bicycle, SYMBOL_KIND.Straight, SYMBOL_KIND.Left, SYMBOL_KIND.Right],
  [SYMBOL_KIND.StraightLeft, SYMBOL_KIND.StraightRight, SYMBOL_KIND.LeftRight, SYMBOL_KIND.UTurn],
];

const kindLabel = (t: ReturnType<typeof useT>, kind: number): string => t(`symbol.kind.${kind}` as StringKey);

const KindPicker = ({ value, leftHandTraffic, onPick }: { value: number; leftHandTraffic: boolean; onPick: (kind: number) => void }) => {
  const t = useT();
  return (
    <>
      {PALETTE.map((row) => (
        <ModeRow key={row[0]}>
          {row.map((kind) => (
            <Tooltip key={kind} content={t(`symbol.kind.${kind}.tooltip` as StringKey)}>
              <ModeBtn $active={value === kind} onClick={() => onPick(kind)}>
                {symbolHasText(kind) || kind === SYMBOL_KIND.Bus ? (
                  kindLabel(t, kind)
                ) : (
                  <SymbolIcon
                    kind={kind}
                    leftHandTraffic={leftHandTraffic}
                    size={16}
                    color={value === kind ? T.colorTextOnActive : undefined}
                  />
                )}
              </ModeBtn>
            </Tooltip>
          ))}
        </ModeRow>
      ))}
    </>
  );
};

const ColourPicker = ({ value, onPick }: { value: number; onPick: (colour: number) => void }) => {
  const t = useT();
  return (
    <ModeRow>
      <ModeBtn $active={value === SYMBOL_COLOUR.White} onClick={() => onPick(SYMBOL_COLOUR.White)}>
        {t("symbol.colour.white")}
      </ModeBtn>
      <ModeBtn $active={value === SYMBOL_COLOUR.Yellow} onClick={() => onPick(SYMBOL_COLOUR.Yellow)}>
        {t("symbol.colour.yellow")}
      </ModeBtn>
    </ModeRow>
  );
};

// The text of a sign or its speed number. While the user types, the draft owns the field, since C#
// drops a space at the end of what it gets. With `live` every key counts at once, as a click on the
// road can come next; otherwise Enter or leaving the field commits.
const SymbolTextField = ({ kind, text, live, onCommit }: { kind: number; text: string; live: boolean; onCommit: (text: string) => void }) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  const isNumber = kind === SYMBOL_KIND.Number;
  const finish = () => {
    // C# answers an empty text with a message; a field that starts out empty asks for one too.
    if (draft !== null && (draft.trim() !== text || text === "")) onCommit(draft);
    setDraft(null);
  };
  return (
    <FieldRow>
      <Tooltip content={t(isNumber ? "symbol.number.tooltip" : "symbol.text.tooltip")}>
        <FieldLabel>{t(isNumber ? "symbol.number" : "symbol.text")}</FieldLabel>
      </Tooltip>
      <TextField
        type="text"
        value={draft ?? text}
        onChange={(e: ChangeEvent<HTMLInputElement>) => {
          const typed = e.target.value.toUpperCase().replace(isNumber ? /[^0-9]/g : /[^A-Z0-9 ]/g, "").slice(0, SYMBOL_TEXT_MAX);
          setDraft(typed);
          if (live) onCommit(typed);
        }}
        onBlur={finish}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") finish();
        }}
      />
    </FieldRow>
  );
};

/** What the next click on a lane places. */
export const SymbolPalette = ({ state }: { state: MarkingSymbolsVM }) => {
  const t = useT();
  return (
    <>
      <KindPicker value={state.kind} leftHandTraffic={state.leftHandTraffic} onPick={cmdSetSymbolKind} />
      {symbolHasText(state.kind) && (
        <SymbolTextField key={state.kind} kind={state.kind} text={state.text} live onCommit={cmdSetSymbolText} />
      )}
      <ColourPicker value={state.colour} onPick={cmdSetSymbolColour} />
      <NoteLine>{t("symbol.place.hint")}</NoteLine>
      <Btn $full onClick={cmdToggleSymbolMode}>
        <span>{t("symbol.place.done")}</span>
      </Btn>
    </>
  );
};

const SymbolRow = ({
  symbol,
  index,
  isExpanded,
  isGameHovered,
  leftHandTraffic,
  onToggleExpand,
}: {
  symbol: MarkingSymbolVM;
  index: number;
  isExpanded: boolean;
  isGameHovered: boolean;
  leftHandTraffic: boolean;
  onToggleExpand: () => void;
}) => {
  const t = useT();
  const deleteConfirm = useConfirm();
  // A text or speed number picked for a symbol C# has no text for yet: it stays what it is until
  // one is typed below. Forgotten once the symbol changes or the row closes.
  const [pending, setPending] = useState<number | null>(null);
  const seenNow = `${isExpanded}:${symbol.kind}:${symbol.text}`;
  const [seen, setSeen] = useState(seenNow);
  if (seen !== seenNow) {
    setSeen(seenNow);
    setPending(null);
  }
  const kind = pending ?? symbol.kind;
  const pick = (picked: number) => {
    setPending(symbolHasText(picked) && picked !== symbol.kind ? picked : null);
    cmdChangeSymbolKind(index, picked);
  };
  return (
    <LineRowOuter
      $expanded={isExpanded}
      $gameHovered={isGameHovered}
      onMouseEnter={() => cmdSetHoveredSymbol(index)}
      onMouseLeave={() => cmdSetHoveredSymbol(-1)}
    >
      <LineHeader onClick={onToggleExpand}>
        <Chevron $open={isExpanded}>
          <ChevronRight size={10} />
        </Chevron>
        <LineTitle>{symbol.text !== "" ? symbol.text : kindLabel(t, symbol.kind)}</LineTitle>
        <Swatch>
          <SymbolIcon kind={symbol.kind} leftHandTraffic={leftHandTraffic} size={14} />
        </Swatch>
        <LineSegCount>{t("symbol.at", { m: symbol.distance.toFixed(1) })}</LineSegCount>
      </LineHeader>
      <LineBody $open={isExpanded}>
        <KindPicker value={kind} leftHandTraffic={leftHandTraffic} onPick={pick} />
        {symbolHasText(kind) && (
          <SymbolTextField
            key={kind}
            kind={kind}
            text={pending === null ? symbol.text : ""}
            live={false}
            onCommit={(text) => cmdChangeSymbolText(index, kind, text)}
          />
        )}
        <ColourPicker value={symbol.colour} onPick={(colour) => cmdChangeSymbolColour(index, colour)} />
        <NumberField
          label={t("symbol.distance")}
          tooltip={t("symbol.distance.tooltip")}
          unit={t("unit.metres")}
          value={symbol.distance}
          decimals={1}
          step={0.5}
          bigStep={2}
          min={0}
          max={symbol.maxDistance}
          onCommit={(v) => cmdChangeSymbolDistance(index, Math.round(v * 100))}
        />
        <Btn $danger $full $armed={deleteConfirm.armed} onClick={() => deleteConfirm.press(() => cmdDeleteSymbol(index))}>
          <Trash size={12} color={T.colorDanger} />
          <span>{t(deleteConfirm.armed ? "symbol.delete.confirm" : "symbol.delete")}</span>
        </Btn>
      </LineBody>
    </LineRowOuter>
  );
};

/** The symbols of the selected junction or road. `owner` tells one selection from the next. */
export const SymbolList = ({ state, owner }: { state: MarkingSymbolsVM; owner: number }) => {
  const t = useT();
  const [folded, setFolded] = useState(false);
  const [expanded, setExpanded] = useState(-1);

  // Adjusted while rendering, as the panel does for its line rows: another selection closes the open
  // row, a click on a symbol in the world opens its row.
  const seenNow = `${owner}:${state.clickTick}`;
  const [seen, setSeen] = useState(seenNow);
  if (seen !== seenNow) {
    setSeen(seenNow);
    setExpanded(state.clicked);
  }

  if (state.symbols.length === 0) return null;
  return (
    <>
      <FoldoutHeader onClick={() => setFolded(!folded)}>
        <Chevron $open={!folded}>
          <ChevronRight size={10} />
        </Chevron>
        <span>{`${t("section.symbols")} · ${state.symbols.length}`}</span>
      </FoldoutHeader>
      <PanelList>
        {state.symbols.map((symbol, index) =>
          folded && expanded !== index && state.hovered !== index ? null : (
            <SymbolRow
              key={index}
              symbol={symbol}
              index={index}
              isExpanded={expanded === index}
              isGameHovered={state.hovered === index}
              leftHandTraffic={state.leftHandTraffic}
              onToggleExpand={() => setExpanded(expanded === index ? -1 : index)}
            />
          ),
        )}
      </PanelList>
    </>
  );
};
