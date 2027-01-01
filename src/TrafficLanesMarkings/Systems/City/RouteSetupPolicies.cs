namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// The city's policies for high priority roads and roundabouts: what the set-ups of Adjust
    /// Roads and the Roundabout builder do from then on (Utilities/BulkRuleUtils.cs, the only
    /// reader). A road that is set up already keeps its rules when a policy changes. They are the
    /// two policy groups of Traffic Manager: President Edition, with its defaults.
    /// </summary>
    public struct RouteSetupPolicies
    {
        /// <summary>High priority roads: leave the pedestrian crossings over the road.</summary>
        public bool mainCrossings;
        /// <summary>Leave the turns across the other direction of the road.</summary>
        public bool farTurns;
        /// <summary>Traffic of the side roads may enter a blocked junction.</summary>
        public bool enterBlocked;
        /// <summary>Stop signs instead of yield signs on the side roads.</summary>
        public bool stopAtEntry;

        /// <summary>Roundabouts: no pedestrian crossings over the ring.</summary>
        public bool ringNoCrossings;
        /// <summary>No pedestrian crossings over the roads that meet the ring.</summary>
        public bool entryNoCrossings;
        /// <summary>The lanes of the ring stay in lane.</summary>
        public bool ringStayInLane;
        /// <summary>So do those of short roads into the ring.</summary>
        public bool entryStayInLane;
        /// <summary>The exits get a lane of their own.</summary>
        public bool ringExitLanes;
        /// <summary>Roads into the ring yield, the ring has priority.</summary>
        public bool ringSigns;
        /// <summary>Traffic that yields does not enter a blocked ring.</summary>
        public bool ringKeepClear;
        /// <summary>A speed limit from the radius of the ring.</summary>
        public bool ringSpeedLimit;
        /// <summary>No parking on the ring.</summary>
        public bool ringNoParking;
        /// <summary>No parking on the roads that meet the ring, up to their next junction.</summary>
        public bool entryNoParking;

        public static RouteSetupPolicies OfCity() => new RouteSetupPolicies
        {
            mainCrossings = CitySettingsSystem.IsSet(PolicyId.PriorityRoadCrossings),
            farTurns = CitySettingsSystem.IsSet(PolicyId.PriorityRoadFarTurns),
            enterBlocked = CitySettingsSystem.IsSet(PolicyId.PriorityRoadEnterBlocked),
            stopAtEntry = CitySettingsSystem.IsSet(PolicyId.PriorityRoadStopAtEntry),
            ringNoCrossings = CitySettingsSystem.IsSet(PolicyId.RoundaboutNoCrossings),
            entryNoCrossings = CitySettingsSystem.IsSet(PolicyId.RoundaboutNoEntryCrossings),
            ringStayInLane = CitySettingsSystem.IsSet(PolicyId.RoundaboutStayInLane),
            entryStayInLane = CitySettingsSystem.IsSet(PolicyId.RoundaboutEntryStayInLane),
            ringExitLanes = CitySettingsSystem.IsSet(PolicyId.RoundaboutExitLanes),
            ringSigns = CitySettingsSystem.IsSet(PolicyId.RoundaboutPrioritySigns),
            ringKeepClear = CitySettingsSystem.IsSet(PolicyId.RoundaboutKeepClear),
            ringSpeedLimit = CitySettingsSystem.IsSet(PolicyId.RoundaboutSpeedLimit),
            ringNoParking = CitySettingsSystem.IsSet(PolicyId.RoundaboutNoParking),
            entryNoParking = CitySettingsSystem.IsSet(PolicyId.RoundaboutNoEntryParking),
        };

        /// <summary>For taking a set-up back: every rule one can write, whatever the policies are
        /// now, because they may have been different when it was written. Only the speed limit of
        /// the ring still goes by its policy: Adjust Roads sets the same limit with a button of its
        /// own, which also takes it back.</summary>
        public RouteSetupPolicies WithEveryRule()
        {
            var all = this;
            all.mainCrossings = false;
            all.farTurns = false;
            all.enterBlocked = true;
            all.ringNoCrossings = true;
            all.entryNoCrossings = true;
            all.ringStayInLane = true;
            all.entryStayInLane = true;
            all.ringExitLanes = true;
            all.ringSigns = true;
            all.ringNoParking = true;
            all.entryNoParking = true;
            return all;
        }
    }
}
