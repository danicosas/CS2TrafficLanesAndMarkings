using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using CarLane = Game.Net.CarLane;
using Edge = Game.Net.Edge;
using Moving = Game.Objects.Moving;
using OutsideConnection = Game.Net.OutsideConnection;
using PersonalCar = Game.Vehicles.PersonalCar;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// The highway policies about how vehicles drive (PolicyId.HighwayLaneRules is about how
    /// lanes connect: CustomLaneSystem.Highway.cs). On roads with the game's highway
    /// rules:
    ///   - HighwayKeepLane: a vehicle stays in its lane, and in the lane that one leads to at
    ///     the next junctions, until its route needs another lane, its lane ends or it is held
    ///     up by a clearly slower vehicle and the lane beside it is clear;
    ///   - HighwayMoveOver: a vehicle that needs another lane further on, for an exit or a
    ///     split, changes to it HighwayMoveOverDistance metres before that point;
    ///   - HighwaySlowLane: the first, and vehicles also go back to the slow lane, one lane at a
    ///     time, when there is room; trucks do not pass;
    ///   - HighwayHeavySlowLane: that for trucks alone, also while the first and third are off;
    ///     and trucks pass as cars do.
    ///
    /// The game's car navigation is not replaced. A vehicle carries the next lanes of its route
    /// in a list (CarNavigationLane) and the game picks among the lanes side by side by cost, but
    /// leaves an entry alone that has the flag FixedLane (CarLaneSelectIterator.cs:72, 388, 659), and
    /// moves the vehicle to a lane that leads there. Right before CarNavigationSystem runs, for
    /// the sixteenth of the vehicles it is about to handle, this system enters the lanes wanted,
    /// with that flag, and asks for a new choice (UpdateOptimalLane). Its own entries carry a
    /// mark (kMark), so that they can be changed or taken back on the vehicle's next turn. What
    /// it takes no part in stays the game's choice.
    ///
    /// Only lanes the route already goes through and that are open to the vehicle are ever
    /// entered, so vehicle restrictions, lane connectors, arrows, bans and speed limits decide
    /// first. Left alone: emergency vehicles on a call; ambulances, police cars and fire engines
    /// in general; public transport; bicycles; vehicles out of control or standing still, held
    /// up by a blocked lane, in a queue, or not up to speed yet on a highway that comes in from
    /// outside the map; vehicles that may use bus lanes, where there is one; vehicles in a lane
    /// that ends (the game merges them); lanes the game or another mod has settled.
    /// </summary>
    public partial class HighwayDrivingSystem : GameSystemBase
    {
        private const uint kVehicleGroups = SteeredVehicles.kVehicleGroups;
        private const uint kEntryCheckFrames = 256;

        private SimulationSystem _simulationSystem;
        private CityConfigurationSystem _cityConfigurationSystem;
        private EntityQuery _vehicleQuery;
        private EntityQuery _borderQuery;

        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<Car> _carType;
        private ComponentTypeHandle<PseudoRandomSeed> _seedType;
        private ComponentTypeHandle<PrefabRef> _prefabRefType;
        private ComponentTypeHandle<Moving> _movingType;
        private ComponentTypeHandle<Blocker> _blockerType;
        private ComponentTypeHandle<CarNavigation> _navigationType;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private ComponentTypeHandle<PersonalCar> _personalCarType;
        private BufferTypeHandle<LayoutElement> _layoutType;
        private BufferTypeHandle<PathElement> _pathElementType;
        private ComponentTypeHandle<CarCurrentLane> _currentLaneType;
        private BufferTypeHandle<CarNavigationLane> _navigationLaneType;
        private ComponentLookup<CarData> _carData;
        private ComponentLookup<Moving> _movingData;
        private ComponentLookup<Controller> _controllerData;
        private BufferLookup<LaneObject> _laneObjects;
        private BufferLookup<ConnectedEdge> _connectedEdges;
        private HighwayLaneReader _lanes;

        // Highways within a kilometre of the edge of the map, and the nodes between them, with the
        // way driven from there in metres: x for lanes that run from the road's start to its end, y
        // for the others.
        private NativeParallelHashMap<Entity, float2> _entryRoads;
        private bool _entryKnown;
        private uint _entryFrame;
        private int _entryVersion;
        private JobHandle _lastJob;

        // Turns left in which vehicles still get this system's entries taken back after the last
        // of the policies is switched off, or after a load with all of them off.
        private uint _cleanupFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _vehicleQuery = GetEntityQuery(SteeredVehicles.Query());
            _borderQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadOnly<OutsideConnection>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _carType = GetComponentTypeHandle<Car>(isReadOnly: true);
            _seedType = GetComponentTypeHandle<PseudoRandomSeed>(isReadOnly: true);
            _prefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            _movingType = GetComponentTypeHandle<Moving>(isReadOnly: true);
            _blockerType = GetComponentTypeHandle<Blocker>(isReadOnly: true);
            _navigationType = GetComponentTypeHandle<CarNavigation>(isReadOnly: true);
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: true);
            _personalCarType = GetComponentTypeHandle<PersonalCar>(isReadOnly: true);
            _layoutType = GetBufferTypeHandle<LayoutElement>(isReadOnly: true);
            _pathElementType = GetBufferTypeHandle<PathElement>(isReadOnly: true);
            _currentLaneType = GetComponentTypeHandle<CarCurrentLane>(isReadOnly: false);
            _navigationLaneType = GetBufferTypeHandle<CarNavigationLane>(isReadOnly: false);
            _carData = GetComponentLookup<CarData>(isReadOnly: true);
            _movingData = GetComponentLookup<Moving>(isReadOnly: true);
            _controllerData = GetComponentLookup<Controller>(isReadOnly: true);
            _laneObjects = GetBufferLookup<LaneObject>(isReadOnly: true);
            _connectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true);
            _lanes = new HighwayLaneReader
            {
                m_OwnerData = GetComponentLookup<Owner>(isReadOnly: true),
                m_LaneData = GetComponentLookup<Lane>(isReadOnly: true),
                m_CarLaneData = GetComponentLookup<CarLane>(isReadOnly: true),
                m_SlaveLaneData = GetComponentLookup<SlaveLane>(isReadOnly: true),
                m_MasterLaneData = GetComponentLookup<MasterLane>(isReadOnly: true),
                m_CurveData = GetComponentLookup<Curve>(isReadOnly: true),
                m_EdgeData = GetComponentLookup<Edge>(isReadOnly: true),
                m_EdgeLaneData = GetComponentLookup<EdgeLane>(isReadOnly: true),
                m_SubLanes = GetBufferLookup<SubLane>(isReadOnly: true),
            };
            _entryRoads = new NativeParallelHashMap<Entity, float2>(128, Allocator.Persistent);
            RequireForUpdate(_vehicleQuery);
        }

        protected override void OnDestroy()
        {
            _lastJob.Complete();
            _entryRoads.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // The entries are saved with the vehicles; a city whose policies are off now may
            // have been saved with one of them on.
            _cleanupFrames = kVehicleGroups;
            _entryKnown = false;
        }

        protected override void OnUpdate()
        {
            CitySettings city = CitySettingsSystem.Current;
            bool keepLane = city.IsSet(PolicyId.HighwayKeepLane);
            bool slowLane = city.IsSet(PolicyId.HighwaySlowLane);
            bool moveOver = city.IsSet(PolicyId.HighwayMoveOver);
            bool heavySlowLane = city.IsSet(PolicyId.HighwayHeavySlowLane);
            if (keepLane || slowLane || moveOver || heavySlowLane) _cleanupFrames = kVehicleGroups;
            else if (_cleanupFrames > 0) _cleanupFrames--;
            else return;

            uint frame = _simulationSystem.frameIndex;
            // The query keeps the filter, and RequireForUpdate looks past it.
            _vehicleQuery.ResetFilter();
            _vehicleQuery.SetSharedComponentFilter(new UpdateFrame(frame % kVehicleGroups));

            _entityType.Update(this);
            _carType.Update(this);
            _seedType.Update(this);
            _prefabRefType.Update(this);
            _movingType.Update(this);
            _blockerType.Update(this);
            _navigationType.Update(this);
            _pathOwnerType.Update(this);
            _personalCarType.Update(this);
            _layoutType.Update(this);
            _pathElementType.Update(this);
            _currentLaneType.Update(this);
            _navigationLaneType.Update(this);
            _carData.Update(this);
            _movingData.Update(this);
            _controllerData.Update(this);
            _laneObjects.Update(this);
            _lanes.Update(this);
            _lanes.m_LeftHandTraffic = _cityConfigurationSystem.leftHandTraffic;

            JobHandle dependency = keepLane || slowLane || heavySlowLane ? FindEntryRoads(frame) : Dependency;
            var job = new DriveJob
            {
                m_EntityType = _entityType,
                m_CarType = _carType,
                m_SeedType = _seedType,
                m_PrefabRefType = _prefabRefType,
                m_MovingType = _movingType,
                m_BlockerType = _blockerType,
                m_NavigationType = _navigationType,
                m_PathOwnerType = _pathOwnerType,
                m_PersonalCarType = _personalCarType,
                m_LayoutType = _layoutType,
                m_PathElementType = _pathElementType,
                m_CurrentLaneType = _currentLaneType,
                m_NavigationLaneType = _navigationLaneType,
                m_CarData = _carData,
                m_MovingData = _movingData,
                m_ControllerData = _controllerData,
                m_LaneObjects = _laneObjects,
                m_Lanes = _lanes,
                m_EntryRoads = _entryRoads,
                m_Styles = DriverStyles.Of(city),
                m_KeepLane = keepLane || slowLane,
                m_SlowLane = slowLane,
                m_HeavySlowLane = heavySlowLane,
                m_MoveOver = moveOver,
                m_MoveOverDistance = city.Get(PolicyId.HighwayMoveOverDistance),
            };
            Dependency = JobChunkExtensions.ScheduleParallel(job, _vehicleQuery, dependency);
            _lastJob = Dependency;
        }

        /// <summary>Collects the highways near the edge of the map again when roads have been
        /// built or removed; looks for that every few seconds.</summary>
        private JobHandle FindEntryRoads(uint frame)
        {
            if (_entryKnown && frame - _entryFrame < kEntryCheckFrames) return Dependency;
            _entryFrame = frame;
            int version = EntityManager.GetComponentOrderVersion<Edge>();
            if (_entryKnown && version == _entryVersion) return Dependency;
            _entryKnown = true;
            _entryVersion = version;
            _connectedEdges.Update(this);
            NativeArray<Entity> borderNodes = _borderQuery.ToEntityArray(Allocator.TempJob);
            var job = new FindEntryRoadsJob
            {
                m_BorderNodes = borderNodes,
                m_ConnectedEdges = _connectedEdges,
                m_Lanes = _lanes,
                m_Roads = _entryRoads,
            };
            JobHandle handle = IJobExtensions.Schedule(job, JobHandle.CombineDependencies(Dependency, _lastJob));
            borderNodes.Dispose(handle);
            return handle;
        }
    }
}
