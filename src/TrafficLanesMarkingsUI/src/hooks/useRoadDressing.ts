import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { RoadTypeVM } from "./useEditNetwork";
import type { ToolboxLayoutVM } from "./useToolbar";

// The pages of the window: RoadDressingKind (Components/RoadDressing.cs).
export const KIND_STREETLIGHTS = 1;
export const KIND_PILLARS = 2;
export const KIND_EDGING = 3;
export const KIND_WIRES = 4;
// The selected sign is in hooks/useRoadSigns.ts.
export const KIND_SIGNS = 5;

// StreetlightSide (Components/RoadDressing.cs), seen along the road.
export const LIGHTS_NONE = 0;
export const LIGHTS_LEFT = 1;
export const LIGHTS_RIGHT = 2;
export const LIGHTS_BOTH = 3;
export const LIGHTS_BOTH_STAGGERED = 4;
export const LIGHTS_MEDIAN = 5;

// RoadSides (Components/ParkingBan.cs), seen along the road.
export const SIDES_LEFT = 1;
export const SIDES_RIGHT = 2;
export const SIDES_BOTH = 3;

// EdgingChoice (Systems/Tool/RoadDressingToolSystem.Edging.cs).
export const EDGING_NONE = 0;
export const EDGING_SOUND_BARRIER = 1;
export const EDGING_MODEL = 2;

// The first row of a list of models: pass to cmdSetStreetlightModel for the model of the road
// type, to cmdSetPillarModel for the one the game chose, and to cmdSetEdgingModel for none.
export const MODEL_OF_ROAD = -1;

// Metres between two lights (kMinSpacing and kMaxSpacing in Utilities/RoadDressingUtils.cs),
// and what the game's own roads have.
export const SPACING_MIN = 5;
export const SPACING_MAX = 100;
export const SPACING_DEFAULT = 40;

// The Road Dressing window. Mirrors RoadDressingVM, published by TLMUISystem.RoadDressing.cs.
export interface RoadDressingVM {
  active: boolean;  // the Road Dressing tool is the active tool
  kind: number;     // KIND_*: the page that is open
  reset: boolean;   // a click gives a road back what its type has, of what the page is about
  side: number;     // LIGHTS_*
  spacing: number;  // metres
  model: number;    // RoadTypeVM.id in the list of streetlights, or MODEL_OF_ROAD
  sides: number;    // SIDES_*
  edging: number;   // EDGING_*
  edgingModel: number; // RoadTypeVM.id in the list of guardrails and fences, or MODEL_OF_ROAD
  hideWires: boolean;  // what a click on a road with overhead wires hides
  hidePoles: boolean;
  pillar: boolean;     // a pillar is selected; the rest is about it
  pillarHeld: boolean; // it stands on a road below and cannot be moved
  along: number;       // metres from where the game puts it, and how far it can go
  alongMin: number;
  alongMax: number;
  across: number;
  acrossMin: number;
  acrossMax: number;
  pillarModel: number; // RoadTypeVM.id in the list of pillars, or MODEL_OF_ROAD
}

const NONE: RoadDressingVM = {
  active: false,
  kind: KIND_STREETLIGHTS,
  reset: false,
  side: LIGHTS_BOTH,
  spacing: SPACING_DEFAULT,
  model: MODEL_OF_ROAD,
  sides: SIDES_BOTH,
  edging: EDGING_MODEL,
  edgingModel: MODEL_OF_ROAD,
  hideWires: true,
  hidePoles: true,
  pillar: false,
  pillarHeld: false,
  along: 0,
  alongMin: 0,
  alongMax: 0,
  across: 0,
  acrossMin: 0,
  acrossMax: 0,
  pillarModel: MODEL_OF_ROAD,
};
const NO_MODELS: RoadTypeVM[] = [];
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const DRESSING_BINDING = bindValue<RoadDressingVM>(BINDING_GROUP, "GetRoadDressing", NONE);
// The models to pick from, in the form of the road types of Edit Network.
const STREETLIGHTS_BINDING = bindValue<RoadTypeVM[]>(BINDING_GROUP, "GetStreetlightModels", NO_MODELS);
const EDGINGS_BINDING = bindValue<RoadTypeVM[]>(BINDING_GROUP, "GetEdgingModels", NO_MODELS);
// Those the selected pillar can have.
const PILLARS_BINDING = bindValue<RoadTypeVM[]>(BINDING_GROUP, "GetPillarModels", NO_MODELS);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const DRESSING_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetRoadDressingLayout", DEFAULT_LAYOUT);

export const useRoadDressing = (): RoadDressingVM => useValue(DRESSING_BINDING) ?? NONE;

export const useStreetlightModels = (): RoadTypeVM[] => useValue(STREETLIGHTS_BINDING) ?? NO_MODELS;

export const useEdgingModels = (): RoadTypeVM[] => useValue(EDGINGS_BINDING) ?? NO_MODELS;

export const usePillarModels = (): RoadTypeVM[] => useValue(PILLARS_BINDING) ?? NO_MODELS;

export const useRoadDressingLayout = (): ToolboxLayoutVM => useValue(DRESSING_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

export const cmdSetRoadDressingKind = (kind: number) => trigger(BINDING_GROUP, "SetRoadDressingKind", kind);

export const cmdSetStreetlightSide = (side: number) => trigger(BINDING_GROUP, "SetStreetlightSide", side);

// C# keeps it within the range it allows.
export const cmdSetStreetlightSpacing = (metres: number) =>
  trigger(BINDING_GROUP, "SetStreetlightSpacing", Math.round(metres));

export const cmdSetStreetlightModel = (id: number) => trigger(BINDING_GROUP, "SetStreetlightModel", id);

export const cmdSetEdgingSides = (sides: number) => trigger(BINDING_GROUP, "SetEdgingSides", sides);

export const cmdSetEdgingPick = (pick: number) => trigger(BINDING_GROUP, "SetEdgingPick", pick);

export const cmdSetEdgingModel = (id: number) => trigger(BINDING_GROUP, "SetEdgingModel", id);

export const cmdSetHiddenWires = (wires: boolean, poles: boolean) =>
  trigger(BINDING_GROUP, "SetHiddenWires", wires, poles);

export const cmdSetPillarModel = (id: number) => trigger(BINDING_GROUP, "SetPillarModel", id);

// Metres; sent as centimetres. C# keeps both within what the deck allows.
export const cmdSetPillarAlong = (metres: number) => trigger(BINDING_GROUP, "SetPillarAlong", Math.round(metres * 100));

export const cmdSetPillarAcross = (metres: number) =>
  trigger(BINDING_GROUP, "SetPillarAcross", Math.round(metres * 100));

export const cmdRemovePillar = () => trigger(BINDING_GROUP, "RemovePillar");

export const cmdResetPillar = () => trigger(BINDING_GROUP, "ResetPillar");

export const cmdSetRoadDressingReset = (reset: boolean) => trigger(BINDING_GROUP, "SetRoadDressingReset", reset);

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetRoadDressingLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetRoadDressingLayout", Math.round(x), Math.round(y));
