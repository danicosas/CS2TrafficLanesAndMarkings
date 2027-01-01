import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { ToolboxLayoutVM } from "./useToolbar";

// EditNetworkMode (EditNetworkToolSystem.cs): what a click of the tool does.
export const EDIT_MODE_ADD_NODE = 0;
export const EDIT_MODE_REMOVE_NODE = 1;
export const EDIT_MODE_CONNECT = 2;
export const EDIT_MODE_PARALLEL = 3;
export const EDIT_MODE_INTERSECT = 4;
export const EDIT_MODE_EVEN_SLOPE = 5;
export const EDIT_MODE_LINE = 6;
export const EDIT_MODE_CIRCLE = 7;
export const EDIT_MODE_JOIN_NODES = 8;
export const EDIT_MODE_SPLIT_NODE = 9;
export const EDIT_MODE_FLIP = 10;
export const EDIT_MODE_UNLOCK = 11;

// ConnectShape (EditNetworkToolSystem.Connect.cs): the road Connect builds.
export const CONNECT_SHAPE_CURVE = 0;
export const CONNECT_SHAPE_LOOP = 1;

// Pass to cmdSetConnectRoad for the type of the first end.
export const ROAD_OF_FIRST_END = -1;
// Pass to cmdSetParallelRoad for the type of the stretch.
export const ROAD_OF_STRETCH = -1;
// Pass to cmdSetSplitRoad for the type of the widest road that moves.
export const ROAD_OF_WIDEST = -1;

// Metres from the middle of the stretch to the middle of the copy (kParallelDistanceMin and
// kParallelDistanceMax in EditNetworkToolSystem.Parallel.cs).
export const PARALLEL_DISTANCE_MIN = 1;
export const PARALLEL_DISTANCE_MAX = 240;

// The Edit Network window. Mirrors EditNetworkVM (ViewModels.cs), published by
// TLMUISystem.EditNetwork.cs.
export interface EditNetworkVM {
  active: boolean;        // the Edit Network tool is the active tool
  mode: number;           // EDIT_MODE_*
  shape: number;          // CONNECT_SHAPE_*
  loopRadius: number;     // metres
  loopOtherSide: boolean; // the loop turns away from the second end
  road: number;           // RoadTypeVM.id, or ROAD_OF_FIRST_END
  parallelDistance: number; // metres
  parallelLeft: boolean;  // the copy runs left of the stretch, seen from its first node
  parallelRoad: number;   // RoadTypeVM.id, or ROAD_OF_STRETCH
  splitRoad: number;      // RoadTypeVM.id, or ROAD_OF_WIDEST
  canUndoArrange: boolean; // the last Even slope, Line or Circle can be taken back
}

// A road type a tool can build. Mirrors RoadTypeVM (ViewModels.cs).
export interface RoadTypeVM {
  id: number;
  name: string;
  icon: string;
}

const NONE: EditNetworkVM = {
  active: false,
  mode: EDIT_MODE_ADD_NODE,
  shape: CONNECT_SHAPE_CURVE,
  loopRadius: 0,
  loopOtherSide: false,
  road: ROAD_OF_FIRST_END,
  parallelDistance: 0,
  parallelLeft: false,
  parallelRoad: ROAD_OF_STRETCH,
  splitRoad: ROAD_OF_WIDEST,
  canUndoArrange: false,
};
const NO_ROADS: RoadTypeVM[] = [];
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const EDIT_BINDING = bindValue<EditNetworkVM>(BINDING_GROUP, "GetEditNetwork", NONE);
const ROAD_TYPES_BINDING = bindValue<RoadTypeVM[]>(BINDING_GROUP, "GetRoadTypes", NO_ROADS);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const EDIT_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetEditNetworkLayout", DEFAULT_LAYOUT);

export const useEditNetwork = (): EditNetworkVM => useValue(EDIT_BINDING) ?? NONE;

export const useRoadTypes = (): RoadTypeVM[] => useValue(ROAD_TYPES_BINDING) ?? NO_ROADS;

export const useEditNetworkLayout = (): ToolboxLayoutVM => useValue(EDIT_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

export const cmdSetEditNetworkMode = (mode: number) => trigger(BINDING_GROUP, "SetEditNetworkMode", mode);

export const cmdSetConnectShape = (shape: number) => trigger(BINDING_GROUP, "SetConnectShape", shape);

// C# keeps it within the range it allows.
export const cmdSetConnectLoopRadius = (metres: number) =>
  trigger(BINDING_GROUP, "SetConnectLoopRadius", Math.round(metres));

export const cmdSetConnectLoopOtherSide = (otherSide: boolean) =>
  trigger(BINDING_GROUP, "SetConnectLoopOtherSide", otherSide);

export const cmdSetConnectRoad = (id: number) => trigger(BINDING_GROUP, "SetConnectRoad", id);

export const cmdSetParallelDistance = (metres: number) =>
  trigger(BINDING_GROUP, "SetParallelDistance", Math.round(metres));

export const cmdSetParallelLeft = (left: boolean) => trigger(BINDING_GROUP, "SetParallelLeft", left);

export const cmdSetParallelRoad = (id: number) => trigger(BINDING_GROUP, "SetParallelRoad", id);

export const cmdSetSplitRoad = (id: number) => trigger(BINDING_GROUP, "SetSplitRoad", id);

// Takes the last Even slope, Line or Circle back.
export const cmdUndoArrange = () => trigger(BINDING_GROUP, "UndoArrange");

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetEditNetworkLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetEditNetworkLayout", Math.round(x), Math.round(y));
