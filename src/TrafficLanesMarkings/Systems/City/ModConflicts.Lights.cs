using System;
using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Systems.Tool;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Mods that run the traffic lights, and the player's choice about them
    /// (<see cref="TLMSetting.OtherModLights"/>). Unlike with the lanes, both can run: TLM
    /// replaces no traffic light system, its programs write the signals after whoever else did.
    /// So nothing has to be settled while the mods load. Which of them run is looked up once, when
    /// all have loaded; the choice is followed from then on, whenever the player changes it, and
    /// needs no restart. "TLM runs them", and the way back, are in ModConflicts.LightsTakeover.cs.
    /// </summary>
    public static partial class ModConflicts
    {
        private static readonly List<KeyValuePair<KnownMod, ExecutableAsset>> s_LightMods = new List<KeyValuePair<KnownMod, ExecutableAsset>>();
        private static bool s_LightsSettled;
        private static bool s_LightsFailed;
        // The choice that is in force. AskMe: none yet, both run.
        private static TLMSetting.OtherModLightsEnum s_LightsInForce = TLMSetting.OtherModLightsEnum.AskMe;

        private static TLMSetting.OtherModLightsEnum LightsChoice => Mod.Settings?.OtherModLights ?? TLMSetting.OtherModLightsEnum.AskMe;

        /// <summary>Finds the light mods that run, and asks the player if that is the choice. Once
        /// per session.</summary>
        private static void SettleLights()
        {
            if (s_LightsSettled) return;
            s_LightsSettled = true;
            try
            {
                foreach (var mod in s_LightMods)
                {
                    if (RunsLights(mod.Key, mod.Value)) s_RunningLightMods.Add(mod);
                    else log.Info($"mod check: '{mod.Key.title}' is installed but its traffic lights are not running");
                }
                if (s_RunningLightMods.Count == 0) return;
                string name = LightModNames();
                log.Info($"mod check: {name} runs traffic lights. The player's choice: {LightsChoice}");
                if (LightsChoice == TLMSetting.OtherModLightsEnum.AskMe) AskLights(name);
            }
            catch (Exception e)
            {
                // Kept in here: the watchdog over the lanes must not stop because of it.
                s_LightsFailed = true;
                log.Error(e, "mod check: the choice for the traffic lights failed, both mods keep running");
            }
        }

        /// <summary>Every look of the watchdog, at the start of a frame: carries out the choice
        /// when it is another than the one in force, from the dialog or the options, and has
        /// every junction with lights set up again once. Going back to "Ask me" changes nothing
        /// before the next start of the game, which asks.</summary>
        private static void FollowLightsChoice()
        {
            if (s_LightsFailed || s_RunningLightMods.Count == 0) return;
            try
            {
                TLMSetting.OtherModLightsEnum choice = LightsChoice;
                if (choice != s_LightsInForce && choice != TLMSetting.OtherModLightsEnum.AskMe)
                {
                    s_LightsInForce = choice;
                    if (choice == TLMSetting.OtherModLightsEnum.TLM) TakeOverLights();
                    else if (s_LightsTaken) HandBackLights();
                    if (choice == TLMSetting.OtherModLightsEnum.OtherMod) StandDownLights(LightModNames());
                    else StandUpLights();
                    s_RebuildLights = true;
                }
                if (s_LightsTaken) KeepLights();
                if (s_LightsInForce != TLMSetting.OtherModLightsEnum.AskMe) RebuildLightsOnce();
            }
            catch (Exception e)
            {
                // Kept in here, as in SettleLights. Once: it would come back every frame.
                s_LightsFailed = true;
                log.Error(e, "mod check: changing who runs the traffic lights failed");
            }
        }

        /// <summary>False only when the mod did not load, or its light systems were found and are
        /// all off (switched off in its own options). One that is not found proves nothing.</summary>
        private static bool RunsLights(KnownMod known, ExecutableAsset asset)
        {
            if (!asset.isLoaded) return false;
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

        /// <summary>True while TLM's manual and timed lights are stood down for another mod: from
        /// <see cref="StandDownLights"/> to <see cref="StandUpLights"/>, the only two that block and
        /// unblock their tools.</summary>
        public static bool ProgramsStoodDown => IsToolBlocked(TimedTrafficLightToolSystem.kToolKey);

        /// <summary>TLM's manual and timed lights do nothing while this is the choice. The programs
        /// stay in the city, and the traffic lights on the posts go back to what the game gave them
        /// (SignalHeadSystem goes by TrafficLightProgramSystem being on). Toggle Traffic Lights (it
        /// only decides whether a junction has lights) and turn on red (it only eases a red the other
        /// mod has set) keep working. <see cref="ProgramsStoodDown"/> says so to everyone else: the lane
        /// system (no lights on the crossings of a level crossing) and the tools.</summary>
        private static void StandDownLights(string name)
        {
            Block(new[] { ManualTrafficLightToolSystem.kToolKey, TimedTrafficLightToolSystem.kToolKey });
            var programs = s_World?.GetExistingSystemManaged<TrafficLightProgramSystem>();
            if (programs == null) return;
            programs.Enabled = false;
            log.Info($"[TLM] User selected that {name} runs the traffic lights: stood down TLM's own system {programs.GetType().FullName}.");
        }

        /// <summary>TLM's manual and timed lights work again after <see cref="StandDownLights"/>.</summary>
        private static void StandUpLights()
        {
            if (!IsToolBlocked(ManualTrafficLightToolSystem.kToolKey)) return;
            Unblock(new[] { ManualTrafficLightToolSystem.kToolKey, TimedTrafficLightToolSystem.kToolKey });
            var programs = s_World.GetExistingSystemManaged<TrafficLightProgramSystem>();
            if (programs == null) return;
            programs.Enabled = true;
            log.Info($"[TLM] User selected {LightsChoice} for the traffic lights: switched TLM's own system {programs.GetType().FullName} on again.");
        }

        private static void AskLights(string name)
        {
            var text = new List<string> { "Lights.When", "Lights.Body", "Lights.IfMod", "Lights.IfTlm", "Lights.IfBoth", "Lights.Where" };
            s_Choices.Enqueue(new ChoiceDialog
            {
                title = Lookup("Lights.Title"),
                message = string.Join("\n\n", text.ConvertAll(key => Lookup(key).Replace("{MOD}", Escape(name)))),
                keep = Lookup("Lights.Button.Keep").Replace("{MOD}", name),
                other = Lookup("Lights.Button.Tlm"),
                third = Lookup("Lights.Button.Both"),
                answer = OnLightsChoice,
            });
        }

        // Carried out by the watchdog's next look, at the start of a frame: a click comes in the
        // middle of one.
        private static void OnLightsChoice(int button)
        {
            Mod.Settings.OtherModLights = button == kKeepButton ? TLMSetting.OtherModLightsEnum.OtherMod
                : button == kOtherButton ? TLMSetting.OtherModLightsEnum.TLM : TLMSetting.OtherModLightsEnum.Both;
            Mod.Settings.Apply();
            log.Info($"mod check: the player chose {Mod.Settings.OtherModLights} for the traffic lights");
        }
    }
}
