using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Ambulance = Game.Vehicles.Ambulance;
using CarLaneFlags = Game.Vehicles.CarLaneFlags;
using FireEngine = Game.Vehicles.FireEngine;
using Moving = Game.Objects.Moving;
using PoliceCar = Game.Vehicles.PoliceCar;
using PublicTransport = Game.Vehicles.PublicTransport;
using TripSource = Game.Objects.TripSource;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>The vehicles TLM has a hand in while they drive: which ones, and what the systems
    /// that do it (HighwayDrivingSystem, RecklessDriverSystem, DrivingStyleSystem) have to know
    /// about them alike.</summary>
    internal static class SteeredVehicles
    {
        /// <summary>CarNavigationSystem handles a sixteenth of the vehicles each frame
        /// (CarNavigationSystem.OnUpdate).</summary>
        public const uint kVehicleGroups = 16;

        /// <summary>The game's step for one vehicle: sixteen frames
        /// (CarNavigationSystem.cs:2269).</summary>
        public const float kTimeStep = 4f / 15f;

        /// <summary>In these states the vehicle is not driving along a lane of a road.</summary>
        public const CarLaneFlags kOffRoad = CarLaneFlags.TransformTarget | CarLaneFlags.ParkingSpace | CarLaneFlags.Connection
            | CarLaneFlags.Area | CarLaneFlags.ResetSpeed | CarLaneFlags.EndReached | CarLaneFlags.Obsolete;

        /// <summary>The moving vehicles of CarNavigationSystem's own query, without those that are
        /// left alone: emergency services, public transport, bicycles, vehicles out of control.
        /// All for reading; what a system writes, its type handles say.</summary>
        public static EntityQueryDesc Query() => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<UpdateFrame>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<PseudoRandomSeed>(), ComponentType.ReadOnly<Moving>(), ComponentType.ReadOnly<Blocker>(),
                ComponentType.ReadOnly<CarNavigation>(), ComponentType.ReadOnly<PathOwner>(), ComponentType.ReadOnly<PathElement>(),
                ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<CarNavigationLane>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<TripSource>(),
                ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<Bicycle>(), ComponentType.ReadOnly<OutOfControl>(),
                ComponentType.ReadOnly<PublicTransport>(), ComponentType.ReadOnly<Ambulance>(),
                ComponentType.ReadOnly<PoliceCar>(), ComponentType.ReadOnly<FireEngine>(),
            },
        };

        /// <summary>Trucks and what drives like one.</summary>
        public static bool IsTruck(bool isPersonal, bool hasTrailer, SizeClass size)
        {
            return !isPersonal && (hasTrailer || size == SizeClass.Large);
        }

        /// <summary>Metres a vehicle has to see clear in front of it: its braking distance with
        /// something to spare, and two steps of driving. The numbers of the mod AI Traffic
        /// Rules.</summary>
        public static float ClearDistance(in CarData limits, float speed)
        {
            return 1.25f * VehicleUtils.GetBrakingDistance(limits, speed, kTimeStep) + 2f * speed * kTimeStep + 25f;
        }
    }

    /// <summary>Reads what a vehicle can do, for a job.</summary>
    internal struct VehicleLimitReader
    {
        [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
        [ReadOnly] public ComponentLookup<CarData> m_CarData;

        public void Update(SystemBase system)
        {
            m_PrefabRefData.Update(system);
            m_CarData.Update(system);
        }

        /// <summary>The vehicle's own data, held back by what it pulls as the game does it
        /// (CarNavigationSystem.UpdateCarLimits).</summary>
        public bool TryGetLimits(Entity prefab, BufferAccessor<LayoutElement> layouts, int index, out CarData limits)
        {
            if (!m_CarData.TryGetComponent(prefab, out limits)) return false;
            if (layouts.Length == 0) return true;
            DynamicBuffer<LayoutElement> layout = layouts[index];
            for (int i = 1; i < layout.Length; i++)
            {
                if (!m_PrefabRefData.TryGetComponent(layout[i].m_Vehicle, out PrefabRef trailer) || !m_CarData.TryGetComponent(trailer.m_Prefab, out CarData pulled)) continue;
                limits.m_Acceleration = math.min(limits.m_Acceleration, pulled.m_Acceleration);
                limits.m_Braking = math.min(limits.m_Braking, pulled.m_Braking);
                limits.m_MaxSpeed = math.min(limits.m_MaxSpeed, pulled.m_MaxSpeed);
                limits.m_Turning = math.min(limits.m_Turning, pulled.m_Turning);
            }
            return true;
        }
    }
}
