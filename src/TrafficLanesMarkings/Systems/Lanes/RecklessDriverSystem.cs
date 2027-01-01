using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.City;
using CarLane = Game.Net.CarLane;
using Curve = Game.Net.Curve;
using DriveFlags = Game.Vehicles.CarLaneFlags;
using Edge = Game.Net.Edge;
using Moving = Game.Objects.Moving;
using NetLaneFlags = Game.Net.CarLaneFlags;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// The policy "Reckless drivers" (PolicyId.RecklessDrivers), first half: a reckless driver
    /// does not stop for red lights, stop signs and yield signs, and goes faster than the limit.
    ///
    /// The game decides both per vehicle from one value, the flag CarFlags.Emergency
    /// (VehicleUtils.GetPriority and GetSpeedLimitFactor): with it a vehicle passes signals and
    /// stop signs, does not give way (CarLaneSpeedIterator.cs:412, 425, 440, 1201) and may go at
    /// twice the limit, and the game still brakes it for every vehicle and pedestrian in its way.
    /// So the flag is on while CarNavigationSystem looks at a reckless driver, and only then:
    /// this system sets it right before, <see cref="DrivingStyleSystem"/> takes it off right after,
    /// undoes what the game does for others when an ambulance comes, and brings the speed down
    /// to the driver's own. No other system sees the flag on a reckless driver.
    ///
    /// A reckless driver behaves like any other, for that one look, where the flag would let
    /// it do more than it may: near a level crossing; where a real emergency vehicle or a
    /// tram has asked for the right of way on its lanes or the lanes beside them; and when the game is about to pick lanes for it and one of them is closed to it
    /// (bus lane, banned lane), because the game minds that less with the flag
    /// (CarLaneSelectIterator.cs:371). Its route is planned like everybody's, so bans, vehicle
    /// restrictions and lane connectors hold for it.
    /// </summary>
    public partial class RecklessDriverSystem : GameSystemBase
    {
        private SimulationSystem _simulationSystem;
        private EntityQuery _vehicleQuery;

        private ComponentTypeHandle<Car> _carType;
        private ComponentTypeHandle<PseudoRandomSeed> _seedType;
        private ComponentTypeHandle<PrefabRef> _prefabRefType;
        private ComponentTypeHandle<Moving> _movingType;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private ComponentTypeHandle<CarCurrentLane> _currentLaneType;
        private BufferTypeHandle<CarNavigationLane> _navigationLaneType;
        private BufferTypeHandle<PathElement> _pathElementType;
        private BufferTypeHandle<LayoutElement> _layoutType;
        private ComponentLookup<LaneReservation> _laneReservationData;
        private ComponentLookup<LaneSignal> _laneSignalData;
        private HighwayLaneReader _lanes;
        private VehicleLimitReader _vehicles;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _vehicleQuery = GetEntityQuery(SteeredVehicles.Query());
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _carType = GetComponentTypeHandle<Car>(isReadOnly: false);
            _seedType = GetComponentTypeHandle<PseudoRandomSeed>(isReadOnly: true);
            _prefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            _movingType = GetComponentTypeHandle<Moving>(isReadOnly: true);
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: true);
            _currentLaneType = GetComponentTypeHandle<CarCurrentLane>(isReadOnly: true);
            _navigationLaneType = GetBufferTypeHandle<CarNavigationLane>(isReadOnly: true);
            _pathElementType = GetBufferTypeHandle<PathElement>(isReadOnly: true);
            _layoutType = GetBufferTypeHandle<LayoutElement>(isReadOnly: true);
            _laneReservationData = GetComponentLookup<LaneReservation>(isReadOnly: true);
            _laneSignalData = GetComponentLookup<LaneSignal>(isReadOnly: true);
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
            if (styles.m_RecklessShare <= 0f) return;

            // The query keeps the filter, and RequireForUpdate looks past it.
            _vehicleQuery.ResetFilter();
            _vehicleQuery.SetSharedComponentFilter(new UpdateFrame(_simulationSystem.frameIndex % SteeredVehicles.kVehicleGroups));

            _carType.Update(this);
            _seedType.Update(this);
            _prefabRefType.Update(this);
            _movingType.Update(this);
            _pathOwnerType.Update(this);
            _currentLaneType.Update(this);
            _navigationLaneType.Update(this);
            _pathElementType.Update(this);
            _layoutType.Update(this);
            _laneReservationData.Update(this);
            _laneSignalData.Update(this);
            _lanes.Update(this);
            _vehicles.Update(this);

            var job = new HurryJob
            {
                m_CarType = _carType,
                m_SeedType = _seedType,
                m_PrefabRefType = _prefabRefType,
                m_MovingType = _movingType,
                m_PathOwnerType = _pathOwnerType,
                m_CurrentLaneType = _currentLaneType,
                m_NavigationLaneType = _navigationLaneType,
                m_PathElementType = _pathElementType,
                m_LayoutType = _layoutType,
                m_LaneReservationData = _laneReservationData,
                m_LaneSignalData = _laneSignalData,
                m_Lanes = _lanes,
                m_Vehicles = _vehicles,
                m_Styles = styles,
            };
            Dependency = JobChunkExtensions.ScheduleParallel(job, _vehicleQuery, Dependency);
        }

        [BurstCompile]
        private struct HurryJob : IJobChunk
        {
            // The game lines up at most this many lanes ahead of a vehicle
            // (CarNavigationSystem.cs:820).
            private const int kLanesAhead = 12;

            // Nothing is lined up behind these.
            private const DriveFlags kLastLane = DriveFlags.EndOfPath | DriveFlags.ParkingSpace | DriveFlags.Waypoint;

            public ComponentTypeHandle<Car> m_CarType;
            [ReadOnly] public ComponentTypeHandle<PseudoRandomSeed> m_SeedType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<Moving> m_MovingType;
            [ReadOnly] public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public BufferTypeHandle<PathElement> m_PathElementType;
            [ReadOnly] public BufferTypeHandle<LayoutElement> m_LayoutType;
            [ReadOnly] public ComponentLookup<LaneReservation> m_LaneReservationData;
            [ReadOnly] public ComponentLookup<LaneSignal> m_LaneSignalData;
            public HighwayLaneReader m_Lanes;
            public VehicleLimitReader m_Vehicles;
            public DriverStyles m_Styles;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<PseudoRandomSeed> seeds = chunk.GetNativeArray(ref m_SeedType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                NativeArray<Moving> movings = chunk.GetNativeArray(ref m_MovingType);
                NativeArray<PathOwner> pathOwners = chunk.GetNativeArray(ref m_PathOwnerType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                BufferAccessor<PathElement> pathElements = chunk.GetBufferAccessor(ref m_PathElementType);
                BufferAccessor<LayoutElement> layouts = chunk.GetBufferAccessor(ref m_LayoutType);
                for (int i = 0; i < chunk.Count; i++)
                {
                    if (!m_Styles.IsReckless(seeds[i])) continue;
                    Car car = cars[i];
                    if ((car.m_Flags & CarFlags.Emergency) != 0) continue;
                    if (!m_Vehicles.TryGetLimits(prefabRefs[i].m_Prefab, layouts, i, out CarData limits)) continue;
                    float near = SteeredVehicles.ClearDistance(in limits, math.length(movings[i].m_Velocity));
                    NetLaneFlags closed = VehicleUtils.GetForbiddenLaneFlags(car, isBicycle: false);
                    if (!MayHurry(currentLanes[i], navigationLanes[i], pathElements[i], pathOwners[i].m_ElementIndex, near, closed)) continue;
                    car.m_Flags |= CarFlags.Emergency | DriverStyles.kMark;
                    cars[i] = car;
                }
            }

            /// <summary>Whether the game may see the vehicle as one in a hurry this time.</summary>
            /// <param name="near">Metres ahead in which a level crossing counts.</param>
            /// <param name="closed">Marks of the lanes that are closed to the vehicle.</param>
            private bool MayHurry(in CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead, DynamicBuffer<PathElement> route, int routeIndex, float near, NetLaneFlags closed)
            {
                if ((current.m_LaneFlags & SteeredVehicles.kOffRoad) != 0) return false;
                DriveFlags last = ahead.Length != 0 ? ahead[ahead.Length - 1].m_Flags : current.m_LaneFlags;
                int first = math.max(0, routeIndex);
                // The game goes on with the list while it has room: it adds lanes from the route,
                // or marks the end once the route is used up. It picks lanes again after either,
                // and when the vehicle asks for it.
                bool hasRoom = (last & kLastLane) == 0 && ahead.Length < kLanesAhead;
                int added = hasRoom ? math.clamp(route.Length - first, 0, kLanesAhead - ahead.Length) : 0;
                bool picksLanes = hasRoom || (current.m_LaneFlags & DriveFlags.UpdateOptimalLane) != 0;

                if (!IsOpen(current.m_Lane, isNear: true, picksLanes, closed)) return false;
                if (current.m_ChangeLane != Entity.Null && !IsOpen(current.m_ChangeLane, isNear: true, picksLanes, closed)) return false;
                float distance = LengthOf(current.m_Lane, current.m_CurvePosition.xz);
                for (int i = 0; i < ahead.Length; i++)
                {
                    CarNavigationLane next = ahead[i];
                    if (!IsOpen(next.m_Lane, distance < near, picksLanes, closed)) return false;
                    distance += LengthOf(next.m_Lane, next.m_CurvePosition);
                }
                for (int i = first; i < first + added; i++)
                {
                    if (!IsRowOpen(m_Lanes.RouteLane(route[i].m_Target, out _), picksLanes, closed)) return false;
                }
                return true;
            }

            private bool IsOpen(Entity lane, bool isNear, bool picksLanes, NetLaneFlags closed)
            {
                if (!m_Lanes.m_CarLaneData.TryGetComponent(lane, out CarLane carLane)) return true;
                // The road up to the crossing has the mark as well, together with Approach.
                if (isNear && (carLane.m_Flags & (NetLaneFlags.LevelCrossing | NetLaneFlags.Approach)) == NetLaneFlags.LevelCrossing) return false;
                return IsRowOpen(lane, picksLanes, closed);
            }

            /// <summary>Whether nobody has asked for the right of way on the lane and those beside
            /// it and, when the game is about to choose between them, none is closed to the
            /// vehicle.</summary>
            private bool IsRowOpen(Entity lane, bool picksLanes, NetLaneFlags closed)
            {
                if (!m_Lanes.m_SlaveLaneData.TryGetComponent(lane, out SlaveLane slaveLane) || !m_Lanes.m_OwnerData.TryGetComponent(lane, out Owner owner)
                    || !m_Lanes.m_SubLanes.TryGetBuffer(owner.m_Owner, out DynamicBuffer<SubLane> lanes)) return !IsAskedFor(lane);
                int max = math.min(slaveLane.m_MaxIndex, lanes.Length - 1);
                bool hasChoice = picksLanes && max > slaveLane.m_MinIndex;
                for (int i = slaveLane.m_MinIndex; i <= max; i++)
                {
                    Entity beside = lanes[i].m_SubLane;
                    if (IsAskedFor(beside)) return false;
                    if (hasChoice && m_Lanes.m_CarLaneData.TryGetComponent(beside, out CarLane carLane) && (carLane.m_Flags & closed) != 0) return false;
                }
                return true;
            }

            /// <summary>Whether a vehicle that goes first, one on a call or a tram, has reserved
            /// the lane or asked its light for green.</summary>
            private bool IsAskedFor(Entity lane)
            {
                return (m_LaneReservationData.TryGetComponent(lane, out LaneReservation reservation) && reservation.GetPriority() > DrivingStyleSystem.kOrdinaryPriority)
                    || (m_LaneSignalData.TryGetComponent(lane, out LaneSignal signal) && signal.m_Priority > DrivingStyleSystem.kOrdinaryPriority);
            }

            private float LengthOf(Entity lane, float2 driven)
            {
                return m_Lanes.m_CurveData.TryGetComponent(lane, out Curve curve) ? curve.m_Length * math.abs(driven.y - driven.x) : 0f;
            }
        }
    }
}
