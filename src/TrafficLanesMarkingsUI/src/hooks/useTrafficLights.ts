import { useMemo } from "react";
import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { ToolboxLayoutVM } from "./useToolbar";

// The Timed Traffic Lights window. Mirrors TimedLightsVM and TimedStepVM (ViewModels.cs),
// published by TLMUISystem.TrafficLights.cs while that tool is active.

export interface TimedStepVM {
  name: string;  // empty: the window shows "Step n"
  min: number;   // seconds
  max: number;
  green: number; // lights green in this step at the selected junction
  change: number; // what ends the step early: CHANGE_* below
  sensitivity: number; // for CHANGE_MORE_WAITING
}

export type TimedState = "none" | "manual" | "timed";

export interface TimedLightsVM {
  active: boolean;     // the Timed Traffic Lights tool is the active tool
  selected: boolean;   // a junction is selected
  state: TimedState;
  approaches: number;  // roads at the junction
  inGroup: boolean;
  groupSize: number;
  groupMode: boolean;  // a click on another junction adds it to the group
  running: boolean;
  test: boolean;
  currentStep: number; // -1 while leaving what was shown before the program took over
  nextStep: number;
  phase: number;       // TrafficLightPhase: PHASE_* below
  elapsed: number;     // seconds in the current phase
  wait: number;        // vehicles waiting on red, as last measured (whole group)
  flow: number;        // vehicles flowing on green
  ending: boolean;     // they meet the condition of the step that is on
  crossings: boolean;  // the junction has pedestrian crossings
  crossingsAuto: boolean; // all of them follow the vehicle lights in every step
  busRoads: number;    // roads where buses can have lights of their own: a bus lane beside other lanes
  busOwn: number;      // on how many of them they have
  tramRoads: number;   // the same for trams: a track beside the road lanes
  tramOwn: number;
  tramsShareLane: boolean; // on a road here trams share a lane with cars or buses
  trains: boolean;     // a train or metro track runs through the junction
  trainsUnlit: boolean; // and its pedestrian crossings get no lights: TLM does not build the lanes
  turnRoads: number;   // roads whose turns have different lights
  addedLights: number; // traffic lights added on the posts here to show them
  turnsShare: boolean; // some turn has none of its own: there is none to add
  editStep: number;    // the step whose lights the map shows
  follow: boolean;     // running or in Test, and editStep moves on with the program
  removeArmed: boolean; // the next press of Remove or of the reset key removes the program
  steps: TimedStepVM[];
  hasClipboard: boolean;
  canPaste: boolean;
}

// TrafficLightPhase (Components/TrafficLightProgram.cs).
export const PHASE_GREEN = 0;
export const PHASE_AMBER = 1;
export const PHASE_ALL_RED = 2;
export const PHASE_STARTING = 3;

// TrafficLightStepChange (Components/TrafficLightProgram.cs).
export const CHANGE_MORE_WAITING = 0;
export const CHANGE_FIRST_FLOW = 1;
export const CHANGE_FIRST_WAIT = 2;
export const CHANGE_NO_FLOW = 3;
export const CHANGE_NO_WAIT = 4;

// The range of a step's sensitivity (Systems/TrafficLights/StepChange.cs).
export const MIN_SENSITIVITY = 0.001;
export const MAX_SENSITIVITY = 10;

// SignalVehicles (Components/RoadLights.cs).
export const VEHICLES_BUSES = 2;
export const VEHICLES_TRAMS = 4;

// TrafficLightPreset (Utilities/TrafficLightProgramUtils.cs).
export const PRESET_EMPTY = 0;
export const PRESET_SPLIT = 1;
export const PRESET_OPPOSITE = 2;

