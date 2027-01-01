import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { StringKey } from "../i18n";
import type { CityPolicyVM } from "./useToolbar";

// The City tools tab of the city window. Its switch and its tick lists are policies of the
// city, so they come with CityWindowVM and are set with cmdSetCityPolicy; here are the rest:
// StuckVehiclesVM and the two buttons (TLMUISystem.CityTools.cs).

// PolicyGroup.CityTools in C# (Systems/City/CityPolicies.cs): not listed on the Policies tab.
export const POLICY_GROUP_CITY_TOOLS = 6;

export const POLICY_DESPAWN = "despawn";
// Bits of the kinds below that stay in a jam although despawn is on.
export const POLICY_PROTECTED_TYPES = "protectedTypes";
// Bits of the kinds ticked for the button.
export const POLICY_REMOVE_TYPES = "removeTypes";

export interface TrafficType {
  bit: number;
  label: StringKey;
}

// TrafficTypes in C# (Utilities/TrafficTypes.cs).
export const ON_THE_WAY_TYPES: TrafficType[] = [
  { bit: 1 << 0, label: "cityTools.type.cars" },
  { bit: 1 << 1, label: "cityTools.type.bicycles" },
  { bit: 1 << 2, label: "cityTools.type.taxis" },
  { bit: 1 << 3, label: "cityTools.type.deliveryTrucks" },
  { bit: 1 << 4, label: "cityTools.type.buses" },
  { bit: 1 << 5, label: "cityTools.type.trams" },
  { bit: 1 << 6, label: "cityTools.type.trains" },
  { bit: 1 << 7, label: "cityTools.type.services" },
  { bit: 1 << 8, label: "cityTools.type.aircraftAndShips" },
  { bit: 1 << 9, label: "cityTools.type.pedestrians" },
];

export const PARKED_TYPES: TrafficType[] = [
  { bit: 1 << 10, label: "cityTools.type.parkedCars" },
  { bit: 1 << 11, label: "cityTools.type.parkedBicycles" },
  { bit: 1 << 12, label: "cityTools.type.parkedTrains" },
  { bit: 1 << 13, label: "cityTools.type.parkedOthers" },
];

export const policyValue = (policies: CityPolicyVM[], key: string, fallback: number): number =>
  policies.find((policy) => policy.key === key)?.value ?? fallback;

// Reset stuck vehicles: busy while a run lasts; once finished, how many vehicles got a new
// route and how many were removed.
export interface StuckVehiclesVM {
  busy: boolean;
  finished: boolean;
  rerouted: number;
  removed: number;
}

const NO_RUN: StuckVehiclesVM = { busy: false, finished: false, rerouted: 0, removed: 0 };
const STUCK_BINDING = bindValue<StuckVehiclesVM>(BINDING_GROUP, "GetStuckVehicles", NO_RUN);

export const useStuckVehicles = (): StuckVehiclesVM => useValue(STUCK_BINDING) ?? NO_RUN;

// Both ask first, in the game's own confirmation window.
export const cmdRunCityTool = (tool: "removeTypes" | "resetStuck") => {
  trigger(BINDING_GROUP, "RunCityTool", tool);
};
