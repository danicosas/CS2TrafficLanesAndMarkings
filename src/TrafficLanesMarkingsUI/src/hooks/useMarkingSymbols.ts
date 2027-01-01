import { useMemo } from "react";
import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// The marking panel's symbols and texts on the lanes. Mirrors MarkingSymbolsVM and MarkingSymbolVM
// (TLMUISystem.MarkingSymbols.cs).

// Mirrors C# RoadSymbolKind.
export const SYMBOL_KIND = {
  Text: 0,
  Number: 1,
  Bus: 2,
  Bicycle: 3,
  Straight: 4,
  Left: 5,
  Right: 6,
  StraightLeft: 7,
  StraightRight: 8,
  LeftRight: 9,
  UTurn: 10,
} as const;

// Mirrors C# RoadSymbolColour.
export const SYMBOL_COLOUR = {
  White: 0,
  Yellow: 1,
} as const;

// As MarkingSymbol.kMaxTextLength.
export const SYMBOL_TEXT_MAX = 10;

export const symbolHasText = (kind: number): boolean => kind === SYMBOL_KIND.Text || kind === SYMBOL_KIND.Number;

export interface MarkingSymbolVM {
  kind: number;           // SYMBOL_KIND value
  text: string;           // the text or speed number; empty for other kinds
  colour: number;         // SYMBOL_COLOUR value
  // Metres from the junction (on a road: from the end it was nearer to when it was placed) to the
  // middle of the symbol, and the length of its road.
  distance: number;
  maxDistance: number;
}

export interface MarkingSymbolsVM {
  // Symbol mode is on: a click on a lane places the symbol below.
  placing: boolean;
  kind: number;
  text: string;
  colour: number;
  // The U-turn arrow turns to the right.
  leftHandTraffic: boolean;
  // Symbol under the cursor in the world, -1 for none.
  hovered: number;
  // Symbol clicked or placed last, -1 for none; clickTick is bumped every time.
  clicked: number;
  clickTick: number;
  symbols: MarkingSymbolVM[];
}

const EMPTY: MarkingSymbolsVM = {
  placing: false,
  kind: SYMBOL_KIND.Number,
  text: "",
  colour: SYMBOL_COLOUR.White,
  leftHandTraffic: false,
  hovered: -1,
  clicked: -1,
  clickTick: 0,
  symbols: [],
};

const SYMBOLS_BINDING = bindValue<MarkingSymbolsVM>(BINDING_GROUP, "GetMarkingSymbols", EMPTY);

export const useMarkingSymbols = (): MarkingSymbolsVM => {
  const state = useValue(SYMBOLS_BINDING);
  return useMemo(
    () => (state ? { ...state, symbols: Array.isArray(state.symbols) ? state.symbols : [] } : EMPTY),
    [state],
  );
};

// Into symbol mode, or back to lines; the panel counterpart of the T hotkey.
export const cmdToggleSymbolMode = () => {
  trigger(BINDING_GROUP, "ToggleSymbolMode");
};

// What the next click on a lane places. C# keeps one text for texts and one for speed numbers, and
// cleans what is typed: capitals, digits and spaces, or digits only.
export const cmdSetSymbolKind = (kind: number) => {
  trigger(BINDING_GROUP, "SetSymbolKind", kind);
};

export const cmdSetSymbolText = (text: string) => {
  trigger(BINDING_GROUP, "SetSymbolText", text);
};

export const cmdSetSymbolColour = (colour: number) => {
  trigger(BINDING_GROUP, "SetSymbolColour", colour);
};

// The same for a symbol that is there already, by its place in the list.
export const cmdChangeSymbolKind = (index: number, kind: number) => {
  trigger(BINDING_GROUP, "ChangeSymbolKind", index, kind);
};

// `kind` is Text or Number, also for a symbol that is still another one: it becomes one.
export const cmdChangeSymbolText = (index: number, kind: number, text: string) => {
  trigger(BINDING_GROUP, "ChangeSymbolText", index, kind, text);
};

export const cmdChangeSymbolColour = (index: number, colour: number) => {
  trigger(BINDING_GROUP, "ChangeSymbolColour", index, colour);
};

export const cmdChangeSymbolDistance = (index: number, centimetres: number) => {
  trigger(BINDING_GROUP, "ChangeSymbolDistance", index, centimetres);
};

export const cmdDeleteSymbol = (index: number) => {
  trigger(BINDING_GROUP, "DeleteSymbol", index);
};

// Symbol row hovered in the panel; the overlay frames that symbol. Pass -1 on leave.
export const cmdSetHoveredSymbol = (index: number) => {
  trigger(BINDING_GROUP, "SetHoveredSymbol", index);
};
