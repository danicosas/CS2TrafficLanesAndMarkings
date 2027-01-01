using System;

namespace TrafficLanesMarkings.Components
{
    /// <summary>The kinds of vehicles that can have lights of their own on a road, as a bit
    /// set, by the lane they drive in (Systems.Signals.SignalGeometry.VehiclesOf). Saved;
    /// append only.</summary>
    [Flags]
    public enum SignalVehicles : byte
    {
        None = 0,
        /// <summary>Every lane that is neither of the two below, also one that buses or trams
        /// share with cars.</summary>
        Cars = 1,
        /// <summary>Bus lanes. A tram in a bus lane goes by the same light.</summary>
        Buses = 2,
        /// <summary>Tram tracks beside the road lanes.</summary>
        Trams = 4,

        Transit = Buses | Trams,
        All = Cars | Transit,
    }

    /// <summary>Ways through a junction from one road, per kind of vehicle.</summary>
    public struct VehicleMovements
    {
        /// <summary>Holds the bits of the pedestrian crossing over the road as well.</summary>
        public SignalMovements cars;
        public SignalMovements buses;
        public SignalMovements trams;

        /// <summary>The ways of these kinds of vehicles together.</summary>
        public readonly SignalMovements Of(SignalVehicles vehicles)
        {
            var movements = SignalMovements.None;
            if ((vehicles & SignalVehicles.Cars) != 0) movements |= cars;
            if ((vehicles & SignalVehicles.Buses) != 0) movements |= buses;
            if ((vehicles & SignalVehicles.Trams) != 0) movements |= trams;
            return movements;
        }

        /// <summary>Sets the ways of each of these kinds of vehicles.</summary>
        public void Set(SignalVehicles vehicles, SignalMovements movements)
        {
            if ((vehicles & SignalVehicles.Cars) != 0) cars = movements;
            if ((vehicles & SignalVehicles.Buses) != 0) buses = movements;
            if ((vehicles & SignalVehicles.Trams) != 0) trams = movements;
        }

        public void Add(SignalVehicles vehicles, SignalMovements movements)
        {
            if ((vehicles & SignalVehicles.Cars) != 0) cars |= movements;
            if ((vehicles & SignalVehicles.Buses) != 0) buses |= movements;
            if ((vehicles & SignalVehicles.Trams) != 0) trams |= movements;
        }

        public void Add(in VehicleMovements other)
        {
            cars |= other.cars;
            buses |= other.buses;
            trams |= other.trams;
        }

        /// <summary>The kinds of vehicles that have any way at all.</summary>
        public readonly SignalVehicles Kinds
            => ((cars & SignalMovements.Vehicles) != 0 ? SignalVehicles.Cars : SignalVehicles.None)
               | (buses != 0 ? SignalVehicles.Buses : SignalVehicles.None)
               | (trams != 0 ? SignalVehicles.Trams : SignalVehicles.None);
    }

    /// <summary>
    /// The lights of one road in one step: which ways are green for cars, buses and trams.
    /// Buses and trams have lights of their own where <see cref="own"/> says so and follow the
    /// car lights otherwise, as the vehicle types without a separate light do in Traffic
    /// Manager: President Edition.
    /// </summary>
    public struct RoadLights
    {
        /// <summary>For the cars also the crossing, Pedestrian and PedestrianAuto. Buses and
        /// trams that went back to the car lights keep what was set for them, unused.</summary>
        public VehicleMovements green;
        /// <summary>Buses, Trams: they have lights of their own.</summary>
        public SignalVehicles own;

        public readonly bool Owns(SignalVehicles vehicles) => (own & vehicles) != 0;

        /// <summary>The kinds of vehicles that go by the car lights.</summary>
        public readonly SignalVehicles OnCarLights => SignalVehicles.All & ~(own & SignalVehicles.Transit);

        /// <summary>What is green for any of these kinds of vehicles, by their own lights or
        /// by the car lights. For the cars also the crossing.</summary>
        public readonly SignalMovements GreenFor(SignalVehicles vehicles)
        {
            var movements = green.Of(vehicles & own & SignalVehicles.Transit);
            return (vehicles & OnCarLights) != 0 ? movements | green.cars : movements;
        }

        /// <summary>Whether a light a vehicle or a pedestrian can go by is green.</summary>
        public readonly bool AnyGreen => (GreenFor(SignalVehicles.All) & SignalMovements.All) != 0;

        /// <summary>Only the lights of ways that exist (<paramref name="ways"/>); the
        /// automatic crossing bit stays.</summary>
        public readonly RoadLights LimitedTo(VehicleMovements ways)
        {
            var limited = this;
            limited.own &= ways.Kinds;
            limited.green.cars &= ways.Of(limited.OnCarLights) | SignalMovements.PedestrianAuto;
            limited.green.buses &= ways.buses;
            limited.green.trams &= ways.trams;
            return limited;
        }

        /// <summary>Two entries for the same road and step count as one.</summary>
        public static RoadLights operator |(RoadLights a, RoadLights b)
        {
            a.green.cars |= b.green.cars;
            a.green.buses |= b.green.buses;
            a.green.trams |= b.green.trams;
            a.own |= b.own;
            return a;
        }
    }
}
