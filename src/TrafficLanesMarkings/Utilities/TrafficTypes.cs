using System;
using Game.Creatures;
using Game.Rendering;
using Game.Vehicles;
using Unity.Entities;
using TrackTypes = Game.Net.TrackTypes;
using TrainData = Game.Prefabs.TrainData;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>The kinds of traffic the city tools tell apart. The bits are saved with the
    /// city (PolicyId.ProtectedTypes and RemoveTypes) and are part of the UI contract
    /// (hooks/useCityTools.ts): append only, never renumbered.</summary>
    [Flags]
    public enum TrafficTypes
    {
        None = 0,
        Cars = 1 << 0,
        Bicycles = 1 << 1,
        Taxis = 1 << 2,
        DeliveryTrucks = 1 << 3,
        Buses = 1 << 4,
        Trams = 1 << 5,
        /// <summary>Metros included.</summary>
        Trains = 1 << 6,
        /// <summary>City services, work vehicles and whatever fits nowhere else.</summary>
        Services = 1 << 7,
        AircraftAndShips = 1 << 8,
        Pedestrians = 1 << 9,
        /// <summary>Everything that can be on its way, so what can jam.</summary>
        OnTheWay = (1 << 10) - 1,

        /// <summary>Parked cars, vans and aircraft of citizens and of services.</summary>
        ParkedCars = 1 << 10,
        ParkedBicycles = 1 << 11,
        ParkedTrains = 1 << 12,
        /// <summary>Standing without being parked as a car or train: ships at a dock, planes
        /// at a gate.</summary>
        ParkedOthers = 1 << 13,
        All = (1 << 14) - 1,
    }

    /// <summary>Which kind of traffic an entity is. A kind is a matter of components, so a
    /// chunk has one; only trams and trains look the same and need <see cref="Rail"/>. Usable
    /// from Burst jobs.</summary>
    public static class TrafficTypeUtils
    {
        /// <summary>The kind of a chunk of vehicles or people on their way. Trains stands for
        /// everything on rails: ask <see cref="Rail"/> per train.</summary>
        public static TrafficTypes OnTheWay(ArchetypeChunk chunk)
        {
            if (chunk.Has<Human>()) return TrafficTypes.Pedestrians;
            if (chunk.Has<Bicycle>()) return TrafficTypes.Bicycles;
            if (chunk.Has<Train>()) return TrafficTypes.Trains;
            if (chunk.Has<Aircraft>() || chunk.Has<Watercraft>()) return TrafficTypes.AircraftAndShips;
            if (chunk.Has<Taxi>()) return TrafficTypes.Taxis;
            if (chunk.Has<PersonalCar>()) return TrafficTypes.Cars;
            if (chunk.Has<DeliveryTruck>() || chunk.Has<CargoTransport>()) return TrafficTypes.DeliveryTrucks;
            if (chunk.Has<PassengerTransport>() || chunk.Has<PublicTransport>()) return TrafficTypes.Buses;
            return TrafficTypes.Services;
        }

        /// <summary>The same for vehicles that may be parked. The game takes
        /// InterpolatedTransform off what stands still for good (MovingObjectPrefab.cs:30).</summary>
        public static TrafficTypes OfVehicles(ArchetypeChunk chunk)
        {
            if (chunk.Has<ParkedTrain>()) return TrafficTypes.ParkedTrains;
            bool stands = !chunk.Has<InterpolatedTransform>();
            if (chunk.Has<Bicycle>()) return stands ? TrafficTypes.ParkedBicycles : TrafficTypes.Bicycles;
            if (chunk.Has<ParkedCar>()) return TrafficTypes.ParkedCars;
            return stands ? TrafficTypes.ParkedOthers : OnTheWay(chunk);
        }

        /// <summary>Tram or train, from the track its prefab runs on.</summary>
        public static TrafficTypes Rail(TrainData train)
            => (train.m_TrackType & TrackTypes.Tram) != 0 ? TrafficTypes.Trams : TrafficTypes.Trains;
    }
}
