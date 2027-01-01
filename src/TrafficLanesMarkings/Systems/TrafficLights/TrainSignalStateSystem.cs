using System;
using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using PropState = Game.Objects.TrafficLightState;
using TrafficLight = Game.Objects.TrafficLight;
using TripSource = Game.Objects.TripSource;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Works out what every train signal shows, and holds the trains where the player says so.
    ///
    /// A signal shows stop while another train is on the track it stands for, or has reserved it.
    /// Both are the game's own: a train is in the list of objects of the lanes it is on
    /// (LaneObject), and marks the lanes ahead of it that it has reserved, as far as it needs to
    /// brake (TrainLaneFlags.Reserved, TrainNavigationSystem.cs:1144-1192). When a train is on its
    /// way to the signal, only the track on its own route counts, and what crosses or joins that:
    /// trains to different platforms do not stop each other. Otherwise any track beyond the signal
    /// does.
    ///
    /// Two trains can both have reserved tracks that cross or meet, because a train looks at the
    /// reservation of each track by itself (TrainNavigationSystem.CanReserveLane). So that they do
    /// not both see stop, the signals are gone through by how near their trains are, and what a
    /// train behind a red signal has reserved does not stop the others there.
    ///
    /// Trains are held through the reservation they make themselves. A train goes on to a track
    /// only when nobody has a reservation there (TrainNavigationSystem.CanReserveLane,
    /// TrainNavigationSystem.cs:1194-1211), and stops before it otherwise (:553-560). So the first
    /// track beyond a held signal gets one, and gets it again every time, because the game lets
    /// go of it after sixteen to thirty-two frames (NetLaneReservationSystem.cs:29-41): nothing has
    /// to be undone, not in a save either. It is the lowest there is: road traffic, traffic lights and
    /// other trains compare the number and take no notice of it. It names no train, and so the
    /// held train counts as blocked by nobody; StuckMovingObjectSystem, which has jammed traffic
    /// removed, passes such a train by (StuckMovingObjectSystem.cs:82). A train that had already
    /// reserved the track when the signal was set to stop can no longer brake and passes. The method
    /// is that of Railway Signals.
    ///
    /// A stretch of track that has to be kept clear, above all one that is driven both ways, is
    /// reserved in one go with the first track behind it, or not at all
    /// (TrainNavigationSystem.cs:331-333, :901-926, :1163-1167). A train that is held at the end of one
    /// therefore waits before it, and one that is on it already passes.
    ///
    /// Only where a train is coming: a track that is driven both ways has one lane through the
    /// junction, which would otherwise be closed for trains the other way too.
    ///
    /// Right before the game's TrainNavigationSystem and as often, every sixteen frames, as a job;
    /// idle in a city without train signals.
    /// </summary>
    public partial class TrainSignalStateSystem : GameSystemBase
    {
        /// <summary>TrainNavigationSystem.GetUpdateInterval.</summary>
        private const int kFramesPerUpdate = 16;

        private TrainSignalSystem _signals;
        private EntityQuery _trainQuery;
        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private BufferTypeHandle<LayoutElement> _layoutType;
        private BufferTypeHandle<TrainNavigationLane> _navigationLaneType;
        private BufferTypeHandle<PathElement> _pathType;
        private ComponentLookup<TrainCurrentLane> _currentLaneData;
        private ComponentLookup<TrainData> _trainPrefabData;
        private ComponentLookup<Train> _trainData;
        private ComponentLookup<Controller> _controllerData;
        private ComponentLookup<TrafficLight> _trafficLightData;
        private ComponentLookup<LaneReservation> _reservationData;
        private BufferLookup<LaneObject> _laneObjects;
        private RailNetwork _network;

        private NativeParallelHashMap<Entity, Claim> _reserved;
        private NativeParallelHashMap<int, Route> _routes;
        private NativeList<Entity> _routeLanes;
        private NativeList<Entity> _heldLanes;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => kFramesPerUpdate;

        protected override void OnCreate()
        {
            base.OnCreate();
            _signals = World.GetOrCreateSystemManaged<TrainSignalSystem>();
            // The trains TrainNavigationSystem moves.
            _trainQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Train>(), ComponentType.ReadOnly<LayoutElement>(), ComponentType.ReadOnly<TrainNavigationLane>(),
                    ComponentType.ReadOnly<PathElement>(), ComponentType.ReadOnly<PathOwner>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<ParkedTrain>(), ComponentType.ReadOnly<TripSource>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: true);
            _layoutType = GetBufferTypeHandle<LayoutElement>(isReadOnly: true);
            _navigationLaneType = GetBufferTypeHandle<TrainNavigationLane>(isReadOnly: true);
            _pathType = GetBufferTypeHandle<PathElement>(isReadOnly: true);
            _currentLaneData = GetComponentLookup<TrainCurrentLane>(isReadOnly: true);
            _trainPrefabData = GetComponentLookup<TrainData>(isReadOnly: true);
            _trainData = GetComponentLookup<Train>(isReadOnly: true);
            _controllerData = GetComponentLookup<Controller>(isReadOnly: true);
            _trafficLightData = GetComponentLookup<TrafficLight>(isReadOnly: false);
            _reservationData = GetComponentLookup<LaneReservation>(isReadOnly: false);
            _laneObjects = GetBufferLookup<LaneObject>(isReadOnly: true);
            _network = new RailNetwork
            {
                m_LaneData = GetComponentLookup<Lane>(isReadOnly: true),
                m_TrackLaneData = GetComponentLookup<Game.Net.TrackLane>(isReadOnly: true),
                m_EdgeLaneData = GetComponentLookup<EdgeLane>(isReadOnly: true),
                m_CurveData = GetComponentLookup<Curve>(isReadOnly: true),
                m_OwnerData = GetComponentLookup<Owner>(isReadOnly: true),
                m_EdgeData = GetComponentLookup<Game.Net.Edge>(isReadOnly: true),
                m_PrefabRefData = GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_PrefabTrackData = GetComponentLookup<TrackLaneData>(isReadOnly: true),
                m_ConnectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true),
                m_SubLanes = GetBufferLookup<Game.Net.SubLane>(isReadOnly: true),
                m_LaneOverlaps = GetBufferLookup<LaneOverlap>(isReadOnly: true),
            };
            _reserved = new NativeParallelHashMap<Entity, Claim>(256, Allocator.Persistent);
            _routes = new NativeParallelHashMap<int, Route>(64, Allocator.Persistent);
            _routeLanes = new NativeList<Entity>(256, Allocator.Persistent);
            _heldLanes = new NativeList<Entity>(16, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            _signals.CompleteJob();
            _reserved.Dispose();
            _routes.Dispose();
            _routeLanes.Dispose();
            _heldLanes.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (_signals.IsEmpty) return;
            // The one of sixteen frames ago; it is long done.
            _signals.CompleteJob();

            _entityType.Update(this);
            _pathOwnerType.Update(this);
            _layoutType.Update(this);
            _navigationLaneType.Update(this);
            _pathType.Update(this);
            _currentLaneData.Update(this);
            _trainPrefabData.Update(this);
            _trainData.Update(this);
            _controllerData.Update(this);
            _trafficLightData.Update(this);
            _reservationData.Update(this);
            _laneObjects.Update(this);
            _network.Update(this);
            NativeList<ArchetypeChunk> trains = _trainQuery.ToArchetypeChunkListAsync(Allocator.TempJob, out JobHandle listed);
            var job = new StateJob
            {
                m_Trains = trains,
                m_EntityType = _entityType,
                m_PathOwnerType = _pathOwnerType,
                m_LayoutType = _layoutType,
                m_NavigationLaneType = _navigationLaneType,
                m_PathType = _pathType,
                m_CurrentLaneData = _currentLaneData,
                m_TrainPrefabData = _trainPrefabData,
                m_TrainData = _trainData,
                m_ControllerData = _controllerData,
                m_LaneObjects = _laneObjects,
                m_Network = _network,
                m_Plan = _signals.Plan,
                m_Reserved = _reserved,
                m_Routes = _routes,
                m_RouteLanes = _routeLanes,
                m_HeldLanes = _heldLanes,
                m_TrafficLightData = _trafficLightData,
                m_ReservationData = _reservationData,
            };
            Dependency = IJobExtensions.Schedule(job, JobHandle.CombineDependencies(Dependency, listed));
            trains.Dispose(Dependency);
            _signals.SetJob(Dependency);
        }

        /// <summary>Who has reserved a lane.</summary>
        private struct Claim
        {
            public Entity train;
            /// <summary>The last signal the train still has to pass before the lane; -1 for
            /// none.</summary>
            public int guard;
        }

        /// <summary>The way of the train that comes to a signal first.</summary>
        private struct Route : IComparable<Route>
        {
            public int site;
            public Entity train;
            /// <summary>Metres from the train to the signal.</summary>
            public float distance;
            /// <summary>Its track beyond the signal: first and count in the list of lanes.</summary>
            public int2 lanes;

            /// <summary>The nearer train first.</summary>
            public int CompareTo(Route other)
            {
                int order = distance.CompareTo(other.distance);
                return order != 0 ? order : train.Index.CompareTo(other.train.Index);
            }
        }

        [BurstCompile]
        private struct StateJob : IJob
        {
            /// <summary>Metres a train looks ahead: more than any needs to brake and to see a signal
            /// (VehicleUtils.GetBrakingDistance and GetSignalDistance). The routes over a signal are
            /// looked for within it; holds too, and on to the end of a stretch that is kept clear,
            /// which the train reserves whole, however long it is.</summary>
            private const float kAheadM = 2000f;
            private const byte kHoldPriority = 1;

            [ReadOnly] public NativeList<ArchetypeChunk> m_Trains;
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            [ReadOnly] public BufferTypeHandle<LayoutElement> m_LayoutType;
            [ReadOnly] public BufferTypeHandle<TrainNavigationLane> m_NavigationLaneType;
            [ReadOnly] public BufferTypeHandle<PathElement> m_PathType;
            [ReadOnly] public ComponentLookup<TrainCurrentLane> m_CurrentLaneData;
            [ReadOnly] public ComponentLookup<TrainData> m_TrainPrefabData;
            [ReadOnly] public ComponentLookup<Train> m_TrainData;
            [ReadOnly] public ComponentLookup<Controller> m_ControllerData;
            [ReadOnly] public BufferLookup<LaneObject> m_LaneObjects;
            public RailNetwork m_Network;
            public TrainSignalPlan m_Plan;

            public NativeParallelHashMap<Entity, Claim> m_Reserved;
            /// <summary>By the signal's index in the plan.</summary>
            public NativeParallelHashMap<int, Route> m_Routes;
            public NativeList<Entity> m_RouteLanes;
            /// <summary>The lanes behind held signals that a train is coming to.</summary>
            public NativeList<Entity> m_HeldLanes;
            public ComponentLookup<TrafficLight> m_TrafficLightData;
            public ComponentLookup<LaneReservation> m_ReservationData;

            /// <summary>How far along its way a train has been followed.</summary>
            private struct Walk
            {
                public DirectedTrack last;
                public float distance;
                /// <summary>The first signal on the way; -1 before it.</summary>
                public int site;
                public float toSite;
                /// <summary>Metres past that signal.</summary>
                public float past;
                /// <summary>The way past that signal has come to a station.</summary>
                public bool station;
                public bool routeKnown;
                /// <summary>The last signal on the way so far; -1 before the first.</summary>
                public int guard;
                /// <summary>The next lane is the one behind a held signal.</summary>
                public bool atHeld;
                public bool holdKnown;

                public readonly bool Done => routeKnown && holdKnown;
            }

            public void Execute()
            {
                m_Reserved.Clear();
                m_Routes.Clear();
                m_RouteLanes.Clear();
                m_HeldLanes.Clear();
                for (int c = 0; c < m_Trains.Length; c++)
                {
                    ArchetypeChunk chunk = m_Trains[c];
                    NativeArray<Entity> trains = chunk.GetNativeArray(m_EntityType);
                    NativeArray<PathOwner> pathOwners = chunk.GetNativeArray(ref m_PathOwnerType);
                    BufferAccessor<LayoutElement> layouts = chunk.GetBufferAccessor(ref m_LayoutType);
                    BufferAccessor<TrainNavigationLane> navigationLanes = chunk.GetBufferAccessor(ref m_NavigationLaneType);
                    BufferAccessor<PathElement> paths = chunk.GetBufferAccessor(ref m_PathType);
                    for (int i = 0; i < trains.Length; i++) Follow(trains[i], layouts[i], navigationLanes[i], paths[i], pathOwners[i].m_ElementIndex);
                }
                // A signal with a train on its way is red until it is its turn below.
                for (int i = 0; i < m_Plan.m_Sites.Length; i++)
                    m_Plan.m_Stop[i] = m_Plan.m_Held[i] || m_Routes.ContainsKey(i) || IsSectionTaken(m_Plan.m_Sections[i]);
                NativeArray<Route> routes = m_Routes.GetValueArray(Allocator.Temp);
                routes.Sort();
                for (int i = 0; i < routes.Length; i++)
                    if (!m_Plan.m_Held[routes[i].site]) m_Plan.m_Stop[routes[i].site] = IsRouteTaken(routes[i]);
                routes.Dispose();
                for (int i = 0; i < m_Plan.m_Sites.Length; i++) Show(m_Plan.m_Posts[i], m_Plan.m_Stop[i] ? PropState.Red : PropState.Green);
                for (int i = 0; i < m_HeldLanes.Length; i++) Hold(m_HeldLanes[i]);
            }

            /// <summary>Follows a train's way: the track it is on, the lanes it is about to take
            /// and then the rest of its route, from which the game takes these.</summary>
            private void Follow(Entity train, DynamicBuffer<LayoutElement> layout, DynamicBuffer<TrainNavigationLane> ahead, DynamicBuffer<PathElement> path, int pathIndex)
            {
                if (layout.Length == 0) return;
                // The part in front; the one that leads the train can be at its end.
                Entity front = layout[0].m_Vehicle;
                if (!m_CurrentLaneData.TryGetComponent(front, out TrainCurrentLane current) || current.m_Front.m_Lane == Entity.Null) return;
                if (!m_Network.m_PrefabRefData.TryGetComponent(front, out PrefabRef prefab)
                    || !m_TrainPrefabData.TryGetComponent(prefab.m_Prefab, out TrainData trainData) || !TrainCrossing.IsTrain(trainData.m_TrackType)) return;

                int first = m_RouteLanes.Length;
                var walk = new Walk { site = -1, guard = -1 };
                float4 position = current.m_Front.m_CurvePosition;
                Step(ref walk, current.m_Front.m_Lane, position.xw, math.abs(position.w - position.y), current.m_Front.m_LaneFlags);
                // To the end, for what it has reserved there.
                for (int i = 0; i < ahead.Length; i++)
                {
                    TrainNavigationLane next = ahead[i];
                    if ((next.m_Flags & TrainLaneFlags.Reserved) != 0) m_Reserved.TryAdd(next.m_Lane, new Claim { train = train, guard = walk.guard });
                    Step(ref walk, next.m_Lane, next.m_CurvePosition, math.abs(next.m_CurvePosition.y - next.m_CurvePosition.x), next.m_Flags);
                }
                for (int i = math.max(0, pathIndex); i < path.Length && !walk.Done; i++)
                {
                    PathElement next = path[i];
                    // As TrainNavigationSystem.FillNavigationPaths will mark it.
                    bool keepClear = i + 1 < path.Length && ((next.m_Flags & PathElementFlags.Reverse) != 0 || m_Network.IsKeptClear(next.m_Target));
                    Step(ref walk, next.m_Target, next.m_TargetDelta, math.abs(next.m_TargetDelta.y - next.m_TargetDelta.x), keepClear ? TrainLaneFlags.KeepClear : default);
                }

                int count = m_RouteLanes.Length - first;
                if (count == 0) return;
                if (m_Routes.TryGetValue(walk.site, out Route nearer) && nearer.distance <= walk.toSite)
                {
                    m_RouteLanes.Length = first;
                    return;
                }
                m_Routes[walk.site] = new Route { site = walk.site, train = train, distance = walk.toSite, lanes = new int2(first, count) };
            }

            /// <summary>One lane further. <paramref name="span"/>: the way along its curve,
            /// <paramref name="share"/>: how much of it lies ahead, <paramref name="flags"/>: what
            /// the train does there.</summary>
            private void Step(ref Walk walk, Entity lane, float2 span, float share, TrainLaneFlags flags)
            {
                // A route also names stops and the like.
                if (!m_Network.IsRail(lane)) return;
                var backward = new DirectedTrack(lane, false);
                // Without a length it says nothing about the direction.
                if (span.x == span.y && m_Network.CanRun(backward)) return;
                DirectedTrack track = span.y < span.x ? backward : new DirectedTrack(lane, true);
                // The route can name the lane a train is on once more.
                if (track.Equals(walk.last)) return;
                walk.last = track;
                float length = share * m_Network.Length(lane);
                walk.distance += length;
                bool isSite = m_Plan.m_SiteOf.TryGetValue(track, out int site);
                if (isSite) walk.guard = site;
                if (walk.Done) return;

                if (walk.atHeld)
                {
                    m_HeldLanes.Add(lane);
                    walk.atHeld = false;
                    // When it can no longer stop there, the next held signal is the one for it.
                    walk.holdKnown = (flags & TrainLaneFlags.Reserved) == 0;
                }
                if (walk.distance > kAheadM)
                {
                    walk.holdKnown |= (flags & TrainLaneFlags.KeepClear) == 0;
                    walk.routeKnown |= walk.site < 0;
                }
                if (!walk.holdKnown && isSite && m_Plan.m_Held[site]) walk.atHeld = true;

                if (walk.routeKnown) return;
                if (walk.site < 0)
                {
                    if (!isSite) return;
                    walk.site = site;
                    walk.toSite = walk.distance;
                    return;
                }
                // The section ends where TrainSignalPlanJob ends it.
                bool station = m_Network.IsStation(lane);
                if (walk.station && !station)
                {
                    walk.routeKnown = true;
                    return;
                }
                walk.station = station;
                m_RouteLanes.Add(lane);
                walk.past += length;
                walk.routeKnown = isSite || walk.past >= TrainSignalPlanJob.kSectionM;
            }

            private bool IsRouteTaken(in Route route)
            {
                for (int i = route.lanes.x; i < route.lanes.x + route.lanes.y; i++)
                {
                    Entity lane = m_RouteLanes[i];
                    if (IsOccupied(lane, route.train)) return true;
                    if (m_Reserved.TryGetValue(lane, out Claim claim) && claim.train != route.train) return true;
                    if (!m_Network.m_LaneOverlaps.TryGetBuffer(lane, out DynamicBuffer<LaneOverlap> overlaps)) continue;
                    for (int j = 0; j < overlaps.Length; j++)
                    {
                        Entity other = overlaps[j].m_Other;
                        if (!m_Network.IsRail(other)) continue;
                        if (IsOccupied(other, route.train)) return true;
                        if (m_Reserved.TryGetValue(other, out Claim across) && across.train != route.train && IsComing(across)) return true;
                    }
                }
                return false;
            }

            /// <summary>Whether the train goes on to what it has reserved: no signal before it is
            /// red. One that the player holds does not count, because a train that has reserved the
            /// track behind it passes.</summary>
            private bool IsComing(in Claim claim) => claim.guard < 0 || m_Plan.m_Held[claim.guard] || !m_Plan.m_Stop[claim.guard];

            private bool IsSectionTaken(int2 section)
            {
                for (int i = section.x; i < section.x + section.y; i++)
                    if (m_Reserved.ContainsKey(m_Plan.m_SectionLanes[i]) || IsOccupied(m_Plan.m_SectionLanes[i], Entity.Null)) return true;
                return false;
            }

            /// <summary>Whether a train other than <paramref name="train"/> is on the lane.</summary>
            private bool IsOccupied(Entity lane, Entity train)
            {
                if (!m_LaneObjects.TryGetBuffer(lane, out DynamicBuffer<LaneObject> objects)) return false;
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity part = objects[i].m_LaneObject;
                    if (!m_TrainData.HasComponent(part)) continue;
                    if (!m_ControllerData.TryGetComponent(part, out Controller controller) || controller.m_Controller != train) return true;
                }
                return false;
            }

            private void Show(Entity post, PropState state)
            {
                if (!m_TrafficLightData.TryGetComponent(post, out TrafficLight light) || light.m_State == state) return;
                light.m_State = state;
                m_TrafficLightData[post] = light;
            }

            private void Hold(Entity lane)
            {
                // One that a train has made keeps the others out as well.
                if (!m_ReservationData.TryGetComponent(lane, out LaneReservation reservation) || reservation.m_Next.m_Priority != 0) return;
                reservation.m_Next.m_Priority = kHoldPriority;
                m_ReservationData[lane] = reservation;
            }
        }
    }
}
