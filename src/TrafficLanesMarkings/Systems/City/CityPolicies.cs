using System.Collections.Generic;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// City-wide policies. The value is the policy's slot in <see cref="CitySettings.policies"/>:
    /// saved, append only, never renumbered, below <see cref="CitySettings.kMaxPolicies"/>.
    ///
    /// How to add a policy:
    ///   1. a value here, the next free number;
    ///   2. one Switch / Choice / Number line in the constructor of <see cref="CityPolicies"/>;
    ///   3. its text in the UI's i18n/strings.ts: "policy.&lt;key&gt;.label" and
    ///      "policy.&lt;key&gt;.description" (a Choice also "policy.&lt;key&gt;.choice.&lt;name&gt;");
    ///   4. <see cref="PolicyNeeds"/> in the line of step 2, when it acts through a system that
    ///      does not run in every session.
    /// The Policies tab lists it without further work. Read it with
    /// <c>CitySettingsSystem.Get(PolicyId.X)</c> on the main thread, or in a job with
    /// <c>settings.Get(PolicyId.X)</c> on a <see cref="CitySettings"/> field filled from
    /// <c>CitySettingsSystem.Current</c>.
    /// </summary>
    public enum PolicyId : byte
    {
        /// <summary>Every junction approach without arrows or connectors of the player's gets
        /// the first dedicated-turning-lane layout (CustomLaneSystem.Connectors.cs).</summary>
        DedicatedTurningLanes = 0,
        /// <summary>Priority signs also count at junctions with traffic lights (TlmYield).</summary>
        PrioritySignsAtLights = 1,
        /// <summary>U-turns at junctions: 0 as the game builds them, 1 never, 2 always where
        /// the road is two-way (<see cref="CityPolicies.kUTurnNever"/>, kUTurnAlways).</summary>
        UTurns = 2,
        /// <summary>Lane changing while going straight on through a junction.</summary>
        LaneChange = 3,
        TurnOnRedNear = 4,
        /// <summary>Far-side turn on red, between one-way roads.</summary>
        TurnOnRedFar = 5,
        /// <summary>On: the game gives large junctions traffic lights, as it always has. Off:
        /// TrafficLightChoiceSystem takes those away.</summary>
        AutoTrafficLights = 6,
        /// <summary>Private cars and trucks may not use bus lanes: their path edges get those
        /// vehicle types added to the banned ones (CustomLanesModifiedSystem.Restrictions.cs).</summary>
        BusLanes = 7,
        /// <summary>Off: the game may not remove jammed traffic (JamDespawnSystem).</summary>
        Despawn = 8,
        /// <summary>The <see cref="Utilities.TrafficTypes"/> that stay in a jam even while
        /// Despawn is on. Kept as the protected ones, so a kind added later may despawn.</summary>
        ProtectedTypes = 9,
        /// <summary>The <see cref="Utilities.TrafficTypes"/> ticked for the button that removes
        /// them (CityMaintenanceSystem).</summary>
        RemoveTypes = 10,
        /// <summary>Vehicles on highways change lanes only with a reason
        /// (HighwayDrivingSystem, as the next three).</summary>
        HighwayKeepLane = 11,
        /// <summary>Vehicles that need another lane further on, for an exit or a split, change to
        /// it early.</summary>
        HighwayMoveOver = 12,
        /// <summary>How early, in metres.</summary>
        HighwayMoveOverDistance = 13,
        /// <summary>Vehicles on highways keep to the slow lane except to pass; trucks
        /// always, unless <see cref="HighwayHeavySlowLane"/> is on.</summary>
        HighwaySlowLane = 14,
        /// <summary>One lane leads into one lane where highways split and merge
        /// (CustomLaneSystem.Highway.cs).</summary>
        HighwayLaneRules = 15,
        /// <summary>Trucks on highways keep to the slow lane except to pass
        /// (HighwayDrivingSystem).</summary>
        HighwayHeavySlowLane = 16,
        /// <summary>Emergency vehicles on a call may use the connections that lane connectors and
        /// lane arrows took away (CustomLaneSystem.Emergency.cs).</summary>
        EmergencyIgnoreConnectors = 17,
        /// <summary>How many drivers are reckless (RecklessDriverSystem): one of the levels of
        /// <see cref="CityPolicies.RecklessShare"/>.</summary>
        RecklessDrivers = 18,
        /// <summary>Every driver has a speed and a way of speeding up of its own
        /// (DrivingStyleSystem).</summary>
        DrivingStyles = 19,
        /// <summary>No overhead wires are drawn above tracks (OverheadWireSystem).</summary>
        HideOverheadWires = 20,
        /// <summary>The same for the poles that hold them.</summary>
        HideWirePoles = 21,
        /// <summary>What the set-ups for a high-priority road do; with the ten after these four
        /// read in one place, <see cref="RouteSetupPolicies"/>.</summary>
        PriorityRoadCrossings = 22,
        PriorityRoadFarTurns = 23,
        PriorityRoadEnterBlocked = 24,
        PriorityRoadStopAtEntry = 25,
        /// <summary>What the set-ups for a roundabout do.</summary>
        RoundaboutNoCrossings = 26,
        RoundaboutNoEntryCrossings = 27,
        RoundaboutStayInLane = 28,
        RoundaboutEntryStayInLane = 29,
        RoundaboutExitLanes = 30,
        RoundaboutPrioritySigns = 31,
        RoundaboutKeepClear = 32,
        RoundaboutSpeedLimit = 33,
        RoundaboutNoParking = 34,
        RoundaboutNoEntryParking = 35,
    }

    /// <summary>Which of the game systems TLM replaces a policy acts through. Where the game or
    /// another mod does that job the policy does nothing, and the City settings window shows it
    /// locked. By who reads the policy.</summary>
    [System.Flags]
    public enum PolicyNeeds
    {
        /// <summary>It works whoever builds the lanes and the routes.</summary>
        None = 0,
        /// <summary>TLM builds the lanes: read by CustomLaneSystem or TurnOnRedSystem, or by a set-up
        /// that turns it into lane arrows, lane connectors, priority signs or speed limits
        /// (BulkRuleUtils), which only CustomLaneSystem applies. The text "Lost.Tlm.Lanes" in
        /// LocaleEN.cs names these for the player; that of the option OtherModLanes means all of
        /// them without naming any.</summary>
        Lanes = 1,
        /// <summary>TLM makes the path edges (CustomLanesModifiedSystem). Texts as above:
        /// "Lost.Tlm.Routes".</summary>
        Routes = 2,
    }

    /// <summary>Which control the Policies tab draws. The numbers are part of the UI
    /// contract (hooks/useToolbar.ts).</summary>
    public enum PolicyKind
    {
        /// <summary>On or off; the value is 1 or 0.</summary>
        Switch = 0,
        /// <summary>One of a list; the value is the index.</summary>
        Choice = 1,
        /// <summary>A whole number between a minimum and a maximum.</summary>
        Number = 2,
    }

    /// <summary>Heading a policy is listed under; the UI names it by <c>policy.group.&lt;n&gt;</c>.
    /// The numbers are part of the UI contract; add at the end.</summary>
    public enum PolicyGroup
    {
        Junctions = 0,
        Roads = 1,
        Highways = 2,
        PriorityRoads = 3,
        Roundabouts = 4,
        Emergency = 5,
        /// <summary>Listed on the City tools tab instead of the Policies tab.</summary>
        CityTools = 6,
    }

    public sealed class PolicyDefinition
    {
        public PolicyId id;
        /// <summary>Stable name: the UI's text keys and the SetCityPolicy trigger use it.</summary>
        public string key;
        public PolicyGroup group;
        public PolicyKind kind;
        public int defaultValue;
        public int min;
        public int max;
        public int step = 1;
        /// <summary>Names of a Choice's options, in value order.</summary>
        public string[] choices = System.Array.Empty<string>();
        public PolicyNeeds needs;

        public int Clamp(int value) => value < min ? min : (value > max ? max : value);
    }

    /// <summary>The list of policies and their defaults. Managed; jobs read values through
    /// <see cref="CitySettingsExtensions"/>.</summary>
    public static class CityPolicies
    {
        private static readonly List<PolicyDefinition> s_All = new List<PolicyDefinition>();

        public static IReadOnlyList<PolicyDefinition> All => s_All;

        public const int kUTurnNever = 1;
        public const int kUTurnAlways = 2;

        // What Traffic Utils ticks from the start: people on foot, parked trains and ships and
        // planes at their stop are not.
        private const TrafficTypes kRemoveTypes = TrafficTypes.All
            & ~(TrafficTypes.Pedestrians | TrafficTypes.ParkedTrains | TrafficTypes.ParkedOthers);

        static CityPolicies()
        {
            // One line per policy, in the order the Policies tab shows them.
            Switch(PolicyId.AutoTrafficLights, "autoTrafficLights", PolicyGroup.Junctions, defaultOn: true);
            Switch(PolicyId.PrioritySignsAtLights, "prioritySignsAtLights", PolicyGroup.Junctions, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.DedicatedTurningLanes, "dedicatedTurningLanes", PolicyGroup.Junctions, defaultOn: false, needs: PolicyNeeds.Lanes);
            Choice(PolicyId.UTurns, "uTurns", PolicyGroup.Junctions, 0, PolicyNeeds.Lanes, "game", "never", "always");
            Switch(PolicyId.LaneChange, "laneChange", PolicyGroup.Junctions, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.TurnOnRedNear, "turnOnRedNear", PolicyGroup.Junctions, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.TurnOnRedFar, "turnOnRedFar", PolicyGroup.Junctions, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.BusLanes, "busLanes", PolicyGroup.Roads, defaultOn: false, needs: PolicyNeeds.Routes);
            // Levels, their names and both defaults as in Traffic Manager: President Edition.
            Choice(PolicyId.RecklessDrivers, "recklessDrivers", PolicyGroup.Roads, 3, PolicyNeeds.None, "pathOfEvil", "rushHour", "minorComplaints", "holyCity");
            Switch(PolicyId.DrivingStyles, "drivingStyles", PolicyGroup.Roads, defaultOn: true);
            Switch(PolicyId.HideOverheadWires, "hideOverheadWires", PolicyGroup.Roads, defaultOn: false);
            Switch(PolicyId.HideWirePoles, "hideWirePoles", PolicyGroup.Roads, defaultOn: false);
            // How vehicles drive: on, with the distance, as in AI Traffic Rules. Heavy vehicles and
            // how lanes connect: off, as in Traffic Manager: President Edition.
            Switch(PolicyId.HighwayKeepLane, "highwayKeepLane", PolicyGroup.Highways, defaultOn: true);
            Switch(PolicyId.HighwayMoveOver, "highwayMoveOver", PolicyGroup.Highways, defaultOn: true);
            Number(PolicyId.HighwayMoveOverDistance, "highwayMoveOverDistance", PolicyGroup.Highways, 400, 100, 1000, step: 50);
            Switch(PolicyId.HighwaySlowLane, "highwaySlowLane", PolicyGroup.Highways, defaultOn: true);
            Switch(PolicyId.HighwayHeavySlowLane, "highwayHeavySlowLane", PolicyGroup.Highways, defaultOn: false);
            Switch(PolicyId.HighwayLaneRules, "highwayLaneRules", PolicyGroup.Highways, defaultOn: false, needs: PolicyNeeds.Lanes);
            // The two groups, their order and their defaults as in Traffic Manager: President Edition.
            Switch(PolicyId.PriorityRoadCrossings, "priorityRoadCrossings", PolicyGroup.PriorityRoads, defaultOn: false);
            Switch(PolicyId.PriorityRoadFarTurns, "priorityRoadFarTurns", PolicyGroup.PriorityRoads, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.PriorityRoadEnterBlocked, "priorityRoadEnterBlocked", PolicyGroup.PriorityRoads, defaultOn: false);
            Switch(PolicyId.PriorityRoadStopAtEntry, "priorityRoadStopAtEntry", PolicyGroup.PriorityRoads, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutNoCrossings, "roundaboutNoCrossings", PolicyGroup.Roundabouts, defaultOn: true);
            Switch(PolicyId.RoundaboutNoEntryCrossings, "roundaboutNoEntryCrossings", PolicyGroup.Roundabouts, defaultOn: false);
            Switch(PolicyId.RoundaboutStayInLane, "roundaboutStayInLane", PolicyGroup.Roundabouts, defaultOn: true, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutEntryStayInLane, "roundaboutEntryStayInLane", PolicyGroup.Roundabouts, defaultOn: true, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutExitLanes, "roundaboutExitLanes", PolicyGroup.Roundabouts, defaultOn: true, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutPrioritySigns, "roundaboutPrioritySigns", PolicyGroup.Roundabouts, defaultOn: true, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutKeepClear, "roundaboutKeepClear", PolicyGroup.Roundabouts, defaultOn: true);
            Switch(PolicyId.RoundaboutSpeedLimit, "roundaboutSpeedLimit", PolicyGroup.Roundabouts, defaultOn: false, needs: PolicyNeeds.Lanes);
            Switch(PolicyId.RoundaboutNoParking, "roundaboutNoParking", PolicyGroup.Roundabouts, defaultOn: true);
            Switch(PolicyId.RoundaboutNoEntryParking, "roundaboutNoEntryParking", PolicyGroup.Roundabouts, defaultOn: false);
            // Off: in Traffic Manager: President Edition connectors bind emergency vehicles too.
            Switch(PolicyId.EmergencyIgnoreConnectors, "emergencyIgnoreConnectors", PolicyGroup.Emergency, defaultOn: false, needs: PolicyNeeds.Lanes | PolicyNeeds.Routes);
            Switch(PolicyId.Despawn, "despawn", PolicyGroup.CityTools, defaultOn: true);
            Number(PolicyId.ProtectedTypes, "protectedTypes", PolicyGroup.CityTools, (int)TrafficTypes.None, 0, (int)TrafficTypes.OnTheWay);
            Number(PolicyId.RemoveTypes, "removeTypes", PolicyGroup.CityTools, (int)kRemoveTypes, 0, (int)TrafficTypes.All);
        }

        /// <summary>The share of reckless drivers, 0 to 1, for a value of
        /// <see cref="PolicyId.RecklessDrivers"/>.</summary>
        public static float RecklessShare(int level)
        {
            switch (level)
            {
                case 0: return 0.1f;
                case 1: return 0.05f;
                case 2: return 0.02f;
                default: return 0f;
            }
        }

        public static void Switch(PolicyId id, string key, PolicyGroup group, bool defaultOn, PolicyNeeds needs = PolicyNeeds.None)
            => Add(new PolicyDefinition { id = id, key = key, group = group, kind = PolicyKind.Switch, defaultValue = defaultOn ? 1 : 0, min = 0, max = 1, needs = needs });

        public static void Choice(PolicyId id, string key, PolicyGroup group, int defaultIndex, PolicyNeeds needs, params string[] choices)
            => Add(new PolicyDefinition { id = id, key = key, group = group, kind = PolicyKind.Choice, defaultValue = defaultIndex, min = 0, max = choices.Length - 1, choices = choices, needs = needs });

        public static void Number(PolicyId id, string key, PolicyGroup group, int defaultValue, int min, int max, int step = 1)
            => Add(new PolicyDefinition { id = id, key = key, group = group, kind = PolicyKind.Number, defaultValue = defaultValue, min = min, max = max, step = step < 1 ? 1 : step });

        private static void Add(PolicyDefinition definition)
        {
            if ((int)definition.id >= CitySettings.kMaxPolicies || Find(definition.id) != null || Find(definition.key) != null)
            {
                Mod.log.Error($"city policies: '{definition.key}' (slot {(int)definition.id}) is out of range or defined twice; ignored");
                return;
            }
            s_All.Add(definition);
        }

        public static PolicyDefinition Find(PolicyId id)
        {
            for (int i = 0; i < s_All.Count; i++)
            {
                if (s_All[i].id == id) return s_All[i];
            }
            return null;
        }

        public static PolicyDefinition Find(string key)
        {
            for (int i = 0; i < s_All.Count; i++)
            {
                if (s_All[i].key == key) return s_All[i];
            }
            return null;
        }

        /// <summary>Gives every policy the city has no value for its default: all of them in
        /// a city saved before the store existed, the later ones in a city saved before they
        /// were added. A stored value that is no longer allowed is pulled into range.</summary>
        public static void FillDefaults(ref CitySettings settings)
        {
            int stored = settings.policies.Length;
            for (int i = 0; i < s_All.Count; i++)
            {
                PolicyDefinition definition = s_All[i];
                int slot = (int)definition.id;
                settings.SetRaw(slot, slot < stored ? definition.Clamp(settings.GetRaw(slot)) : definition.defaultValue);
            }
        }
    }

    /// <summary>Typed reading of policy values, also from Burst jobs: no managed state here.</summary>
    public static class CitySettingsExtensions
    {
        public static int Get(this ref CitySettings settings, PolicyId id) => settings.GetRaw((int)id);

        public static bool IsSet(this ref CitySettings settings, PolicyId id) => settings.GetRaw((int)id) != 0;
    }
}
