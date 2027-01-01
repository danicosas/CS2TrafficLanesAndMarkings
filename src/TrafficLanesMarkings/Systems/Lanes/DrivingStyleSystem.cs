using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrafficLanesMarkings.Systems.City;
using Ambulance = Game.Vehicles.Ambulance;
using CarLane = Game.Net.CarLane;
using Curve = Game.Net.Curve;
using FireEngine = Game.Vehicles.FireEngine;
using LaneOverlap = Game.Net.LaneOverlap;
using Moving = Game.Objects.Moving;
using PersonalCar = Game.Vehicles.PersonalCar;
using PoliceCar = Game.Vehicles.PoliceCar;
using PublicTransport = Game.Vehicles.PublicTransport;
using SubLane = Game.Net.SubLane;
using Temp = Game.Tools.Temp;
using Transform = Game.Objects.Transform;
using TripSource = Game.Objects.TripSource;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// The policy "Individual driving styles" (PolicyId.DrivingStyles) and the second half of
    /// "Reckless drivers" (PolicyId.RecklessDrivers, see <see cref="RecklessDriverSystem"/>): how
    /// fast each driver goes and how it speeds up and brakes. Who drives how is in
    /// <see cref="DriverStyles"/>.
    ///
    /// The game's CarNavigationSystem works out the speed of a vehicle for its next sixteen frames
    /// and CarMoveSystem drives it at exactly that speed (CarNavigation.m_MaxSpeed). This system runs
    /// between the two, for the sixteenth of the vehicles that were just handled, and changes that
    /// one number:
    ///   - down to the driver's own speed, a share of the limit of the lane, and in time for
    ///     slower lanes and bends ahead;
    ///   - up to it, where nothing but the limit held the vehicle back. The game stops looking at
    ///     what is ahead of a vehicle that is faster than it can brake to its own idea of the
    ///     speed in one step, so beyond that the way has to be clear for the whole braking
    ///     distance: no junction, no crossing or merging lane, no vehicle too close. The method
    ///     and the distances are those of the mod AI Traffic Rules;
    ///   - speeding up is quicker or slower by the same share;
    ///   - a driver slower than the limit also brakes that much more gently, so earlier, for red
    ///     lights, stop signs, the vehicles in front of it, slower lanes and bends. Nobody brakes
    ///     harder than the game has it: it already brakes as hard as the vehicle can, by what the
    ///     prefab says for all vehicles of a kind (CarNavigationSystem.cs:449).
    ///
    /// The limit is the one the lane has, so TLM's speed limits are what a style is a share of.
    /// Left alone: what HighwayDrivingSystem leaves alone (<see cref="SteeredVehicles"/>), vehicles
    /// on a call, and vehicles that park, turn into a building or have just set off.
    /// </summary>
    public partial class DrivingStyleSystem : GameSystemBase
    {
        /// <summary>The game's priority of a vehicle that is not on a call
        /// (VehicleUtils.GetPriority). Above it are the vehicles that go first: those on a call,
        /// trams and trains.</summary>
        internal const int kOrdinaryPriority = 100;

        /// <summary>The game's priority of a vehicle on a call, for the lanes and lights ahead of
        /// it (VehicleUtils.GetPriority).</summary>
        private const int kOnCallPriority = 108;

        /// <summary>What the game reserves the lanes beside a vehicle on a call with, so that the
        /// others make room (CarNavigationSystem.ReserveNavigationLanes).</summary>
        private const int kClearedPriority = 102;

        private SimulationSystem _simulationSystem;
        private EntityQuery _vehicleQuery;
        private EntityQuery _onCallQuery;

        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<Car> _carType;
        private ComponentTypeHandle<CarNavigation> _navigationType;
        private ComponentTypeHandle<PseudoRandomSeed> _seedType;
        private ComponentTypeHandle<PrefabRef> _prefabRefType;
        private ComponentTypeHandle<Transform> _transformType;
        private ComponentTypeHandle<Moving> _movingType;
        private ComponentTypeHandle<Blocker> _blockerType;
        private ComponentTypeHandle<PersonalCar> _personalCarType;
        private ComponentTypeHandle<CarCurrentLane> _currentLaneType;
        private BufferTypeHandle<CarNavigationLane> _navigationLaneType;
        private BufferTypeHandle<LayoutElement> _layoutType;
        private ComponentLookup<LaneReservation> _laneReservationData;
        private ComponentLookup<LaneSignal> _laneSignalData;
        private ComponentLookup<Owner> _ownerData;
        private ComponentLookup<CarLane> _carLaneData;
        private ComponentLookup<SlaveLane> _slaveLaneData;
        private ComponentLookup<Curve> _curveData;
        private ComponentLookup<LaneCondition> _laneConditionData;
        private ComponentLookup<ObjectGeometryData> _geometryData;
        private ComponentLookup<Moving> _movingData;
        private ComponentLookup<Controller> _controllerData;
        private BufferLookup<SubLane> _subLanes;
        private BufferLookup<LaneObject> _laneObjects;
        private BufferLookup<LaneOverlap> _laneOverlaps;
        private VehicleLimitReader _vehicles;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _vehicleQuery = GetEntityQuery(SteeredVehicles.Query());
            // The vehicles the game sends on calls; buses and the like can be among them
            // (TransportCarAISystem).
            _onCallQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<UpdateFrame>(), ComponentType.ReadOnly<Moving>(),
                    ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<CarNavigationLane>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<Ambulance>(), ComponentType.ReadOnly<PoliceCar>(), ComponentType.ReadOnly<FireEngine>(),
                    ComponentType.ReadOnly<PublicTransport>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<TripSource>(),
                    ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<OutOfControl>(),
                },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _carType = GetComponentTypeHandle<Car>(isReadOnly: false);
            _navigationType = GetComponentTypeHandle<CarNavigation>(isReadOnly: false);
            _seedType = GetComponentTypeHandle<PseudoRandomSeed>(isReadOnly: true);
            _prefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            _transformType = GetComponentTypeHandle<Transform>(isReadOnly: true);
            _movingType = GetComponentTypeHandle<Moving>(isReadOnly: true);
            _blockerType = GetComponentTypeHandle<Blocker>(isReadOnly: true);
            _personalCarType = GetComponentTypeHandle<PersonalCar>(isReadOnly: true);
            _currentLaneType = GetComponentTypeHandle<CarCurrentLane>(isReadOnly: true);
            _navigationLaneType = GetBufferTypeHandle<CarNavigationLane>(isReadOnly: true);
            _layoutType = GetBufferTypeHandle<LayoutElement>(isReadOnly: true);
            _laneReservationData = GetComponentLookup<LaneReservation>(isReadOnly: false);
            _laneSignalData = GetComponentLookup<LaneSignal>(isReadOnly: false);
            _ownerData = GetComponentLookup<Owner>(isReadOnly: true);
            _carLaneData = GetComponentLookup<CarLane>(isReadOnly: true);
            _slaveLaneData = GetComponentLookup<SlaveLane>(isReadOnly: true);
            _curveData = GetComponentLookup<Curve>(isReadOnly: true);
            _laneConditionData = GetComponentLookup<LaneCondition>(isReadOnly: true);
            _geometryData = GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            _movingData = GetComponentLookup<Moving>(isReadOnly: true);
            _controllerData = GetComponentLookup<Controller>(isReadOnly: true);
            _subLanes = GetBufferLookup<SubLane>(isReadOnly: true);
            _laneObjects = GetBufferLookup<LaneObject>(isReadOnly: true);
            _laneOverlaps = GetBufferLookup<LaneOverlap>(isReadOnly: true);
            _vehicles = new VehicleLimitReader
            {
                m_PrefabRefData = GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_CarData = GetComponentLookup<CarData>(isReadOnly: true),
            };
            RequireForUpdate(_vehicleQuery);
        }

        protected override void OnUpdate()
        {
            DriverStyles styles = DriverStyles.Of(CitySettingsSystem.Current);
            if (styles.IsNeutral) return;

            // The query keeps the filter, and RequireForUpdate looks past it.
            _vehicleQuery.ResetFilter();
            var updateFrame = new UpdateFrame(_simulationSystem.frameIndex % SteeredVehicles.kVehicleGroups);
            _vehicleQuery.SetSharedComponentFilter(updateFrame);

            _entityType.Update(this);
            _carType.Update(this);
            _navigationType.Update(this);
            _seedType.Update(this);
            _prefabRefType.Update(this);
            _transformType.Update(this);
            _movingType.Update(this);
            _blockerType.Update(this);
            _personalCarType.Update(this);
            _currentLaneType.Update(this);
            _navigationLaneType.Update(this);
            _layoutType.Update(this);
            _laneReservationData.Update(this);
            _laneSignalData.Update(this);
            _ownerData.Update(this);
            _carLaneData.Update(this);
            _slaveLaneData.Update(this);
            _curveData.Update(this);
            _laneConditionData.Update(this);
            _geometryData.Update(this);
            _movingData.Update(this);
            _controllerData.Update(this);
            _subLanes.Update(this);
            _laneObjects.Update(this);
            _laneOverlaps.Update(this);
            _vehicles.Update(this);

            JobHandle dependency = Dependency;
            if (styles.m_RecklessShare > 0f)
            {
                _onCallQuery.ResetFilter();
                _onCallQuery.SetSharedComponentFilter(updateFrame);
                var onCallLanes = new NativeParallelHashSet<Entity>(64, Allocator.TempJob);
                var onCallJob = new OnCallJob
                {
                    m_CarType = _carType,
                    m_CurrentLaneType = _currentLaneType,
                    m_NavigationLaneType = _navigationLaneType,
                    m_OwnerData = _ownerData,
                    m_SlaveLaneData = _slaveLaneData,
                    m_SubLanes = _subLanes,
                    m_OnCallLanes = onCallLanes,
                };
                dependency = JobChunkExtensions.Schedule(onCallJob, _onCallQuery, dependency);
                var calmJob = new CalmJob
                {
                    m_EntityType = _entityType,
                    m_CarType = _carType,
                    m_CurrentLaneType = _currentLaneType,
                    m_NavigationLaneType = _navigationLaneType,
                    m_OwnerData = _ownerData,
                    m_SlaveLaneData = _slaveLaneData,
                    m_SubLanes = _subLanes,
                    m_OnCallLanes = onCallLanes,
                    m_LaneReservationData = _laneReservationData,
                    m_LaneSignalData = _laneSignalData,
                };
                // One after the other: two vehicles can have the same lane ahead of them.
                dependency = JobChunkExtensions.Schedule(calmJob, _vehicleQuery, dependency);
                onCallLanes.Dispose(dependency);
            }
            var styleJob = new StyleJob
            {
                m_EntityType = _entityType,
                m_CarType = _carType,
                m_NavigationType = _navigationType,
                m_SeedType = _seedType,
                m_PrefabRefType = _prefabRefType,
                m_TransformType = _transformType,
                m_MovingType = _movingType,
                m_BlockerType = _blockerType,
                m_PersonalCarType = _personalCarType,
                m_CurrentLaneType = _currentLaneType,
                m_NavigationLaneType = _navigationLaneType,
                m_LayoutType = _layoutType,
                m_CarLaneData = _carLaneData,
                m_CurveData = _curveData,
                m_LaneConditionData = _laneConditionData,
                m_LaneReservationData = _laneReservationData,
                m_LaneSignalData = _laneSignalData,
                m_GeometryData = _geometryData,
                m_MovingData = _movingData,
                m_ControllerData = _controllerData,
                m_LaneObjects = _laneObjects,
                m_LaneOverlaps = _laneOverlaps,
                m_Vehicles = _vehicles,
                m_Styles = styles,
                m_SimulationFrame = _simulationSystem.frameIndex,
            };
            Dependency = JobChunkExtensions.ScheduleParallel(styleJob, _vehicleQuery, dependency);
        }
    }
}