const NONE: TimedLightsVM = {
  active: false,
  selected: false,
  state: "none",
  approaches: 0,
  inGroup: false,
  groupSize: 0,
  groupMode: false,
  running: false,
  test: false,
  currentStep: 0,
  nextStep: 0,
  phase: PHASE_GREEN,
  elapsed: 0,
  wait: 0,
  flow: 0,
  ending: false,
  crossings: false,
  crossingsAuto: false,
  busRoads: 0,
  busOwn: 0,
  tramRoads: 0,
  tramOwn: 0,
  tramsShareLane: false,
  trains: false,
  trainsUnlit: false,
  turnRoads: 0,
  addedLights: 0,
  turnsShare: false,
  editStep: 0,
  follow: false,
  removeArmed: false,
  steps: [],
  hasClipboard: false,
  canPaste: false,
};
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const TIMED_BINDING = bindValue<TimedLightsVM>(BINDING_GROUP, "GetTimedLights", NONE);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const TIMED_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetTimedLightsLayout", DEFAULT_LAYOUT);

export const useTimedLights = (): TimedLightsVM => {
  const vm = useValue(TIMED_BINDING);
  return useMemo(() => (vm && Array.isArray(vm.steps) ? vm : NONE), [vm]);
};

export const useTimedLightsLayout = (): ToolboxLayoutVM => useValue(TIMED_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

export const cmdTlCreate = (preset: number) => trigger(BINDING_GROUP, "TlCreate", preset);
export const cmdTlConvert = () => trigger(BINDING_GROUP, "TlConvert");
export const cmdTlSelectStep = (index: number) => trigger(BINDING_GROUP, "TlSelectStep", index);
export const cmdTlSetFollow = (on: boolean) => trigger(BINDING_GROUP, "TlSetFollow", on);
export const cmdTlAddStep =(scramble: boolean) => trigger(BINDING_GROUP, "TlAddStep", scramble);
export const cmdTlRemoveStep = (index: number) => trigger(BINDING_GROUP, "TlRemoveStep", index);
export const cmdTlMoveStep = (index: number, direction: number) => trigger(BINDING_GROUP, "TlMoveStep", index, direction);
export const cmdTlRenameStep = (index: number, name: string) => trigger(BINDING_GROUP, "TlRenameStep", index, name);
export const cmdTlSetStepTimes = (index: number, min: number, max: number) =>
  trigger(BINDING_GROUP, "TlSetStepTimes", index, Math.round(min), Math.round(max));
export const cmdTlSetStepChange = (index: number, change: number) => trigger(BINDING_GROUP, "TlSetStepChange", index, change);
// Sent in thousandths; C# rounds it to what a step can have.
export const cmdTlSetStepSensitivity = (index: number, sensitivity: number) =>
  trigger(BINDING_GROUP, "TlSetStepSensitivity", index, Math.round(sensitivity * 1000));
export const cmdTlSetCrossingsAuto = () => trigger(BINDING_GROUP, "TlSetCrossingsAuto");
// On every road of the junction where these vehicles can have lights of their own.
export const cmdTlSetOwnLights = (vehicles: number, on: boolean) => trigger(BINDING_GROUP, "TlSetOwnLights", vehicles, on);
export const cmdTlSetRunning = (on: boolean) => trigger(BINDING_GROUP, "TlSetRunning", on);
export const cmdTlSetTest = (on: boolean) => trigger(BINDING_GROUP, "TlSetTest", on);
export const cmdTlSkip = () => trigger(BINDING_GROUP, "TlSkip");
export const cmdTlSetGroupMode = (on: boolean) => trigger(BINDING_GROUP, "TlSetGroupMode", on);
export const cmdTlLeaveGroup = () => trigger(BINDING_GROUP, "TlLeaveGroup");
export const cmdTlCopy = () => trigger(BINDING_GROUP, "TlCopy");
export const cmdTlPaste = () => trigger(BINDING_GROUP, "TlPaste");
export const cmdTlRotate = (direction: number) => trigger(BINDING_GROUP, "TlRotate", direction);
export const cmdTlRemove = () => trigger(BINDING_GROUP, "TlRemove");

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetTimedLightsLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetTimedLightsLayout", Math.round(x), Math.round(y));
