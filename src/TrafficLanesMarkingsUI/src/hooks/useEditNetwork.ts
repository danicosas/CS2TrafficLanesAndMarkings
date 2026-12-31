import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { ToolboxLayoutVM } from "./useToolbar";

// The Edit Network window. Mirrors EditNetworkVM (ViewModels.cs), published by
// TLMUISystem.EditNetwork.cs.
export interface EditNetworkVM {
  active: boolean;     // the Edit Network tool is the active tool
  removeMode: boolean; // clicks remove a node; they add one otherwise
}

const NONE: EditNetworkVM = { active: false, removeMode: false };
const DEFAULT_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0 };

const EDIT_BINDING = bindValue<EditNetworkVM>(BINDING_GROUP, "GetEditNetwork", NONE);
// Where the player last dragged the window (x = -1: never moved); w and h unused.
const EDIT_LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetEditNetworkLayout", DEFAULT_LAYOUT);

export const useEditNetwork = (): EditNetworkVM => useValue(EDIT_BINDING) ?? NONE;

export const useEditNetworkLayout = (): ToolboxLayoutVM => useValue(EDIT_LAYOUT_BINDING) ?? DEFAULT_LAYOUT;

export const cmdSetEditNetworkRemoveMode = (remove: boolean) =>
  trigger(BINDING_GROUP, "SetEditNetworkRemoveMode", remove);

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetEditNetworkLayout = (x: number, y: number) =>
  trigger(BINDING_GROUP, "SetEditNetworkLayout", Math.round(x), Math.round(y));
