using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using CarLane = Game.Net.CarLane;
using Edge = Game.Net.Edge;
using NetLaneFlags = Game.Net.CarLaneFlags;
using Owner = Game.Common.Owner;
using PseudoRandomSeed = Game.Common.PseudoRandomSeed;
using DriveFlags = Game.Vehicles.CarLaneFlags;
using Moving = Game.Objects.Moving;
using PersonalCar = Game.Vehicles.PersonalCar;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    // The jobs of HighwayDrivingSystem: how one vehicle picks its lanes. The rules and their
    // numbers are those of the mod AI Traffic Rules, whose lane choice works the same way.
    public partial class HighwayDrivingSystem
    {
        /// <summary>Set on the entries this system made. A bit the game does not use
        /// (Game.Vehicles.CarLaneFlags ends at 0x20000000); it is saved with the vehicle and
        /// passes from the list to the current lane as the vehicle drives on.</summary>
        private const DriveFlags kMark = (DriveFlags)0x40000000u;

        // A lane the vehicle stops in, starts in or leaves the road by, or that the game has
        // reserved for it: not to be changed any more.
        private const DriveFlags kSettled = DriveFlags.EndOfPath | DriveFlags.TransformTarget | DriveFlags.ParkingSpace
            | DriveFlags.Reserved | DriveFlags.Waypoint | DriveFlags.GroupTarget | DriveFlags.Interruption | DriveFlags.FixedStart
            | DriveFlags.Connection | DriveFlags.Area | DriveFlags.Roundabout;

        // The route ends or is interrupted there.
        private const DriveFlags kStops = DriveFlags.EndOfPath | DriveFlags.TransformTarget | DriveFlags.ParkingSpace
            | DriveFlags.Waypoint | DriveFlags.GroupTarget;

        // In these states the vehicle's current lane is the game's business.
        private const DriveFlags kNotDriving = kStops | DriveFlags.EndReached | DriveFlags.Obsolete | DriveFlags.IgnoreBlocker
            | DriveFlags.IsBlocked | DriveFlags.Connection | DriveFlags.Area | DriveFlags.Roundabout;

        private const PathFlags kRouteChanges = PathFlags.Pending | PathFlags.Failed | PathFlags.Obsolete | PathFlags.Updated;

        private const float kTimeStep = SteeredVehicles.kTimeStep;

        // Below these shares of the speed it could drive, behind another vehicle, it is in a queue.
        private const float kQueueShare = 0.6f;
        private const float kJamShare = 0.3f;

        // On the way in from outside the map: up to speed, and how far in that matters.
        private const float kUpToSpeedShare = 0.85f;
        private const float kEntryDistance = 1000f;

        // How far before the point its route needs another lane a vehicle that keeps its lane is
        // left to the game, when moving over early is off.
        private const float kLiftDistance = 400f;

        // Elements of the planned route looked at past the game's own list of next lanes.
        private const int kRouteAhead = 24;

        // Held up: the vehicle in front is slower by this share and this much (metres a second).
        private const float kSlowerShare = 0.85f;
        private const float kSlowerBy = 2f;

        // Room asked for in the other lane, in metres and in seconds of driving.
        private const float kPassBehind = 15f;
        private const float kPassAhead = 15f;
        private const float kPassTime = 1.5f;
        private const float kReturnBehind = 10f;
        private const float kReturnAhead = 25f;
        private const float kReturnTime = 2f;
        private const float kTruckReturnAhead = 15f;
        private const float kTruckReturnTime = 1f;

        /// <summary>What the job knows about the vehicle it steers.</summary>
        private struct Vehicle
        {
            public Entity m_Entity;
            public CarData m_CarData;
            public Blocker m_Blocker;
            public float m_Speed;
            /// <summary>What its driver would go at in its lane with nobody in the way.</summary>
            public float m_FreeSpeed;
            /// <summary>How far ahead a needed lane counts.</summary>
            public float m_Distance;
            /// <summary>A truck while the switch for heavy vehicles is off: with the slow lane
            /// policy it goes back sooner than others and stays there.</summary>
            public bool m_NeverPasses;
            public bool m_MayUseBusLanes;
            public bool m_KeepLane;
            public bool m_SlowLane;
            public bool m_MoveOver;
        }

        [BurstCompile]
        private struct DriveJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Car> m_CarType;
            [ReadOnly] public ComponentTypeHandle<PseudoRandomSeed> m_SeedType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<Moving> m_MovingType;
            [ReadOnly] public ComponentTypeHandle<Blocker> m_BlockerType;
            [ReadOnly] public ComponentTypeHandle<CarNavigation> m_NavigationType;
            [ReadOnly] public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            [ReadOnly] public ComponentTypeHandle<PersonalCar> m_PersonalCarType;
            [ReadOnly] public BufferTypeHandle<LayoutElement> m_LayoutType;
            [ReadOnly] public BufferTypeHandle<PathElement> m_PathElementType;
            public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            public BufferTypeHandle<CarNavigationLane> m_NavigationLaneType;
            [ReadOnly] public ComponentLookup<CarData> m_CarData;
            [ReadOnly] public ComponentLookup<Moving> m_MovingData;
            [ReadOnly] public ComponentLookup<Controller> m_ControllerData;
            [ReadOnly] public BufferLookup<LaneObject> m_LaneObjects;
            public HighwayLaneReader m_Lanes;
            [ReadOnly] public NativeParallelHashMap<Entity, float2> m_EntryRoads;
            public DriverStyles m_Styles;
            public bool m_KeepLane;
            public bool m_SlowLane;
            public bool m_HeavySlowLane;
            public bool m_MoveOver;
            public float m_MoveOverDistance;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Car> cars = chunk.GetNativeArray(ref m_CarType);
                NativeArray<PseudoRandomSeed> seeds = chunk.GetNativeArray(ref m_SeedType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                NativeArray<Moving> movings = chunk.GetNativeArray(ref m_MovingType);
                NativeArray<Blocker> blockers = chunk.GetNativeArray(ref m_BlockerType);
                NativeArray<CarNavigation> navigations = chunk.GetNativeArray(ref m_NavigationType);
                NativeArray<PathOwner> pathOwners = chunk.GetNativeArray(ref m_PathOwnerType);
                NativeArray<CarCurrentLane> currentLanes = chunk.GetNativeArray(ref m_CurrentLaneType);
                BufferAccessor<CarNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                BufferAccessor<PathElement> pathElements = chunk.GetBufferAccessor(ref m_PathElementType);
                BufferAccessor<LayoutElement> layouts = chunk.GetBufferAccessor(ref m_LayoutType);
                bool isPersonal = chunk.Has(ref m_PersonalCarType);
                var rows = new HighwayRows(Allocator.Temp);
                for (int i = 0; i < chunk.Count; i++)
                {
                    PathOwner pathOwner = pathOwners[i];
                    if ((pathOwner.m_State & kRouteChanges) != 0) continue;
                    CarCurrentLane current = currentLanes[i];
                    DynamicBuffer<CarNavigationLane> ahead = navigationLanes[i];
                    var vehicle = new Vehicle
                    {
                        m_Entity = entities[i],
                        m_Blocker = blockers[i],
                        m_Speed = math.length(movings[i].m_Velocity),
                        m_MayUseBusLanes = (cars[i].m_Flags & (CarFlags.UsePublicTransportLanes | CarFlags.PreferPublicTransportLanes)) != 0,
                    };
                    bool hasTrailer = layouts.Length != 0 && layouts[i].Length > 1;
                    bool changed = (cars[i].m_Flags & CarFlags.Emergency) == 0
                        && m_CarData.TryGetComponent(prefabRefs[i].m_Prefab, out vehicle.m_CarData)
                        && TryPrepare(ref vehicle, in current, seeds[i], navigations[i].m_MaxSpeed, isPersonal, hasTrailer)
                        ? Steer(in vehicle, ref current, ahead, pathElements[i], pathOwner.m_ElementIndex, ref rows)
                        : Release(ref current, ahead);
                    if (!changed) continue;
                    current.m_LaneFlags |= DriveFlags.UpdateOptimalLane;
                    currentLanes[i] = current;
                }
                rows.Dispose();
            }

            /// <summary>Which of the rules count for the vehicle right now; false for none.</summary>
            private bool TryPrepare(ref Vehicle vehicle, in CarCurrentLane current, PseudoRandomSeed seed, float maxSpeed, bool isPersonal, bool hasTrailer)
            {
                bool isTruck = SteeredVehicles.IsTruck(isPersonal, hasTrailer, vehicle.m_CarData.m_SizeClass);
                bool isHeavyRule = m_HeavySlowLane && isTruck;
                bool keepLane = m_KeepLane || isHeavyRule;
                if (!keepLane && !m_MoveOver) return false;
                if ((current.m_LaneFlags & kNotDriving) != 0) return false;
                // The route ends before the end of the lane, or runs against it.
                if (current.m_CurvePosition.z < 1f || current.m_CurvePosition.x > current.m_CurvePosition.z) return false;
                if (!m_Lanes.m_CarLaneData.TryGetComponent(current.m_Lane, out CarLane lane) || (lane.m_Flags & NetLaneFlags.Highway) == 0) return false;

                // The driver's own share of the limit (DrivingStyleSystem), so that a fast one is
                // held up sooner and a slow one does not pass for nothing. A queue, and being up to
                // speed, are judged by the limit still where the driver would go beyond it.
                float limitSpeed = VehicleUtils.GetMaxDriveSpeed(vehicle.m_CarData, lane);
                lane.m_SpeedLimit *= math.min(m_Styles.SpeedShare(seed, isTruck), DriverStyles.kFastest);
                vehicle.m_FreeSpeed = VehicleUtils.GetMaxDriveSpeed(vehicle.m_CarData, lane);
                float usualSpeed = math.min(limitSpeed, vehicle.m_FreeSpeed);
                bool isBehind = vehicle.m_Blocker.m_Type == BlockerType.Continuing && vehicle.m_Blocker.m_Blocker != Entity.Null;
                vehicle.m_MoveOver = m_MoveOver && !(isBehind && vehicle.m_Speed < kJamShare * usualSpeed);
                vehicle.m_KeepLane = keepLane && !(isBehind && vehicle.m_Speed < kQueueShare * usualSpeed) && !IsEntering(in vehicle, current.m_Lane, usualSpeed);
                if (!vehicle.m_KeepLane && !vehicle.m_MoveOver) return false;
                vehicle.m_SlowLane = (m_SlowLane || isHeavyRule) && vehicle.m_KeepLane;
                vehicle.m_NeverPasses = isTruck && !m_HeavySlowLane;

                // Half to all of the distance, always the same for one vehicle, so that not all of
                // them change lanes at the same spot; never less than it takes to brake.
                float share = 0.5f + 0.5f * (math.hash(new int2(vehicle.m_Entity.Index, vehicle.m_Entity.Version)) & 0xFFFF) / 65535f;
                float reachSpeed = math.max(vehicle.m_Speed, math.abs(maxSpeed));
                float reach = vehicle.m_CarData.m_Braking > 0.1f
                    ? 1.3f * VehicleUtils.GetBrakingDistance(vehicle.m_CarData, reachSpeed, kTimeStep) + 2f * reachSpeed * kTimeStep + 10f
                    : 0f;
                vehicle.m_Distance = math.max((m_MoveOver ? m_MoveOverDistance : kLiftDistance) * share, reach);
                return true;
            }

            /// <summary>On the way in from outside the map and not up to speed yet. Vehicles on
            /// their way out do not count; inside a junction no direction is known.</summary>
            private bool IsEntering(in Vehicle vehicle, Entity lane, float usualSpeed)
            {
                if (!m_Lanes.m_OwnerData.TryGetComponent(lane, out Owner owner) || !m_EntryRoads.TryGetValue(owner.m_Owner, out float2 distance)) return false;
                bool fromEnd = m_Lanes.m_EdgeLaneData.TryGetComponent(lane, out EdgeLane edgeLane) && edgeLane.m_EdgeDelta.y < edgeLane.m_EdgeDelta.x;
                return (fromEnd ? distance.y : distance.x) < kEntryDistance
                    && vehicle.m_Speed < kUpToSpeedShare * math.min(vehicle.m_CarData.m_MaxSpeed, usualSpeed);
            }

            /// <summary>Enters the lanes the vehicle is to drive in, as far as the rules have a
            /// say. True when something changed.</summary>
            private bool Steer(in Vehicle vehicle, ref CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead, DynamicBuffer<PathElement> route, int routeIndex, ref HighwayRows rows)
            {
                Entity lane = current.m_ChangeLane != Entity.Null ? current.m_ChangeLane : current.m_Lane;
                FillRows(in vehicle, in current, lane, ahead, route, routeIndex, ref rows);
                if (rows.m_Rows.Length < 2) return Release(ref current, ahead);
                rows.FindWay(vehicle.m_Distance);
                int own = rows.PlaceOf(0, lane);
                if (own < 0 || !TryChooseLane(in vehicle, in current, in rows, own, out int leaveBy, out bool stay)) return Release(ref current, ahead);

                bool wasHeld = (current.m_LaneFlags & kMark) != 0;
                if (wasHeld) current.m_LaneFlags = Unmark(current.m_LaneFlags);
                if (stay) current.m_LaneFlags |= DriveFlags.FixedLane | kMark;
                bool changed = EnterLanes(in vehicle, ahead, in rows, leaveBy);
                return changed || wasHeld != stay;
            }

            /// <summary>The rows of lanes from the vehicle's own to the end of what counts: the
            /// game's list of next lanes, then the planned route behind it.</summary>
            private void FillRows(in Vehicle vehicle, in CarCurrentLane current, Entity lane, DynamicBuffer<CarNavigationLane> ahead, DynamicBuffer<PathElement> route, int routeIndex, ref HighwayRows rows)
            {
                rows.Clear();
                if (!m_Lanes.TryAddRow(ref rows, lane, isOpenChoice: true, current.m_CurvePosition.xz, vehicle.m_MayUseBusLanes)) return;
                float distance = 0f;
                for (int i = 0; i < ahead.Length; i++)
                {
                    if (distance >= vehicle.m_Distance) return;
                    CarNavigationLane next = ahead[i];
                    if (!m_Lanes.TryAddRow(ref rows, next.m_Lane, !IsSettled(next.m_Flags), next.m_CurvePosition, vehicle.m_MayUseBusLanes)) return;
                    if ((next.m_Flags & kStops) != 0) return;
                    distance += rows.m_Rows[rows.m_Rows.Length - 1].m_Length;
                }
                int first = math.max(0, routeIndex);
                int end = math.min(route.Length, first + kRouteAhead);
                for (int i = first; i < end && distance < vehicle.m_Distance; i++)
                {
                    Entity next = m_Lanes.RouteLane(route[i].m_Target, out bool isOpenChoice);
                    if (!m_Lanes.TryAddRow(ref rows, next, isOpenChoice, route[i].m_TargetDelta, vehicle.m_MayUseBusLanes)) return;
                    distance += rows.m_Rows[rows.m_Rows.Length - 1].m_Length;
                }
            }

            /// <summary>
            /// The lane to be in at the end of the current row (<paramref name="leaveBy"/>), and
            /// whether the vehicle stays where it is until then (<paramref name="stay"/>)
            /// instead of changing now. False when the choice is the game's.
            /// </summary>
            private bool TryChooseLane(in Vehicle vehicle, in CarCurrentLane current, in HighwayRows rows, int own, out int leaveBy, out bool stay)
            {
                leaveBy = own;
                stay = false;
                LaneRow row = rows.m_Rows[0];
                // Nothing to choose, and no lane is changed inside a junction.
                if (!row.m_IsEdge || row.m_Count == 1) return vehicle.m_KeepLane || row.m_Need >= 0f;
                if ((current.m_LaneFlags & (DriveFlags.FixedLane | kMark)) == DriveFlags.FixedLane) return false;
                uint bit = 1u << own;
                // In a lane that ends, merging is left to the game.
                if (row.m_HasBusLane || (row.m_Through & bit) == 0) return false;

                bool isChanging = current.m_ChangeLane != Entity.Null;
                if (row.m_Need >= 0f && (row.m_Way & bit) == 0)
                {
                    leaveBy = HighwayRows.Nearest(row.m_Way, own);
                    bool isNear = row.m_Need + row.m_Length <= vehicle.m_Distance;
                    // Too early, or a change is under way: stay, but do not plan on from here.
                    stay = isChanging || !isNear;
                    return isNear ? vehicle.m_MoveOver : vehicle.m_KeepLane;
                }
                // At the end of the highway the game shares vehicles out over the lanes that lead
                // where they go, by the queue in each.
                LaneRow next = rows.m_Rows[1];
                if (!next.m_IsEdge && !next.m_IsHighway) return false;
                if (!vehicle.m_KeepLane) return row.m_Need >= 0f;
                if (!isChanging) leaveBy = KeepOrChange(in vehicle, in current, in rows, own);
                return true;
            }

            /// <summary>Stays, goes back towards the slow lane, or passes: one lane at a time,
            /// and only into a lane with room, that leads where the vehicle goes.</summary>
            private int KeepOrChange(in Vehicle vehicle, in CarCurrentLane current, in HighwayRows rows, int own)
            {
                LaneRow row = rows.m_Rows[0];
                uint lanes = row.m_Need >= 0f ? row.m_Way : row.m_Through;
                uint below = lanes & ((1u << own) - 1u);
                uint above = lanes & ~((1u << own) | ((1u << own) - 1u));
                int slower = below != 0 ? 31 - math.lzcnt(below) : -1;
                int faster = above != 0 ? math.tzcnt(above) : -1;
                if (vehicle.m_SlowLane)
                {
                    float speed = math.max(vehicle.m_Speed, vehicle.m_FreeSpeed);
                    float room = vehicle.m_NeverPasses ? math.max(kTruckReturnAhead, speed * kTruckReturnTime) : math.max(kReturnAhead, speed * kReturnTime);
                    if (slower >= 0 && HasRoom(in vehicle, in current, in rows, slower, kReturnBehind, room)) return slower;
                    if (vehicle.m_NeverPasses) return own;
                }
                if (!IsHeldUp(in vehicle)) return own;
                float ahead = math.max(kPassAhead, vehicle.m_Speed * kPassTime);
                if (faster >= 0 && HasRoom(in vehicle, in current, in rows, faster, kPassBehind, ahead)) return faster;
                // Without a slow lane to keep to, the other side is as good; otherwise everyone
                // would end up in the fastest lane.
                if (!vehicle.m_SlowLane && slower >= 0 && HasRoom(in vehicle, in current, in rows, slower, kPassBehind, ahead)) return slower;
                return own;
            }

            private bool IsHeldUp(in Vehicle vehicle)
            {
                Blocker blocker = vehicle.m_Blocker;
                if (blocker.m_Type != BlockerType.Continuing || !m_MovingData.TryGetComponent(blocker.m_Blocker, out Moving moving)) return false;
                float speed = math.length(moving.m_Velocity);
                // Blocker.m_MaxSpeed: the speed it leaves the vehicle, in the game's own unit
                // (CarNavigationSystem.cs:1423).
                return speed < kSlowerShare * vehicle.m_FreeSpeed && vehicle.m_FreeSpeed - speed > kSlowerBy
                    && blocker.m_MaxSpeed / 2.2949998f < vehicle.m_FreeSpeed;
            }

            /// <summary>Whether another lane beside the vehicle is free from <paramref name="behind"/>
            /// metres behind it to <paramref name="ahead"/> metres past what it has reserved in
            /// its own, also where that is beyond the end of the lane. Not known, so false, as
            /// long as the lane does not reach that far back.</summary>
            private bool HasRoom(in Vehicle vehicle, in CarCurrentLane current, in HighwayRows rows, int place, float behind, float ahead)
            {
                if (!m_Lanes.m_CurveData.TryGetComponent(current.m_Lane, out Curve curve) || curve.m_Length < 1f) return false;
                float at = current.m_CurvePosition.x * curve.m_Length;
                if (at < behind) return false;
                float front = math.max(current.m_CurvePosition.x, current.m_CurvePosition.y) * curve.m_Length + ahead;
                if (!IsClear(in vehicle, rows.LaneAt(0, place), (at - behind) / curve.m_Length, front / curve.m_Length)) return false;

                float rest = front - curve.m_Length;
                for (int i = 1; i < rows.m_Rows.Length && rest > 0f; i++)
                {
                    uint next = rows.LanesFrom(i - 1, place);
                    if (next == 0) break;
                    place = math.tzcnt(next);
                    Entity lane = rows.LaneAt(i, place);
                    if (!m_Lanes.m_CurveData.TryGetComponent(lane, out curve) || curve.m_Length < 0.01f) break;
                    if (!IsClear(in vehicle, lane, 0f, rest / curve.m_Length)) return false;
                    rest -= curve.m_Length;
                }
                return true;
            }

            private bool IsClear(in Vehicle vehicle, Entity lane, float from, float to)
            {
                if (!m_LaneObjects.TryGetBuffer(lane, out DynamicBuffer<LaneObject> objects)) return true;
                for (int i = 0; i < objects.Length; i++)
                {
                    LaneObject other = objects[i];
                    if (math.cmax(other.m_CurvePosition) < from || math.cmin(other.m_CurvePosition) > to) continue;
                    if (other.m_LaneObject == vehicle.m_Entity) continue;
                    if (m_ControllerData.TryGetComponent(other.m_LaneObject, out Controller controller) && controller.m_Controller == vehicle.m_Entity) continue;
                    return false;
                }
                return true;
            }

            /// <summary>
            /// Goes along the rows ahead from the lane the vehicle leaves its own row by. Inside
            /// junctions it follows the lane, and along the next roads it stays in the lane it
            /// comes out in, unless the route needs another one from there. Stops, and leaves the
            /// rest to the game, where the highway ends or a rule no longer has a say.
            /// </summary>
            private bool EnterLanes(in Vehicle vehicle, DynamicBuffer<CarNavigationLane> ahead, in HighwayRows rows, int place)
            {
                bool changed = false;
                int i = 1;
                for (; i < rows.m_Rows.Length && i <= ahead.Length; i++)
                {
                    LaneRow before = rows.m_Rows[i - 1];
                    LaneRow row = rows.m_Rows[i];
                    if (!vehicle.m_KeepLane && before.m_Need < 0f) break;
                    CarNavigationLane next = ahead[i - 1];
                    if (IsSettled(next.m_Flags))
                    {
                        place = 0;
                        continue;
                    }
                    if (row.m_IsEdge ? !row.m_IsHighway || row.m_HasBusLane : !row.m_IsHighway && before.m_Need < 0f) break;
                    uint reached = rows.LanesFrom(i - 1, place) & row.m_Open;
                    if (reached == 0) break;
                    // Of several, those that lead where the route goes, then those that go on
                    // without merging; among these the game's pick, or the slowest.
                    uint good = (reached & row.m_Way) != 0 ? reached & row.m_Way : reached;
                    if ((good & row.m_Through) != 0) good &= row.m_Through;
                    place = rows.PlaceOf(i, next.m_Lane);
                    if (place < 0 || (good & (1u << place)) == 0 || (vehicle.m_SlowLane && !row.m_IsEdge)) place = math.tzcnt(good);
                    uint bit = 1u << place;
                    // It comes out in a lane that ends: merging is the game's.
                    if (row.m_IsEdge && (row.m_Through & bit) == 0) break;

                    Entity lane = rows.LaneAt(i, place);
                    if (next.m_Lane != lane || (next.m_Flags & kMark) == 0)
                    {
                        next.m_Lane = lane;
                        next.m_Flags |= DriveFlags.FixedLane | kMark;
                        ahead[i - 1] = next;
                        changed = true;
                    }
                    if (!row.m_IsHighway)
                    {
                        i++;
                        break;
                    }
                    if (row.m_IsEdge && row.m_Need >= 0f && (row.m_Way & bit) == 0)
                    {
                        if (!vehicle.m_MoveOver)
                        {
                            i++;
                            break;
                        }
                        place = HighwayRows.Nearest(row.m_Way, place);
                    }
                }
                for (; i <= ahead.Length; i++) changed |= Release(ahead, i - 1);
                return changed;
            }

            /// <summary>Whether this entry of the list is no longer, or was never, a choice
            /// between lanes: one the game settled, or a lane fixed by somebody else.</summary>
            private static bool IsSettled(DriveFlags flags)
            {
                return (flags & kSettled) != 0 || (flags & (DriveFlags.FixedLane | kMark)) == DriveFlags.FixedLane;
            }

            /// <summary>Takes this system's hand off the vehicle.</summary>
            private static bool Release(ref CarCurrentLane current, DynamicBuffer<CarNavigationLane> ahead)
            {
                bool changed = false;
                if ((current.m_LaneFlags & kMark) != 0)
                {
                    current.m_LaneFlags = Unmark(current.m_LaneFlags);
                    changed = true;
                }
                for (int i = 0; i < ahead.Length; i++) changed |= Release(ahead, i);
                return changed;
            }

            private static bool Release(DynamicBuffer<CarNavigationLane> ahead, int index)
            {
                CarNavigationLane lane = ahead[index];
                if ((lane.m_Flags & kMark) == 0) return false;
                lane.m_Flags = Unmark(lane.m_Flags);
                ahead[index] = lane;
                return true;
            }

            /// <summary>A lane the vehicle stops in was fixed by the game as well, and stays
            /// so.</summary>
            private static DriveFlags Unmark(DriveFlags flags)
            {
                return (flags & kStops) != 0 ? flags & ~kMark : flags & ~(kMark | DriveFlags.FixedLane);
            }
        }

        /// <summary>The highways and junctions within kEntryDistance on the way in from the points
        /// where roads enter the map, per direction. Vehicles come in there from standing still, and
        /// with all of them in one lane they would never get up to speed.</summary>
        [BurstCompile]
        private struct FindEntryRoadsJob : IJob
        {
            [ReadOnly] public NativeArray<Entity> m_BorderNodes;
            [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;
            public HighwayLaneReader m_Lanes;
            public NativeParallelHashMap<Entity, float2> m_Roads;

            private struct Step
            {
                public Entity m_Node;
                /// <summary>The road it came by, not to be driven back.</summary>
                public Entity m_From;
                public float m_Distance;
            }

            public void Execute()
            {
                m_Roads.Clear();
                var steps = new NativeList<Step>(64, Allocator.Temp);
                for (int i = 0; i < m_BorderNodes.Length; i++)
                {
                    // The lanes inside a junction belong to its node.
                    m_Roads[m_BorderNodes[i]] = 0f;
                    var step = new Step { m_Node = m_BorderNodes[i] };
                    steps.Add(in step);
                }
                for (int i = 0; i < steps.Length; i++)
                {
                    Step step = steps[i];
                    if (!m_ConnectedEdges.TryGetBuffer(step.m_Node, out DynamicBuffer<ConnectedEdge> roads)) continue;
                    for (int j = 0; j < roads.Length; j++)
                    {
                        Entity road = roads[j].m_Edge;
                        if (road == step.m_From || !m_Lanes.m_EdgeData.TryGetComponent(road, out Edge edge)) continue;
                        bool fromStart = edge.m_Start == step.m_Node;
                        if (!fromStart && edge.m_End != step.m_Node) continue;
                        float2 known = DistanceOf(road);
                        if ((fromStart ? known.x : known.y) <= step.m_Distance) continue;
                        if (!IsHighway(road, fromStart) || !m_Lanes.m_CurveData.TryGetComponent(road, out Curve curve)) continue;
                        m_Roads[road] = fromStart ? new float2(step.m_Distance, known.y) : new float2(known.x, step.m_Distance);
                        var next = new Step
                        {
                            m_Node = fromStart ? edge.m_End : edge.m_Start,
                            m_From = road,
                            m_Distance = step.m_Distance + curve.m_Length,
                        };
                        if (next.m_Distance >= kEntryDistance) continue;
                        m_Roads[next.m_Node] = math.min(DistanceOf(next.m_Node), next.m_Distance);
                        steps.Add(in next);
                    }
                }
                steps.Dispose();
            }

            private float2 DistanceOf(Entity entity)
            {
                return m_Roads.TryGetValue(entity, out float2 distance) ? distance : new float2(float.MaxValue);
            }

            /// <summary>Whether the road has highway lanes in this direction.</summary>
            private bool IsHighway(Entity road, bool fromStart)
            {
                if (!m_Lanes.m_SubLanes.TryGetBuffer(road, out DynamicBuffer<SubLane> lanes)) return false;
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity lane = lanes[i].m_SubLane;
                    if (m_Lanes.m_CarLaneData.TryGetComponent(lane, out CarLane carLane) && (carLane.m_Flags & NetLaneFlags.Highway) != 0
                        && m_Lanes.m_EdgeLaneData.TryGetComponent(lane, out EdgeLane edgeLane)
                        && edgeLane.m_EdgeDelta.y > edgeLane.m_EdgeDelta.x == fromStart) return true;
                }
                return false;
            }
        }
    }
}
