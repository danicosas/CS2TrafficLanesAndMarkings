using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Routes;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Attached = Game.Objects.Attached;
using ConnectionLane = Game.Net.ConnectionLane;
using OutsideConnection = Game.Objects.OutsideConnection;
using PedestrianLane = Game.Net.PedestrianLane;
using SpawnLocation = Game.Objects.SpawnLocation;
using SubLane = Game.Net.SubLane;
using Transform = Game.Objects.Transform;
using TransportStop = Game.Routes.TransportStop;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    /// <summary>
    /// The Transit access view: how far it is on foot from each building to the nearest stop of
    /// passenger transport, along the lanes the game's own pedestrians walk on. Of any kind: bus, tram,
    /// train, metro, ship, ferry, aircraft; with a line or still without one.
    ///
    /// Three jobs copy the lanes, the stops and the entrances of the buildings in one frame
    /// (TransitAccessSystem.Read.cs, TransitAccessSystem.Access.cs), and one job works out the distances
    /// from the copy, for as many frames as it takes (TransitAccessSystem.Walk.cs). Started when the
    /// view opens and when a stop, a path or a building changed, not more often than every two seconds.
    /// </summary>
    public partial class TransitAccessSystem : InfoviewDataSystem
    {
        private EntityQuery _laneQuery;
        private EntityQuery _stopQuery;
        private EntityQuery _buildingQuery;
        private EntityQuery _changedQuery;
        private NativeList<WalkLane> _lanes;
        private NativeQueue<WalkPoint> _stops;
        private NativeQueue<WalkPoint> _entrances;
        private AccessFinder _access;
        private ReadLanesJob _readLanes;
        private ReadStopsJob _readStops;
        private ReadEntrancesJob _readEntrances;

        protected override InfoviewKind Kind => InfoviewKind.TransitAccess;
        protected override float PauseS => 2f;
        protected override bool HasChanged() => !_changedQuery.IsEmptyIgnoreFilter;

        protected override void OnCreate()
        {
            base.OnCreate();
            var gone = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() };
            _laneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Lane>(), ComponentType.ReadOnly<Curve>() },
                Any = new[] { ComponentType.ReadOnly<PedestrianLane>(), ComponentType.ReadOnly<ConnectionLane>() },
                None = gone,
            });
            _stopQuery = GetEntityQuery(new EntityQueryDesc
            {
                // Every stop a line can call at (Prefabs/TransportStop.cs): no taxi stands, no bicycle
                // stands, no mailboxes.
                All = new[] { ComponentType.ReadOnly<TransportStop>(), ComponentType.ReadOnly<ConnectedRoute>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<OutsideConnection>() },
            });
            _buildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>() },
                // Part of another building: InfoviewColorSystem gives it the colour of that one.
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Owner>() },
            });
            var watched = new[]
            {
                ComponentType.ReadOnly<PedestrianLane>(), ComponentType.ReadOnly<ConnectionLane>(),
                ComponentType.ReadOnly<Waypoint>(), ComponentType.ReadOnly<TransportStop>(),
                ComponentType.ReadOnly<Building>(),
            };
            _changedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Updated>() },
                Any = watched,
                None = new[] { ComponentType.ReadOnly<Temp>() },
            }, new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Deleted>() },
                Any = watched,
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _lanes = new NativeList<WalkLane>(Allocator.Persistent);
            _stops = new NativeQueue<WalkPoint>(Allocator.Persistent);
            _entrances = new NativeQueue<WalkPoint>(Allocator.Persistent);

            _readLanes = new ReadLanesJob
            {
                m_EntityType = GetEntityTypeHandle(),
                m_LaneType = GetComponentTypeHandle<Lane>(isReadOnly: true),
                m_CurveType = GetComponentTypeHandle<Curve>(isReadOnly: true),
                m_PedestrianLaneType = GetComponentTypeHandle<PedestrianLane>(isReadOnly: true),
                m_ConnectionLaneType = GetComponentTypeHandle<ConnectionLane>(isReadOnly: true),
            };
            _access = new AccessFinder
            {
                m_Attached = GetComponentLookup<Attached>(isReadOnly: true),
                m_Buildings = GetComponentLookup<Building>(isReadOnly: true),
                m_BuildingDatas = GetComponentLookup<BuildingData>(isReadOnly: true),
                m_ConnectionLanes = GetComponentLookup<ConnectionLane>(isReadOnly: true),
                m_Curves = GetComponentLookup<Curve>(isReadOnly: true),
                m_Owners = GetComponentLookup<Owner>(isReadOnly: true),
                m_PedestrianLanes = GetComponentLookup<PedestrianLane>(isReadOnly: true),
                m_PrefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_SpawnLocations = GetComponentLookup<SpawnLocation>(isReadOnly: true),
                m_SpawnLocationDatas = GetComponentLookup<SpawnLocationData>(isReadOnly: true),
                m_Transforms = GetComponentLookup<Transform>(isReadOnly: true),
                m_Doors = GetBufferLookup<SpawnLocationElement>(isReadOnly: true),
                m_SubLanes = GetBufferLookup<SubLane>(isReadOnly: true),
            };
            _readStops = new ReadStopsJob
            {
                m_EntityType = GetEntityTypeHandle(),
                m_PrefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true),
                m_ConnectedRouteType = GetBufferTypeHandle<ConnectedRoute>(isReadOnly: true),
                m_TransportStopDatas = GetComponentLookup<TransportStopData>(isReadOnly: true),
                m_TransportLineDatas = GetComponentLookup<TransportLineData>(isReadOnly: true),
                m_AccessLanes = GetComponentLookup<AccessLane>(isReadOnly: true),
            };
            _readEntrances = new ReadEntrancesJob { m_EntityType = GetEntityTypeHandle() };
        }

        protected override void OnDestroy()
        {
            // Completes the jobs first.
            base.OnDestroy();
            _lanes.Dispose();
            _stops.Dispose();
            _entrances.Dispose();
        }

        protected override JobHandle Start(NativeHashMap<Entity, InfoviewColor> colors)
        {
            _lanes.Clear();
            _stops.Clear();
            _entrances.Clear();
            int laneCount = _laneQuery.CalculateEntityCount();
            if (_lanes.Capacity < laneCount) _lanes.Capacity = laneCount;

            _readLanes.m_EntityType.Update(this);
            _readLanes.m_LaneType.Update(this);
            _readLanes.m_CurveType.Update(this);
            _readLanes.m_PedestrianLaneType.Update(this);
            _readLanes.m_ConnectionLaneType.Update(this);
            _readLanes.m_Lanes = _lanes.AsParallelWriter();

            _access.Update(this);
            _readStops.m_EntityType.Update(this);
            _readStops.m_PrefabRefType.Update(this);
            _readStops.m_ConnectedRouteType.Update(this);
            _readStops.m_TransportStopDatas.Update(this);
            _readStops.m_TransportLineDatas.Update(this);
            _readStops.m_AccessLanes.Update(this);
            _readStops.m_Access = _access;
            _readStops.m_Stops = _stops.AsParallelWriter();

            _readEntrances.m_EntityType.Update(this);
            _readEntrances.m_Access = _access;
            _readEntrances.m_Entrances = _entrances.AsParallelWriter();

            JobHandle before = Dependency;
            Dependency = JobHandle.CombineDependencies(
                _readLanes.ScheduleParallel(_laneQuery, before),
                _readStops.ScheduleParallel(_stopQuery, before),
                _readEntrances.ScheduleParallel(_buildingQuery, before));
            // Reads nothing of the city any more, so the game never waits for it.
            return new WalkJob
            {
                m_Lanes = _lanes,
                m_Stops = _stops,
                m_Entrances = _entrances,
                m_LimitsM = Limits(),
                m_Colors = colors,
            }.Schedule(Dependency);
        }

        private static FixedList64Bytes<float> Limits()
        {
            var limits = new FixedList64Bytes<float>();
            foreach (int limit in InfoviewPrefabSystem.kWalkLimitsM) limits.Add(limit);
            return limits;
        }
    }
}
