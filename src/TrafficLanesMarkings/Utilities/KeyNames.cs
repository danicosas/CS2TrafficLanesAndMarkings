using System.Text;
using Game.Input;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>A key the player bound, as it is written in the tools' texts: "Ctrl+Shift+T".</summary>
    public static class KeyNames
    {
        /// <summary>The first key of the action on the keyboard; empty when it has none.</summary>
        public static string Of(ProxyAction action)
        {
            if (action == null) return "";
            foreach (ProxyBinding binding in action.bindings)
            {
                if (binding.isKeyboard && binding.isSet) return Of(binding);
            }
            return "";
        }

        private static string Of(ProxyBinding binding)
        {
            bool ctrl = false, shift = false, alt = false;
            foreach (ProxyModifier modifier in binding.modifiers)
            {
                ctrl |= modifier.m_Path == InputManager.kCtrlName;
                shift |= modifier.m_Path == InputManager.kShiftName;
                alt |= modifier.m_Path == InputManager.kAltName;
            }
            var text = new StringBuilder();
            if (ctrl) text.Append("Ctrl+");
            if (shift) text.Append("Shift+");
            if (alt) text.Append("Alt+");
            return text.Append(KeyName(binding.path)).ToString();
        }

        /// <summary>A key with a sign of its own is named by what is printed on it, which depends on
        /// the player's keyboard; the game's options page decides the same way
        /// (<see cref="ControlPath.NeedLocalName"/>).</summary>
        private static string KeyName(string path)
        {
            string name = InputSystem.FindControl(path) is KeyControl key && key.device is Keyboard keyboard
                          && ControlPath.NeedLocalName(keyboard, key) && !string.IsNullOrEmpty(key.displayName)
                ? key.displayName
                : ControlPath.ToHumanReadablePath(path);
            return name.Length == 1 ? name.ToUpperInvariant() : name;
        }
    }
}
