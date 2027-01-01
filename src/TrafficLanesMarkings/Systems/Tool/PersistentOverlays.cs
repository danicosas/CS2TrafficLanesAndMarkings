using System;
using System.Collections.Generic;
using TrafficLanesMarkings.Systems.City;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// The "stays on the map" switch of each tool: whether what the player changed with it is drawn
    /// while the tool box is open, whichever tool is active. The switches are options of
    /// the mod (<see cref="TLMSetting"/>, group Overlays); the eye on a tool's button in the tool box
    /// flips the same option.
    ///
    /// The Roundabout builder has none: it leaves ordinary roads behind, and the signs, connectors and
    /// other rules it sets are those of the other tools, which have their own switches.
    /// </summary>
    public static class PersistentOverlays
    {
        private readonly struct Switch
        {
            public readonly Func<TLMSetting, bool> get;
            public readonly Action<TLMSetting, bool> set;

            public Switch(Func<TLMSetting, bool> get, Action<TLMSetting, bool> set)
            {
                this.get = get;
                this.set = set;
            }
        }

        private static readonly Dictionary<string, Switch> s_Switches = new Dictionary<string, Switch>
        {
            { MarkingNodeToolSystem.kToolKey, new Switch(s => s.PersistentMarkings, (s, on) => s.PersistentMarkings = on) },
            { TrafficLightToolSystem.kToolKey, new Switch(s => s.PersistentTrafficLights, (s, on) => s.PersistentTrafficLights = on) },
            { ManualTrafficLightToolSystem.kToolKey, new Switch(s => s.PersistentManualTrafficLights, (s, on) => s.PersistentManualTrafficLights = on) },
            { TimedTrafficLightToolSystem.kToolKey, new Switch(s => s.PersistentTrafficLightPrograms, (s, on) => s.PersistentTrafficLightPrograms = on) },
            { TrainSignalToolSystem.kToolKey, new Switch(s => s.PersistentTrainSignals, (s, on) => s.PersistentTrainSignals = on) },
            { JunctionRestrictionToolSystem.kToolKey, new Switch(s => s.PersistentJunctionRestrictions, (s, on) => s.PersistentJunctionRestrictions = on) },
            { LaneConnectorToolSystem.kToolKey, new Switch(s => s.PersistentLaneConnectors, (s, on) => s.PersistentLaneConnectors = on) },
            { LaneArrowToolSystem.kToolKey, new Switch(s => s.PersistentLaneArrows, (s, on) => s.PersistentLaneArrows = on) },
            { PrioritySignToolSystem.kToolKey, new Switch(s => s.PersistentPrioritySigns, (s, on) => s.PersistentPrioritySigns = on) },
            { SpeedLimitToolSystem.kToolKey, new Switch(s => s.PersistentSpeedLimits, (s, on) => s.PersistentSpeedLimits = on) },
            { ParkingRestrictionToolSystem.kToolKey, new Switch(s => s.PersistentParkingRestrictions, (s, on) => s.PersistentParkingRestrictions = on) },
            { VehicleRestrictionToolSystem.kToolKey, new Switch(s => s.PersistentVehicleRestrictions, (s, on) => s.PersistentVehicleRestrictions = on) },
            { AdjustRoadsToolSystem.kToolKey, new Switch(s => s.PersistentPinnedRoutes, (s, on) => s.PersistentPinnedRoutes = on) },
            { EditNetworkToolSystem.kToolKey, new Switch(s => s.PersistentEditNetwork, (s, on) => s.PersistentEditNetwork = on) },
            { JunctionShapeToolSystem.kToolKey, new Switch(s => s.PersistentJunctionShapes, (s, on) => s.PersistentJunctionShapes = on) },
            { RoadDressingToolSystem.kToolKey, new Switch(s => s.PersistentRoadDressing, (s, on) => s.PersistentRoadDressing = on) },
        };

        /// <summary>Whether the tool has such a switch.</summary>
        public static bool Has(string toolKey) => s_Switches.ContainsKey(toolKey);

        /// <summary>The player's choice for the tool.</summary>
        public static bool IsSet(string toolKey)
            => Mod.Settings != null && s_Switches.TryGetValue(toolKey, out Switch option) && option.get(Mod.Settings);

        /// <summary>Whether the tool's changes are to be drawn while the tool box is open: the
        /// switch is on and the tool is available in this city.</summary>
        public static bool IsOn(string toolKey) => IsSet(toolKey) && CityFeatures.IsToolAvailable(toolKey);

        public static void Set(string toolKey, bool on)
        {
            if (Mod.Settings == null || !s_Switches.TryGetValue(toolKey, out Switch option) || option.get(Mod.Settings) == on) return;
            option.set(Mod.Settings, on);
            Mod.Settings.Apply();
        }
    }
}
