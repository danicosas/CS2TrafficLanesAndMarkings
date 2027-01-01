using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using CarLane = Game.Net.CarLane;
using Curve = Game.Net.Curve;
using DriveFlags = Game.Vehicles.CarLaneFlags;
using LaneOverlap = Game.Net.LaneOverlap;
using Moving = Game.Objects.Moving;
using NetLaneFlags = Game.Net.CarLaneFlags;
using PersonalCar = Game.Vehicles.PersonalCar;
using SubLane = Game.Net.SubLane;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Lanes
{
    // The jobs of DrivingStyleSystem.
    public partial class DrivingStyleSystem
    {
        /// <summary>
        /// Lists the lanes for which a vehicle that really is on a call may just have asked for the
        /// right of way: those it is on and those ahead of it, with the lanes beside them. Only for
        /// the vehicles the game handled together with the reckless drivers; what the others asked
        /// for was there before, and RecklessDriverSystem saw it.
        /// </summary>
        [BurstCompile]
        private struct OnCallJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<Car> m_CarType;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
            [ReadOnly] public ComponentLookup<SlaveLane> m_SlaveLaneData;
            [ReadOnly] public BufferLookup<SubLane> m_SubLanes;
            public NativeParallelHashSet<Entity> m_OnCallLanes;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                for (int i = 0; i < chunk.Count; i++)
                {
                    if ((cars[i].m_Flags & CarFlags.Emergency) == 0) continue;
                    // The lane it changes to lies beside the one it is on.
                    AddWithLanesBeside(currentLanes[i].m_Lane);
                    DynamicBuffer<CarNavigationLane> ahead = navigationLanes[i];
                    for (int j = 0; j < ahead.Length; j++) AddWithLanesBeside(ahead[j].m_Lane);
                }
            }

            private void AddWithLanesBeside(Entity lane)
            {
                m_OnCallLanes.Add(lane);
                if (!m_SlaveLaneData.TryGetComponent(lane, out SlaveLane slaveLane) || !m_OwnerData.TryGetComponent(lane, out Owner owner)
                    || !m_SubLanes.TryGetBuffer(owner.m_Owner, out DynamicBuffer<SubLane> lanes)) return;
                int max = math.min(slaveLane.m_MaxIndex, lanes.Length - 1);
                for (int i = slaveLane.m_MinIndex; i <= max; i++) m_OnCallLanes.Add(lanes[i].m_SubLane);
            }
        }

        /// <summary>
        /// While the game looked at a reckless driver as at one on a call (RecklessDriverSystem),
        /// it also did for it what it does for an ambulance: asked the traffic lights ahead for
        /// green, had the lanes beside it cleared and its own lanes kept free
        /// (CarNavigationSystem.ReserveNavigationLanes). This brings all of that down to what the
        /// game does for an ordinary vehicle, before anybody reads it. What an emergency vehicle
        /// or a tram asked for stays: where one of them had done so before, on a lane of the driver
        /// or beside it, the driver was not let through; where one did in the same step, the lane
        /// is in <see cref="m_OnCallLanes"/>; and only the exact numbers the game writes for a
        /// vehicle on a call are lowered, which a tram's and a train's are not.
        /// </summary>
        [BurstCompile]
        private struct CalmJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Car> m_CarType;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
            [ReadOnly] public ComponentLookup<SlaveLane> m_SlaveLaneData;
            [ReadOnly] public BufferLookup<SubLane> m_SubLanes;
            [ReadOnly] public NativeParallelHashSet<Entity> m_OnCallLanes;
            public ComponentLookup<LaneReservation> m_LaneReservationData;
            public ComponentLookup<LaneSignal> m_LaneSignalData;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                for (int i = 0; i < chunk.Count; i++)
                {
                    if ((cars[i].m_Flags & DriverStyles.kMark) == 0) continue;
                    CarCurrentLane current = currentLanes[i];
                    Calm(entities[i], current.m_Lane);
                    if (current.m_ChangeLane != Entity.Null) Calm(entities[i], current.m_ChangeLane);
                    DynamicBuffer<CarNavigationLane> ahead = navigationLanes[i];
                    for (int j = 0; j < ahead.Length; j++) Calm(entities[i], ahead[j].m_Lane);
                }
            }

            private void Calm(Entity vehicle, Entity lane)
            {
                if (m_LaneSignalData.TryGetComponent(lane, out LaneSignal signal) && signal.m_Petitioner == vehicle && signal.m_Priority == kOnCallPriority
                    && !m_OnCallLanes.Contains(lane))
                {
                    signal.m_Priority = (sbyte)kOrdinaryPriority;
                    m_LaneSignalData[lane] = signal;
                }
                LowerReservation(lane, kOnCallPriority, kOrdinaryPriority);

                // An ordinary vehicle reserves nothing in the lanes beside its own.
                if (!m_SlaveLaneData.TryGetComponent(lane, out SlaveLane slaveLane) || !m_OwnerData.TryGetComponent(lane, out Owner owner)
                    || !m_SubLanes.TryGetBuffer(owner.m_Owner, out DynamicBuffer<SubLane> lanes)) return;
                int max = math.min(slaveLane.m_MaxIndex, lanes.Length - 1);
                for (int i = slaveLane.m_MinIndex; i <= max; i++)
                {
                    Entity beside = lanes[i].m_SubLane;
                    if (beside != lane) LowerReservation(beside, kClearedPriority, 0);
                }
            }

            private void LowerReservation(Entity lane, int from, int to)
            {
                if (!m_LaneReservationData.TryGetComponent(lane, out LaneReservation reservation) || reservation.m_Next.m_Priority != from
                    || m_OnCallLanes.Contains(lane)) return;
                reservation.m_Next.m_Priority = (byte)to;
                m_LaneReservationData[lane] = reservation;
            }
        }

        /// <summary>What the job knows about the vehicle whose speed it sets.</summary>
        private struct Driver
        {
            public Entity m_Entity;
            /// <summary>What the vehicle can do.</summary>
            public CarData m_Limits;
            public float m_Speed;
            /// <summary>Its own speed as a share of the limit.</summary>
            public float m_Share;
            /// <summary>The share of the limit the game let it go up to this time.</summary>
            public float m_GameShare;
            /// <summary>Metres from its position to where it is on its lane by CarCurrentLane,
            /// which is the point it steers for.</summary>
            public float m_Lead;
            /// <summary>Metres from its position to its front end.</summary>
            public float m_Front;
            /// <summary>The game's step with the time the driver takes to react
            /// (VehicleUtils.GetDrivingStyle).</summary>
            public float m_SafeStep;

            /// <summary>The game let it pass lights and stop signs this time.</summary>
            public readonly bool IsHurried => m_GameShare > 1f;
        }

        [BurstCompile]
        private struct StyleJob : IJobChunk
        {
            // The share of the limit the game allows a vehicle on a call
            // (VehicleUtils.GetSpeedLimitFactor).
            private const float kHurryShare = 2f;

            // Nobody goes slower than this because of a style: 10 km/h, as in Traffic Manager:
            // President Edition (VehicleBehaviorManager.MIN_SPEED). In metres a second.
            private const float kSlowest = 10f / 3.6f;

            // Up to the first of these parts of one step's braking above the game's own speed the
            // game still sees everything ahead; the second is what is asked for there.
            private const float kSeenPart = 0.9f;
            private const float kRaisedPart = 0.8f;

            // Below this speed (metres a second) the game alone brings a vehicle to a halt, so that
            // nobody stands still because of a style. The speed at which the game has vehicles
            // creep up to what blocks them (CarLaneSpeedIterator.UpdateMaxSpeed).
            private const float kCreep = 3f;

            // The route stops or leaves the road there.
            private const DriveFlags kStops = DriveFlags.EndOfPath | DriveFlags.TransformTarget | DriveFlags.ParkingSpace
                | DriveFlags.Waypoint | DriveFlags.GroupTarget | DriveFlags.Interruption | DriveFlags.Connection | DriveFlags.Area;

            // Lanes in a junction where somebody has to wait for somebody.
            private const NetLaneFlags kGiveWay = NetLaneFlags.TrafficLights | NetLaneFlags.LevelCrossing | NetLaneFlags.Stop
                | NetLaneFlags.Yield | NetLaneFlags.Roundabout | NetLaneFlags.Unsafe | NetLaneFlags.Forbidden;

            [ReadOnly] public EntityTypeHandle m_EntityType;
            public ComponentTypeHandle<Car> m_CarType;
            public ComponentTypeHandle<CarNavigation> m_NavigationType;
            [ReadOnly] public ComponentTypeHandle<PseudoRandomSeed> m_SeedType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<Transform> m_TransformType;
            [ReadOnly] public ComponentTypeHandle<Moving> m_MovingType;
            [ReadOnly] public ComponentTypeHandle<Blocker> m_BlockerType;
            [ReadOnly] public ComponentTypeHandle<PersonalCar> m_PersonalCarType;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            [ReadOnly] public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public BufferTypeHandle<LayoutElement> m_LayoutType;
            [ReadOnly] public ComponentLookup<CarLane> m_CarLaneData;
            [ReadOnly] public ComponentLookup<Curve> m_CurveData;
            [ReadOnly] public ComponentLookup<LaneCondition> m_LaneConditionData;
            [ReadOnly] public ComponentLookup<LaneReservation> m_LaneReservationData;
            [ReadOnly] public ComponentLookup<LaneSignal> m_LaneSignalData;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_GeometryData;
            [ReadOnly] public ComponentLookup<Moving> m_MovingData;
            [ReadOnly] public ComponentLookup<Controller> m_ControllerData;
            [ReadOnly] public BufferLookup<LaneObject> m_LaneObjects;
            [ReadOnly] public BufferLookup<LaneOverlap> m_LaneOverlaps;
            public VehicleLimitReader m_Vehicles;
            public DriverStyles m_Styles;
            public uint m_SimulationFrame;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<CarNavigation> navigations = chunk.GetNativeArray(ref m_NavigationType);
                NativeArray<PseudoRandomSeed> seeds = chunk.GetNativeArray(ref m_SeedType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                NativeArray<Transform> transforms = chunk.GetNativeArray(ref m_TransformType);
                NativeArray<Moving> movings = chunk.GetNativeArray(ref m_MovingType);
                NativeArray<Blocker> blockers = chunk.GetNativeArray(ref m_BlockerType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                BufferAccessor<LayoutElement> layouts = chunk.GetBufferAccessor(ref m_LayoutType);
                bool isPersonal = chunk.Has(ref m_PersonalCarType);
                for (int i = 0; i < chunk.Count; i++)
                {
                    Car car = cars[i];
                    bool wasHurried = (car.m_Flags & DriverStyles.kMark) != 0;
                    if (wasHurried)
                    {
                        car.m_Flags &= ~(DriverStyles.kMark | CarFlags.Emergency);
                        cars[i] = car;
                    }
                    else if ((car.m_Flags & CarFlags.Emergency) != 0) continue;

                    CarNavigation navigation = navigations[i];
                    CarCurrentLane current = currentLanes[i];
                    // Standing still, reversing, or not on the road.
                    if (navigation.m_MaxSpeed <= 0f || (current.m_LaneFlags & SteeredVehicles.kOffRoad) != 0) continue;
                    if (!m_Vehicles.TryGetLimits(prefabRefs[i].m_Prefab, layouts, i, out CarData limits) || limits.m_Braking <= 0.1f) continue;

                    bool hasTrailer = layouts.Length != 0 && layouts[i].Length > 1;
                    m_GeometryData.TryGetComponent(prefabRefs[i].m_Prefab, out ObjectGeometryData geometry);
                    VehicleUtils.GetDrivingStyle(m_SimulationFrame, seeds[i], isBicycle: false, out float reaction);
                    var driver = new Driver
                    {
                        m_Entity = entities[i],
                        m_Limits = limits,
                        m_Speed = math.min(math.length(movings[i].m_Velocity), limits.m_MaxSpeed),
                        m_Share = m_Styles.SpeedShare(seeds[i], SteeredVehicles.IsTruck(isPersonal, hasTrailer, limits.m_SizeClass)),
                        m_GameShare = wasHurried ? kHurryShare : 1f,
                        m_Lead = math.distance(transforms[i].m_Position, navigation.m_TargetPosition),
                        m_Front = geometry.m_Bounds.max.z,
                        m_SafeStep = SteeredVehicles.kTimeStep + reaction,
                    };
                    if (driver.m_Share == driver.m_GameShare) continue;
                    float speed = ChooseSpeed(in driver, in current, navigationLanes[i], blockers[i], navigation.m_MaxSpeed);
                    if (speed == navigation.m_MaxSpeed) continue;
                    navigation.m_MaxSpeed = speed;
                    navigations[i] = navigation;
                }
            }

            /// <summary>The speed for the vehicle's next step.</summary>
            /// <param name="gameSpeed">What the game chose, always kept where it is lower for a
            /// reason other than the limit.</param>
            private float ChooseSpeed(in Driver driver, in CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead, Blocker blocker, float gameSpeed)
            {
                if (!TryGetSpeeds(in driver, current.m_Lane, out float allowed, out float wanted)) return gameSpeed;
                if (current.m_ChangeLane != Entity.Null)
                {
                    if (!TryGetSpeeds(in driver, current.m_ChangeLane, out float allowedBeside, out float wantedBeside)) return gameSpeed;
                    allowed = math.min(allowed, allowedBeside);
                    wanted = math.min(wanted, wantedBeside);
                }

                // How much the vehicle speeds up and slows down in one step, by the game and by
                // this driver. Nobody brakes harder than the vehicle can.
                float pace = math.min(driver.m_Share, DriverStyles.kFastest);
                float brake = driver.m_Limits.m_Braking * SteeredVehicles.kTimeStep;
                float gain = VehicleUtils.CalculateSpeedRange(driver.m_Limits, driver.m_Speed, SteeredVehicles.kTimeStep).max - driver.m_Speed;
                float quickest = driver.m_Speed + gain * pace;
                CarData gentle = driver.m_Limits;
                gentle.m_Braking *= math.min(1f, pace);

                wanted = math.min(SlowDownFor(in driver, in gentle, in current, ahead, wanted), driver.m_Limits.m_MaxSpeed);
                float speed = gameSpeed;
                if (wanted > gameSpeed && quickest > gameSpeed)
                {
                    bool isSeen = driver.m_Speed <= allowed + kSeenPart * brake;
                    if (!isSeen || IsHeldByLimitOnly(blocker, gameSpeed, allowed, driver.m_Speed + gain))
                    {
                        float raised = math.min(wanted, allowed + kRaisedPart * brake);
                        if (wanted > raised && quickest > raised && IsWayClear(in driver, in current, ahead, math.max(driver.m_Speed, math.min(wanted, quickest)))) raised = wanted;
                        float slowest = driver.m_Speed - brake;
                        speed = math.max(speed, math.clamp(raised, slowest, math.max(slowest, quickest)));
                    }
                }
                speed = math.min(speed, math.max(wanted, driver.m_Speed - gentle.m_Braking * SteeredVehicles.kTimeStep));
                return speed > driver.m_Speed ? math.min(speed, quickest) : speed;
            }

            /// <summary>Whether the game would have the vehicle go faster if the limit were higher
            /// or it could speed up more in one step.</summary>
            private static bool IsHeldByLimitOnly(Blocker blocker, float gameSpeed, float allowed, float reachable)
            {
                if (blocker.m_Blocker != Entity.Null) return false;
                if (blocker.m_Type == BlockerType.Limit) return gameSpeed >= 0.99f * allowed;
                return blocker.m_Type == BlockerType.None && gameSpeed >= 0.99f * reachable;
            }

            /// <summary>What the game allows in a lane (<paramref name="allowed"/>) and what the
            /// driver makes of it. False when it is no lane for cars.</summary>
            private bool TryGetSpeeds(in Driver driver, Entity lane, out float allowed, out float wanted)
            {
                allowed = wanted = 0f;
                if (!m_CarLaneData.TryGetComponent(lane, out CarLane carLane)) return false;
                float limit = carLane.m_SpeedLimit;
                carLane.m_SpeedLimit = limit * driver.m_GameShare;
                allowed = VehicleUtils.GetMaxDriveSpeed(driver.m_Limits, carLane);
                carLane.m_SpeedLimit = math.max(limit * driver.m_Share, math.min(limit, kSlowest));
                wanted = VehicleUtils.GetMaxDriveSpeed(driver.m_Limits, carLane);
                if (m_LaneConditionData.TryGetComponent(lane, out LaneCondition condition))
                {
                    VehicleUtils.ModifyDriveSpeed(ref allowed, condition);
                    VehicleUtils.ModifyDriveSpeed(ref wanted, condition);
                }
                return true;
            }

            /// <summary>The speed from which the driver, braking its own way, is down to what it
            /// wants to drive in each of the lanes ahead when it gets there. One that brakes more
            /// gently than the vehicle can also starts earlier for red lights, stop signs and the
            /// vehicles in front of it.</summary>
            private float SlowDownFor(in Driver driver, in CarData gentle, in CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead, float wanted)
            {
                bool isGentle = gentle.m_Braking < driver.m_Limits.m_Braking;
                float2 driven = current.m_CurvePosition.xz;
                float distance = driver.m_Lead;
                if (isGentle)
                {
                    wanted = FollowGently(in driver, in gentle, current.m_Lane, driven, distance, wanted);
                    if (current.m_ChangeLane != Entity.Null) wanted = FollowGently(in driver, in gentle, current.m_ChangeLane, driven, distance, wanted);
                }
                distance += LengthOf(current.m_Lane, driven);
                NetLaneFlags before = FlagsOf(current.m_Lane);
                for (int i = 0; i < ahead.Length; i++)
                {
                    if (distance - driver.m_Front >= VehicleUtils.GetBrakingDistance(gentle, wanted, driver.m_SafeStep)) break;
                    CarNavigationLane next = ahead[i];
                    if ((next.m_Flags & SteeredVehicles.kOffRoad) != 0 || !TryGetSpeeds(in driver, next.m_Lane, out _, out float there)) break;
                    wanted = math.min(wanted, math.max(there, VehicleUtils.GetMaxBrakingSpeed(gentle, distance, there, SteeredVehicles.kTimeStep)));
                    NetLaneFlags flags = FlagsOf(next.m_Lane);
                    if (isGentle)
                    {
                        float gap = distance - driver.m_Front;
                        if (!driver.IsHurried && (before & NetLaneFlags.Approach) != 0 && HasToStop(in driver, next.m_Lane, flags, gap))
                        {
                            // The game stops half a metre before the line.
                            wanted = math.min(wanted, math.max(kCreep, VehicleUtils.GetMaxBrakingSpeed(gentle, math.max(0f, gap - 0.5f), driver.m_SafeStep)));
                        }
                        wanted = FollowGently(in driver, in gentle, next.m_Lane, next.m_CurvePosition, distance, wanted);
                    }
                    distance += LengthOf(next.m_Lane, next.m_CurvePosition);
                    before = flags;
                }
                return wanted;
            }

            /// <summary>Whether the game stops the vehicle before this lane of a junction for its
            /// light or its stop sign (CarLaneSpeedIterator.IterateNextLane, with the same
            /// distances): not when the light changes too late to stop.</summary>
            /// <param name="gap">Metres from the front of the vehicle to the line.</param>
            private bool HasToStop(in Driver driver, Entity lane, NetLaneFlags flags, float gap)
            {
                if ((flags & NetLaneFlags.Approach) != 0) return false;
                if ((flags & (NetLaneFlags.LevelCrossing | NetLaneFlags.TrafficLights)) != 0 && m_LaneSignalData.TryGetComponent(lane, out LaneSignal signal))
                {
                    float needed = VehicleUtils.GetBrakingDistance(driver.m_Limits, driver.m_Speed, 0f);
                    return signal.m_Signal == LaneSignalType.Stop ? needed <= gap + 1f : signal.m_Signal == LaneSignalType.SafeStop && needed <= gap;
                }
                return (flags & NetLaneFlags.Stop) != 0 && gap >= 1.1f;
            }

            /// <summary>The speed from which the driver, braking its own way, can still stay behind
            /// every vehicle in front of it on this lane. The game's own sum with its own distances
            /// (CarLaneSpeedIterator.UpdateMaxSpeed).</summary>
            /// <param name="driven">The part of the lane the vehicle drives along.</param>
            /// <param name="covered">Metres from the vehicle to the start of that part.</param>
            private float FollowGently(in Driver driver, in CarData gentle, Entity lane, float2 driven, float covered, float wanted)
            {
                if (driven.y < driven.x || !m_CurveData.TryGetComponent(lane, out Curve curve) || !m_LaneObjects.TryGetBuffer(lane, out DynamicBuffer<LaneObject> objects)) return wanted;
                for (int i = 0; i < objects.Length; i++)
                {
                    LaneObject other = objects[i];
                    // Behind the vehicle, or coming the other way.
                    if (other.m_CurvePosition.x < driven.x || other.m_CurvePosition.y < other.m_CurvePosition.x) continue;
                    if (IsPartOf(in driver, other.m_LaneObject) || !m_Vehicles.m_PrefabRefData.TryGetComponent(other.m_LaneObject, out PrefabRef prefabRef)) continue;
                    m_GeometryData.TryGetComponent(prefabRef.m_Prefab, out ObjectGeometryData geometry);
                    float rear = -geometry.m_Bounds.min.z;
                    // Past the point where this vehicle leaves the lane.
                    if ((other.m_CurvePosition.x - driven.y) * curve.m_Length >= rear) continue;
                    float gap = covered + (other.m_CurvePosition.x - driven.x) * curve.m_Length - rear - driver.m_Front - 0.9f;
                    if (gap >= VehicleUtils.GetBrakingDistance(gentle, wanted, driver.m_SafeStep)) continue;

                    if (!m_Vehicles.m_CarData.TryGetComponent(prefabRef.m_Prefab, out CarData otherLimits)) otherLimits = driver.m_Limits;
                    float otherSpeed = 0f;
                    if (m_MovingData.TryGetComponent(other.m_LaneObject, out Moving moving))
                    {
                        otherSpeed = math.max(0f, math.length(moving.m_Velocity) - 2f * otherLimits.m_Braking * SteeredVehicles.kTimeStep);
                    }
                    float speed = gentle.m_Braking >= otherLimits.m_Braking
                        ? VehicleUtils.GetMaxBrakingSpeed(gentle, gap + otherSpeed * driver.m_SafeStep, otherSpeed, driver.m_SafeStep)
                        : VehicleUtils.GetMaxBrakingSpeed(gentle, gap + VehicleUtils.GetBrakingDistance(otherLimits, otherSpeed, driver.m_SafeStep), driver.m_SafeStep);
                    wanted = math.min(wanted, math.max(kCreep, speed));
                }
                return wanted;
            }

            /// <summary>Whether the vehicle can go this fast where the game no longer looks ahead
            /// for it.</summary>
            private bool IsWayClear(in Driver driver, in CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead, float speed)
            {
                float needed = SteeredVehicles.ClearDistance(in driver.m_Limits, speed);
                float2 driven = current.m_CurvePosition.xz;
                if (driven.y < driven.x || !IsLaneClear(in driver, current.m_Lane, driven.x, 0f, needed, speed)) return false;
                if (current.m_ChangeLane != Entity.Null && !IsLaneClear(in driver, current.m_ChangeLane, driven.x, 0f, needed, speed)) return false;
                float covered = LengthOf(current.m_Lane, driven);
                for (int i = 0; i < ahead.Length && covered < needed; i++)
                {
                    CarNavigationLane next = ahead[i];
                    driven = next.m_CurvePosition;
                    if ((next.m_Flags & kStops) != 0 || driven.y < driven.x || !IsLaneClear(in driver, next.m_Lane, driven.x, covered, needed, speed)) return false;
                    covered += LengthOf(next.m_Lane, driven);
                }
                return covered >= needed;
            }

            /// <param name="from">Where on the lane the vehicle is or comes in.</param>
            /// <param name="covered">Metres from the vehicle to that point.</param>
            private bool IsLaneClear(in Driver driver, Entity lane, float from, float covered, float needed, float speed)
            {
                if (!m_CarLaneData.TryGetComponent(lane, out CarLane carLane) || !m_CurveData.TryGetComponent(lane, out Curve curve)) return false;
                // The road up to a junction has the junction's marks as well, together with Approach.
                if ((carLane.m_Flags & NetLaneFlags.Approach) == 0 && (carLane.m_Flags & kGiveWay) != 0) return false;
                // The game slows vehicles down along such a stretch, for an accident for example.
                if (carLane.m_CautionEnd >= carLane.m_CautionStart) return false;
                if (m_LaneReservationData.TryGetComponent(lane, out LaneReservation reservation) && reservation.GetPriority() > kOrdinaryPriority) return false;
                if (m_LaneOverlaps.TryGetBuffer(lane, out DynamicBuffer<LaneOverlap> overlaps))
                {
                    for (int i = 0; i < overlaps.Length; i++)
                    {
                        LaneOverlap overlap = overlaps[i];
                        float start = overlap.m_ThisStart / 255f;
                        float end = overlap.m_ThisEnd / 255f;
                        if (end > from && covered + (start - from) * curve.m_Length < needed) return false;
                    }
                }
                if (!m_LaneObjects.TryGetBuffer(lane, out DynamicBuffer<LaneObject> objects)) return true;
                for (int i = 0; i < objects.Length; i++)
                {
                    if (IsTooClose(in driver, objects[i], from, covered, curve.m_Length, speed)) return false;
                }
                return true;
            }

            private bool IsTooClose(in Driver driver, LaneObject other, float from, float covered, float length, float speed)
            {
                if (math.cmax(other.m_CurvePosition) <= from || IsPartOf(in driver, other.m_LaneObject)) return false;
                // Ten metres for what the two vehicles stick out beyond their positions.
                float gap = covered + (math.cmin(other.m_CurvePosition) - from) * length - 10f;
                float brake = driver.m_Limits.m_Braking;
                float otherSpeed = 0f;
                if (other.m_CurvePosition.y >= other.m_CurvePosition.x && m_MovingData.TryGetComponent(other.m_LaneObject, out Moving moving))
                {
                    otherSpeed = math.max(0f, math.length(moving.m_Velocity) - 2f * brake * SteeredVehicles.kTimeStep);
                }
                float room = 1.25f * math.max(0f, speed * speed - otherSpeed * otherSpeed) / (2f * brake) + 2f * speed * SteeredVehicles.kTimeStep + 20f;
                return gap < room;
            }

            /// <summary>The vehicle itself or what it pulls.</summary>
            private bool IsPartOf(in Driver driver, Entity other)
            {
                return other == driver.m_Entity || (m_ControllerData.TryGetComponent(other, out Controller controller) && controller.m_Controller == driver.m_Entity);
            }

            private NetLaneFlags FlagsOf(Entity lane)
            {
                return m_CarLaneData.TryGetComponent(lane, out CarLane carLane) ? carLane.m_Flags : 0;
            }

            private float LengthOf(Entity lane, float2 driven)
            {
                return m_CurveData.TryGetComponent(lane, out Curve curve) ? curve.m_Length * math.abs(driven.y - driven.x) : 0f;
            }
        }
    }
}
