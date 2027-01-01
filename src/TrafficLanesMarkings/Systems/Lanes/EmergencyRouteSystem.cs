using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrafficLanesMarkings.Components;
using Ambulance = Game.Vehicles.Ambulance;
using CarLaneFlags = Game.Vehicles.CarLaneFlags;
using ConnectionLane = Game.Net.ConnectionLane;
using DeliveryTruck = Game.Vehicles.DeliveryTruck;
using FireEngine = Game.Vehicles.FireEngine;
using ParkingLane = Game.Net.ParkingLane;
using PoliceCar = Game.Vehicles.PoliceCar;
using TripSource = Game.Objects.TripSource;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps vehicles that are not on a call off the junction lanes for emergency vehicles
    /// (Components/EmergencyLane) where the route planner cannot tell. The path edge of such a
    /// lane bans other vehicle types and costs more than any other route for a police car, fire
    /// engine or ambulance without a call (CustomLanesModifiedSystem.Emergency.cs). Four cases
    /// get through all the same:
    ///
    ///   - A police car on patrol that needs a new route on its way asks for it as one on a call
    ///     does, by time alone (PoliceCarAISystem.FindNewPath). This system asks again for it,
    ///     with the same request plus a vehicle type those lanes are closed to.
    ///   - A vehicle that has no other way to where it is going. Without these lanes the planner
    ///     would have found no route, and that is what the vehicle is told: its own AI does the
    ///     rest.
    ///   - A delivery truck sets off on the route its company found, and companies ask without a
    ///     vehicle type (ResourceBuyerSystem, ResourceExporterSystem, StorageTransferSystem). Its
    ///     own AI asks with one, so the route is marked obsolete.
    ///   - A police car whose call is cancelled on the way joins its next route to the one it is
    ///     on (PoliceCarAISystem.SelectNextDispatch), and the lanes it has lined up until there
    ///     stay (CarNavigationLane, up to 12). It gets a new route from where it is. Lanes the
    ///     game has reserved for it are left alone: it is too close to them to stop.
    ///
    /// Whether a vehicle is on a call is the game's own mark, CarFlags.Emergency. The AI sets it when
    /// it takes over a new route, so routes it has not looked at yet are left alone, and the
    /// lane a route starts on does not count: the call may have ended there.
    ///
    /// Runs right before CarNavigationSystem, for the sixteenth of the vehicles that system is
    /// about to handle, so no lane of such a route is entered. Idle while there is no lane for emergency
    /// vehicles.
    /// </summary>
    public partial class EmergencyRouteSystem : GameSystemBase
    {
        // CarNavigationSystem handles a sixteenth of the vehicles each frame
        // (CarNavigationSystem.OnUpdate).
        private const uint kVehicleGroups = 16;

        private SimulationSystem _simulationSystem;
        private PathfindSetupSystem _pathfindSetupSystem;
        private EntityQuery _vehicleQuery;
        private EntityQuery _laneQuery;

        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<Car> _carType;
        private ComponentTypeHandle<Target> _targetType;
        private ComponentTypeHandle<PrefabRef> _prefabRefType;
        private ComponentTypeHandle<PoliceCar> _policeCarType;
        private ComponentTypeHandle<DeliveryTruck> _deliveryTruckType;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private ComponentTypeHandle<CarCurrentLane> _currentLaneType;
        private BufferTypeHandle<PathElement> _pathElementType;
        private BufferTypeHandle<CarNavigationLane> _navigationLaneType;
        private ComponentLookup<EmergencyLane> _emergencyLanes;
        private ComponentLookup<CarData> _carData;
        private ComponentLookup<ParkingLane> _parkingLaneData;
        private ComponentLookup<ConnectionLane> _connectionLaneData;
        private ComponentLookup<PrefabRef> _prefabRefData;
        private ComponentLookup<ObjectGeometryData> _objectGeometryData;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _pathfindSetupSystem = World.GetOrCreateSystemManaged<PathfindSetupSystem>();
            // Without the vehicles CarNavigationSystem and the police cars' AI leave alone.
            _vehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<UpdateFrame>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Target>(), ComponentType.ReadWrite<PathOwner>(), ComponentType.ReadWrite<PathElement>(),
                    ComponentType.ReadWrite<CarCurrentLane>(), ComponentType.ReadOnly<CarNavigationLane>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<PoliceCar>(), ComponentType.ReadOnly<FireEngine>(),
                    ComponentType.ReadOnly<Ambulance>(), ComponentType.ReadOnly<DeliveryTruck>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<TripSource>(),
                    ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<OutOfControl>(),
                },
            });
            _laneQuery = GetEntityQuery(ComponentType.ReadOnly<EmergencyLane>());
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _carType = GetComponentTypeHandle<Car>(isReadOnly: true);
            _targetType = GetComponentTypeHandle<Target>(isReadOnly: true);
            _prefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            _policeCarType = GetComponentTypeHandle<PoliceCar>(isReadOnly: true);
            _deliveryTruckType = GetComponentTypeHandle<DeliveryTruck>(isReadOnly: true);
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: false);
            _currentLaneType = GetComponentTypeHandle<CarCurrentLane>(isReadOnly: false);
            _pathElementType = GetBufferTypeHandle<PathElement>(isReadOnly: false);
            _navigationLaneType = GetBufferTypeHandle<CarNavigationLane>(isReadOnly: true);
            _emergencyLanes = GetComponentLookup<EmergencyLane>(isReadOnly: true);
            _carData = GetComponentLookup<CarData>(isReadOnly: true);
            _parkingLaneData = GetComponentLookup<ParkingLane>(isReadOnly: true);
            _connectionLaneData = GetComponentLookup<ConnectionLane>(isReadOnly: true);
            _prefabRefData = GetComponentLookup<PrefabRef>(isReadOnly: true);
            _objectGeometryData = GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            RequireForUpdate(_vehicleQuery);
            RequireForUpdate(_laneQuery);
        }

        protected override void OnUpdate()
        {
            // The query keeps the filter, and RequireForUpdate looks past it.
            _vehicleQuery.ResetFilter();
            _vehicleQuery.SetSharedComponentFilter(new UpdateFrame(_simulationSystem.frameIndex % kVehicleGroups));

            _entityType.Update(this);
            _carType.Update(this);
            _targetType.Update(this);
            _prefabRefType.Update(this);
            _policeCarType.Update(this);
            _deliveryTruckType.Update(this);
            _pathOwnerType.Update(this);
            _currentLaneType.Update(this);
            _pathElementType.Update(this);
            _navigationLaneType.Update(this);
            _emergencyLanes.Update(this);
            _carData.Update(this);
            _parkingLaneData.Update(this);
            _connectionLaneData.Update(this);
            _prefabRefData.Update(this);
            _objectGeometryData.Update(this);
            var job = new CheckRoutesJob
            {
                m_EntityType = _entityType,
                m_CarType = _carType,
                m_TargetType = _targetType,
                m_PrefabRefType = _prefabRefType,
                m_PoliceCarType = _policeCarType,
                m_DeliveryTruckType = _deliveryTruckType,
                m_PathOwnerType = _pathOwnerType,
                m_CurrentLaneType = _currentLaneType,
                m_PathElementType = _pathElementType,
                m_NavigationLaneType = _navigationLaneType,
                m_EmergencyLanes = _emergencyLanes,
                m_CarData = _carData,
                m_ParkingLaneData = _parkingLaneData,
                m_ConnectionLaneData = _connectionLaneData,
                m_PrefabRefData = _prefabRefData,
                m_ObjectGeometryData = _objectGeometryData,
                // The game's own queue for route requests, asked for as the police cars' AI does.
                m_PathfindQueue = _pathfindSetupSystem.GetQueue(this, 64).AsParallelWriter(),
            };
            Dependency = JobChunkExtensions.ScheduleParallel(job, _vehicleQuery, Dependency);
            _pathfindSetupSystem.AddQueueWriter(Dependency);
        }

        [BurstCompile]
        private struct CheckRoutesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Car> m_CarType;
            [ReadOnly] public ComponentTypeHandle<Target> m_TargetType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<PoliceCar> m_PoliceCarType;
            [ReadOnly] public ComponentTypeHandle<DeliveryTruck> m_DeliveryTruckType;
            public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            public BufferTypeHandle<PathElement> m_PathElementType;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public ComponentLookup<EmergencyLane> m_EmergencyLanes;
            [ReadOnly] public ComponentLookup<CarData> m_CarData;
            [ReadOnly] public ComponentLookup<ParkingLane> m_ParkingLaneData;
            [ReadOnly] public ComponentLookup<ConnectionLane> m_ConnectionLaneData;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometryData;
            public NativeQueue<SetupQueueItem>.ParallelWriter m_PathfindQueue;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> vehicles = chunk.GetNativeArray(m_EntityType);
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<Target> targets = chunk.GetNativeArray(ref m_TargetType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                NativeArray<PoliceCar> policeCars = chunk.GetNativeArray(ref m_PoliceCarType);
                NativeArray<PathOwner> pathOwners = chunk.GetNativeArray(ref m_PathOwnerType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<PathElement> paths = chunk.GetBufferAccessor(ref m_PathElementType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                bool isTruck = chunk.Has(ref m_DeliveryTruckType);
                for (int i = 0; i < vehicles.Length; i++)
                {
                    if ((cars[i].m_Flags & CarFlags.Emergency) != 0) continue;
                    PathOwner pathOwner = pathOwners[i];
                    const PathFlags unsettled = PathFlags.Pending | PathFlags.Scheduled | PathFlags.Updated | PathFlags.Obsolete
                        | PathFlags.DivertObsolete | PathFlags.Failed | PathFlags.Stuck;
                    if ((pathOwner.m_State & unsettled) != 0) continue;
                    bool isInRoute = HasEmergencyLaneAhead(paths[i], pathOwner.m_ElementIndex);
                    if (!isInRoute && !HasEmergencyLaneLinedUp(navigationLanes[i])) continue;

                    if (policeCars.Length != 0 && (policeCars[i].m_State & PoliceCarFlags.Returning) == 0)
                    {
                        CarCurrentLane currentLane = currentLanes[i];
                        AskAgain(vehicles[i], prefabRefs[i], targets[i], ref currentLane, ref pathOwner);
                        currentLanes[i] = currentLane;
                    }
                    // Lined up only, the lane is from before: a route its AI asks for now avoids it.
                    else if (isTruck || !isInRoute)
                    {
                        pathOwner.m_State |= PathFlags.Obsolete;
                    }
                    else
                    {
                        paths[i].Clear();
                        pathOwner.m_ElementIndex = 0;
                        pathOwner.m_State |= PathFlags.Failed;
                    }
                    pathOwners[i] = pathOwner;
                }
            }

            private bool HasEmergencyLaneAhead(DynamicBuffer<PathElement> path, int start)
            {
                for (int i = start; i < path.Length; i++)
                {
                    if ((path[i].m_Flags & PathElementFlags.PathStart) == 0 && m_EmergencyLanes.HasComponent(path[i].m_Target)) return true;
                }
                return false;
            }

            /// <summary>Only lanes a new route takes back count (CarNavigationSystem.ClearNavigationLanes).</summary>
            private bool HasEmergencyLaneLinedUp(DynamicBuffer<CarNavigationLane> lanes)
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    if ((lanes[i].m_Flags & (CarLaneFlags.Reserved | CarLaneFlags.ClearedForPathfind)) == 0 && m_EmergencyLanes.HasComponent(lanes[i].m_Lane)) return true;
                }
                return false;
            }

            /// <summary>The request of a police car on patrol (PoliceCarAISystem.FindNewPath)
            /// with one vehicle type more. If there is no route for it, the game answers that
            /// as always.</summary>
            private void AskAgain(Entity vehicle, PrefabRef prefabRef, Target target, ref CarCurrentLane currentLane, ref PathOwner pathOwner)
            {
                var parameters = new PathfindParameters
                {
                    m_MaxSpeed = m_CarData[prefabRef.m_Prefab].m_MaxSpeed,
                    m_WalkSpeed = 5.555556f,
                    m_Weights = new PathfindWeights(1f, 0f, 0f, 0f),
                    m_Methods = PathMethod.Road | PathMethod.SpecialParking,
                    m_ParkingTarget = VehicleUtils.GetParkingSource(vehicle, currentLane, ref m_ParkingLaneData, ref m_ConnectionLaneData),
                    m_ParkingDelta = currentLane.m_CurvePosition.z,
                    m_ParkingSize = VehicleUtils.GetParkingSize(vehicle, ref m_PrefabRefData, ref m_ObjectGeometryData),
                    m_IgnoredRules = RuleFlags.ForbidCombustionEngines | RuleFlags.ForbidTransitTraffic | RuleFlags.ForbidHeavyTraffic
                        | RuleFlags.ForbidPrivateTraffic | RuleFlags.ForbidSlowTraffic | RuleFlags.AvoidBicycles,
                    m_VehicleTypes = CarTypes.Police | CustomLanesModifiedSystem.kTlmNotOnCall,
                };
                var origin = new SetupQueueTarget
                {
                    m_Type = SetupTargetType.CurrentLocation,
                    m_Methods = PathMethod.Road | PathMethod.SpecialParking,
                    m_RoadTypes = RoadTypes.Car,
                };
                var destination = new SetupQueueTarget
                {
                    m_Type = SetupTargetType.CurrentLocation,
                    m_Methods = PathMethod.Road,
                    m_RoadTypes = RoadTypes.Car,
                    m_Entity = target.m_Target,
                };
                VehicleUtils.SetupPathfind(ref currentLane, ref pathOwner, m_PathfindQueue, new SetupQueueItem(vehicle, parameters, origin, destination));
            }
        }
    }
}
