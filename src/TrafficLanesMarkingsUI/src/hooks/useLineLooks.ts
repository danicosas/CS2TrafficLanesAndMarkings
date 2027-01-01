import { useMemo } from "react";
import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// Colour, width and settings of a line. Mirrors TLMUISystem.MarkingLooks.cs.
//
// A look travels as one text, "word=value;word=value" (C# LineLooks.ToText): the settings the
// player changed, or for a style every setting it has with the value it is drawn with by itself.
// Colours are RRGGBB, or RRGGBBAA for see-through paint; lengths are metres, wear is percent.

export interface LineStyleVM {
  style: number;      // MarkingStyle value
  settings: string;   // a look text with every setting of the style
}

export type LineLook = Record<string, string>;

const STYLES_BINDING = bindValue<LineStyleVM[]>(BINDING_GROUP, "GetLineStyles", []);

export const parseLook = (text: string): LineLook => {
  const look: LineLook = {};
  for (const part of (text ?? "").split(";")) {
    const at = part.indexOf("=");
    if (at > 0) look[part.slice(0, at)] = part.slice(at + 1);
  }
  return look;
};

export const formatLook = (look: LineLook): string =>
  Object.keys(look).map((word) => `${word}=${look[word]}`).join(";");

// The settings of each of these styles with their own values; those of Solid (0) for one C# does
// not know.
export const useStyleSettings = (wanted: number[]): LineLook[] => {
  const styles = useValue(STYLES_BINDING);
  // A list with the same styles in it is another list each time the panel is drawn.
  const key = Array.from(new Set(wanted)).join(",");
  return useMemo(() => {
    const list = Array.isArray(styles) ? styles : [];
    return key.split(",").map((style) => {
      const found = list.find((s) => s.style === Number(style)) ?? list.find((s) => s.style === 0);
      return parseLook(found?.settings ?? "");
    });
  }, [styles, key]);
};

// A colour of a look as CSS, without how see-through it is: small samples have to stay visible.
export const lookColour = (value: string | undefined): string | undefined =>
  value && value.length >= 6 ? `#${value.slice(0, 6)}` : undefined;

// The colour of the line a look text stands for, if the player changed it.
export const lookTextColour = (text: string): string | undefined => lookColour(parseLook(text).colour);

// The next lines drawn.
export const cmdSetCurrentLook = (look: string) => {
  trigger(BINDING_GROUP, "SetCurrentLook", look);
};

// A drawn line, all its parts.
export const cmdSetLineLook = (lineIndex: number, look: string) => {
  trigger(BINDING_GROUP, "SetLineLook", lineIndex, look);
};

// One of the game's lines along the selected road; Shift held applies it along the stretch.
export const cmdSetRoadLineLook = (rowIndex: number, look: string) => {
  trigger(BINDING_GROUP, "SetRoadLineLook", rowIndex, look);
};
