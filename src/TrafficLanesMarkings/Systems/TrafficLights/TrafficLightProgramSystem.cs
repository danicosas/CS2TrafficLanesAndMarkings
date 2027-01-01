using Colossal.Mathematics;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using CarLane = Game.Net.CarLane;
using PathNode = Game.Pathfind.PathNode;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;
using TrackLane = Game.Net.TrackLane;
using TrackLaneData = Game.Prefabs.TrackLaneData;
using TrainData = Game.Prefabs.TrainData;
using PrefabRef = Game.Prefabs.PrefabRef;
using PropState = Game.Objects.TrafficLightState;
using Transform = Game.Objects.Transform;
using TrafficLight = Game.Objects.TrafficLight;
using GameTrafficLights = Game.Net.TrafficLights;
using NetTrafficLightState = Game.Net.TrafficLightState;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Sets the signals of every junction whose <see cref="TrafficLightProgram"/> is in
    /// charge (a manual setting, or a timed program that is running, being tested or held by
    /// the timed tool), in place of what the game's TrafficLightSystem decided. No game
    /// system is replaced:
    ///
    ///   - Registered with UpdateAfter&lt;this, TrafficLightSystem&gt; in GameSimulation and
    ///     with the same update interval (4), so it inherits the game system's frame offset
    ///     and runs on exactly the frames it runs, right after it (UpdateSystem.cs:404-420,
    ///     440-487). Every reader of a signal comes earlier in the phase: CarNavigationSystem,
    ///     TrainNavigationSystem, HumanNavigationSystem, ResidentAISystem
    ///     (SystemOrder.cs:321-363, TrafficLightSystem at 544). They read in the next frame and
    ///     only ever see what this system wrote. The job writes LaneSignal and TrafficLight, so
    ///     the job system orders it after the game's job and before any later reader.
    ///   - The game's TrafficLights component (its own cycle state) is not touched, so the
    ///     game's cycle carries on underneath and takes the junction back on its next step
    ///     (at most 64 frames later) when the program stops or goes.
    ///   - The change from one step to the next is the game's own: Ending (amber), Changing
    ///     (all red), Beginning (Yield before green), computed by the game's static
    ///     TrafficLightSystem.UpdateLaneSignal and UpdateTrafficLightState with two virtual
    ///     signal groups: 1 = green in the step being left, 2 = green in the step coming.
    ///     Those functions look at the previous signal, which the game's own update may
    ///     just have changed, so the signal is worked out from the start of the step each
    ///     time (Ongoing, then each change-over state up to the current one) and never read.
    ///     Durations are the game's, in frames: a junction is stepped every 64 frames and
    ///     holds Ending for 2 steps, Changing and Beginning for 1 (TrafficLightSystem.cs:268-333).
    ///   - Traffic light props: each vehicle lane and crossing is given to the prop the game
    ///     gave it (SecondaryObjectSystem.cs:2075-2120 and 2318-2367: the nearest prop facing
    ///     the lane's traffic, kept to props whose game group mask contains the lane's), and
    ///     the prop's state is computed from the program the same way. A prop that has lanes on
    ///     the car lights shows those only; the own light of a bus lane shows on a prop that
    ///     has no other lanes. On a road whose turns have different lights, SignalHeadSystem has
    ///     said which light each prop shows (SignalHead): it gets the lanes of that light and no
    ///     others, trams and buses with lights of their own included. Lanes that came to share a
    ///     light only by an edit can differ in what they leave (the snapshot step): it is then
    ///     green only as far as all of them are (LightMask).
    ///   - A level crossing with a program keeps the game's signals for trains and metros: their
    ///     lanes are never written, so a train is never held. While one is coming or passing,
    ///     every lane the game stops for it stops here too, whatever the program shows
    ///     (TrainCrossing, FollowTrain). All lights there flash and move the barriers as the
    ///     game's do: TrafficLightFlags.LevelCrossing goes into the prop's state. The game's
    ///     cycle rests on the roads while no train comes and then writes no signals, so for a
    ///     stopped program they are set again from its state (ShowGameSignals). The crossings
    ///     over the roads have a signal there only because of the program: they are taken out of
    ///     the tracks' signal groups, so that nobody on foot asks for the track's green
    ///     (KeepCrossingsOffTracks), a train never stops them, as in the game, and they are open
    ///     while the program is stopped.
    ///   - TurnOnRedSystem runs later in the frame (end of the phase) and still turns this
    ///     system's Stop into Yield where turn on red applies.
    ///
    /// Buses and trams go by lights of their own where the road has them (RoadLights.own) and
    /// by the car lights otherwise. Which light a lane goes by is worked out here
    /// (LaneVehicles, SignalGeometry.VehiclesOf): bus lanes and tram tracks are lanes of
    /// their own with a LaneSignal of their own, which CarLaneSpeedIterator and
    /// TrainLaneSpeedIterator read for the lane ahead. The game's signal groups are not
    /// touched for it.
    ///
    /// Crossings that follow the vehicle lights (SignalMovements.PedestrianAuto) are worked out
    /// here from the lanes that are green in each step (FollowVehicles, CrossingLights).
    ///
    /// Adaptive timing: after its minimum time a running step ends when its condition is met
    /// (StepChange), which compares the vehicles that wait on red and flow on green. Counted from the game's LaneObject buffers (the vehicles on a
    /// lane): on each road lane leading into the junction, the vehicles within
    /// <see cref="kQueueDistanceM"/> of it, as waiting when none of the junction lanes it
    /// feeds shows Go or Yield and as flowing otherwise, plus the vehicles inside the
    /// junction on lanes that show Go. Buses in bus lanes are among them; trams on their own
    /// tracks are counted on roads where they have lights of their own, each car of a tram as one
    /// vehicle, like a truck and its trailer. A group adds up its junctions.
    ///
    /// Simulation time: frames counted by this system, which only runs while the simulation
    /// runs (SimulationSystem.cs:221-286: 60 frames a second at normal speed, none paused).
    /// Idle in a city without programs (RequireForUpdate) and while the Timed Traffic Lights
    /// feature is switched off.
    /// </summary>
    public partial class TrafficLightProgramSystem : GameSystemBase
    {
        public const int kFramesPerUpdate = 4;
        public const int kFramesPerSecond = 60;
        public const int kAmberFrames = 128;
        public const int kAllRedFrames = 64;
        public const int kStartingFrames = 64;
        public const int kMeasureFrames = 16;
        public const float kQueueDistanceM = 60f;

        private EntityQuery _query;
        private CityConfigurationSystem _cityConfigurationSystem;
        private ComponentLookup<TrafficLightProgram> _programs;
        private BufferLookup<TrafficLightStep> _steps;
        private BufferLookup<TrafficLightStepLight> _lights;
        private ComponentLookup<GameTrafficLights> _trafficLights;
        private ComponentLookup<Node> _nodeData;
        private ComponentLookup<Edge> _edgeData;
        private ComponentLookup<Curve> _curveData;
        private ComponentLookup<Lane> _laneData;
        private ComponentLookup<CarLane> _carLaneData;
        private ComponentLookup<TrackLane> _trackLaneData;
        private ComponentLookup<MasterLane> _masterLaneData;
        private ComponentLookup<PedestrianLane> _pedestrianLaneData;
        private ComponentLookup<EdgeLane> _edgeLaneData;
        private ComponentLookup<Transform> _transformData;
        private ComponentLookup<PrefabRef> _prefabRefData;
        private ComponentLookup<TrackLaneData> _prefabTrackLaneData;
        private ComponentLookup<TrainData> _prefabTrainData;
        private BufferLookup<SubLane> _subLanes;
        private BufferLookup<SubObject> _subObjects;
        private BufferLookup<ConnectedEdge> _connectedEdges;
        private BufferLookup<LaneObject> _laneObjects;
        private ComponentLookup<LaneSignal> _laneSignals;
        private ComponentLookup<TrafficLight> _trafficLightObjects;
        private ComponentLookup<SignalHead> _signalHeads;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => kFramesPerUpdate;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<TrafficLightProgram>(),
                    ComponentType.ReadOnly<GameTrafficLights>(),
                    ComponentType.ReadOnly<SubLane>(),
                },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Destroyed>() },
            });
            // Created here, not in OnUpdate: the job dependencies are worked out from the
            // types asked for before the update starts.
            _programs = GetComponentLookup<TrafficLightProgram>(isReadOnly: false);
            _steps = GetBufferLookup<TrafficLightStep>(isReadOnly: true);
            _lights = GetBufferLookup<TrafficLightStepLight>(isReadOnly: true);
            _trafficLights = GetComponentLookup<GameTrafficLights>(isReadOnly: true);
            _nodeData = GetComponentLookup<Node>(isReadOnly: true);
            _edgeData = GetComponentLookup<Edge>(isReadOnly: true);
            _curveData = GetComponentLookup<Curve>(isReadOnly: true);
            _laneData = GetComponentLookup<Lane>(isReadOnly: true);
            _carLaneData = GetComponentLookup<CarLane>(isReadOnly: true);
            _trackLaneData = GetComponentLookup<TrackLane>(isReadOnly: true);
            _masterLaneData = GetComponentLookup<MasterLane>(isReadOnly: true);
            _pedestrianLaneData = GetComponentLookup<PedestrianLane>(isReadOnly: true);
            _edgeLaneData = GetComponentLookup<EdgeLane>(isReadOnly: true);
            _transformData = GetComponentLookup<Transform>(isReadOnly: true);
            _prefabRefData = GetComponentLookup<PrefabRef>(isReadOnly: true);
            _prefabTrackLaneData = GetComponentLookup<TrackLaneData>(isReadOnly: true);
            _prefabTrainData = GetComponentLookup<TrainData>(isReadOnly: true);
            _subLanes = GetBufferLookup<SubLane>(isReadOnly: true);
            _subObjects = GetBufferLookup<SubObject>(isReadOnly: true);
            _connectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true);
            _laneObjects = GetBufferLookup<LaneObject>(isReadOnly: true);
            _laneSignals = GetComponentLookup<LaneSignal>(isReadOnly: false);
            _trafficLightObjects = GetComponentLookup<TrafficLight>(isReadOnly: false);
            _signalHeads = GetComponentLookup<SignalHead>(isReadOnly: true);
            RequireForUpdate(_query);
        }

        protected override void OnUpdate()
        {
            if (!CitySettingsSystem.IsOn(Feature.TimedTrafficLights)) return;
            _programs.Update(this);
            _steps.Update(this);
            _lights.Update(this);
            _trafficLights.Update(this);
            _nodeData.Update(this);
            _edgeData.Update(this);
            _curveData.Update(this);
            _laneData.Update(this);
            _carLaneData.Update(this);
            _trackLaneData.Update(this);
            _masterLaneData.Update(this);
            _pedestrianLaneData.Update(this);
            _edgeLaneData.Update(this);
            _transformData.Update(this);
            _prefabRefData.Update(this);
            _prefabTrackLaneData.Update(this);
            _prefabTrainData.Update(this);
            _subLanes.Update(this);
            _subObjects.Update(this);
            _connectedEdges.Update(this);
            _laneObjects.Update(this);
            _laneSignals.Update(this);
            _trafficLightObjects.Update(this);
            _signalHeads.Update(this);

            NativeList<Entity> nodes = _query.ToEntityListAsync(Allocator.TempJob, out JobHandle listJob);
            var job = new ProgramJob
            {
                m_Nodes = nodes,
                m_Programs = _programs,
                m_Steps = _steps,
                m_Lights = _lights,
                m_TrafficLights = _trafficLights,
                m_NodeData = _nodeData,
                m_EdgeData = _edgeData,
                m_CurveData = _curveData,
                m_LaneData = _laneData,
                m_CarLaneData = _carLaneData,
                m_TrackLaneData = _trackLaneData,
                m_MasterLaneData = _masterLaneData,
                m_PedestrianLaneData = _pedestrianLaneData,
                m_EdgeLaneData = _edgeLaneData,
                m_TransformData = _transformData,
                m_PrefabRefData = _prefabRefData,
                m_PrefabTrackLaneData = _prefabTrackLaneData,
                m_PrefabTrainData = _prefabTrainData,
                m_SubLanes = _subLanes,
                m_SubObjects = _subObjects,
                m_ConnectedEdges = _connectedEdges,
                m_LaneObjects = _laneObjects,
                m_LaneSignals = _laneSignals,
                m_TrafficLightObjects = _trafficLightObjects,
                m_SignalHeads = _signalHeads,
                m_LeftHandTraffic = _cityConfigurationSystem.leftHandTraffic,
            };
            Dependency = job.Schedule(JobHandle.CombineDependencies(Dependency, listJob));
            nodes.Dispose(Dependency);
        }

        private struct Prop
        {
            public Entity entity;
            public float3 position;
            public float2 forward;
            public ushort gameVehicleMask;
            public ushort gamePedestrianMask;
            public int vehicleMask;
            /// <summary>Of the bus lanes that go by a light of their own.</summary>
            public int busMask;
            /// <summary>Whether it was given a lane that goes by the car lights.</summary>
            public bool hasCarLights;
            public int pedestrianMask;
            /// <summary>The road whose lights it shows (SignalHead), numbered like the junction's
            /// roads, and which of them; -1: every lane the game gave it.</summary>
            public int road;
            public VehicleMovements ways;
            /// <summary>Of such a prop: its lanes have different lights (SignalHead.mixed).</summary>
            public bool mixed;
            /// <summary>Of such a prop: green for every lane it shows, where vehicleMask is green
            /// for any.</summary>
            public int commonMask;
            /// <summary>Of such a prop: a lane it shows stops for the train that is coming or
            /// passing.</summary>
            public bool stops;
        }

        [BurstCompile]
        private struct ProgramJob : IJob
        {
            [ReadOnly] public NativeList<Entity> m_Nodes;
            public ComponentLookup<TrafficLightProgram> m_Programs;
            [ReadOnly] public BufferLookup<TrafficLightStep> m_Steps;
            [ReadOnly] public BufferLookup<TrafficLightStepLight> m_Lights;
            [ReadOnly] public ComponentLookup<GameTrafficLights> m_TrafficLights;
            [ReadOnly] public ComponentLookup<Node> m_NodeData;
            [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
            [ReadOnly] public ComponentLookup<Curve> m_CurveData;
            [ReadOnly] public ComponentLookup<Lane> m_LaneData;
            [ReadOnly] public ComponentLookup<CarLane> m_CarLaneData;
            [ReadOnly] public ComponentLookup<TrackLane> m_TrackLaneData;
            [ReadOnly] public ComponentLookup<MasterLane> m_MasterLaneData;
            [ReadOnly] public ComponentLookup<PedestrianLane> m_PedestrianLaneData;
            [ReadOnly] public ComponentLookup<EdgeLane> m_EdgeLaneData;
            [ReadOnly] public ComponentLookup<Transform> m_TransformData;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
            [ReadOnly] public ComponentLookup<TrackLaneData> m_PrefabTrackLaneData;
            [ReadOnly] public ComponentLookup<TrainData> m_PrefabTrainData;
            [ReadOnly] public BufferLookup<SubLane> m_SubLanes;
            [ReadOnly] public BufferLookup<SubObject> m_SubObjects;
            [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;
            [ReadOnly] public BufferLookup<LaneObject> m_LaneObjects;
            public ComponentLookup<LaneSignal> m_LaneSignals;
            public ComponentLookup<TrafficLight> m_TrafficLightObjects;
            [ReadOnly] public ComponentLookup<SignalHead> m_SignalHeads;
            public bool m_LeftHandTraffic;

            public void Execute()
            {
                // 1. Measure the junctions of running timelines (every kMeasureFrames), then
                // move each timeline on once, at its leader. What a train holds up says nothing
                // about the step that is on: a junction closed for one is not measured.
                var totals = new NativeHashMap<Entity, float2>(m_Nodes.Length, Allocator.Temp);
                for (int i = 0; i < m_Nodes.Length; i++)
                {
                    Entity node = m_Nodes[i];
                    if (!Usable(node)) continue;
                    if (m_Programs[node].trainPhase != TrafficLightPhase.Green) continue;
                    Entity leader = LeaderOf(node);
                    if (!WantsMeasure(leader)) continue;
                    float2 measure = Measure(node);
                    totals.TryGetValue(leader, out float2 sum);
                    totals[leader] = sum + measure;
                }
                var advanced = new NativeHashSet<Entity>(m_Nodes.Length, Allocator.Temp);
                for (int i = 0; i < m_Nodes.Length; i++)
                {
                    Entity node = m_Nodes[i];
                    if (!Usable(node)) continue;
                    Entity leader = LeaderOf(node);
                    if (advanced.Add(leader)) Advance(leader, ref totals);
                }
                // 2. See where trains come, once the timelines stand where this update shows them,
                // and set the signals.
                for (int i = 0; i < m_Nodes.Length; i++)
                {
                    Entity node = m_Nodes[i];
                    if (!Usable(node)) continue;
                    FollowTrain(node);
                    Apply(node);
                }
                totals.Dispose();
                advanced.Dispose();
            }

            // Bridges keep the game's signals whatever is stored.
            private bool Usable(Entity node)
            {
                if (!m_TrafficLights.TryGetComponent(node, out GameTrafficLights lights)) return false;
                return (lights.m_Flags & (TrafficLightFlags.MoveableBridge | TrafficLightFlags.IsSubNode)) == 0;
            }

            /// <summary>Moves the junction's train phase on (TrainCrossing); Green anywhere but at
            /// a level crossing.</summary>
            private void FollowTrain(Entity node)
            {
                var program = m_Programs[node];
                if ((m_TrafficLights[node].m_Flags & TrafficLightFlags.LevelCrossing) == 0)
                {
                    if (program.trainPhase == TrafficLightPhase.Green) return;
                    program.trainPhase = TrafficLightPhase.Green;
                    program.trainFrames = 0;
                }
                else
                {
                    var timeline = m_Programs[LeaderOf(node)];
                    var stepPhase = IsActive(timeline) ? timeline.phase : TrafficLightPhase.Green;
                    TrainCrossing.Advance(ref program, IsTrainThere(node, TrainCrossing.IsTrainThere(program)), stepPhase);
                }
                m_Programs[node] = program;
            }

            /// <summary>Whether the game's cycle is on, or changing to, the tracks for a train or
            /// metro. For a tram, whose track is in the same group, it is not: the lanes that do
            /// not get the green name who asked for it (LaneSignal.m_Blocker, set by
            /// TrafficLightSystem.GetNextSignalGroup from the asker of the highest priority). With
            /// no name there it is as before.</summary>
            private bool IsTrainThere(Entity node, bool before)
            {
                int target = TrainCrossing.Target(m_TrafficLights[node]);
                if (target == 0) return false;
                var subLanes = m_SubLanes[node];
                if ((TrainGroups(subLanes) & target) == 0) return false;
                Entity asker = Entity.Null;
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) || IsTrainLane(lane)) continue;
                    if ((signal.m_GroupMask & target) == 0 && signal.m_Blocker != Entity.Null) asker = signal.m_Blocker;
                }
                return m_PrefabRefData.TryGetComponent(asker, out PrefabRef prefab) && m_PrefabTrainData.TryGetComponent(prefab.m_Prefab, out TrainData train)
                    ? TrainCrossing.IsTrain(train.m_TrackType)
                    : before;
            }

            private bool IsTrainLane(Entity lane)
                => m_TrackLaneData.HasComponent(lane) && !m_CarLaneData.HasComponent(lane)
                   && m_PrefabRefData.TryGetComponent(lane, out PrefabRef prefab)
                   && m_PrefabTrackLaneData.TryGetComponent(prefab.m_Prefab, out TrackLaneData track) && TrainCrossing.IsTrain(track.m_TrackTypes);

            /// <summary>The game's signal groups of the train and metro tracks, as bits.</summary>
            private int TrainGroups(DynamicBuffer<SubLane> subLanes)
            {
                int groups = 0;
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) && IsTrainLane(lane)) groups |= signal.m_GroupMask;
                }
                return groups;
            }

            private bool IsCrosswalk(Entity lane)
                => m_PedestrianLaneData.TryGetComponent(lane, out PedestrianLane pedestrian) && (pedestrian.m_Flags & PedestrianLaneFlags.Crosswalk) != 0;

            /// <summary>Takes the crossings over the roads of a level crossing out of the signal
            /// groups of the tracks. The game puts a crossing in every group but those of the
            /// tracks it lies on (TrafficLightInitializationSystem.ProcessPedestrianLaneGroups),
            /// and whoever sets foot on one asks for all its groups (HumanNavigationSystem), so
            /// the game's cycle would close the roads for people as if for a train. Every
            /// signalled crossing over a road is TLM's there (CustomLaneSystem.LevelCrossing.cs).
            /// The game gives out the groups anew whenever the junction is rebuilt.</summary>
            private void KeepCrossingsOffTracks(DynamicBuffer<SubLane> subLanes)
            {
                int trainGroups = TrainGroups(subLanes);
                if (trainGroups == 0) return;
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) || !IsCrosswalk(lane)) continue;
                    int groups = signal.m_GroupMask & ~trainGroups;
                    if (groups == 0 || groups == signal.m_GroupMask) continue;
                    signal.m_GroupMask = (ushort)groups;
                    m_LaneSignals[lane] = signal;
                }
            }

            private Entity LeaderOf(Entity node)
            {
                Entity leader = m_Programs[node].leader;
                if (leader == Entity.Null || leader == node || !m_Programs.TryGetComponent(leader, out TrafficLightProgram program)) return node;
                return program.leader == Entity.Null && program.kind == TrafficLightProgramKind.Timed ? leader : node;
            }

            private static bool IsActive(in TrafficLightProgram program)
                => program.kind == TrafficLightProgramKind.Manual
                   || (program.flags & (TrafficLightProgramFlags.Running | TrafficLightProgramFlags.Test | TrafficLightProgramFlags.Hold)) != 0;

            private static bool Runs(in TrafficLightProgram program)
                => program.kind == TrafficLightProgramKind.Timed
                   && (program.flags & TrafficLightProgramFlags.Hold) == 0
                   && (program.flags & (TrafficLightProgramFlags.Running | TrafficLightProgramFlags.Test)) != 0;

            // Through the whole green, for the panel; only past the minimum does it decide.
            private bool WantsMeasure(Entity leader)
            {
                var program = m_Programs[leader];
                if (!Runs(program) || program.phase != TrafficLightPhase.Green) return false;
                return (program.frames + kFramesPerUpdate) % kMeasureFrames == 0;
            }

            private void Advance(Entity leader, ref NativeHashMap<Entity, float2> totals)
            {
                var program = m_Programs[leader];
                if (!IsActive(program)) return;
                int count = m_Steps.TryGetBuffer(leader, out var steps) ? steps.Length : 0;
                if (program.frames < (1 << 30)) program.frames += kFramesPerUpdate;
                switch (program.phase)
                {
                    case TrafficLightPhase.Green:
                    {
                        bool skip = (program.flags & TrafficLightProgramFlags.Skip) != 0;
                        program.flags &= ~TrafficLightProgramFlags.Skip;
                        if (!Runs(program) || count < 1) break;
                        if (program.step >= count)
                        {
                            Change(ref program, 0);
                            break;
                        }
                        if (count < 2) break;
                        var step = steps[program.step];
                        int min = step.minSeconds * kFramesPerSecond;
                        int max = math.max(min, step.maxSeconds * kFramesPerSecond);
                        bool end = skip || program.frames >= max;
                        if (totals.TryGetValue(leader, out float2 measure))
                        {
                            program.wait = measure.x;
                            program.flow = measure.y;
                            end |= program.frames >= min && StepChange.IsMet(step, measure.x, measure.y);
                        }
                        if (end) Change(ref program, (byte)((program.step + 1) % count));
                        break;
                    }
                    case TrafficLightPhase.Amber:
                        if (program.frames >= kAmberFrames) Next(ref program, TrafficLightPhase.AllRed);
                        break;
                    case TrafficLightPhase.AllRed:
                        if (program.frames >= kAllRedFrames) Next(ref program, TrafficLightPhase.Starting);
                        break;
                    case TrafficLightPhase.Starting:
                        if (program.frames >= kStartingFrames)
                        {
                            Next(ref program, TrafficLightPhase.Green);
                            program.step = program.nextStep;
                            program.wait = 0f;
                            program.flow = 0f;
                        }
                        break;
                }
                m_Programs[leader] = program;
            }

            private static void Change(ref TrafficLightProgram program, byte next)
            {
                program.nextStep = next;
                Next(ref program, TrafficLightPhase.Amber);
            }

            private static void Next(ref TrafficLightProgram program, TrafficLightPhase phase)
            {
                program.phase = phase;
                program.frames = 0;
            }

            /// <summary>x: vehicles waiting on red, y: vehicles flowing on green.</summary>
            private float2 Measure(Entity node)
            {
                float wait = 0f, flow = 0f;
                var nodeLanes = m_SubLanes[node];
                for (int i = 0; i < nodeLanes.Length; i++)
                {
                    Entity lane = nodeLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) || signal.m_Signal != LaneSignalType.Go) continue;
                    if (!IsCounted(node, lane, m_LaneData[lane].m_StartNode.GetOwnerIndex())) continue;
                    if (m_LaneObjects.TryGetBuffer(lane, out var inside)) flow += inside.Length;
                }
                if (!m_ConnectedEdges.TryGetBuffer(node, out var edges)) return new float2(wait, flow);
                for (int e = 0; e < edges.Length; e++)
                {
                    Entity edge = edges[e].m_Edge;
                    if (!m_EdgeData.TryGetComponent(edge, out Edge ends) || (ends.m_Start != node && ends.m_End != node)) continue;
                    if (!m_SubLanes.TryGetBuffer(edge, out var edgeLanes)) continue;
                    // A lane flows into the junction where its own end touches the node
                    // (LaneConnectorUtils.AddEdgeLaneEnds reads EdgeLane the same way).
                    float delta = ends.m_End == node ? 1f : 0f;
                    for (int l = 0; l < edgeLanes.Length; l++)
                    {
                        Entity lane = edgeLanes[l].m_SubLane;
                        if (!m_EdgeLaneData.TryGetComponent(lane, out EdgeLane edgeLane) || edgeLane.m_EdgeDelta.y != delta) continue;
                        if (!IsCounted(node, lane, edge.Index)) continue;
                        if (!m_LaneObjects.TryGetBuffer(lane, out var objects) || objects.Length == 0) continue;
                        float length = m_CurveData[lane].m_Length;
                        int count = 0;
                        for (int o = 0; o < objects.Length; o++)
                        {
                            if ((1f - objects[o].m_CurvePosition.x) * length <= kQueueDistanceM) count++;
                        }
                        if (count == 0) continue;
                        if (FeedsGreen(nodeLanes, m_LaneData[lane].m_EndNode)) flow += count;
                        else wait += count;
                    }
                }
                return new float2(wait, flow);
            }

            /// <summary>Whether the vehicles on a lane from this road count: every road lane, and
            /// tram tracks where the road has lights of their own for trams.</summary>
            private bool IsCounted(Entity node, Entity lane, int edgeIndex)
            {
                if (m_CarLaneData.HasComponent(lane)) return !m_MasterLaneData.HasComponent(lane);
                if (!m_TrackLaneData.HasComponent(lane) || !m_Lights.TryGetBuffer(node, out var lights)) return false;
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i].edge.Index == edgeIndex && lights[i].step != TrafficLightProgram.kSnapshotStep && lights[i].lights.Owns(SignalVehicles.Trams)) return true;
                }
                return false;
            }

            private bool FeedsGreen(DynamicBuffer<SubLane> nodeLanes, PathNode roadEnd)
            {
                for (int i = 0; i < nodeLanes.Length; i++)
                {
                    Entity lane = nodeLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal)) continue;
                    if (signal.m_Signal != LaneSignalType.Go && signal.m_Signal != LaneSignalType.Yield) continue;
                    if (m_LaneData.TryGetComponent(lane, out Lane path) && path.m_StartNode.EqualsIgnoreCurvePos(roadEnd)) return true;
                }
                return false;
            }

            private void Apply(Entity node)
            {
                var program = m_Programs[node];
                Entity leader = LeaderOf(node);
                var timeline = leader == node ? program : m_Programs[leader];
                if (leader != node && (program.step != timeline.step || program.nextStep != timeline.nextStep
                    || program.phase != timeline.phase || program.frames != timeline.frames
                    || ((program.flags ^ timeline.flags) & TrafficLightProgramFlags.Running) != 0))
                {
                    // A member keeps a copy of the timeline, so that whichever member takes
                    // over a group whose leader went carries on where it stood.
                    program.flags = (program.flags & ~TrafficLightProgramFlags.Running) | (timeline.flags & TrafficLightProgramFlags.Running);
                    program.step = timeline.step;
                    program.nextStep = timeline.nextStep;
                    program.phase = timeline.phase;
                    program.frames = timeline.frames;
                    program.wait = timeline.wait;
                    program.flow = timeline.flow;
                    m_Programs[node] = program;
                }
                var levelCrossing = m_TrafficLights[node].m_Flags & TrafficLightFlags.LevelCrossing;
                if (levelCrossing != 0) KeepCrossingsOffTracks(m_SubLanes[node]);
                if (!IsActive(timeline))
                {
                    if (levelCrossing != 0) ShowGameSignals(node);
                    return;
                }
                byte current = timeline.step;
                byte next = timeline.phase == TrafficLightPhase.Green ? timeline.step : timeline.nextStep;

                // The junction's roads and what is green for each in the two steps.
                float3 nodePosition = m_NodeData[node].m_Position;
                var edgeIndex = new FixedList128Bytes<int>();
                var outward = new FixedList128Bytes<float2>();
                if (m_ConnectedEdges.TryGetBuffer(node, out var edges))
                {
                    for (int e = 0; e < edges.Length && outward.Length < outward.Capacity; e++)
                    {
                        Entity edge = edges[e].m_Edge;
                        if (!m_EdgeData.TryGetComponent(edge, out Edge ends) || (ends.m_Start != node && ends.m_End != node)) continue;
                        if (!m_CurveData.TryGetComponent(edge, out Curve curve)) continue;
                        edgeIndex.Add(edge.Index);
                        outward.Add(SignalGeometry.Outward(curve.m_Bezier, ends.m_Start == node));
                    }
                }
                var greenNow = new FixedList128Bytes<RoadLights>();
                var greenNext = new FixedList128Bytes<RoadLights>();
                for (int a = 0; a < outward.Length; a++)
                {
                    greenNow.Add(default);
                    greenNext.Add(default);
                }
                var own = SignalVehicles.None;
                if (m_Lights.TryGetBuffer(node, out var lights))
                {
                    for (int i = 0; i < lights.Length; i++)
                    {
                        int a = IndexOf(edgeIndex, lights[i].edge.Index);
                        if (a < 0) continue;
                        if (lights[i].step == current) greenNow[a] |= lights[i].lights;
                        if (lights[i].step == next) greenNext[a] |= lights[i].lights;
                        own |= lights[i].lights.own;
                    }
                }
                // Without own bus lights nowhere every road lane goes by the car lights anyway.
                var busLanes = new FixedList512Bytes<PathNode>();
                if ((own & SignalVehicles.Buses) != 0) CollectBusLanes(node, edges, ref busLanes);

                var props = new NativeList<Prop>(8, Allocator.Temp);
                int dividedRoads = CollectProps(node, edgeIndex, props);

                var subLanes = m_SubLanes[node];
                var tracks = levelCrossing != 0 ? CollectTracks(subLanes, edgeIndex) : default;
                bool closed = program.trainPhase != TrafficLightPhase.Green;
                bool trainThere = TrainCrossing.IsTrainThere(program);
                FollowVehicles(node, program.kind, subLanes, edgeIndex, busLanes, tracks.Any, ref greenNow, ref greenNext);
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) || !m_CurveData.TryGetComponent(lane, out Curve curve)) continue;
                    // Trains are never held: their lanes keep the game's signal.
                    if (tracks.Any && IsTrainLane(lane)) continue;
                    int a;
                    SignalMovements movement;
                    // The bits of a crossing are with those of the cars.
                    var vehicles = SignalVehicles.Cars;
                    bool crossing = m_PedestrianLaneData.TryGetComponent(lane, out PedestrianLane pedestrian);
                    bool crosswalk = crossing && (pedestrian.m_Flags & PedestrianLaneFlags.Crosswalk) != 0;
                    bool car = m_CarLaneData.HasComponent(lane);
                    // The game never stops people crossing a road for a train.
                    bool stops = closed && !crosswalk && tracks.StopsForTrains(signal.m_GroupMask);
                    if (crossing)
                    {
                        a = tracks.CrossingRoad(crosswalk, signal.m_GroupMask, nodePosition, curve.m_Bezier, outward);
                        if (a < 0 && tracks.Any && !crosswalk) continue;
                        movement = SignalMovements.Pedestrian;
                    }
                    else
                    {
                        a = m_LaneData.TryGetComponent(lane, out Lane path) ? IndexOf(edgeIndex, path.m_StartNode.GetOwnerIndex()) : -1;
                        movement = VehicleMovement(lane, curve.m_Bezier);
                        vehicles = LaneVehicles(subLanes, lane, busLanes);
                    }
                    bool now = a >= 0 && (greenNow[a].GreenFor(vehicles) & movement) != 0;
                    bool coming = a >= 0 && (greenNext[a].GreenFor(vehicles) & movement) != 0;
                    int mask = (now ? 1 : 0) | (coming ? 2 : 0);

                    LaneSignal computed = signal;
                    computed.m_GroupMask = (ushort)mask;
                    Chain(ref computed, timeline.phase);
                    if (stops) TrainCrossing.Hold(ref computed, program.trainPhase);
                    // The game names the vehicle holding the green here; with a program
                    // there is none, unless it is a train.
                    bool clear = signal.m_Blocker != Entity.Null && !(stops && trainThere);
                    if (computed.m_Signal != signal.m_Signal || clear)
                    {
                        signal.m_Signal = computed.m_Signal;
                        if (clear) signal.m_Blocker = Entity.Null;
                        m_LaneSignals[lane] = signal;
                    }

                    if (props.Length == 0) continue;
                    if (!crossing && a >= 0 && (dividedRoads & (1 << a)) != 0)
                    {
                        if (!m_MasterLaneData.HasComponent(lane)) GiveTurn(props, a, vehicles, movement, mask, stops);
                    }
                    else if (car)
                    {
                        // The step coming tells whether the light is the buses' own: the
                        // snapshot step always keeps buses apart (ReadSignals).
                        bool ownBusLight = a >= 0 && vehicles == SignalVehicles.Buses && greenNext[a].Owns(SignalVehicles.Buses);
                        // A red lane only matters where it keeps a bus light off its prop.
                        if ((mask != 0 || busLanes.Length != 0) && !m_MasterLaneData.HasComponent(lane))
                            GiveVehicleLane(props, curve.m_Bezier, signal.m_GroupMask, mask, ownBusLight);
                    }
                    else if (mask != 0 && crosswalk) GiveCrossing(props, curve.m_Bezier, signal.m_GroupMask, mask);
                }

                for (int p = 0; p < props.Length; p++)
                {
                    var prop = props[p];
                    TrafficLight light = m_TrafficLightObjects[prop.entity];
                    TrafficLight computed = light;
                    computed.m_GroupMask0 = (ushort)(prop.road >= 0 ? LightMask(prop) : prop.hasCarLights ? prop.vehicleMask : prop.busMask);
                    computed.m_GroupMask1 = (ushort)prop.pedestrianMask;
                    ChainProp(ref computed, timeline.phase, levelCrossing);
                    // A turn that does not cross the track stays open, and its light with it.
                    if (closed && (prop.road < 0 || prop.stops))
                    {
                        PropState open = computed.m_State;
                        TrainCrossing.Hold(ref computed, program.trainPhase);
                        computed.m_State = TrainCrossing.WithPedestrians(computed.m_State, open);
                    }
                    if (computed.m_State != light.m_State)
                    {
                        light.m_State = computed.m_State;
                        m_TrafficLightObjects[prop.entity] = light;
                    }
                }
                props.Dispose();
            }

            /// <summary>What the game's cycle shows, for a level crossing whose program is stopped:
            /// the game sets the signals only when its cycle moves on, which without a train can
            /// take forever. The crossings over the roads, which have no signal in the game, are
            /// open all the time.</summary>
            private void ShowGameSignals(Entity node)
            {
                GameTrafficLights lights = m_TrafficLights[node];
                bool resting = lights.m_State == NetTrafficLightState.Ongoing;
                var subLanes = m_SubLanes[node];
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal)) continue;
                    LaneSignal shown = signal;
                    if (IsCrosswalk(lane))
                    {
                        shown.m_Signal = LaneSignalType.Go;
                        shown.m_Blocker = Entity.Null;
                    }
                    else if (resting) TrafficLightSystem.UpdateLaneSignal(lights, ref shown);
                    if (shown.m_Signal != signal.m_Signal || shown.m_Blocker != signal.m_Blocker) m_LaneSignals[lane] = shown;
                }
                if (!m_SubObjects.TryGetBuffer(node, out var objects)) return;
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity entity = objects[i].m_SubObject;
                    if (!m_TrafficLightObjects.TryGetComponent(entity, out TrafficLight light)) continue;
                    TrafficLight shown = light;
                    if (resting) TrafficLightSystem.UpdateTrafficLightState(lights, ref shown);
                    if (light.m_GroupMask1 != 0) shown.m_State = TrainCrossing.WithPedestrians(shown.m_State, TrainCrossing.kPedestriansGo);
                    if (shown.m_State != light.m_State) m_TrafficLightObjects[entity] = shown;
                }
            }

            /// <summary>The train and metro tracks through a level crossing, numbered like its
            /// roads.</summary>
            private TrainTracks CollectTracks(DynamicBuffer<SubLane> subLanes, in FixedList128Bytes<int> edgeIndex)
            {
                var tracks = new TrainTracks();
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.TryGetComponent(lane, out LaneSignal signal) || !m_LaneData.TryGetComponent(lane, out Lane path)) continue;
                    int from = IndexOf(edgeIndex, path.m_StartNode.GetOwnerIndex());
                    int to = IndexOf(edgeIndex, path.m_EndNode.GetOwnerIndex());
                    if (IsTrainLane(lane)) tracks.AddTrainLane(signal.m_GroupMask, from, to);
                    else if (m_CarLaneData.HasComponent(lane)) tracks.AddRoadLane(from, to);
                }
                return tracks;
            }

            private SignalMovements VehicleMovement(Entity lane, Bezier4x3 curve)
                => m_CarLaneData.TryGetComponent(lane, out CarLane carLane) ? SignalGeometry.MovementOf(carLane.m_Flags) : SignalGeometry.MovementOf(curve);

            /// <summary>Whose light a vehicle lane of the junction goes by. A master lane, which
            /// stands for the lanes side by side in its group, goes by the light of each of
            /// them.</summary>
            private SignalVehicles LaneVehicles(DynamicBuffer<SubLane> subLanes, Entity lane, in FixedList512Bytes<PathNode> busLanes)
            {
                bool roadLane = m_CarLaneData.HasComponent(lane);
                if (!roadLane || busLanes.Length == 0 || !m_MasterLaneData.TryGetComponent(lane, out MasterLane master))
                    return SignalGeometry.VehiclesOf(roadLane, m_LaneData[lane].m_StartNode, busLanes);
                var vehicles = SignalVehicles.None;
                for (int i = master.m_MinIndex; i <= master.m_MaxIndex && i < subLanes.Length; i++)
                {
                    if (m_LaneData.TryGetComponent(subLanes[i].m_SubLane, out Lane path)) vehicles |= SignalGeometry.VehiclesOf(true, path.m_StartNode, busLanes);
                }
                return vehicles != SignalVehicles.None ? vehicles : SignalVehicles.Cars;
            }

            /// <summary>Where the bus lanes that lead into the junction end.</summary>
            private void CollectBusLanes(Entity node, DynamicBuffer<ConnectedEdge> edges, ref FixedList512Bytes<PathNode> busLanes)
            {
                for (int e = 0; e < edges.Length; e++)
                {
                    Entity edge = edges[e].m_Edge;
                    if (!m_EdgeData.TryGetComponent(edge, out Edge ends) || (ends.m_Start != node && ends.m_End != node)) continue;
                    if (!m_SubLanes.TryGetBuffer(edge, out var edgeLanes)) continue;
                    float delta = ends.m_End == node ? 1f : 0f;
                    for (int l = 0; l < edgeLanes.Length && busLanes.Length < busLanes.Capacity; l++)
                    {
                        Entity lane = edgeLanes[l].m_SubLane;
                        if (!m_CarLaneData.TryGetComponent(lane, out CarLane carLane) || (carLane.m_Flags & CarLaneFlags.PublicOnly) == 0) continue;
                        if (!m_EdgeLaneData.TryGetComponent(lane, out EdgeLane edgeLane) || edgeLane.m_EdgeDelta.y != delta) continue;
                        busLanes.Add(m_LaneData[lane].m_EndNode);
                    }
                }
            }

            /// <summary>Works out the crossings that follow the vehicle lights, in the step
            /// that is green and in the one coming.</summary>
            private void FollowVehicles(Entity node, TrafficLightProgramKind kind, DynamicBuffer<SubLane> subLanes, in FixedList128Bytes<int> edgeIndex,
                in FixedList512Bytes<PathNode> busLanes, bool hasTrains, ref FixedList128Bytes<RoadLights> greenNow, ref FixedList128Bytes<RoadLights> greenNext)
            {
                bool any = false;
                for (int a = 0; a < greenNow.Length; a++) any |= ((greenNow[a].green.cars | greenNext[a].green.cars) & SignalMovements.PedestrianAuto) != 0;
                if (!any) return;
                var crossings = new CrossingLights(greenNow.Length);
                for (int i = 0; i < subLanes.Length; i++)
                {
                    Entity lane = subLanes[i].m_SubLane;
                    if (!m_LaneSignals.HasComponent(lane) || m_PedestrianLaneData.HasComponent(lane)) continue;
                    if (hasTrains && IsTrainLane(lane)) continue;
                    if (!m_LaneData.TryGetComponent(lane, out Lane path) || !m_CurveData.TryGetComponent(lane, out Curve curve)) continue;
                    int from = IndexOf(edgeIndex, path.m_StartNode.GetOwnerIndex());
                    if (from < 0) continue;
                    int to = IndexOf(edgeIndex, path.m_EndNode.GetOwnerIndex());
                    crossings.AddWay(from, LaneVehicles(subLanes, lane, busLanes), VehicleMovement(lane, curve.m_Bezier), to < 0 ? 0 : 1 << to, m_LeftHandTraffic);
                }
                if (kind == TrafficLightProgramKind.Timed && m_Steps.TryGetBuffer(node, out var steps) && m_Lights.TryGetBuffer(node, out var lights))
                {
                    for (int step = 0; step < steps.Length; step++)
                    {
                        var stored = new FixedList128Bytes<RoadLights>();
                        for (int a = 0; a < greenNow.Length; a++) stored.Add(default);
                        for (int i = 0; i < lights.Length; i++)
                        {
                            if (lights[i].step != step) continue;
                            int a = IndexOf(edgeIndex, lights[i].edge.Index);
                            if (a >= 0) stored[a] |= lights[i].lights;
                        }
                        crossings.AddStep(stored);
                    }
                }
                crossings.Resolve(ref greenNow);
                crossings.Resolve(ref greenNext);
            }

            private static int IndexOf(in FixedList128Bytes<int> list, int value)
            {
                for (int i = 0; i < list.Length; i++)
                {
                    if (list[i] == value) return i;
                }
                return -1;
            }

            /// <summary>The signal at this point of the step, from the start of it.</summary>
            private static void Chain(ref LaneSignal signal, TrafficLightPhase phase)
            {
                TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Ongoing), ref signal);
                if (phase == TrafficLightPhase.Green) return;
                TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Ending), ref signal);
                if (phase == TrafficLightPhase.Amber) return;
                TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Changing), ref signal);
                if (phase == TrafficLightPhase.AllRed) return;
                TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Beginning), ref signal);
            }

            private static void ChainProp(ref TrafficLight light, TrafficLightPhase phase, TrafficLightFlags flags)
            {
                TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Ongoing, flags), ref light);
                if (phase == TrafficLightPhase.Green) return;
                TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Ending, flags), ref light);
                if (phase == TrafficLightPhase.Amber) return;
                TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Changing, flags), ref light);
                if (phase == TrafficLightPhase.AllRed) return;
                TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Beginning, flags), ref light);
            }

            /// <summary>Lists the traffic lights of the junction. Returns the roads, as bits, whose
            /// lights are divided among them (SignalHead).</summary>
            private int CollectProps(Entity node, in FixedList128Bytes<int> edgeIndex, NativeList<Prop> props)
            {
                int dividedRoads = 0;
                if (!m_SubObjects.TryGetBuffer(node, out var objects)) return dividedRoads;
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity entity = objects[i].m_SubObject;
                    if (!m_TrafficLightObjects.TryGetComponent(entity, out TrafficLight light)) continue;
                    if (!m_TransformData.TryGetComponent(entity, out Transform transform)) continue;
                    var prop = new Prop
                    {
                        entity = entity,
                        position = transform.m_Position,
                        forward = math.normalizesafe(math.forward(transform.m_Rotation).xz),
                        gameVehicleMask = light.m_GroupMask0,
                        gamePedestrianMask = light.m_GroupMask1,
                        road = -1,
                    };
                    if (m_SignalHeads.TryGetComponent(entity, out SignalHead head))
                    {
                        prop.road = IndexOf(edgeIndex, head.road.Index);
                        prop.ways = head.ways;
                        prop.mixed = head.mixed;
                        prop.commonMask = 3;
                    }
                    if (prop.road >= 0)
                    {
                        // Not for the lanes of another road.
                        prop.gameVehicleMask = 0;
                        dividedRoads |= 1 << prop.road;
                    }
                    props.Add(prop);
                }
                return dividedRoads;
            }

            /// <summary>Shows a lane of a road whose lights are divided on every prop that shows
            /// its light.</summary>
            private static void GiveTurn(NativeList<Prop> props, int road, SignalVehicles vehicles, SignalMovements movement, int mask, bool stops)
            {
                for (int p = 0; p < props.Length; p++)
                {
                    var prop = props[p];
                    if (prop.road != road || (prop.ways.Of(vehicles) & movement) == 0) continue;
                    prop.vehicleMask |= mask;
                    prop.commonMask &= mask;
                    prop.stops |= stops;
                    props[p] = prop;
                }
            }

            /// <summary>In which of the two steps a prop that shows one light is green. Its lanes
            /// have the same light in every step of the program, but not always in the one from
            /// before an edit: a light that comes is green before that only if all its lanes are,
            /// so that it never tells a lane at red to go. One that ends goes through amber if any
            /// of them does, as the game's do.</summary>
            private static int LightMask(in Prop prop)
            {
                int common = prop.vehicleMask & prop.commonMask;
                return !prop.mixed && (common & 2) != 0 ? common : prop.vehicleMask;
            }

            // SecondaryObjectSystem.cs:2075-2120: the nearest sign facing the lane's
            // traffic, measured from 1.25 m to the driving side of the lane's start.
            private void GiveVehicleLane(NativeList<Prop> props, Bezier4x3 curve, ushort gameMask, int mask, bool ownBusLight)
            {
                float3 from = SignalGeometry.LightSide(curve, m_LeftHandTraffic, out float2 direction);
                int best = -1;
                float bestDistance = float.MaxValue;
                for (int p = 0; p < props.Length; p++)
                {
                    if ((props[p].gameVehicleMask & gameMask) == 0) continue;
                    if (!SignalGeometry.FacesTraffic(props[p].forward, direction)) continue;
                    float distance = math.distance(from, props[p].position);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = p;
                    }
                }
                if (best < 0) return;
                var prop = props[best];
                if (ownBusLight) prop.busMask |= mask;
                else
                {
                    prop.vehicleMask |= mask;
                    prop.hasCarLights = true;
                }
                props[best] = prop;
            }

            // SecondaryObjectSystem.cs:2318-2367: each end of a crossing goes to the sign
            // nearest to it, weighted by how much the sign faces along the crossing.
            private void GiveCrossing(NativeList<Prop> props, Bezier4x3 curve, ushort gameMask, int mask)
            {
                float2 startDirection = math.normalizesafe(MathUtils.StartTangent(curve).xz);
                float2 endDirection = math.normalizesafe(MathUtils.EndTangent(curve).xz);
                int bestStart = -1, bestEnd = -1;
                float startScore = float.MaxValue, endScore = float.MaxValue;
                for (int p = 0; p < props.Length; p++)
                {
                    if ((props[p].gamePedestrianMask & gameMask) == 0) continue;
                    float scoreA = (1f + math.distance(curve.a, props[p].position)) * (1f + math.abs(math.dot(startDirection, props[p].forward)));
                    float scoreD = (1f + math.distance(curve.d, props[p].position)) * (1f + math.abs(math.dot(endDirection, props[p].forward)));
                    if (scoreA < startScore)
                    {
                        startScore = scoreA;
                        bestStart = p;
                    }
                    if (scoreD < endScore)
                    {
                        endScore = scoreD;
                        bestEnd = p;
                    }
                }
                if (bestStart >= 0)
                {
                    var prop = props[bestStart];
                    prop.pedestrianMask |= mask;
                    props[bestStart] = prop;
                }
                if (bestEnd >= 0)
                {
                    var prop = props[bestEnd];
                    prop.pedestrianMask |= mask;
                    props[bestEnd] = prop;
                }
            }
        }
    }
}
