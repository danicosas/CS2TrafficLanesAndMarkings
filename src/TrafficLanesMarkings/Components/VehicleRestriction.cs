using System;
using Colossal.Serialization.Entities;
using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>The vehicle groups Vehicle Restrictions tells apart. Saved in
    /// <see cref="VehicleRestriction.banned"/> and <see cref="VehicleRestriction.discouraged"/>;
    /// append only.</summary>
    [Flags]
    public enum VehicleKinds : ushort
    {
        None = 0,
        Cars = 1,
        Taxis = 2,
        Buses = 4,
        Trucks = 8,
        Services = 16,
        Emergency = 32,
        Bicycles = 64,
        /// <summary>Everything that drives on car lanes.</summary>
        Motorized = Cars | Taxis | Buses | Trucks | Services | Emergency,
        All = Motorized | Bicycles,
        /// <summary>The groups that can also be discouraged: the game has a rule that makes a
        /// lane cost them extra (<see cref="VehicleRestriction.ToRuleFlags"/>), and none for
        /// the others.</summary>
        Discourageable = Cars | Trucks,
    }

    /// <summary>What a vehicle group may do on a lane group.</summary>
    public enum VehicleAccess : byte
    {
        Allowed,
        /// <summary>Only where the trip starts or ends there or there is no other way.</summary>
        Discouraged,
        Banned,
    }

    /// <summary>
    /// Vehicle groups the player banned from or discouraged on one lane group of a road; a
    /// buffer of these sits on the edge. A lane group is what the game plans routes on: the
    /// lanes of one direction that lie side by side and are alike share one path-finding lane, and
    /// <see cref="lane"/> is that lane's index (or the index of a lane that stands alone).
    /// CustomLanesModifiedSystem adds the banned types to the lane's path edge, where the
    /// game's route planner refuses them outright, and the rules behind the discouraged ones,
    /// which make the lane cost those vehicles more.
    ///
    /// One entry with <see cref="lane"/> = <see cref="kWholeRoad"/> makes the road a private
    /// street (<see cref="privateStreet"/>), whatever its lanes.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct VehicleRestriction : IBufferElementData, ISerializable
    {
        /// <summary>The entry is about the road, not about one lane group.</summary>
        public const int kWholeRoad = -1;

        /// <summary>The game's rule against through traffic, the one its district policy sets
        /// (LanesModifiedSystem.GetRuleFlags). Like the two of <see cref="ToRuleFlags"/> it costs a
        /// route request that does not ignore it 1 per metre, so a street is used where the trip
        /// starts or ends on it or there is no better way. Requests that ignore it: police,
        /// fire, ambulances, garbage, post, road maintenance, evacuation and bicycles.</summary>
        public const RuleFlags kThroughTrafficRule = RuleFlags.ForbidTransitTraffic;

        /// <summary>NetCompositionLane.m_Index of the group's path-finding lane, or
        /// <see cref="kWholeRoad"/>.</summary>
        public int lane;
        public VehicleKinds banned;
        /// <summary>A group is in one of the two at most.</summary>
        public VehicleKinds discouraged;
        /// <summary>LaneConnectorUtils.Signature of the edge when the restriction was set; 0 on
        /// a whole-road entry, which does not depend on the lane layout.</summary>
        public uint signature;
        /// <summary>No through traffic on the road. Only on the whole-road entry.</summary>
        public bool privateStreet;

        // 2 added discouraged, 3 privateStreet.
        private const int kVersion = 3;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(lane);
            writer.Write((ushort)banned);
            writer.Write(signature);
            writer.Write((ushort)discouraged);
            writer.Write(privateStreet);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out lane);
            reader.Read(out ushort value);
            banned = (VehicleKinds)value;
            reader.Read(out signature);
            discouraged = VehicleKinds.None;
            if (version >= 2)
            {
                reader.Read(out ushort soft);
                discouraged = (VehicleKinds)soft;
            }
            privateStreet = false;
            if (version >= 3) reader.Read(out privateStreet);
        }

        /// <summary>The game's vehicle types behind each group. Every route request of a motor
        /// vehicle names one of these types (PathfindParameters.m_VehicleTypes); bicycles have
        /// none and are told by their path method (PathMethod.Bicycle).</summary>
        public static CarTypes ToCarTypes(VehicleKinds kinds)
        {
            CarTypes types = CarTypes.None;
            if ((kinds & VehicleKinds.Cars) != 0) types |= CarTypes.PersonalCar;
            if ((kinds & VehicleKinds.Taxis) != 0) types |= CarTypes.Taxi;
            if ((kinds & VehicleKinds.Buses) != 0) types |= CarTypes.PublicTransport;
            if ((kinds & VehicleKinds.Trucks) != 0) types |= CarTypes.DeliveryTruck | CarTypes.WorkCar;
            if ((kinds & VehicleKinds.Services) != 0) types |= CarTypes.Maintenance | CarTypes.GarbageTruck | CarTypes.PostVan | CarTypes.Hearse;
            if ((kinds & VehicleKinds.Emergency) != 0) types |= CarTypes.Ambulance | CarTypes.FireTruck | CarTypes.Police;
            return types;
        }

        /// <summary>The game's rules behind the discouraged groups. A rule a route request does
        /// not ignore costs it 1 per metre (PathfindJobs.CalculateCost), a deterrent and not a
        /// ban. Cars: private traffic, which is also what delivery trucks, work vehicles and
        /// bicycles count as; the rule of a bus lane. Trucks: heavy traffic, the rule of the game's
        /// district policy. That is large vehicles (VehicleUtils.GetIgnoredPathfindRules), and
        /// every goods delivery, because its route is planned before a truck of any size is
        /// chosen (GoodsDeliveryDispatchSystem.cs:220, ResourceBuyerSystem.cs:923).</summary>
        public static RuleFlags ToRuleFlags(VehicleKinds kinds)
        {
            RuleFlags rules = 0;
            if ((kinds & VehicleKinds.Cars) != 0) rules |= RuleFlags.ForbidPrivateTraffic;
            if ((kinds & VehicleKinds.Trucks) != 0) rules |= RuleFlags.ForbidHeavyTraffic;
            return rules;
        }
    }
}
