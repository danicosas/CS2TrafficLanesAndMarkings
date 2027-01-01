using System;
using Game.Input;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// The key that switches a TLM tool between the surface and the underground view
    /// (<see cref="TLMSetting.ToggleUndergroundView"/>). Its default, Page Down, is the key the game
    /// goes underground with: "Change Elevation", Page Down and Page Up. Where a key is the game's as
    /// well as a mod's the game keeps it from the mod (InputConflictResolution.ResolveConflicts), so
    /// while a tool is open and the two share a key, the game's action is held back, as the marking
    /// tool holds back the camera zoom, and this class answers to the game's keys itself: one goes
    /// underground, the other back up. With any other key the game's own pair works next to it,
    /// through the underground button of the game's toolbar.
    /// </summary>
    internal sealed class UndergroundViewKey : IDisposable
    {
        private const string kGameAction = "Change Elevation";

        private readonly ProxyAction _key;
        private readonly ProxyAction _gameKeys;
        private readonly InputBarrier _gameKeysBarrier;
        private bool _shared;
        private int _version = -1;

        /// <summary>The key as the player reads it, such as "Page Down"; empty when it has
        /// none.</summary>
        public string Text { get; private set; } = "";

        public UndergroundViewKey()
        {
            if (Mod.Settings != null) _key = Mod.Settings.GetAction(TLMSetting.ToggleUndergroundView);
            if (_key == null || InputManager.instance == null) return;
            if (InputManager.instance.TryFindAction(InputManager.kShortcutsMap, kGameAction, out _gameKeys))
                _gameKeysBarrier = _gameKeys.CreateBarrier(nameof(UndergroundViewKey));
            else
                Mod.log.Warn($"UndergroundViewKey: the game has no action '{kGameAction}'");
        }

        /// <summary>Every frame of an open tool: the view the keys ask for, given the one that
        /// is on.</summary>
        public bool Update(bool underground)
        {
            if (_key == null) return underground;
            ReadBindings();
            _key.shouldBeEnabled = true;
            // The same action has the gamepad's elevation controls.
            if (_gameKeysBarrier != null) _gameKeysBarrier.blocked = _shared && InputManager.instance.activeControlScheme == InputManager.ControlScheme.KeyboardAndMouse;

            if (_key.WasPerformedThisFrame()) return !underground;
            if (!_shared || InputManager.instance.hasInputFieldFocus) return underground;
            if (WasGameKeyPressed(ActionComponent.Positive)) return false;
            return underground || WasGameKeyPressed(ActionComponent.Negative);
        }

        /// <summary>The tool closes: the game has its keys back.</summary>
        public void Release()
        {
            if (_key != null) _key.shouldBeEnabled = false;
            if (_gameKeysBarrier != null) _gameKeysBarrier.blocked = false;
        }

        public void Dispose()
        {
            Release();
            _gameKeysBarrier?.Dispose();
        }

        // The player can change either key in the options while a tool is open.
        private void ReadBindings()
        {
            int version = InputManager.instance.actionVersion;
            if (version == _version) return;
            _version = version;
            _shared = _gameKeys != null
                && InputManager.HasConflicts(_gameKeys, _key, InputManager.DeviceType.Keyboard, InputManager.DeviceType.Keyboard);
            Text = KeyNames.Of(_key);
        }

        private bool WasGameKeyPressed(ActionComponent side)
        {
            if (!_gameKeys.TryGetComposite(InputManager.DeviceType.Keyboard, out ProxyComposite keys)
                || !keys.TryGetBinding(side, out ProxyBinding binding) || !binding.isSet) return false;
            if (!(InputSystem.FindControl(binding.path) is ButtonControl key) || !key.wasPressedThisFrame) return false;
            foreach (ProxyModifier modifier in binding.modifiers)
            {
                if (!(InputSystem.FindControl(modifier.m_Path) is ButtonControl held) || !held.isPressed) return false;
            }
            return true;
        }
    }
}
