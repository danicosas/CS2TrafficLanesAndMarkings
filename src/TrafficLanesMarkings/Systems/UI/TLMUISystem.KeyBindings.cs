using System;
using System.Collections.Generic;
using Game.Input;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>The key that is bound to one of TLM's actions now: <c>action</c> is its name in
    /// TLMSetting, <c>keys</c> the text, empty when it has none.</summary>
    public class KeyBindingVM
    {
        public string action = "";
        public string keys = "";
    }

    // The keys of TLM's actions as the player has them, for every text that names one: a hint,
    // tooltip or guide says {key:ActionName} (i18n/useTranslate.ts). Read from the game's input
    // system, which has a new version number after every change of a key.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<KeyBindingVM[]> _keyBindings;
        private int _keyVersion = -1;
        private string _keyLayout;

        private void CreateKeyBindingBindings()
        {
            _keyBindings = CreateBinding("GetKeyBindings", Array.Empty<KeyBindingVM>());
        }

        private void RefreshKeyBindings()
        {
            InputManager input = InputManager.instance;
            if (input == null || Mod.Settings == null) return;
            // The names of the keys follow the keyboard layout.
            string layout = Keyboard.current?.keyboardLayout;
            if (input.actionVersion == _keyVersion && layout == _keyLayout) return;
            _keyVersion = input.actionVersion;
            _keyLayout = layout;

            var keys = new List<KeyBindingVM>();
            foreach (ProxyAction action in Mod.Settings.GetActions())
                keys.Add(new KeyBindingVM { action = action.name, keys = KeyNames.Of(action) });
            if (!IsSame(keys, _keyBindings.Value)) _keyBindings.Value = keys.ToArray();
        }

        private static bool IsSame(List<KeyBindingVM> keys, KeyBindingVM[] shown)
        {
            if (shown == null || shown.Length != keys.Count) return false;
            for (int i = 0; i < shown.Length; i++)
                if (shown[i].action != keys[i].action || shown[i].keys != keys[i].keys) return false;
            return true;
        }
    }
}
