import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { ToolboxLayoutVM } from "./useToolbar";

// The Junction Shape window. Mirrors JunctionShapeVM and JunctionShapeEndVM (ViewModels.cs),
// published by TLMUISystem.JunctionShape.cs while the tool is active.

export interface JunctionShapeEndVM {
  id: number;
  locked: string;     // why the end cannot be changed: "owned", "fixed", or empty
  hasOffset: boolean; // false where the road simply ends, or the node type sets the offset
  offsetSet: boolean; // the player's offset; otherwise `offset` is what the game made
  offset: number;     // metres
  minOffset: number;
  maxOffset: number;
  shift: number;      // metres, positive to the right as seen from the junction
  rotation: number;   // degrees, positive to the left as seen from the junction
  picked: number;     // selected in the window as the first (1) or second (2); otherwise 0
  level: number;      // LEVEL_*
  canMeet: boolean;   // a sloped road lies beside it, so LEVEL_MEET can be chosen
  slope: number;      // degrees the road leaves the junction with, positive upwards
  baseSlope: number;  // the same without the player's added degrees
  stretch: number;    // percent of the width the game gives it
  twist: number;      // degrees, positive with the right edge up as seen from the junction
}

export interface JunctionShapeVM {
  active: boolean;
  changed: boolean; // a road end has a value, or the junction a node type of the player's
  type: number;     // TYPE_*
  types: number[];  // those the junction can have
  // What the node type leaves to the player; canShape for shift, slope, stretch and twist.
  canRotate: boolean;
  canShape: boolean;
  canLevel: boolean;
  ends: JunctionShapeEndVM[]; // empty while no junction is selected
}

// RoadEndValue (Utilities/JunctionShapeUtils.cs).
export const ROAD_END_OFFSET = 0;
export const ROAD_END_SHIFT = 1;
export const ROAD_END_ROTATION = 2;
export const ROAD_END_SLOPE = 3;
export const ROAD_END_LEVEL = 4;
export const ROAD_END_STRETCH = 5;
export const ROAD_END_TWIST = 6;

// JunctionTypeKind (Components/JunctionType.cs).
export const TYPE_MIDDLE = 1;
export const TYPE_BEND = 2;
export const TYPE_STRETCH = 3;
export const TYPE_CROSSING = 4;
export const TYPE_U_TURN = 5;
export const TYPE_END = 6;
export const TYPE_CUSTOM = 7;

// RoadEndLevel (Components/RoadEndShape.cs): how a road end meets the junction in height.
export const LEVEL_GAME = 0; // not set
export const LEVEL_FLAT = 1;
export const LEVEL_MEET = 2;
export const LEVEL_OWN = 3;

// JunctionShapeAction (Systems/Tool/JunctionShapeToolSystem.cs).
export const ACTION_MAKE_FLAT = 0;
export const ACTION_MAKE_SLOPED = 1;
export const ACTION_LINE_UP_LEFT = 2;
export const ACTION_LINE_UP_RIGHT = 3;
export const ACTION_SQUARE = 4;
export const ACTION_SHIFT_FROM_NEARBY = 5;
export const ACTION_SHIFT_FROM_JUNCTIONS = 6;
export const ACTION_SHIFT_SAME = 7;

// Limits of shift, rotation and slope (JunctionShapeUtils.kMaxShift, kMaxRotation,
// JunctionHeights.kMaxSlope), and of stretch and twist (RoadEndSection.kMinStretch,
// kMaxStretch, which count from 100, and kMaxTwist).
export const MAX_SHIFT = 20;
export const MAX_ROTATION = 80;
export const MAX_SLOPE = 89;
export const MIN_STRETCH = 1;
export const MAX_STRETCH = 200;
export const MAX_TWIST = 89;

const NONE: JunctionShapeVM = {
  active: false, changed: false, type: 0, types: [], canRotate: false, canShape: false, canLevel: false, ends: [],
};
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const SHAPE_BINDING = bindValue<JunctionShapeVM>(BINDING_GROUP, "GetJunctionShape", NONE);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const SHAPE_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetJunctionShapeLayout", DEFAULT_LAYOUT);

export const useJunctionShape = (): JunctionShapeVM => useValue(SHAPE_BINDING) ?? NONE;

export const useJunctionShapeLayout = (): ToolboxLayoutVM => useValue(SHAPE_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

// `kind` is ROAD_END_*; 0 takes offset, shift, rotation, level and twist back, baseSlope the
// slope and 100 the stretch. Sent in tenths of a metre, degree or percent.
export const cmdSetRoadEndValue = (road: number, kind: number, value: number) =>
  trigger(BINDING_GROUP, "SetRoadEndValue", road, kind, Math.round(value * 10));

// `type` is TYPE_*.
export const cmdSetJunctionType = (type: number) => trigger(BINDING_GROUP, "SetJunctionType", type);

export const cmdResetJunctionShape = () => trigger(BINDING_GROUP, "ResetJunctionShape");

// `action` is ACTION_*.
export const cmdRunJunctionShapeAction = (action: number) =>
  trigger(BINDING_GROUP, "RunJunctionShapeAction", action);

// Selects the road for the line-up buttons, or deselects it.
export const cmdPickRoadEnd = (road: number) => trigger(BINDING_GROUP, "PickRoadEnd", road);

// Rings the road end on the map; -1 for none.
export const cmdSetHoveredRoadEnd = (road: number) => trigger(BINDING_GROUP, "SetHoveredRoadEnd", road);

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetJunctionShapeLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetJunctionShapeLayout", Math.round(x), Math.round(y));
