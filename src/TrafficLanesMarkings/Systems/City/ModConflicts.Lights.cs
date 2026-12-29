using System;
using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.SceneFlow;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Systems.Tool;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Mods that run the traffic lights, and the player's choice about them
    /// (<see cref="TLMSetting.OtherModLights"/>). Unlike with the lanes, both can run: TLM
    /// replaces no traffic light system, its programs write the signals after whoever else did.
    /// So nothing has to be settled while the mods load. It is done once, when all of them have.
    ///
    /// TLM does not take the lights over from the known mods. Both rewrite the private query of the
    /// game's TrafficLightSystem so that it skips every junction set up in the mod (Traffic Lights
    /// Enhancement: Mod.cs:70-73, Traffic Manager: Mod.cs:73-96). With the mod's systems off,
    /// nothing would run the lights there, even with the game's own switched back on.
    /// </summary>
    public static partial class ModConflicts
    {
        private static readonly List<KeyValuePair<KnownMod, ExecutableAsset>> s_LightMods = new List<KeyValuePair<KnownMod, ExecutableAsset>>();
        private static bool s_LightsSettled;

        private static TLMSetting.OtherModLightsEnum LightsChoice => Mod.Settings?.OtherModLights ?? TLMSetting.OtherModLightsEnum.AskMe;

        /// <summary>Carries out the player's choice, or asks for it. Once per session.</summary>
        private static void SettleLights()
        {
            if (s_LightsSettled) return;
            s_LightsSettled = true;
            try
            {
                var names = new List<string>();
                foreach (var mod in s_LightMods)
                {
                    if (RunsLights(mod.Key, mod.Value)) names.Add(DisplayName(mod.Value));
                    else log.Info($"mod check: '{mod.Key.title}' is installed but its traffic lights are not running");
                }
                if (names.Count == 0) return;
                string name = string.Join(" + ", names);
                log.Info($"mod check: {name} runs traffic lights. The player's choice: {LightsChoice}");
                switch (LightsChoice)
                {
                    case TLMSetting.OtherModLightsEnum.OtherMod:
                        StandDownLights(name);
                        break;
                    case TLMSetting.OtherModLightsEnum.Both:
                        break;
                    default:
                        // "TLM runs them" cannot be done with these mods; the question says why.
                        AskLights(name);
                        break;
                }
            }
            catch (Exception e)
            {
                // Kept in here: the watchdog over the lanes must not stop because of it.
                log.Error(e, "mod check: the choice for the traffic lights failed, both mods keep running");
            }
        }

        /// <summary>False only when the mod did not load, or its light systems were found and are
        /// all off (switched off in its own options). One that is not found proves nothing.</summary>
        private static bool RunsLights(KnownMod known, ExecutableAsset asset)
        {
            if (!asset.isLoaded) return false;
            if (known.lightSystems == null) return true;
            bool found = false;
            foreach (string typeName in known.lightSystems)
            {
                Type type = asset.assembly.GetType(typeName, false);
                ComponentSystemBase system = type != null ? s_World.GetExistingSystemManaged(type) : null;
                if (system == null) continue;
                if (system.Enabled) return true;
                found = true;
            }
            return !found;
        }

        /// <summary>TLM's manual and timed lights do nothing for this session. The programs stay
        /// in the city. Toggle Traffic Lights (it only decides whether a junction has lights) and
        /// turn on red (it only eases a red the other mod has set) keep working.</summary>
        private static void StandDownLights(string name)
        {
            Block(new[] { ManualTrafficLightToolSystem.kToolKey, TimedTrafficLightToolSystem.kToolKey });
            var programs = s_World?.GetExistingSystemManaged<TrafficLightProgramSystem>();
            if (programs == null) return;
            programs.Enabled = false;
            log.Info($"[TLM] User selected that {name} runs the traffic lights: stood down TLM's own system {programs.GetType().FullName}.");
        }

        private static void AskLights(string name)
        {
            var text = new List<string> { "Lights.When", "Lights.Body", "Lights.IfMod", "Lights.IfBoth", "Lights.NoTlm", "Where" };
            s_Choices.Enqueue(new ChoiceDialog
            {
                title = Lookup("Lights.Title"),
                message = string.Join("\n\n", text.ConvertAll(key => Lookup(key).Replace("{MOD}", Escape(name)))),
                keep = Lookup("Lights.Button.Keep").Replace("{MOD}", name),
                other = Lookup("Lights.Button.Both"),
                answer = button => OnLightsChoice(button, name),
            });
        }

        // Both answers can be carried out at once: no lane or road has to be built again.
        private static void OnLightsChoice(int button, string name)
        {
            Mod.Settings.OtherModLights = button == kKeepButton ? TLMSetting.OtherModLightsEnum.OtherMod : TLMSetting.OtherModLightsEnum.Both;
            Mod.Settings.Apply();
            log.Info($"mod check: the player chose {Mod.Settings.OtherModLights} for the traffic lights");
            if (button == kKeepButton) StandDownLights(name);
        }
    }
}
