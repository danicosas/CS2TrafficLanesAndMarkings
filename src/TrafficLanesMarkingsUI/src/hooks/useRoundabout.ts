import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import { NOTHING_LEFT_OUT } from "./useAdjustRoads";
import type { AdjustSkipVM, LeftOutVM } from "./useAdjustRoads";
import type { RoadTypeVM } from "./useEditNetwork";
import type { ToolboxLayoutVM } from "./useToolbar";

// Pass to cmdSetRoundaboutRoad for the type suggested for the junction.
export const RING_ROAD_SUGGESTED = -1;

// Metres from the middle of the ring to the middle of its road (kRadiusMin and kRadiusMax in
// RoundaboutToolSystem.cs).
export const RING_RADIUS_MIN = 12;
export const RING_RADIUS_MAX = 80;

// The Roundabout builder window. Mirrors RoundaboutVM, published by TLMUISystem.Roundabout.cs.
export interface RoundaboutVM {
  active: boolean;       // the Roundabout builder is the active tool
  radius: number;        // metres
  road: number;          // RoadTypeVM.id, or RING_ROAD_SUGGESTED
  suggested: string;     // name of the suggested type; empty while no junction is meant
  followGround: boolean; // the ring lies on the ground instead of level
  leftOut: string[];     // tool keys of the parts the last roundabout did not get: switched off
  noLanes: LeftOutVM;    // and those it did not get because this mod does not build the lanes
  skipped: AdjustSkipVM[]; // rules left out at some of its junctions
  noRoomForApron: boolean; // the road of its ring has no room for the painted apron
}

const NONE: RoundaboutVM = {
  active: false,
  radius: 0,
  road: RING_ROAD_SUGGESTED,
  suggested: "",
  followGround: false,
  leftOut: [],
  noLanes: NOTHING_LEFT_OUT,
  skipped: [],
  noRoomForApron: false,
};
const NO_ROADS: RoadTypeVM[] = [];
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const ROUNDABOUT_BINDING = bindValue<RoundaboutVM>(BINDING_GROUP, "GetRoundabout", NONE);
// The one-way roads of the game's menus.
const RING_ROADS_BINDING = bindValue<RoadTypeVM[]>(BINDING_GROUP, "GetRingRoads", NO_ROADS);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const ROUNDABOUT_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetRoundaboutLayout", DEFAULT_LAYOUT);

export const useRoundabout = (): RoundaboutVM => useValue(ROUNDABOUT_BINDING) ?? NONE;

export const useRingRoads = (): RoadTypeVM[] => useValue(RING_ROADS_BINDING) ?? NO_ROADS;

export const useRoundaboutLayout = (): ToolboxLayoutVM => useValue(ROUNDABOUT_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

export const cmdSetRoundaboutRadius = (metres: number) =>
  trigger(BINDING_GROUP, "SetRoundaboutRadius", Math.round(metres));

export const cmdSetRoundaboutRoad = (id: number) => trigger(BINDING_GROUP, "SetRoundaboutRoad", id);

export const cmdSetRoundaboutFollowGround = (follow: boolean) =>
  trigger(BINDING_GROUP, "SetRoundaboutFollowGround", follow);

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetRoundaboutLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetRoundaboutLayout", Math.round(x), Math.round(y));
