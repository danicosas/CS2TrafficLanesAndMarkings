using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Lanes;
using ConnectionLane = Game.Net.ConnectionLane;
using Edge = Game.Net.Edge;
using GarageLane = Game.Net.GarageLane;
using ParkingLane = Game.Net.ParkingLane;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    /// <summary>
    /// The Parking view: how full the car parking of each road and building is, from the game's
    /// parking lanes and garages and the cars parked on them, counted the way the game counts for its
    /// own windows (VehicleUtils.CheckParkingSubLanes). Spaces belong to the road they lie along, or to
    /// the building whose lot or garage they are in; a road inside a lot shows its own.
    ///
    /// Left out: places where vehicles only stop, spaces for a building's own service vehicles,
    /// bicycle stands, and the spaces of a parking building that is switched off. A road whose parking
    /// the player banned with Parking Restrictions (<see cref="ParkingBan"/>) shows as banned, also
    /// when the ban is for one side only: a road has one colour, and the ban must not stay hidden.
    ///
    /// Once a second while the view is open.
    /// </summary>
    public partial class ParkingUseSystem : InfoviewDataSystem
    {
        // Along a kerb without marked spaces there is no number of spaces, only room: one car's worth.
        private const float kRoomPerCarM = 6f;
        // What the game leaves free at least between two cars parked there.
        private const float kGapM = 1f;

        private struct Share
        {
            public Entity target;
            public float spaces;
            public float taken;
            public bool banned;
            public bool building;
        }

        private EntityQuery _laneQuery;
        private NativeQueue<Share> _shares;
        private ReadLanesJob _read;

        protected override InfoviewKind Kind => InfoviewKind.Parking;
        protected override float PauseS => 1f;
        // Cars come and go all the time.
        protected override bool HasChanged() => true;

        protected override void OnCreate()
        {
            base.OnCreate();
            _laneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<ParkingLane>(), ComponentType.ReadOnly<GarageLane>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _shares = new NativeQueue<Share>(Allocator.Persistent);
            _read = new ReadLanesJob
            {
                m_OwnerType = GetComponentTypeHandle<Owner>(isReadOnly: true),
                m_CurveType = GetComponentTypeHandle<Curve>(isReadOnly: true),
                m_PrefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true),
                m_ParkingLaneType = GetComponentTypeHandle<ParkingLane>(isReadOnly: true),
                m_GarageLaneType = GetComponentTypeHandle<GarageLane>(isReadOnly: true),
                m_ConnectionLaneType = GetComponentTypeHandle<ConnectionLane>(isReadOnly: true),
                m_LaneObjectType = GetBufferTypeHandle<LaneObject>(isReadOnly: true),
                m_Owners = GetComponentLookup<Owner>(isReadOnly: true),
                m_Edges = GetComponentLookup<Edge>(isReadOnly: true),
                m_Buildings = GetComponentLookup<Building>(isReadOnly: true),
                m_Bans = GetComponentLookup<ParkingBan>(isReadOnly: true),
                m_ParkedCars = GetComponentLookup<ParkedCar>(isReadOnly: true),
                m_PrefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_ParkingLaneDatas = GetComponentLookup<ParkingLaneData>(isReadOnly: true),
                m_ObjectGeometryDatas = GetComponentLookup<ObjectGeometryData>(isReadOnly: true),
            };
        }

        protected override void OnDestroy()
        {
            // Completes the jobs first.
            base.OnDestroy();
            _shares.Dispose();
        }

        protected override JobHandle Start(NativeHashMap<Entity, InfoviewColor> colors)
        {
            _read.m_OwnerType.Update(this);
            _read.m_CurveType.Update(this);
            _read.m_PrefabRefType.Update(this);
            _read.m_ParkingLaneType.Update(this);
            _read.m_GarageLaneType.Update(this);
            _read.m_ConnectionLaneType.Update(this);
            _read.m_LaneObjectType.Update(this);
            _read.m_Owners.Update(this);
            _read.m_Edges.Update(this);
            _read.m_Buildings.Update(this);
            _read.m_Bans.Update(this);
            _read.m_ParkedCars.Update(this);
            _read.m_PrefabRefs.Update(this);
            _read.m_ParkingLaneDatas.Update(this);
            _read.m_ObjectGeometryDatas.Update(this);
            _read.m_BansOn = CitySettingsSystem.IsOn(Feature.ParkingRestrictions);
            _read.m_Shares = _shares.AsParallelWriter();
            Dependency = _read.ScheduleParallel(_laneQuery, Dependency);
            return new SumUpJob { m_Shares = _shares, m_Colors = colors }.Schedule(Dependency);
        }

        [BurstCompile]
        private struct ReadLanesJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<Owner> m_OwnerType;
            [ReadOnly] public ComponentTypeHandle<Curve> m_CurveType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentTypeHandle<ParkingLane> m_ParkingLaneType;
            [ReadOnly] public ComponentTypeHandle<GarageLane> m_GarageLaneType;
            [ReadOnly] public ComponentTypeHandle<ConnectionLane> m_ConnectionLaneType;
            [ReadOnly] public BufferTypeHandle<LaneObject> m_LaneObjectType;
            [ReadOnly] public ComponentLookup<Owner> m_Owners;
            [ReadOnly] public ComponentLookup<Edge> m_Edges;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public ComponentLookup<ParkingBan> m_Bans;
            [ReadOnly] public ComponentLookup<ParkedCar> m_ParkedCars;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
            [ReadOnly] public ComponentLookup<ParkingLaneData> m_ParkingLaneDatas;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometryDatas;
            public bool m_BansOn;
            public NativeQueue<Share>.ParallelWriter m_Shares;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Owner> owners = chunk.GetNativeArray(ref m_OwnerType);
                NativeArray<ParkingLane> parkingLanes = chunk.GetNativeArray(ref m_ParkingLaneType);
                if (parkingLanes.Length == 0)
                {
                    ReadGarages(chunk, owners);
                    return;
                }
                if (!chunk.Has(ref m_LaneObjectType)) return;
                NativeArray<Curve> curves = chunk.GetNativeArray(ref m_CurveType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                BufferAccessor<LaneObject> laneObjects = chunk.GetBufferAccessor(ref m_LaneObjectType);
                for (int i = 0; i < parkingLanes.Length; i++)
                {
                    ParkingLane lane = parkingLanes[i];
                    if ((lane.m_Flags & (ParkingLaneFlags.VirtualLane | ParkingLaneFlags.SpecialVehicles)) != 0) continue;
                    if (!m_ParkingLaneDatas.TryGetComponent(prefabRefs[i].m_Prefab, out ParkingLaneData data) || (data.m_RoadTypes & RoadTypes.Car) == 0) continue;
                    if (m_BansOn && m_Bans.TryGetComponent(owners[i].m_Owner, out ParkingBan ban) && (ban.sides & ParkingBanSystem.SideOf(lane.m_Flags)) != 0)
                    {
                        Add(owners[i].m_Owner, new Share { banned = true });
                        continue;
                    }
                    if ((lane.m_Flags & ParkingLaneFlags.ParkingDisabled) != 0) continue;
                    Add(owners[i].m_Owner, Count(lane, data, curves[i], laneObjects[i]));
                }
            }

            private void ReadGarages(in ArchetypeChunk chunk, NativeArray<Owner> owners)
            {
                NativeArray<GarageLane> garages = chunk.GetNativeArray(ref m_GarageLaneType);
                NativeArray<ConnectionLane> connections = chunk.GetNativeArray(ref m_ConnectionLaneType);
                for (int i = 0; i < garages.Length; i++)
                {
                    if (connections.Length != 0)
                    {
                        ConnectionLane connection = connections[i];
                        if ((connection.m_RoadTypes & RoadTypes.Car) == 0 || (connection.m_Flags & ConnectionLaneFlags.Disabled) != 0) continue;
                    }
                    Add(owners[i].m_Owner, new Share { spaces = garages[i].m_VehicleCapacity, taken = garages[i].m_VehicleCount });
                }
            }

            private Share Count(ParkingLane lane, ParkingLaneData data, Curve curve, DynamicBuffer<LaneObject> objects)
            {
                bool marked = data.m_SlotInterval != 0f;
                float spaces = marked ? NetUtils.GetParkingSlotCount(curve, lane, data) : curve.m_Length / kRoomPerCarM;
                float taken = 0f;
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity car = objects[i].m_LaneObject;
                    if (!m_ParkedCars.HasComponent(car)) continue;
                    taken += marked ? 1f : (math.csum(VehicleUtils.GetParkingOffsets(car, ref m_PrefabRefs, ref m_ObjectGeometryDatas)) + kGapM) / kRoomPerCarM;
                }
                spaces = math.max(0f, spaces);
                // What the game decides by whether one more car fits (ParkingLaneDataSystem.
                // CalculateFreeSpace): 0 when no marked space is free, and without marked spaces the
                // length of the longest gap, the distance to the cars around it already taken off. So
                // a kerb is full when that gap is shorter than a car, whatever is left in short ends.
                bool fits = marked ? lane.m_FreeSpace > 0f : lane.m_FreeSpace >= kRoomPerCarM - kGapM;
                if (!fits)
                {
                    // Such as a short stretch between two driveways, where nobody ever parks.
                    if (!marked && taken == 0f) spaces = 0f;
                    taken = spaces;
                }
                return new Share { spaces = spaces, taken = math.min(taken, spaces) };
            }

            /// <summary>For the road and for every building the lane belongs to.</summary>
            private void Add(Entity owner, Share share)
            {
                while (true)
                {
                    share.building = m_Buildings.HasComponent(owner);
                    if (share.building || m_Edges.HasComponent(owner))
                    {
                        share.target = owner;
                        m_Shares.Enqueue(share);
                    }
                    if (!m_Owners.TryGetComponent(owner, out Owner next)) return;
                    owner = next.m_Owner;
                }
            }
        }

        [BurstCompile]
        private struct SumUpJob : IJob
        {
            public NativeQueue<Share> m_Shares;
            public NativeHashMap<Entity, InfoviewColor> m_Colors;

            public void Execute()
            {
                m_Colors.Clear();
                var sums = new NativeHashMap<Entity, Share>(1024, Allocator.Temp);
                while (m_Shares.TryDequeue(out Share share))
                {
                    if (sums.TryGetValue(share.target, out Share sum))
                    {
                        share.spaces += sum.spaces;
                        share.taken += sum.taken;
                        share.banned |= sum.banned;
                    }
                    sums[share.target] = share;
                }
                NativeArray<Share> all = sums.GetValueArray(Allocator.Temp);
                for (int i = 0; i < all.Length; i++)
                {
                    Share sum = all[i];
                    if (sum.banned && !sum.building)
                    {
                        m_Colors[sum.target] = new InfoviewColor { row = (byte)ParkingRow.Banned };
                    }
                    else if (sum.spaces > 0f)
                    {
                        m_Colors[sum.target] = new InfoviewColor
                        {
                            row = (byte)(sum.building ? ParkingRow.Buildings : ParkingRow.Roads),
                            value = (byte)math.round(255f * math.saturate(sum.taken / sum.spaces)),
                        };
                    }
                }
                all.Dispose();
                sums.Dispose();
            }
        }
    }
}
