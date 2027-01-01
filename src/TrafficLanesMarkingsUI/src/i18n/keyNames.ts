// The keys the player has bound to TLM's actions (KeyBindingVM, TLMUISystem.KeyBindings.cs),
// for the texts that name one: {key:ActionName}, with the names of the actions in TLMSetting.
// C# pushes them anew when the player changes a key.

import { useMemo } from "react";
import { bindValue, useValue } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";

interface KeyBindingVM {
  action: string;
  keys: string; // "Ctrl+Shift+T"; empty for an action without a key
}

const NO_KEYS: KeyBindingVM[] = [];
const KEYS_BINDING = bindValue<KeyBindingVM[]>(BINDING_GROUP, "GetKeyBindings", NO_KEYS);

export type KeyNames = Record<string, string>;

export const useKeyNames = (): KeyNames => {
  const bindings = useValue(KEYS_BINDING);
  return useMemo(() => {
    const names: KeyNames = {};
    for (const binding of bindings ?? NO_KEYS) names[binding.action] = binding.keys;
    return names;
  }, [bindings]);
};
