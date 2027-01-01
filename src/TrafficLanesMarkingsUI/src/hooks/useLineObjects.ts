import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

// Lines of objects: props, trees, decals and networks along a line. Mirrors
// TLMUISystem.LineObjects.cs. Which object a line has and how its objects stand is part of the
// line's look (hooks/useLineLooks.ts): the word "model" and those of mods/line-objects.tsx.

// MarkingStyle values.
export const STYLE_PROPS = 24;
export const STYLE_TREES = 25;
export const STYLE_DECALS = 26;
export const STYLE_NETWORK = 27;

export const isObjectStyle = (style: number): boolean => style >= STYLE_PROPS && style <= STYLE_NETWORK;

export interface LineObjectVM {
  id: number;
  name: string;
  icon: string;
  key: string;          // its name in a look text
  colours: number;      // how many it comes in, 0: no choice
  ownColour: boolean;   // it can have a colour of the player's
  width: number;        // its own size in metres: across, up and along the line
  height: number;
  length: number;
}

interface LineObjectListVM {
  style: number;
  objects: LineObjectVM[];
}

const NO_LISTS: LineObjectListVM[] = [];
const NO_OBJECTS: LineObjectVM[] = [];

const OBJECTS_BINDING = bindValue<LineObjectListVM[]>(BINDING_GROUP, "GetLineObjects", NO_LISTS);

// The objects a line of this style can have, and whether an object is in the list of any style.
// Empty until cmdLoadLineObjects was sent.
export const useLineObjects = (style: number) => {
  const sent = useValue(OBJECTS_BINDING);
  const lists = Array.isArray(sent) ? sent : NO_LISTS;
  return {
    loaded: lists.length > 0,
    objects: lists.find((list) => list.style === style)?.objects ?? NO_OBJECTS,
    isInstalled: (key: string) => lists.some((list) => list.objects.some((object) => object.key === key)),
  };
};

// Has C# read the lists; it does so once, and again when something was installed since.
export const cmdLoadLineObjects = () => {
  trigger(BINDING_GROUP, "LoadLineObjects");
};
