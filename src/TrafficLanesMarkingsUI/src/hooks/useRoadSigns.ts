import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// RoadSignKind (Components/RoadSignEdit.cs).
export const SIGN_NONE = 0;
export const SIGN_GUIDE = 1;
export const SIGN_ADVANCE = 2;
export const SIGN_EXIT = 3;
export const SIGN_STREET = 4;

// The longest text a sign can be given (RoadSignUtils.kMaxText).
export const SIGN_TEXT_MAX = 40;

// A text on the selected sign. Mirrors RoadSignTextVM.
export interface RoadSignTextVM {
  part: number;      // which of the sign's texts: pass to cmdSetRoadSignText
  text: string;      // what the sign says
  automatic: string; // the name TLM found
}

// The sign selected on the signs page of the Road Dressing window. Mirrors RoadSignVM, published by
// TLMUISystem.RoadSigns.cs.
export interface RoadSignVM {
  on: boolean;     // signs are switched on
  kind: number;    // SIGN_*; SIGN_NONE while none is selected
  hidden: boolean;
  edited: boolean; // the player changed something on it
  texts: RoadSignTextVM[];
}

const NONE: RoadSignVM = { on: false, kind: SIGN_NONE, hidden: false, edited: false, texts: [] };

const SIGN_BINDING = bindValue<RoadSignVM>(BINDING_GROUP, "GetRoadSign", NONE);

export const useRoadSign = (): RoadSignVM => useValue(SIGN_BINDING) ?? NONE;

// An empty text gives the sign back the name TLM found.
export const cmdSetRoadSignText = (part: number, text: string) => trigger(BINDING_GROUP, "SetRoadSignText", part, text);

export const cmdSetRoadSignHidden = (hidden: boolean) => trigger(BINDING_GROUP, "SetRoadSignHidden", hidden);

export const cmdResetRoadSign = () => trigger(BINDING_GROUP, "ResetRoadSign");
