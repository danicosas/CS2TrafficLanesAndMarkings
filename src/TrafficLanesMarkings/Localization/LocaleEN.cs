using System.Collections.Generic;
using Colossal;

namespace TrafficLanesMarkings.Localization
{
    public class LocaleEN : IDictionarySource
    {
        private readonly TLMSetting _setting;
        public LocaleEN(TLMSetting setting) { _setting = setting; }

        /// <summary>The id of a text of the messages about other mods (ModConflicts.Messages.cs).</summary>
        public static string OtherModsId(string name) => $"TrafficLanesMarkings.OtherMods[{name}]";

        /// <summary>The id of a text of the notice about dropped settings (DroppedSettings.cs).</summary>
        public static string DroppedId(string name) => $"TrafficLanesMarkings.Dropped[{name}]";

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { _setting.GetSettingsLocaleID(), "Traffic, Lanes & Markings" },
                { _setting.GetOptionTabLocaleID(TLMSetting.kSection), "Main" },

                { _setting.GetOptionGroupLocaleID(TLMSetting.kEdgeGroup), "Curb-side edge line" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kParkingGroup), "Parallel parking markings" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kAutoMarkingsGroup), "Markings from traffic rules" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.AutoMarkingsEnabled)), "Paint markings from traffic rules" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.AutoMarkingsEnabled)),
                    "Paints what the traffic rules call for where the game paints nothing: a stop line across a lane that has to stop at a stop sign or traffic lights, shark teeth across one that has to give way, and a solid line before the junction between lanes that may not change lane inside it (only where a city policy allows that elsewhere). Parallel parking lines are left out on a road side where parking is banned. Junctions set to manual in the marking editor, and junctions that already had hand-drawn markings, get none of the painted items; hand-drawn lines always win. Off: the markings are drawn as before. Applies at once." },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentGroup), "Marking editor — segment splitting" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentDevGroup), "Segment splitting — fine tuning" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kInterfaceGroup), "Interface" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kMaintenanceGroup), "Maintenance" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kKeybindGroup), "Tools and keybinds" },

                { _setting.GetOptionGroupLocaleID(TLMSetting.kOverlayGroup), "Overlays" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kOtherModsGroup), "Other mods" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLanes)), "When another mod builds the lanes" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLanes)),
                    "Only one mod can build the game's traffic lanes. This decides who does it when another mod, such as Traffic, wants to as well. Ask me: the other mod builds them for now, and a message lets you choose. The other mod builds them: Lane Connectors, Lane Arrows, Priority Signs and Speed Limits are off in Traffic, Lanes & Markings, and so are its U-turn, lane changing and turn on red rules; markings and everything else keep working. Traffic, Lanes & Markings builds them: the other mod's lane builder is switched off, so its lane tools and the lane rules made with it do nothing. Takes effect the next time you start the game. Without such a mod this option changes nothing." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.AskMe), "Ask me" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.OtherMod), "The other mod builds them (TLM does markings only)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.TLM), "TLM builds them" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLights)), "When another mod runs the traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLights)),
                    "Decides who runs the traffic lights when another mod, such as Traffic Lights Enhancement, Traffic Manager or Traffic Light Manager, does it as well. Ask me: both run for now, and a message lets you choose. The other mod runs them: Manual and Timed Traffic Lights are off in Traffic, Lanes & Markings; what you set up with them stays saved, and Toggle Traffic Lights and turn on red keep working. TLM runs them: the other mod's traffic lights and its light tool are switched off. Junctions set up in it go back to the game's normal lights, and Manual and Timed Traffic Lights work on them; what you set up in the other mod stays saved in the city but does nothing. Run both: both mods run and you are not asked. Takes effect the next time you start the game. Without such a mod this option changes nothing." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.AskMe), "Ask me" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.OtherMod), "The other mod runs them (TLM's light tools off)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.TLM), "TLM runs them" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.Both), "Run both" },

                // The messages about other mods. {NAME} and {MOD}: the mod it is about ({MOD}
                // reads "the other mod" when TLM could not tell which); {BUILDER}: the mod that
                // does, or did, the job; {PART}: one of the Part texts; {LIST}: mod names.
                { OtherModsId("Title.Disabled"), "TLM WAS EXTERNALLY DISABLED" },
                { OtherModsId("Title.Patched"), "ANOTHER MOD CHANGES HOW TLM WORKS" },
                { OtherModsId("Title.SameJob"), "ANOTHER MOD DOES THE SAME JOB AS TLM" },
                { OtherModsId("Part.Lanes"), "lane system" },
                { OtherModsId("Part.Routes"), "route system" },
                { OtherModsId("Part.Markings"), "road marking system" },
                { OtherModsId("NoName"), "TLM could not tell which one" },
                { OtherModsId("OtherMod"), "the other mod" },
                { OtherModsId("Body.DisabledLikely"), "TLM's {PART} was turned off behind the scenes, and not by TLM. Most likely it was {NAME}, another installed mod that does the same job; TLM cannot know for certain. TLM is not broken, it was switched off from outside." },
                { OtherModsId("Body.DisabledUnknown"), "Another installed mod turned off TLM's {PART} behind the scenes without telling you, and TLM could not tell which mod it was. TLM is not broken, it was switched off from outside." },
                { OtherModsId("Body.Lookalikes"), "Installed mods with a part that looks like TLM's {PART}, which does not prove anything: {LIST}." },
                { OtherModsId("Body.GameBack"), "Another installed mod switched the game's own {PART} back on next to TLM's, and TLM could not tell which mod it was. Only one of the two can run: both at once can crash the game." },
                { OtherModsId("Body.SecondBuilder"), "Another installed mod ({NAME}) runs its own {PART} next to TLM's. Only one of the two can run: both at once can crash the game. TLM is not broken." },
                { OtherModsId("Body.Patched"), "Another installed mod ({NAME}) has changed TLM's {PART} from the inside and can stop it from working, without telling you. TLM is not broken." },
                { OtherModsId("Body.Left"), "Another installed mod ({NAME}) does the same job as TLM's {PART}, and only one mod can do it. TLM is not broken: it left the job to {MOD} when the game started." },
                { OtherModsId("Now.Mod"), "For this session {BUILDER} does the job, and TLM's {PART} is off." },
                { OtherModsId("Now.Game"), "For this session the game's own {PART} does the job, and TLM's is off." },
                { OtherModsId("Now.Tlm"), "TLM found no other mod doing the job right now, so TLM's own {PART} is on and does it for this session." },
                { OtherModsId("Done.SwitchedOn"), "As you chose in the options, TLM switched its own {PART} back on." },
                { OtherModsId("Done.GameOff"), "TLM switched the game's own off again, so TLM's does the job." },
                { OtherModsId("Done.StoodDown"), "As you chose in the options, TLM's own {PART} does the job, and that of {BUILDER} was switched off for this session." },
                { OtherModsId("Done.Unpatched"), "TLM took that change out again for this session." },
                { OtherModsId("Done.PatchLeft"), "TLM could not take that change out. If new roads get no lanes, remove {MOD} and restart the game." },
                { OtherModsId("Lost.Tlm.Lanes"), "If you keep {MOD}, these do not work in TLM: Lane Connectors, Lane Arrows, Priority Signs, Speed Limits, and the U-turn, lane changing and turn on red rules and policies. Still working: the marking editor and every marking feature, traffic lights (toggle, manual and timed), parking restrictions, vehicle restrictions, pedestrian crossings and City settings." },
                { OtherModsId("Lost.Tlm.Routes"), "If you keep {MOD}, Vehicle Restrictions and the bus lane policy do not work in TLM. Everything else keeps working." },
                { OtherModsId("Lost.Tlm.Markings"), "The marking editor is off until the game is restarted." },
                { OtherModsId("Lost.IfTlm.Lanes"), "If TLM takes over, the lane tools of {MOD} and the lane rules made with it do not work." },
                { OtherModsId("Lost.IfTlm.Routes"), "If TLM takes over, the route system of {MOD} and what it does for vehicles do not work." },
                { OtherModsId("Lost.Other"), "The lane tools of {BUILDER} and the lane rules made with it do not work this session." },
                { OtherModsId("When.Tlm"), "RESTART NEEDED: if you let TLM take over, restart the game. Until the restart nothing changes." },
                { OtherModsId("When.Keep"), "TLM keeps doing the job until you close the game. Keeping {MOD} takes effect the next time you start it." },
                { OtherModsId("Where"), "You can change this choice in Options > Traffic, Lanes & Markings > Other mods; a change there counts from the next start of the game." },
                { OtherModsId("Button.Keep.Lanes"), "Keep {MOD} (TLM markings only)" },
                { OtherModsId("Button.Keep.Routes"), "Keep {MOD} (no vehicle restrictions in TLM)" },
                { OtherModsId("Button.Tlm"), "Let TLM take over" },
                { OtherModsId("Button.Tlm.Restart"), "Let TLM take over (needs a restart)" },
                { OtherModsId("TownRoadLane.Title"), "Traffic, Lanes & Markings: Town Road Lane is installed" },
                { OtherModsId("TownRoadLane.Body"), "TLM does the job of Town Road Lane and has switched its marking system off for this session. The tools of Town Road Lane will not work. TLM does not take over markings you drew with it: draw those again in TLM. Please unsubscribe from Town Road Lane." },
                { OtherModsId("Lights.Title"), "ANOTHER MOD RUNS TRAFFIC LIGHTS TOO" },
                { OtherModsId("Lights.When"), "NO RESTART NEEDED: your answer counts right away." },
                { OtherModsId("Lights.Body"), "Another installed mod ({MOD}) runs its own traffic lights, and TLM has Manual and Timed Traffic Lights. Both can control the lights of the same junction. Until you choose, both run." },
                { OtherModsId("Lights.IfMod"), "If {MOD} runs them, Manual and Timed Traffic Lights are off in TLM. The lights you set up with them stay saved but do nothing. Toggle Traffic Lights, turn on red and the rest of TLM are not affected by this choice." },
                { OtherModsId("Lights.IfBoth"), "If you run both, no tool is switched off. Set up each junction in only one of the two mods, or its lights can go wrong." },
                { OtherModsId("Lights.IfTlm"), "If TLM runs them, the traffic lights and the light tool of {MOD} are switched off. The junctions you set up in it go back to the game's normal lights: those set-ups stay saved in the city but do nothing. TLM's Manual and Timed Traffic Lights work on these junctions." },
                { OtherModsId("Lights.Button.Keep"), "{MOD} runs them (TLM's light tools off)" },
                { OtherModsId("Lights.Button.Tlm"), "Let TLM run them" },
                { OtherModsId("Lights.Button.Both"), "Run both" },
                { OtherModsId("Lights.Failed.Title"), "TLM COULD NOT TAKE OVER THE TRAFFIC LIGHTS" },
                { OtherModsId("Lights.Failed.Body"), "You chose that TLM runs the traffic lights, but TLM does not know this version of {MOD} and could not take over from it. Nothing was switched off: both mods run. Set up each junction in only one of them, or its lights can go wrong. You can choose something else in Options > Traffic, Lanes & Markings > Other mods." },

                // The notice after a road change that made TLM drop settings. {LIST}: the
                // texts below it, one per kind; {COUNT}: how many of that kind.
                { DroppedId("Title"), "Road changed" },
                { DroppedId("Text"), "TLM settings removed: {LIST}" },
                { DroppedId("LaneConnector.One"), "{COUNT} lane connector" },
                { DroppedId("LaneConnector.More"), "{COUNT} lane connectors" },
                { DroppedId("LaneArrow.One"), "lane arrows of {COUNT} lane" },
                { DroppedId("LaneArrow.More"), "lane arrows of {COUNT} lanes" },
                { DroppedId("PrioritySign.One"), "{COUNT} priority sign" },
                { DroppedId("PrioritySign.More"), "{COUNT} priority signs" },
                { DroppedId("JunctionRule.One"), "junction restrictions of {COUNT} road" },
                { DroppedId("JunctionRule.More"), "junction restrictions of {COUNT} roads" },
                { DroppedId("TrafficLightProgram.One"), "{COUNT} traffic light program" },
                { DroppedId("TrafficLightProgram.More"), "{COUNT} traffic light programs" },
                { DroppedId("TrafficLightRoad.One"), "{COUNT} road in a traffic light program" },
                { DroppedId("TrafficLightRoad.More"), "{COUNT} roads in traffic light programs" },
                { DroppedId("LaneSpeedLimit.One"), "{COUNT} lane speed limit" },
                { DroppedId("LaneSpeedLimit.More"), "{COUNT} lane speed limits" },
                { DroppedId("VehicleRestriction.One"), "{COUNT} vehicle restriction" },
                { DroppedId("VehicleRestriction.More"), "{COUNT} vehicle restrictions" },
                { DroppedId("RoadLine.One"), "{COUNT} changed road line" },
                { DroppedId("RoadLine.More"), "{COUNT} changed road lines" },
                { DroppedId("RoadDrawing.One"), "{COUNT} drawn line or fill" },
                { DroppedId("RoadDrawing.More"), "{COUNT} drawn lines or fills" },
                { DroppedId("SpeedLimit.One"), "{COUNT} speed limit" },
                { DroppedId("SpeedLimit.More"), "{COUNT} speed limits" },
                { DroppedId("ParkingBan.One"), "parking ban on {COUNT} side of a road" },
                { DroppedId("ParkingBan.More"), "parking bans on {COUNT} sides of a road" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentJunctionRestrictions)), "Junction restrictions" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentJunctionRestrictions)),
                    "Keeps the junction restriction icons on the map whenever the TLM tool box is open, whichever tool is active. Only what you changed is shown (crossings, U-turns, lane changes, turn on red), and the icons cannot be clicked until the Junction Restrictions tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentLaneConnectors)), "Lane connectors" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentLaneConnectors)),
                    "Keeps the lane connections you made drawn on the map whenever the TLM tool box is open, whichever tool is active. They cannot be edited until the Lane Connectors tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateLaneConnectorTool)), "Activate lane connectors tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateLaneConnectorTool)),
                    "Toggles the Lane Connectors tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleLaneConnectorToolBinding)), "Toggle lane connectors tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleLaneConnectorToolBinding)),
                    "Activates or deactivates the Lane Connectors tool: select a junction, click an incoming lane, then click the outgoing lanes it may lead to. Default Ctrl+Shift+C. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.StayInLaneBinding)), "Stay in lane (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.StayInLaneBinding)),
                    "In the Lane Connectors tool, with a junction selected: connects every lane to the lane straight ahead, so vehicles cannot change lanes inside the junction. Press again to cycle: both directions, one direction, the other, no connectors. For junctions of up to four roads. Default Ctrl+S. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentPrioritySigns)), "Priority signs" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentPrioritySigns)),
                    "Keeps the priority, yield and stop signs you placed on the map whenever the TLM tool box is open, whichever tool is active. The icons cannot be clicked until the Priority Signs tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivatePrioritySignTool)), "Activate priority signs tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivatePrioritySignTool)),
                    "Toggles the Priority Signs tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.TogglePrioritySignToolBinding)), "Toggle priority signs tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.TogglePrioritySignToolBinding)),
                    "Activates or deactivates the Priority Signs tool: select a junction, then click the icon on each road entering it to cycle no sign, priority, yield, stop. Default Ctrl+Shift+P. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateLaneArrowTool)), "Activate lane arrows tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateLaneArrowTool)),
                    "Toggles the Lane Arrows tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleLaneArrowToolBinding)), "Toggle lane arrows tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleLaneArrowToolBinding)),
                    "Activates or deactivates the Lane Arrows tool: select a junction, then click the left, ahead and right buttons on each incoming lane. Default Ctrl+Shift+A. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.DedicatedTurningLanesBinding)), "Dedicated turning lanes (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.DedicatedTurningLanesBinding)),
                    "In the Lane Arrows tool, with a junction selected: gives every approach separate lanes for turning and for going straight on. Press again for the next layout; after the last one the junction goes back to the game's arrows. Alt+click a lane's button does the same for one approach. Default Ctrl+D. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateJunctionRestrictionTool)), "Activate junction restrictions tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateJunctionRestrictionTool)),
                    "Toggles the Junction Restrictions tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleJunctionRestrictionToolBinding)), "Toggle junction restrictions tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleJunctionRestrictionToolBinding)),
                    "Activates or deactivates the Junction Restrictions tool: select a junction, then click the icons on its approaches to switch pedestrian crossings, U-turns, lane changes and turn on red. Default Ctrl+Shift+J. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ResetSelectionBinding)), "Reset selection (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ResetSelectionBinding)),
                    "While a TLM tool has a junction selected, puts that junction back to what the game built: Junction Restrictions resets its crossings, Lane Connectors removes its connectors, Lane Arrows removes its arrows, Priority Signs removes its signs. In Speed Limits it picks \"road's own speed\". Default Delete. Only listens while such a tool is active." },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentSpeedLimits)), "Speed limits" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentSpeedLimits)),
                    "Keeps the speed limits you set on the map whenever the TLM tool box is open, whichever tool is active. The icons cannot be clicked until the Speed Limits tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateSpeedLimitTool)), "Activate speed limits tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateSpeedLimitTool)),
                    "Toggles the Speed Limits tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleSpeedLimitToolBinding)), "Toggle speed limits tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleSpeedLimitToolBinding)),
                    "Activates or deactivates the Speed Limits tool: pick a speed in its window, then click a road or track to set its limit. Default Ctrl+Shift+L. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitUpBinding)), "Speed limits: next higher speed (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitUpBinding)),
                    "In the Speed Limits tool: picks the next higher speed. Default =. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitDownBinding)), "Speed limits: next lower speed (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitDownBinding)),
                    "In the Speed Limits tool: picks the next lower speed. Default -. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedLimitUnlimitedBinding)), "Speed limits: no limit (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedLimitUnlimitedBinding)),
                    "In the Speed Limits tool: picks \"no limit\", so vehicles run at their own top speed. Default /. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SpeedUnitMph)), "Speeds in mph" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SpeedUnitMph)),
                    "The Speed Limits tool shows and picks speeds in miles per hour instead of kilometres per hour. Display only; the limits you have set do not change. The same switch is in the tool's window." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentParkingRestrictions)), "Parking restrictions" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentParkingRestrictions)),
                    "Keeps the roadside parking bans you set on the map whenever the TLM tool box is open, whichever tool is active. The icons cannot be clicked until the Parking Restrictions tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateParkingRestrictionTool)), "Activate parking restrictions tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateParkingRestrictionTool)),
                    "Toggles the Parking Restrictions tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleParkingRestrictionToolBinding)), "Toggle parking restrictions tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleParkingRestrictionToolBinding)),
                    "Activates or deactivates the Parking Restrictions tool: click a side of a road, or its icon, to ban roadside parking there or allow it again. Default Ctrl+Shift+K. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentVehicleRestrictions)), "Vehicle restrictions" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentVehicleRestrictions)),
                    "Keeps a marker on every road with vehicle restrictions whenever the TLM tool box is open, whichever tool is active. Open the Vehicle Restrictions tool to see and change them." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)), "Activate vehicle restrictions tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)),
                    "Toggles the Vehicle Restrictions tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)), "Toggle vehicle restrictions tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)),
                    "Activates or deactivates the Vehicle Restrictions tool: point at a road, then click a vehicle icon to ban that kind of vehicle from the lanes of that direction or allow it again. Default Ctrl+Shift+V. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)), "Manual and timed traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)),
                    "Keeps a marker on every junction under manual control or with a timed program whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateManualTrafficLightTool)), "Activate manual traffic lights tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateManualTrafficLightTool)),
                    "Toggles the Manual Traffic Lights tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleManualTrafficLightToolBinding)), "Toggle manual traffic lights tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleManualTrafficLightToolBinding)),
                    "Activates or deactivates the Manual Traffic Lights tool: click a junction with traffic lights, then click its lights to switch them between red and green. Default Ctrl+Shift+N. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTimedTrafficLightTool)), "Activate timed traffic lights tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTimedTrafficLightTool)),
                    "Toggles the Timed Traffic Lights tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTimedTrafficLightToolBinding)), "Toggle timed traffic lights tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTimedTrafficLightToolBinding)),
                    "Activates or deactivates the Timed Traffic Lights tool: click a junction with traffic lights and build a program of steps for it in the window that opens. Default Ctrl+Shift+G. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateAdjustRoadsTool)), "Activate adjust roads tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateAdjustRoadsTool)),
                    "Toggles the Adjust Roads tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleAdjustRoadsToolBinding)), "Toggle adjust roads tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleAdjustRoadsToolBinding)),
                    "Activates or deactivates the Adjust Roads tool: pick a route of roads, then apply or remove bundles of rules along it (priority route, high-priority road, roundabout) from its window. Default Ctrl+Shift+R. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateEditNetworkTool)), "Activate edit network tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateEditNetworkTool)),
                    "Toggles the Edit Network tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleEditNetworkToolBinding)), "Toggle edit network tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleEditNetworkToolBinding)),
                    "Activates or deactivates the Edit Network tool: point at a road and click to add a node there, which splits the road in two, or switch to Remove node to join two roads into one. Default Ctrl+Shift+E. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OverlayOpacity)), "Overlay opacity" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OverlayOpacity)),
                    "How solid the icons are that the tools draw over the map, such as the traffic light icons on junctions. Lower values let more of the city show through. Applies at once." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.IconSize)), "Icon size" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.IconSize)),
                    "Size of the icons the tools draw over the map. Bigger icons are easier to click; smaller ones cover less of the road." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)), "Remove all traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "Switches off the traffic lights at every junction of the loaded city. Level crossings keep their signals, because the game requires them. New junctions on large roads still get lights when they are built, unless the city's policy \"Automatically add traffic lights\" (City settings, Policies) is switched off; use the Toggle Traffic Lights tool to change individual junctions. Only available with a city loaded." },
                { _setting.GetOptionWarningLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "Remove the traffic lights from every junction in this city? This cannot be undone, other than by adding them back one junction at a time." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)), "Activate traffic light tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)),
                    "Toggles the Toggle Traffic Lights tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)), "Toggle traffic light tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)),
                    "Activates or deactivates the Toggle Traffic Lights tool: click a junction to add or remove its traffic lights. Default Ctrl+Shift+T. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineEnabled)), "Edge line on city roads" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineEnabled)),
                    "Adds the curb-side edge line to ordinary city roads (3 m car lanes), the way highway roads have it. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineStyle)), "Edge line style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineStyle)),
                    "The mesh style used for the automatic curb-side edge line only — lines drawn with the marking tool keep their own styles. \"G87\" options require the [G87] Road Markings mod; if it isn't installed they fall back to vanilla. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)), "Yellow left edge line (US)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)),
                    "In North American-theme cities, one-way and divided roads get a yellow line along the left (median-side) edge of the carriageway, the way US roads mark it — the white edge line stays on the curb side. European-theme cities are unaffected. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)), "Mark parallel parking zones" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)),
                    "Draws a line along parallel street-parking zones with a cross tick at each end of the block. Roads without a Parking Lane 2 sublane (oneway 3-lane, asymmetric variants) remain unmarked — same coverage as v1.1. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingLineStyle)), "Parking line style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingLineStyle)),
                    "The longitudinal line drawn along the parking zone. \"G87\" options require the [G87] Road Markings mod. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingEndStyle)), "Parking end-tick style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingEndStyle)),
                    "The short perpendicular tick at the start and end of a parking block. \"None\" disables the ticks. \"G87\" options require the [G87] Road Markings mod. Changes take effect after the game is restarted." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinLengthM)), "Minimum segment length (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinLengthM)),
                    "When drawn lines cross, they are split into segments (each can be hidden or restyled). Segments shorter than this merge into their neighbour. Lower = finer segments on densely packed markings; higher = fewer slivers from lines that merely graze each other. Default: 1.0 m. Applies to a junction the next time its lines are edited, and everywhere after reloading the save." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)), "Dead zone around anchor dots (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)),
                    "Crossings closer than this to a line's endpoint don't split the line. Lines that leave the same anchor dot overlap for the first metre or two — without the dead zone that overlap spawns phantom micro-segments. Lower = splits allowed closer to the dots; higher = calmer behaviour around anchors. Default: 2.0 m. Applies to a junction the next time its lines are edited, and everywhere after reloading the save." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)), "Minimum crossing angle (°)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)),
                    "Two lines meeting at less than this angle count as a graze, not a crossing — no split. At 0° every touch splits, and near-parallel lines can produce clusters of micro-segments. Default: 8°. Applies to a junction the next time its lines are edited, and everywhere after reloading the save." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentHitClusterM)), "Crossing cluster radius (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentHitClusterM)),
                    "A shallow crossing is reported as several near-identical intersection points; points within this radius collapse into a single split. Lower = more of those near-duplicates survive as separate splits. Default: 1.5 m. Applies to a junction the next time its lines are edited, and everywhere after reloading the save." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleToolboxBinding)), "Tool box" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleToolboxBinding)),
                    "Opens and closes the tool box, like the button in the top-left row." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateMarkingTool)), "Activate marking tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateMarkingTool)),
                    "Toggles the per-node marking customisation tool. Same as the keyboard shortcut below, but always works (button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleMarkingToolBinding)), "Toggle marking tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleMarkingToolBinding)),
                    "Activates or deactivates the per-node marking customisation tool. Default Ctrl+M. If the hotkey doesn't work (other mod intercepts), use the button above instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CycleMarkingStyleBinding)), "Cycle marking style (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CycleMarkingStyleBinding)),
                    "While the marking tool is active, cycles through Solid → Dashed → … The chosen style is used for the NEXT line you draw. Default Y. The colour of the endpoint dots reflects the current style." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EnterAreaModeBinding)), "Start area polygon (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EnterAreaModeBinding)),
                    "With a node selected, starts the polygon-area mode: click anchor dots to build a filled region. Press the same key again or Esc to cancel. Default A." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CycleAreaStyleBinding)), "Cycle area style (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CycleAreaStyleBinding)),
                    "While the marking tool is active, cycles the fill style for the NEXT area you close (Solid → Junction Box → White Stripes → Yellow Stripes → Green Bike → Red Bus → back). Default U. G87 styles fall back to Solid when G87 isn't installed." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CopyMarkingsBinding)), "Copy markings (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CopyMarkingsBinding)),
                    "In the marking tool, with a junction selected: copies its hand-drawn lines and fills, its moved dots, its \"vanilla markings\" switch and each road's crosswalk paint switch. With a road selected: copies its hand-drawn lines and fills, its moved dots, how each of the game's lines is drawn and its \"vanilla markings\" switch. The copy is kept until the game is closed; it is not saved with the city. Default Ctrl+C. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PasteMarkingsBinding)), "Paste markings (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PasteMarkingsBinding)),
                    "In the marking tool, with a junction selected: replaces its hand-drawn markings with the copied ones, road by road clockwise and dot by dot across each road, and sets its \"vanilla markings\" switch and each road's crosswalk paint switch to the copied ones. With a road selected: replaces its hand-drawn markings with a road's copied ones, dot by dot across the road and row by row along it, and sets how the game's lines are drawn and its \"vanilla markings\" switch. A junction's copy cannot be pasted on a road, nor a road's on a junction. A line or fill with no matching dot is skipped. A junction or road that already has markings asks for a second press. Default Ctrl+V. Only listens while that tool is active." },

                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolidThick), "White solid (thick)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed), "White dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid), "Yellow solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid_G87), "White solid (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed_G87), "White dashed (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid_G87), "Yellow solid (G87)" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashedDense), "White dashed (dense)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed), "White dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed), "Yellow dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid), "Yellow solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid_G87), "White solid (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed_G87), "White dashed (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid_G87), "Yellow solid (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed_G87), "Yellow dashed (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueSolid_G87), "Blue solid (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueDashed_G87), "Blue dashed (G87)" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.None), "None" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolidThick), "White solid (thick)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteTerminal_G87), "White terminal line (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.YellowTerminal_G87), "Yellow terminal line (G87)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.BlueSolid_G87), "Blue solid (G87)" },
            };
        }

        public void Unload() { }
    }
}
