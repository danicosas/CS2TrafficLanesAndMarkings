using System.Collections.Generic;
using Colossal;
using TrafficLanesMarkings.Systems.Infoviews;
using TrafficLanesMarkings.Systems.Prefabs;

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

        /// <summary>The id of a text of the confirmations of the city tools
        /// (TLMUISystem.CityTools.cs).</summary>
        public static string CityToolsId(string name) => $"TrafficLanesMarkings.CityTools[{name}]";

        /// <summary>The id of a text about raised islands: names of lanes, and the question before a
        /// lane loses its last way on (IslandLanes.cs).</summary>
        public static string IslandsId(string name) => $"TrafficLanesMarkings.Islands[{name}]";

        /// <summary>The ids under which the game looks up the name and the description of a road
        /// type with a turn lane (TurnLaneRoadSystem), by the game's road it is made from.</summary>
        private static string TurnLaneRoadName(string source) => $"Assets.NAME[{TurnLaneRoadSystem.kPrefix}{source}]";
        private static string TurnLaneRoadDescription(string source) => $"Assets.DESCRIPTION[{TurnLaneRoadSystem.kPrefix}{source}]";

        /// <summary>The ids under which the game's info view window looks up the name of a view, and the
        /// name, the hint and the gradient ends of a legend row (InfoviewPrefabSystem).</summary>
        private static string InfoviewName(string view) => $"Infoviews.INFOVIEW[{view}]";
        private static string InfoviewRowName(string row) => $"Infoviews.INFOMODE[{row}]";
        private static string InfoviewRowHint(string row) => $"Infoviews.INFOMODE_TOOLTIP[{row}]";
        private static string InfoviewGradientEnd(string end) => $"Infoviews.LABEL[{end}]";

        private static string WalkRow(int row)
        {
            int[] limits = InfoviewPrefabSystem.kWalkLimitsM;
            if (row == 0) return $"Up to {limits[0]} m on foot";
            return row < limits.Length ? $"{limits[row - 1]} to {limits[row]} m on foot" : $"Over {limits[limits.Length - 1]} m, or no way to walk";
        }

        private const string kWalkHint = "How far it is on foot from a building to the nearest stop, along sidewalks, paths and crosswalks. Every kind of public transport counts: bus, tram, train, metro, ship, ferry and aircraft, also a stop that no line uses yet. Taxi stands do not count.";

        private const string kTurnLaneRoad = " The lane in the middle is a turn lane for both directions: vehicles pull into it and wait there to turn across oncoming traffic, into side streets and driveways, while the traffic behind them drives on.";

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
                { _setting.GetOptionGroupLocaleID(TLMSetting.kRoadsGroup), "Roads" },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.TurnLaneRoadsEnabled)), "Roads with a turn lane" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.TurnLaneRoadsEnabled)),
                    "Adds two-, four- and six-lane roads with a turn lane in the middle to the road menu, each next to the road it is made from. Vehicles of both directions pull into that lane and wait there to turn into side streets and driveways. A stretch of road shorter than about 50 m between two junctions is too short for that; vehicles turn from the normal lanes there. When another mod builds the traffic lanes, the roads are there too, but vehicles use the middle lane as the game lets them: they may drive straight on in it, and still cross it directly into driveways. Off: the roads are not in the menu; those already in a city stay and keep working." },
                { InfoviewName(InfoviewPrefabSystem.kParking), "Parking" },
                { InfoviewRowName(InfoviewPrefabSystem.kParkingRoads), "Roadside parking" },
                { InfoviewRowHint(InfoviewPrefabSystem.kParkingRoads), "How full the parking spaces along each road are. Roads without parking stay grey, and roads where you banned parking have a colour of their own." },
                { InfoviewRowName(InfoviewPrefabSystem.kParkingBuildings), "Buildings with parking" },
                { InfoviewRowHint(InfoviewPrefabSystem.kParkingBuildings), "How full the parking lots and garages are, and the parking spaces on the grounds of other buildings. Only spaces for cars count, not those for a building's own service vehicles. Buildings without parking stay grey." },
                { InfoviewRowName(InfoviewPrefabSystem.kParkingBanned), "Parking banned" },
                { InfoviewRowHint(InfoviewPrefabSystem.kParkingBanned), "Roads on which you banned parking with the Parking Restrictions tool, on one side or on both." },
                { InfoviewGradientEnd(InfoviewPrefabSystem.kParkingFree), "Free" },
                { InfoviewGradientEnd(InfoviewPrefabSystem.kParkingFull), "Full" },
                { InfoviewName(InfoviewPrefabSystem.kTransit), "Transit access" },
                { InfoviewRowName(InfoviewPrefabSystem.WalkRowName(0)), WalkRow(0) },
                { InfoviewRowHint(InfoviewPrefabSystem.WalkRowName(0)), kWalkHint },
                { InfoviewRowName(InfoviewPrefabSystem.WalkRowName(1)), WalkRow(1) },
                { InfoviewRowHint(InfoviewPrefabSystem.WalkRowName(1)), kWalkHint },
                { InfoviewRowName(InfoviewPrefabSystem.WalkRowName(2)), WalkRow(2) },
                { InfoviewRowHint(InfoviewPrefabSystem.WalkRowName(2)), kWalkHint },
                { InfoviewRowName(InfoviewPrefabSystem.WalkRowName(3)), WalkRow(3) },
                { InfoviewRowHint(InfoviewPrefabSystem.WalkRowName(3)), kWalkHint },
                { InfoviewRowName(InfoviewPrefabSystem.WalkRowName(4)), WalkRow(4) },
                { InfoviewRowHint(InfoviewPrefabSystem.WalkRowName(4)), kWalkHint + " Buildings without any way to walk to a stop have this colour as well." },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kTrafficLightsGroup), "Traffic lights" },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SignalArrowsEnabled)), "Arrows on traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SignalArrowsEnabled)),
                    "The lamps of a traffic light show an arrow when all the lanes it is for go the same way: left, right, straight on, straight on or left, straight on or right, or a U-turn. The arrow follows the lanes by itself: change a lane connector or a lane arrow, or give a turn a light of its own in Manual or Timed Traffic Lights, and it changes with them. A light for lanes that go different ways stays round. Works on the game's own European and North American traffic lights, not on those of asset packs, and also when another mod runs the lights. Off: every light is round, as in the game. Applies at once." },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSignsGroup), "Road signs" },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.GuideSignsEnabled)), "Signs before highway exits" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.GuideSignsEnabled)),
                    "Puts up signs before every highway exit by itself. The boards show where the exit leads, what comes next along the highway, and an arrow for each lane, read from the lanes as they are connected: change a lane connector or a lane arrow and the sign follows. They hang from a gantry over wide highways and from a single post over narrow ones and ramps, and stand beside highways with traffic in both directions. Further ahead, another sign gives the distance to the exit, where the highway runs on far enough without another exit. A sign only stands where its posts are clear of every road: if they are not, it moves along the road, and it is left out where no place is free. To hide one sign or change its text, use the Signs page of the Road Dressing tool. Applies at once." },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ExitSignsEnabled)), "Signs at highway exits" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ExitSignsEnabled)),
                    "Puts up the small sign with an arrow where an exit leaves the highway. An exit is a ramp: a one-way highway that turns off while a wider one goes on. The sign stands on the open ground between the two roads, or beside the highway just before the exit if there is none. Where neither has room, there is no sign. Applies at once." },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.StreetNameSignsEnabled)), "Street names at junctions" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.StreetNameSignsEnabled)),
                    "Puts up a post with the names of the streets at every junction where streets with different names meet, with a plate along each street, and puts the names on the game's larger traffic lights. At these junctions the game's own street signs, which all show the same made-up name, are hidden. Applies at once." },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SignDensity)), "Number of signs" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SignDensity)),
                    "Few: one sign before each highway exit and street names at one corner of a junction. Normal: also a sign with the distance to the exit, and street names at two corners opposite each other. Many: up to two signs with the distance, and street names at every corner where the game has a street sign or a traffic light for them. Applies at once." },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignDensityEnum.Few), "Few" },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignDensityEnum.Normal), "Normal" },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignDensityEnum.Many), "Many" },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SignStyle)), "Style of the signs" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SignStyle)),
                    "Like the city: American signs in a city with the North American theme, European signs in any other. American: green boards, exit numbers on a tab, distances in miles and \"EXIT ONLY\" on yellow where a lane ends in the exit. European: blue boards, arrows that point up, distances in metres and blue street plates. Applies at once." },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignStyleEnum.CityTheme), "Like the city" },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignStyleEnum.American), "American" },
                { _setting.GetEnumValueLocaleID(TLMSetting.SignStyleEnum.European), "European" },
                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SignViewDistance)), "View distance of signs" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SignViewDistance)),
                    "Signs farther from the camera than this are not drawn. Signs that would be tiny on the screen are left out at any distance. Lower it if the game runs slowly with many signs in view. Applies at once." },
                { TurnLaneRoadName(TurnLaneRoadSystem.kSmallRoad), "Two-Lane Road with Turn Lane" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kSmallRoad), "A two-lane road, one lane in each direction." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kSmallRoadParking), "Two-Lane Road with Turn Lane and Parking Spaces" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kSmallRoadParking), "A two-lane road, one lane in each direction, with parking spaces on both sides." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kSmallRoadAngledParking), "Two-Lane Road with Turn Lane and Angled Parking Spaces" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kSmallRoadAngledParking), "A two-lane road, one lane in each direction, with angled parking spaces on both sides." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kMediumRoad), "Four-Lane Road with Turn Lane" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kMediumRoad), "A four-lane road, two lanes in each direction." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kMediumRoadParking), "Four-Lane Road with Turn Lane and Parking Spaces" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kMediumRoadParking), "A four-lane road, two lanes in each direction, with parking spaces on both sides." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kMediumRoadAngledParking), "Four-Lane Road with Turn Lane and Angled Parking Spaces" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kMediumRoadAngledParking), "A four-lane road, two lanes in each direction, with angled parking spaces on both sides." + kTurnLaneRoad },
                { TurnLaneRoadName(TurnLaneRoadSystem.kLargeRoad), "Six-Lane Road with Turn Lane" },
                { TurnLaneRoadDescription(TurnLaneRoadSystem.kLargeRoad), "A six-lane road, three lanes in each direction." + kTurnLaneRoad },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentGroup), "Marking editor — segment splitting" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kSegmentDevGroup), "Segment splitting — fine tuning" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kInterfaceGroup), "Interface" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kMaintenanceGroup), "Maintenance" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kKeybindGroup), "Tools and keybinds" },

                { _setting.GetOptionGroupLocaleID(TLMSetting.kOverlayGroup), "Overlays" },
                { _setting.GetOptionGroupLocaleID(TLMSetting.kOtherModsGroup), "Other mods" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLanes)), "When another mod builds the lanes" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLanes)),
                    "Only one mod can build the game's traffic lanes. This decides who does it when another mod, such as Traffic, wants to as well. Ask me: the other mod builds them for now, and a message lets you choose. The other mod builds them: Lane Connectors, Lane Arrows, Priority Signs and Speed Limits are off in Traffic, Lanes & Markings, and so is everything else that only works while it builds the lanes itself, such as its U-turn, lane changing and turn on red rules, raised islands that cross lanes and middle turn lanes, with every set-up and every city policy that needs this (City settings shows those policies locked); all other markings and the rest keep working. Traffic, Lanes & Markings builds them: the other mod's lane builder is switched off, so its lane tools and the lane rules made with it do nothing. Takes effect the next time you start the game. Without such a mod this option changes nothing." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.AskMe), "Ask me" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.OtherMod), "The other mod builds them (TLM does markings only)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLanesEnum.TLM), "TLM builds them" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModLights)), "When another mod runs the traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModLights)),
                    "Decides who runs the traffic lights when another mod, such as Traffic Lights Enhancement, Traffic Tool Essentials, Traffic Manager or Traffic Light Manager, does it as well. Ask me: both run for now, and a message lets you choose. The other mod runs them: Manual and Timed Traffic Lights are off in Traffic, Lanes & Markings; what you set up with them stays saved, and Toggle Traffic Lights and turn on red keep working. TLM runs them: the other mod's traffic lights and its light tool are switched off. Junctions set up in it go back to the game's normal lights, and Manual and Timed Traffic Lights work on them; what you set up in the other mod stays saved in the city and works again when you give the lights back. Run both: both mods run and you are not asked. No restart needed: a change counts right away, also when you give the lights back to the other mod. Only Ask me waits: until the next start of the game the lights stay as they are. When the lights change hands, and each time you load a city after you chose, every junction with traffic lights is set up again once, which can take a moment in a big city. Without such a mod this option changes nothing." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.AskMe), "Ask me" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.OtherMod), "The other mod runs them (TLM's light tools off)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.TLM), "TLM runs them" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModLightsEnum.Both), "Run both" },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OtherModShapes)), "When another mod shapes junctions" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OtherModShapes)),
                    "Decides who shapes junctions when Node Controller is installed as well. Ask me: both run for now, and a message lets you choose. The other mod shapes them: the Junction Shape tool is off in Traffic, Lanes & Markings; what you shaped with it stays as it is. TLM shapes them: the parts of Node Controller that change roads are switched off, the game's own road geometry system is switched on again, and the Node Controller tool closes whenever it is opened. Junctions you shaped with it keep their offsets, shifts, rotations and slopes, because those are in the roads themselves, but Traffic, Lanes & Markings has no numbers for them and cannot reset them. Corners you dragged and roads you stretched or twisted go back to normal; they stay saved in the city and return when Node Controller has the job again. Letting TLM do it counts right away, without a restart. Giving the job back to Node Controller counts from the next start of the game. Without Node Controller this option changes nothing." },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModShapesEnum.AskMe), "Ask me" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModShapesEnum.OtherMod), "The other mod shapes them (TLM's Junction Shape tool off)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.OtherModShapesEnum.TLM), "TLM shapes them" },

                // Raised islands. {ROAD} is a street's name, {N} a number, {FROM} one of the lanes.
                { IslandsId("Lane"), "{ROAD}, lane {N} from the left" },
                { IslandsId("Bicycle"), "{ROAD}, bicycle lane {N} from the left" },
                { IslandsId("Track"), "{ROAD}, track {N} from the left" },
                { IslandsId("Parking"), "{ROAD}, parking spaces" },
                { IslandsId("NoName"), "a road without a name" },
                { IslandsId("Driveway"), "{ROAD}, the way to a driveway" },
                { IslandsId("Roundabout"), "the roundabout" },
                { IslandsId("Junction"), "the junction" },
                { IslandsId("Side"), "a driveway" },
                { IslandsId("Way"), "{FROM}, to {TO}" },
                { IslandsId("More"), "{LIST}; and {N} more" },
                { IslandsId("Confirm.Title"), "CLOSE THE ONLY WAY ON?" },
                { IslandsId("Confirm.Text"), "With this raised island these lanes lead nowhere any more:\n\n{LANES}\n\nVehicles that have to go that way will look for another, and where there is none they cannot get through. The lanes open again when you remove the island." },
                { IslandsId("Confirm.Yes"), "Build the island" },
                { IslandsId("Confirm.No"), "Leave it out" },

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
                { OtherModsId("Lost.Tlm.Lanes"), "If you keep {MOD}, these do not work in TLM:\nTools: Lane Connectors, Lane Arrows, Priority Signs and Speed Limits, with the default speeds per road type and the painted merge and U-turn arrows.\nAt junctions: U-turn, lane changing and turn on red rules, the U-turn type of Junction Shape, and pedestrian lights at level crossings with a light program.\nOn roads: raised islands that cross lanes, and turning from TLM's middle turn lanes.\nIn Adjust Roads and the Roundabout builder: everything that needs signs, lane arrows, lane connectors or speed limits.\nPolicies: dedicated turning lanes, U-turns, lane changing, turn on red, priority signs at traffic lights, fixed lanes where highways split and merge, emergency vehicles ignoring lane connectors, and those for high priority roads and roundabouts that need the tools above.\nStill working: all other markings, traffic lights (toggle, manual and timed), parking and vehicle restrictions, pedestrian crossings, driving into a blocked junction and the rest of City settings." },
                { OtherModsId("Lost.Tlm.Routes"), "If you keep {MOD}, Vehicle Restrictions with its private streets, the bus lane policy and the policy that lets emergency vehicles ignore lane connectors do not work in TLM. Everything else keeps working." },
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
                { OtherModsId("CarNavigation.Title"), "Traffic, Lanes & Markings: {MOD} steers the vehicles" },
                { OtherModsId("CarNavigation.Body"), "{MOD} runs its own car navigation instead of the game's. TLM leaves it running, and both mods work. TLM's vehicle restrictions, speed limits and lane connectors keep working next to it. The lane rules you set in {MOD} also decide which lane a vehicle picks, so where both mods have a rule for the same lane, vehicles may not do what you set in TLM. Set up each road in only one of the two mods." },
                { OtherModsId("Lights.Title"), "ANOTHER MOD RUNS TRAFFIC LIGHTS TOO" },
                { OtherModsId("Lights.When"), "NO RESTART NEEDED: your answer counts right away. In a loaded city every junction with traffic lights is then set up again once, which can take a moment in a big city." },
                { OtherModsId("Lights.Body"), "Another installed mod ({MOD}) runs its own traffic lights, and TLM has Manual and Timed Traffic Lights. Both can control the lights of the same junction. Until you choose, both run." },
                { OtherModsId("Lights.IfMod"), "If {MOD} runs them, Manual and Timed Traffic Lights are off in TLM. The lights you set up with them stay saved but do nothing. Toggle Traffic Lights, turn on red and the rest of TLM are not affected by this choice." },
                { OtherModsId("Lights.IfBoth"), "If you run both, no tool is switched off. Set up each junction in only one of the two mods, or its lights can go wrong." },
                { OtherModsId("Lights.IfTlm"), "If TLM runs them, the traffic lights and the light tool of {MOD} are switched off. The junctions you set up in it go back to the game's normal lights: those set-ups stay saved in the city but do nothing until you give the lights back. TLM's Manual and Timed Traffic Lights work on these junctions." },
                { OtherModsId("Lights.Where"), "You can change this choice at any time in Options > Traffic, Lanes & Markings > Other mods. A change there counts right away too, also when you give the lights back to {MOD}." },
                { OtherModsId("Lights.Button.Keep"), "{MOD} runs them (TLM's light tools off)" },
                { OtherModsId("Lights.Button.Tlm"), "Let TLM run them" },
                { OtherModsId("Lights.Button.Both"), "Run both" },
                { OtherModsId("Lights.Failed.Title"), "TLM COULD NOT TAKE OVER THE TRAFFIC LIGHTS" },
                { OtherModsId("Lights.Failed.Body"), "You chose that TLM runs the traffic lights, but TLM does not know this version of {MOD} and could not take over from it. Nothing was switched off: both mods run. Set up each junction in only one of them, or its lights can go wrong. You can choose something else in Options > Traffic, Lanes & Markings > Other mods." },

                { OtherModsId("Shapes.Title"), "ANOTHER MOD SHAPES JUNCTIONS TOO" },
                { OtherModsId("Shapes.When"), "NO RESTART NEEDED if you let TLM do it: your answer counts right away. The roads are then built again once, which can take a moment in a big city. RESTART NEEDED to give the job back to {MOD} later." },
                { OtherModsId("Shapes.Body"), "Another installed mod ({MOD}) shapes junctions, and TLM has the Junction Shape tool. Both change the same roads. Until you choose, both run; do not shape the same junction with both." },
                { OtherModsId("Shapes.IfMod"), "If you keep {MOD}, the Junction Shape tool is off in TLM for as long as that is your choice. What you shaped with it stays as it is. The rest of TLM is not affected." },
                { OtherModsId("Shapes.IfTlm"), "If TLM does it, the parts of {MOD} that change roads are switched off, the game's own road geometry system is switched on again, and the tool of {MOD} closes whenever it is opened. Its offsets, shifts, rotations and slopes stay, because they are in the roads themselves, but TLM has no numbers for them and cannot reset them." },
                { OtherModsId("Shapes.Lost"), "What TLM cannot take over: corners you dragged and roads you stretched or twisted with {MOD} go back to normal. They stay saved in the city and return when {MOD} has the job again." },
                { OtherModsId("Shapes.Where"), "You can change this choice in Options > Traffic, Lanes & Markings > Other mods. Letting TLM do it counts right away there too; giving the job back to {MOD} counts from the next start of the game." },
                { OtherModsId("Shapes.Button.Keep"), "Keep {MOD} (TLM's Junction Shape tool off)" },
                { OtherModsId("Shapes.Button.Tlm"), "Let TLM do it" },
                { OtherModsId("Shapes.Failed.Title"), "TLM COULD NOT TAKE OVER SHAPING JUNCTIONS" },
                { OtherModsId("Shapes.Failed.Body"), "You chose that TLM shapes junctions, but TLM does not know this version of {MOD} and could not take over from it. Nothing was switched off: both mods run. Do not shape the same junction with both. You can choose something else in Options > Traffic, Lanes & Markings > Other mods." },
                { OtherModsId("Shapes.ToolOff.Title"), "Traffic, Lanes & Markings: the Junction Shape tool is off" },
                { OtherModsId("Shapes.ToolOff.Body"), "You chose that {MOD} shapes junctions, so TLM's Junction Shape tool is off. To use it, choose \"TLM shapes them\" in Options > Traffic, Lanes & Markings > Other mods. No restart is needed for that." },

                // The notice after a road change that made TLM drop settings. {LIST}: the
                // texts below it, one per kind; {COUNT}: how many of that kind.
                { CityToolsId("RemoveTypes.Title"), "REMOVE THE TICKED TRAFFIC?" },
                { CityToolsId("RemoveTypes.Text"), "Every vehicle of the ticked kinds disappears now, with what it carries; so do pedestrians, if they are ticked. Citizens are not lost: they carry on with their day. Traffic comes back by itself. This cannot be undone." },
                { CityToolsId("RemoveTypes.Yes"), "Remove them" },
                { CityToolsId("ResetStuck.Title"), "RESET STUCK VEHICLES?" },
                { CityToolsId("ResetStuck.Text"), "One vehicle of each circle of vehicles that block each other gets a new route, and so does every vehicle the game itself counts as stuck, which can be many in a long queue. Those that still have not moved after that are removed, with what they carry. This takes about half a minute while the game is running." },
                { CityToolsId("ResetStuck.Yes"), "Reset them" },
                { CityToolsId("ReplaceFile.Title"), "REPLACE THE FILE?" },
                { CityToolsId("ReplaceFile.Text"), "There is already a file with this name:\n\n{FILE}\n\nExporting replaces everything in it. This cannot be undone." },
                { CityToolsId("ReplaceFile.Yes"), "Replace it" },
                { CityToolsId("No"), "Cancel" },

                { DroppedId("Title"), "Road changed" },
                { DroppedId("Text"), "TLM settings removed: {LIST}" },
                // {NAMES}: lanes and roads at the junctions.
                { DroppedId("Islands"), "Raised islands: {LIST}" },
                { DroppedId("ClosedWay.One"), "{COUNT} way through a junction is closed now ({NAMES})" },
                { DroppedId("ClosedWay.More"), "{COUNT} ways through junctions are closed now ({NAMES})" },
                { DroppedId("OpenWay.One"), "{COUNT} lane would have no way on, so vehicles still drive over the island there ({NAMES}); remove the island and draw it again to close it" },
                { DroppedId("OpenWay.More"), "{COUNT} lanes would have no way on, so vehicles still drive over the islands there ({NAMES}); remove the islands and draw them again to close them" },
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
                { DroppedId("RoadDrawing.One"), "{COUNT} drawn line, fill or symbol" },
                { DroppedId("RoadDrawing.More"), "{COUNT} drawn lines, fills or symbols" },
                { DroppedId("SpeedLimit.One"), "{COUNT} speed limit" },
                { DroppedId("SpeedLimit.More"), "{COUNT} speed limits" },
                { DroppedId("ParkingBan.One"), "parking ban on {COUNT} side of a road" },
                { DroppedId("ParkingBan.More"), "parking bans on {COUNT} sides of a road" },
                { DroppedId("RoadEndShape.One"), "junction shape of {COUNT} road end" },
                { DroppedId("RoadEndShape.More"), "junction shape of {COUNT} road ends" },
                { DroppedId("JunctionType.One"), "node type of {COUNT} junction" },
                { DroppedId("JunctionType.More"), "node type of {COUNT} junctions" },
                { DroppedId("TrafficLightChoice.One"), "traffic lights setting of {COUNT} junction" },
                { DroppedId("TrafficLightChoice.More"), "traffic lights setting of {COUNT} junctions" },
                { DroppedId("MarkingMode.One"), "manual markings setting of {COUNT} junction" },
                { DroppedId("MarkingMode.More"), "manual markings setting of {COUNT} junctions" },
                { DroppedId("RoadDressing.One"), "streetlights of {COUNT} road" },
                { DroppedId("RoadDressing.More"), "streetlights of {COUNT} roads" },
                { DroppedId("BridgePillar.One"), "change to {COUNT} bridge pillar" },
                { DroppedId("BridgePillar.More"), "changes to {COUNT} bridge pillars" },
                { DroppedId("RoadEdging.One"), "guardrail or fence on {COUNT} side of a road" },
                { DroppedId("RoadEdging.More"), "guardrails or fences on {COUNT} sides of a road" },
                { DroppedId("OverheadWires.One"), "hidden overhead wires of {COUNT} road" },
                { DroppedId("OverheadWires.More"), "hidden overhead wires of {COUNT} roads" },
                { DroppedId("PrivateStreet.One"), "private street on {COUNT} road" },
                { DroppedId("PrivateStreet.More"), "private street on {COUNT} roads" },
                { DroppedId("TrainSignal.One"), "{COUNT} held train signal" },
                { DroppedId("TrainSignal.More"), "{COUNT} held train signals" },
                { DroppedId("RoadSign.One"), "{COUNT} change to a road sign" },
                { DroppedId("RoadSign.More"), "{COUNT} changes to road signs" },
                { DroppedId("PinnedRoute.One"), "{COUNT} pinned route" },
                { DroppedId("PinnedRoute.More"), "{COUNT} pinned routes" },
                { DroppedId("PinnedRoutePart.One"), "part of {COUNT} pinned route (now shorter or in pieces)" },
                { DroppedId("PinnedRoutePart.More"), "parts of {COUNT} pinned routes (now shorter or in pieces)" },
                { DroppedId("CrosswalkStyle.One"), "crosswalk style of {COUNT} road" },
                { DroppedId("CrosswalkStyle.More"), "crosswalk styles of {COUNT} roads" },
                { DroppedId("MovedDot.One"), "{COUNT} moved marking dot" },
                { DroppedId("MovedDot.More"), "{COUNT} moved marking dots" },
                // Not in the list but a sentence after it.
                { DroppedId("TrafficLightGreen.One"), "{COUNT} road now drives into a junction with a traffic light program and has no green light there yet: its traffic waits at red until you set one" },
                { DroppedId("TrafficLightGreen.More"), "{COUNT} roads now drive into junctions with a traffic light program and have no green light there yet: their traffic waits at red until you set one" },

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
                    "Activates or deactivates the Lane Connectors tool: select a junction, click an incoming lane or track, then click the outgoing ones it may lead to. Works on roads and on tram, train and metro tracks. Default Ctrl+Shift+C. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.StayInLaneBinding)), "Stay in lane (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.StayInLaneBinding)),
                    "In the Lane Connectors tool, with a junction selected: connects every lane and every track to the one straight ahead, so vehicles cannot change lanes inside the junction. Press again to cycle: both directions, one direction, the other, no connectors. For junctions of up to four roads. Default Ctrl+S. Only listens while that tool is active." },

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
                    "Keeps a marker on every road with vehicle restrictions and on every private street whenever the TLM tool box is open, whichever tool is active. Open the Vehicle Restrictions tool to see and change them." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)), "Activate vehicle restrictions tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateVehicleRestrictionTool)),
                    "Toggles the Vehicle Restrictions tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)), "Toggle vehicle restrictions tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleVehicleRestrictionToolBinding)),
                    "Activates or deactivates the Vehicle Restrictions tool: point at a road, then click a vehicle icon to ban that kind of vehicle, bicycles included, from the lanes of that direction or allow it again; cars and trucks can also be discouraged, and the house icon keeps through traffic off the street. Default Ctrl+Shift+V. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)), "Timed traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentTrafficLightPrograms)),
                    "Keeps a marker on every junction with a timed program whenever the TLM tool box is open, whichever tool is active." },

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
                    "Activates or deactivates the Edit Network tool: point at a road and click to add a node there, which splits the road in two, switch to Remove node to join two roads into one, or to Connect to build a curved or looping road between two road ends. Parallel builds a second road beside a stretch, and Intersect makes a junction where two roads cross without one. Even slope, Line and Circle arrange the nodes of roads that are there already. Join nodes makes one junction of two, Split node moves some of a junction's roads to a new node, and Flip turns a road round. Unlock makes a road that belongs to a building an ordinary one, or lets TLM's tools change it where it has to stay with the building. Default Ctrl+Shift+E. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateJunctionShapeTool)), "Activate junction shape tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateJunctionShapeTool)),
                    "Toggles the Junction Shape tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleJunctionShapeToolBinding)), "Toggle junction shape tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleJunctionShapeToolBinding)),
                    "Activates or deactivates the Junction Shape tool: select a junction, then choose its node type in the window, set how far each road sits back from it, how far it is moved sideways, how far it is turned, how it slopes there, how wide it is and how far it tilts, make the junction flat or sloped, or line its roads up. Default Ctrl+Shift+H. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateRoadDressingTool)), "Activate road dressing tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateRoadDressingTool)),
                    "Toggles the Road Dressing tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleRoadDressingToolBinding)), "Toggle road dressing tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleRoadDressingToolBinding)),
                    "Activates or deactivates the Road Dressing tool: choose streetlights, guardrails and fences, or hidden overhead wires in the window, then click a road, a stretch or a whole street to apply them there. For bridge pillars, click a pillar to move it, change its model or remove it. Default Ctrl+Shift+D. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTrainSignalTool)), "Activate train signals tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTrainSignalTool)),
                    "Toggles the Train Signals tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTrainSignalToolBinding)), "Toggle train signals tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTrainSignalToolBinding)),
                    "Activates or deactivates the Train Signals tool: click a train or metro junction, then click a signal to have the trains on that track wait there, or to let them go again. The signals show whether the track is free without the tool. Default Ctrl+Shift+I. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateRoundaboutTool)), "Activate roundabout builder" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateRoundaboutTool)),
                    "Toggles the Roundabout builder. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleRoundaboutToolBinding)), "Toggle roundabout builder (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleRoundaboutToolBinding)),
                    "Activates or deactivates the Roundabout builder: press on a junction and drag outward to set the radius, and let go to turn it into a finished roundabout with the roads joined to it, yield signs, lane connectors, no crossings over the ring, no parking on it and a painted apron. The window sets the road the ring is made of. Default Ctrl+Shift+O. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.OverlayOpacity)), "Overlay opacity" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.OverlayOpacity)),
                    "How solid the icons are that the tools draw over the map, such as the traffic light icons on junctions. Lower values let more of the city show through. Applies at once." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.IconSize)), "Icon size" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.IconSize)),
                    "Size of the icons the tools draw over the map. Bigger icons are easier to click; smaller ones cover less of the road." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.WindowTransparency)), "Window transparency" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.WindowTransparency)),
                    "How far the tool box and the windows of this mod are see-through while the pointer is not over them. Under the pointer they are always solid. 0% keeps them solid all the time. Applies at once." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.InterfaceScale)), "Interface scale" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.InterfaceScale)),
                    "Size of the tool box, the windows of this mod and their text, on top of the game's own interface scale. Windows that would no longer fit where you put them move back onto the screen. The icons on the map have a size of their own, above. Applies at once." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToolGuidesEnabled)), "Tool guides" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToolGuidesEnabled)),
                    "Shows a short guide beside the tool box the first time you open a tool: what it does and what to click first. Each guide shows once. Switch this off to see none of them." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ShowToolGuidesAgain)), "Show the tool guides again" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ShowToolGuidesAgain)),
                    "Every tool shows its guide once more, the next time you open it." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentMarkings)), "Road markings" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentMarkings)),
                    "Keeps a green ring on every junction, and green kerbs along every road, where you drew or changed markings, whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentTrafficLights)), "Traffic lights added or removed" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentTrafficLights)),
                    "Keeps an icon on every junction where traffic lights were added or taken away by hand, whenever the TLM tool box is open, whichever tool is active. They cannot be clicked until the Toggle Traffic Lights tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentManualTrafficLights)), "Manual traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentManualTrafficLights)),
                    "Keeps a marker on every junction under manual control whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentTrainSignals)), "Train signals" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentTrainSignals)),
                    "Keeps an icon on every train signal you set to stop whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentLaneArrows)), "Lane arrows" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentLaneArrows)),
                    "Keeps the arrows you set drawn on their lanes whenever the TLM tool box is open, whichever tool is active. They cannot be edited until the Lane Arrows tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentPinnedRoutes)), "Adjust roads: pinned routes" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentPinnedRoutes)),
                    "Keeps the routes you pinned in the Adjust Roads window drawn on the map whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentEditNetwork)), "Edit network: opened building roads" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentEditNetwork)),
                    "Keeps a ring on the roads of every building whose roads you opened to the tools with Unlock, whenever the TLM tool box is open, whichever tool is active. Other roads you edited are ordinary roads and have no ring." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentJunctionShapes)), "Junction shape" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentJunctionShapes)),
                    "Keeps a ring on every junction whose node type or road ends you changed whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PersistentRoadDressing)), "Road dressing" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PersistentRoadDressing)),
                    "Keeps a ring on every road, bridge pillar and sign you changed with Road Dressing whenever the TLM tool box is open, whichever tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)), "Remove all traffic lights" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "Switches off the traffic lights at every junction of the loaded city. Level crossings keep their signals, because the game requires them, and junctions with a manual or timed program keep their lights and the program, unless Timed traffic lights is switched off in this city. New junctions on large roads still get lights when they are built, unless the city's policy \"Automatically add traffic lights\" (City settings, Policies) is switched off; use the Toggle Traffic Lights tool to change individual junctions. Only available with a city loaded." },
                { _setting.GetOptionWarningLocaleID(nameof(TLMSetting.RemoveAllTrafficLights)),
                    "Remove the traffic lights from every junction in this city? Junctions with a manual or timed program keep theirs, unless Timed traffic lights is switched off: then lights and program go. This cannot be undone, other than by adding them back one junction at a time." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)), "Activate traffic light tool" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ActivateTrafficLightTool)),
                    "Toggles the Toggle Traffic Lights tool. Same as the keyboard shortcut below, but always works (a button cannot be intercepted by other mods)." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)), "Toggle traffic light tool (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleTrafficLightToolBinding)),
                    "Activates or deactivates the Toggle Traffic Lights tool: click a junction to add or remove its traffic lights. Default Ctrl+Shift+T. If the hotkey doesn't work (another mod intercepts it), use the button above or the tool box instead." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineEnabled)), "Edge line on city roads" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineEnabled)),
                    "Adds the curb-side edge line to ordinary city roads (3 m car lanes), the way highway roads have it." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EdgeLineStyle)), "Edge line style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EdgeLineStyle)),
                    "The mesh style used for the automatic curb-side edge line only — lines drawn with the marking tool keep their own styles." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)), "Yellow left edge line (US)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.YellowLeftLineEnabled)),
                    "In North American-theme cities, one-way and divided roads get a yellow line along the left (median-side) edge of the carriageway, the way US roads mark it — the white edge line stays on the curb side. European-theme cities are unaffected." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)), "Mark parallel parking zones" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingMarkingsEnabled)),
                    "Draws a line along parallel street-parking zones with a cross tick at each end of the block. Roads without a Parking Lane 2 sublane (oneway 3-lane, asymmetric variants) remain unmarked — same coverage as v1.1." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingLineStyle)), "Parking line style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingLineStyle)),
                    "The longitudinal line drawn along the parking zone." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ParkingEndStyle)), "Parking end-tick style" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ParkingEndStyle)),
                    "The short perpendicular tick at the start and end of a parking block. \"None\" disables the ticks." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinLengthM)), "Minimum segment length (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinLengthM)),
                    "When drawn lines cross, they are split into segments (each can be hidden or restyled). Segments shorter than this merge into their neighbour. Lower = finer segments on densely packed markings; higher = fewer slivers from lines that merely graze each other. Default: 1.0 m." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)), "Dead zone around anchor dots (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentAnchorDeadZoneM)),
                    "Crossings closer than this to a line's endpoint don't split the line. Lines that leave the same anchor dot overlap for the first metre or two — without the dead zone that overlap spawns phantom micro-segments. Lower = splits allowed closer to the dots; higher = calmer behaviour around anchors. Default: 2.0 m." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)), "Minimum crossing angle (°)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentMinCrossingAngleDeg)),
                    "Two lines meeting at less than this angle count as a graze, not a crossing — no split. At 0° every touch splits, and near-parallel lines can produce clusters of micro-segments. Default: 8°." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.SegmentHitClusterM)), "Crossing cluster radius (m)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.SegmentHitClusterM)),
                    "A shallow crossing is reported as several near-identical intersection points; points within this radius collapse into a single split. Lower = more of those near-duplicates survive as separate splits. Default: 1.5 m." },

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
                    "While the marking tool is active, each press switches the NEXT area you close to another fill style. It goes through every fill style and then starts over; raised islands and your templates are picked in the panel. Default U." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.ToggleUndergroundViewBinding)), "Underground view (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.ToggleUndergroundViewBinding)),
                    "While any TLM tool is open, switches it between the surface and the underground view: the ground turns see-through, and the tool works on tunnels, subways and the junctions down there. Closing the tool brings back the surface. Default Page Down, the key the game goes underground with. Only listens while a TLM tool is open." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.EnterSymbolModeBinding)), "Place symbols (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.EnterSymbolModeBinding)),
                    "In the marking tool, with a junction or road selected: starts placing symbols and texts on its lanes, such as a speed number, BUS, a bicycle, an arrow or a word of your own. Press the same key again or Esc to stop. Default T. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.CopyMarkingsBinding)), "Copy markings (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.CopyMarkingsBinding)),
                    "In the marking tool, with a junction selected: copies its hand-drawn lines, fills and symbols, its moved dots, its \"vanilla markings\" switch and each road's crosswalk style. With a road selected: copies its hand-drawn lines, fills and symbols, its moved dots, how each of the game's lines is drawn and its \"vanilla markings\" switch. The copy is kept until the game is closed; it is not saved with the city. Default Ctrl+C. Only listens while that tool is active." },

                { _setting.GetOptionLabelLocaleID(nameof(TLMSetting.PasteMarkingsBinding)), "Paste markings (hotkey)" },
                { _setting.GetOptionDescLocaleID(nameof(TLMSetting.PasteMarkingsBinding)),
                    "In the marking tool, with a junction selected: replaces its hand-drawn markings with the copied ones, road by road clockwise and dot by dot across each road, and sets its \"vanilla markings\" switch and each road's crosswalk style to the copied ones. With a road selected: replaces its hand-drawn markings with a road's copied ones, dot by dot across the road and row by row along it, and sets how the game's lines are drawn and its \"vanilla markings\" switch. A junction's copy cannot be pasted on a road, nor a road's on a junction. A line or fill with no matching dot is skipped. A junction or road that already has markings asks for a second press. Default Ctrl+V. Only listens while that tool is active." },

                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolidThick), "White solid (thick)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed), "White dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid), "Yellow solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteSolid_G87), "White solid (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.WhiteDashed_G87), "White dashed (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.EdgeLineStyleEnum.YellowSolid_G87), "Yellow solid (10 cm)" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashedDense), "White dashed (dense)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed), "White dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed), "Yellow dashed" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid), "Yellow solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteSolid_G87), "White solid (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.WhiteDashed_G87), "White dashed (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowSolid_G87), "Yellow solid (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.YellowDashed_G87), "Yellow dashed (10 cm)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueSolid_G87), "Blue solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingLineStyleEnum.BlueDashed_G87), "Blue dashed" },

                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.None), "None" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolid), "White solid" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteSolidThick), "White solid (thick)" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.WhiteTerminal_G87), "White terminal line" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.YellowTerminal_G87), "Yellow terminal line" },
                { _setting.GetEnumValueLocaleID(TLMSetting.ParkingEndStyleEnum.BlueSolid_G87), "Blue solid" },
            };
        }

        public void Unload() { }
    }
}
