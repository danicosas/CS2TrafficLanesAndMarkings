import { bindValue, trigger, useValue } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// Raised islands: a kind of area fill (FILL_KIND.Island) that stands on the road and closes the
// lanes it lies on. The C# side is TLMUISystem.MarkingIslands.cs.

// Mirrors C# IslandSurface: what lies on top. The names are the island.surface.* strings.
export const ISLAND_SURFACES = [0, 1, 2, 3, 4] as const;

// The next areas closed become islands with this surface, until a fill style or a template is
// picked.
export const cmdSetCurrentIsland = (surface: number) => {
  trigger(BINDING_GROUP, "SetCurrentIsland", surface);
};

export const cmdSetAreaIslandSurface = (areaIndex: number, surface: number) => {
  trigger(BINDING_GROUP, "SetAreaIslandSurface", areaIndex, surface);
};

// The lengths go to C# in centimetres.
export const cmdSetAreaIslandHeight = (areaIndex: number, centimetres: number) => {
  trigger(BINDING_GROUP, "SetAreaIslandHeight", areaIndex, centimetres);
};

export const cmdSetAreaKerbWidth = (areaIndex: number, centimetres: number) => {
  trigger(BINDING_GROUP, "SetAreaKerbWidth", areaIndex, centimetres);
};

export const cmdSetAreaCornerRadius = (areaIndex: number, centimetres: number) => {
  trigger(BINDING_GROUP, "SetAreaCornerRadius", areaIndex, centimetres);
};

// The names of lanes and roads in the open tool's message, for its {detail}; "" for none.
const DETAIL_BINDING = bindValue<string>(BINDING_GROUP, "GetMessageDetail", "");

export const useMessageDetail = (): string => useValue(DETAIL_BINDING) ?? "";
