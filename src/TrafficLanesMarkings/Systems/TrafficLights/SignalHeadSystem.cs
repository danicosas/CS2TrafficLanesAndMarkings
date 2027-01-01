using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using Elevation = Game.Objects.Elevation;
using GameTrafficLights = Game.Net.TrafficLights;
using NetTrafficLightState = Game.Net.TrafficLightState;
using PropState = Game.Objects.TrafficLightState;
using StreetLightSystem = Game.Simulation.StreetLightSystem;
using SubObject = Game.Objects.SubObject;
using TrafficLight = Game.Objects.TrafficLight;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// The traffic lights on the posts of a junction with a program, where turns of one road have
    /// different lights: each of these lights gets a traffic light that shows it alone. A traffic
    /// light of the game shows one state for vehicles, that of every lane it was given, so the ones
    /// that stand there are divided among the turns, and what is missing is put up on the same posts
    /// (<see cref="SignalHeadPlan"/>). What one shows is in its <see cref="SignalHead"/>, and in its
    /// signal groups (TrafficLight.m_GroupMask0), which the game's own cycle goes by while the
    /// program is stopped. TrafficLightProgramSystem sets the states.
    ///
    /// An added traffic light is an object of the junction like the game's: made the way
    /// SecondaryObjectSystem.CreateSecondaryObject makes them (SecondaryObjectSystem.cs:3694-3786),
    /// owned by the junction and tagged Secondary, so SecondaryObjectReferencesSystem enters it in
    /// the junction's objects, TrafficLightSystem runs it, and it is saved with the city. The game
    /// throws its secondary objects away and places them anew whenever it rebuilds the junction
    /// (RemoveUnusedOldSubObjects, SecondaryObjectSystem.cs:1190), the added ones with them; they
    /// are then put up again a frame later. So nothing of TLM stays behind on a junction that is
    /// rebuilt without a program, or without TLM.
    ///
    /// Nothing is saved for it: which lights are needed follows from the program, and an added one
    /// is recognised by where it stands, on the post of another and higher. After a load every
    /// junction with a program is looked at once.
    ///
    /// It follows the junctions with a program that the game rebuilds, the edits to their lights,
    /// the programs that go, and the two ways TLM's lights are switched off: the feature switch and
    /// a light mod the player prefers (ModConflicts.StandDownLights switches TrafficLightProgramSystem
    /// off). Then every traffic light goes back to what the game gave it.
    ///
    /// Modification4B, where the game places these objects, before SecondaryObjectReferencesSystem
    /// (Modification5). A junction that is being rebuilt in this frame waits for the next one: the
    /// game's new objects are in its list only then. Main thread, idle while nothing changes. Never
    /// on previews (Temp).
    /// </summary>
    public partial class SignalHeadSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Metres from one traffic light to the next above it. The housing of the game's lights is
        // about 1.05 m tall: its lamps are at 2.59, 2.93 and 3.25 m above the foot.
        private const float kHeadHeightM = 1.1f;
        // Metres, squared: closer than this is the same place.
        private const float kSamePlaceSq = 0.0025f;

        private TrafficLightProgramSystem _programs;
        private CityConfigurationSystem _city;
        private SignalHeadPrefabs _prefabs;
        private EntityQuery _programQuery;
        private EntityQuery _rebuiltQuery;
        private EntityQuery _editedQuery;
        private ComponentTypeSet _changeTags;
        private ComponentTypeSet _ownedTypes;

        // Junctions whose traffic lights are divided, with how many were added and whether a turn
        // is still without one of its own.
        private readonly Dictionary<Entity, (int added, bool incomplete)> _junctions = new Dictionary<Entity, (int added, bool incomplete)>();
        private readonly HashSet<Entity> _pending = new HashSet<Entity>();
        private bool _on;
        private bool _lookAtAll = true;
        private bool _incompleteLogged;

        // Scratch, reused.
        private readonly SignalHeadPlan _plan = new SignalHeadPlan();
        private readonly List<SignalApproach> _approaches = new List<SignalApproach>();
        private readonly List<SignalPost> _found = new List<SignalPost>();
        private readonly List<SignalPost> _added = new List<SignalPost>();
        private readonly List<Entity> _work = new List<Entity>();
        private readonly List<Entity> _changed = new List<Entity>();

        /// <summary>The junctions whose traffic lights were looked at in this frame, for whoever draws
        /// on them (<see cref="SignalArrowSystem"/>).</summary>
        public IReadOnlyList<Entity> Changed => _changed;

        /// <summary>Goes up when the traffic lights of a junction changed.</summary>
        public int Version { get; private set; }

        /// <summary>How many traffic lights were added at the junction.</summary>
        public int AddedAt(Entity node) => _junctions.TryGetValue(node, out var junction) ? junction.added : 0;

        /// <summary>Whether a turn at the junction has to share a traffic light with one that has
        /// another light, or shows on none, because there is none to add.</summary>
        public bool IsIncompleteAt(Entity node) => _junctions.TryGetValue(node, out var junction) && junction.incomplete;

        protected override void OnCreate()
        {
            base.OnCreate();
            _programs = World.GetOrCreateSystemManaged<TrafficLightProgramSystem>();
            _city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _prefabs = new SignalHeadPrefabs(World);
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _programQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLightProgram>() },
                None = notTempDeleted,
            });
            _rebuiltQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLightProgram>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            // A set of components of its own: the filter would otherwise be on the query above.
            _editedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLightStepLight>() },
                None = notTempDeleted,
            });
            _editedQuery.SetChangedVersionFilter(ComponentType.ReadOnly<TrafficLightStepLight>());
            _changeTags = new ComponentTypeSet(ComponentType.ReadWrite<Applied>(), ComponentType.ReadWrite<Created>(), ComponentType.ReadWrite<Updated>());
            _ownedTypes = new ComponentTypeSet(ComponentType.ReadWrite<Secondary>(), ComponentType.ReadWrite<Owner>());
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Entity indices are reused between saves.
            _junctions.Clear();
            _pending.Clear();
            _changed.Clear();
            _prefabs.Forget();
            _lookAtAll = true;
        }

        protected override void OnUpdate()
        {
            var em = EntityManager;
            _changed.Clear();
            bool on = _programs.Enabled && CitySettingsSystem.IsOn(Feature.TimedTrafficLights);
            if (on != _on || _lookAtAll)
            {
                _on = on;
                _lookAtAll = false;
                Queue(_programQuery);
            }
            else if (on)
            {
                if (!_rebuiltQuery.IsEmptyIgnoreFilter) Queue(_rebuiltQuery);
                if (!_editedQuery.IsEmpty) Queue(_editedQuery);
            }
            foreach (Entity node in _junctions.Keys)
            {
                if (!em.HasComponent<TrafficLightProgram>(node)) _pending.Add(node);
            }
            if (_pending.Count == 0) return;

            _work.Clear();
            _work.AddRange(_pending);
            for (int i = 0; i < _work.Count; i++)
            {
                Entity node = _work[i];
                if (!em.Exists(node) || em.HasComponent<Deleted>(node))
                {
                    // Its objects go with it.
                    _pending.Remove(node);
                    _junctions.Remove(node);
                    continue;
                }
                if (em.HasComponent<Updated>(node)) continue;
                _pending.Remove(node);
                Refresh(node);
                _changed.Add(node);
            }
        }

        private void Queue(EntityQuery query)
        {
            using var nodes = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++) _pending.Add(nodes[i]);
        }

        /// <summary>Has the junction's traffic lights show what its program needs now.</summary>
        private void Refresh(Entity node)
        {
            var em = EntityManager;
            bool divided = FindTrafficLights(node);
            if (!TrafficLightProgramUtils.CollectApproaches(em, node, _approaches))
            {
                LeaveToGame(node, divided);
                return;
            }
            int roads = 0;
            _plan.lights.Clear();
            _plan.lanes.Clear();
            if (_on) roads = TrafficLightProgramUtils.CollectTurnLights(em, node, _approaches, _plan.lights);
            if (!divided && roads == 0)
            {
                _junctions.Remove(node);
                return;
            }

            TrafficLightProgramUtils.CollectSignalLanes(em, node, _approaches, _plan.lanes);
            _plan.Make(roads, _city.leftHandTraffic, _prefabs);
            Cycle cycle = ReadCycle(node);
            for (int p = 0; p < _plan.posts.Count; p++)
            {
                Entity post = _plan.posts[p].entity;
                var head = _plan.heads[p];
                if (head.road >= 0) SetHead(post, head);
                else if (em.HasComponent<SignalHead>(post)) em.RemoveComponent<SignalHead>(post);
                else continue;
                SetLight(post, p, head, cycle);
            }
            for (int i = 0; i < _plan.additions.Count; i++)
            {
                var addition = _plan.additions[i];
                var head = _plan.HeadFor(addition.light);
                Entity entity = PutUp(node, addition);
                SetHead(entity, head);
                SetLight(entity, -1, head, cycle);
            }
            // PutUp took out those that stay.
            for (int i = 0; i < _added.Count; i++) TakeDown(_added[i].entity);

            if (roads != 0) _junctions[node] = (_plan.additions.Count, _plan.Incomplete);
            else _junctions.Remove(node);
            Version++;
            log.Debug($"traffic lights at node {node.Index}: {_plan.posts.Count} of the game, {_plan.additions.Count} added, {_added.Count} removed");
            if (_plan.Incomplete && !_incompleteLogged)
            {
                _incompleteLogged = true;
                log.Info($"traffic lights at node {node.Index}: no traffic light found for a turn, it shares one or shows on none. Logged once per session");
            }
        }

        /// <summary>A junction that can have no program any more, such as one that became a
        /// moveable bridge. It got there by being rebuilt, and with that the game has just given
        /// its traffic lights their signal groups and states.</summary>
        private void LeaveToGame(Entity node, bool divided)
        {
            _junctions.Remove(node);
            if (!divided) return;
            for (int p = 0; p < _plan.posts.Count; p++)
            {
                Entity post = _plan.posts[p].entity;
                if (EntityManager.HasComponent<SignalHead>(post)) EntityManager.RemoveComponent<SignalHead>(post);
            }
            for (int i = 0; i < _added.Count; i++) TakeDown(_added[i].entity);
            Version++;
        }

        /// <summary>Sorts the junction's traffic lights into those the game placed, with lamps for
        /// vehicles, and those added here. Returns whether any of them is not as the game left
        /// it.</summary>
        private bool FindTrafficLights(Entity node)
        {
            var em = EntityManager;
            _found.Clear();
            _added.Clear();
            _plan.posts.Clear();
            if (!em.HasBuffer<SubObject>(node)) return false;
            var objects = em.GetBuffer<SubObject>(node, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                // The objects the game's rebuild looks at (FillOldSubObjectsBuffer).
                Entity entity = objects[i].m_SubObject;
                if (!em.HasComponent<TrafficLight>(entity) || !em.HasComponent<Secondary>(entity) || em.HasComponent<Deleted>(entity)) continue;
                if (!em.HasComponent<Owner>(entity) || em.GetComponentData<Owner>(entity).m_Owner != node) continue;
                var transform = em.GetComponentData<Transform>(entity);
                _found.Add(new SignalPost
                {
                    entity = entity,
                    prefab = em.GetComponentData<PrefabRef>(entity).m_Prefab,
                    transform = transform,
                    forward = math.normalizesafe(math.forward(transform.m_Rotation).xz),
                });
            }
            bool divided = false;
            for (int i = 0; i < _found.Count; i++)
            {
                var post = _found[i];
                divided |= em.HasComponent<SignalHead>(post.entity);
                if (StandsOnAnother(i)) _added.Add(post);
                else if (_prefabs.IsForVehicles(post.prefab))
                {
                    post.barrier = _prefabs.HasBarrier(post.prefab);
                    _plan.posts.Add(post);
                }
            }
            return divided || _added.Count > 0;
        }

        /// <summary>The game puts at most one object at each of a road's places for signs and
        /// lights, all at the height of the road.</summary>
        private bool StandsOnAnother(int index)
        {
            float3 position = _found[index].transform.m_Position;
            for (int i = 0; i < _found.Count; i++)
            {
                float3 other = _found[i].transform.m_Position;
                if (math.distancesq(position.xz, other.xz) < kSamePlaceSq && position.y - other.y > kHeadHeightM * 0.5f) return true;
            }
            return false;
        }

        /// <summary>Where the junction's lights stand, by the program or by the game's cycle.</summary>
        private struct Cycle
        {
            /// <summary>The step of the program that is on or coming; -1 while the game's cycle
            /// runs.</summary>
            public int step;
            /// <summary>Lights that open show red and amber.</summary>
            public bool starting;
            /// <summary>The program's lights are closed for a train.</summary>
            public bool closed;
            public bool levelCrossing;
        }

        private Cycle ReadCycle(Entity node)
        {
            var em = EntityManager;
            var cycle = new Cycle { step = -1, levelCrossing = TrafficLightProgramUtils.IsLevelCrossing(em, node) };
            if (_on && TrafficLightProgramUtils.HasProgram(em, node))
            {
                var timeline = TrafficLightProgramUtils.Get(em, TrafficLightProgramUtils.LeaderOf(em, node));
                if (TrafficLightProgramUtils.IsActive(timeline))
                {
                    var trainPhase = TrafficLightProgramUtils.Get(em, node).trainPhase;
                    cycle.step = timeline.phase == TrafficLightPhase.Green ? timeline.step : timeline.nextStep;
                    cycle.starting = timeline.phase == TrafficLightPhase.Starting || trainPhase == TrafficLightPhase.Starting;
                    cycle.closed = trainPhase != TrafficLightPhase.Green;
                    return cycle;
                }
            }
            cycle.starting = em.HasComponent<GameTrafficLights>(node) && em.GetComponentData<GameTrafficLights>(node).m_State == NetTrafficLightState.Beginning;
            return cycle;
        }

        private void SetHead(Entity entity, in SignalHeadPlan.Head shown)
        {
            var head = new SignalHead { road = _approaches[shown.road].edge, ways = shown.ways, mixed = shown.mixed };
            if (EntityManager.HasComponent<SignalHead>(entity)) EntityManager.SetComponentData(entity, head);
            else EntityManager.AddComponentData(entity, head);
        }

        /// <summary>Gives a traffic light the game's signal groups of the lanes it shows, as
        /// SecondaryObjectSystem does (SecondaryObjectSystem.cs:2202), and the state their signals
        /// have now: TrafficLightProgramSystem sets it only while the simulation runs. The
        /// pedestrian lamps are left as they are. Road -1: every lane the game gave to the post.
        ///
        /// The lanes of one light can still differ: when they came to share it only by the edit just
        /// made, or when some of them stop for a train. It is then not green, as in
        /// TrafficLightProgramSystem. While the game's cycle runs, and on a mixed one, any green
        /// lane makes it green, as in the game.</summary>
        private void SetLight(Entity entity, int post, in SignalHeadPlan.Head head, in Cycle cycle)
        {
            int groups = 0;
            bool go = false, allGo = true, stopping = false, opening = false;
            for (int i = 0; i < _plan.lanes.Count; i++)
            {
                var lane = _plan.lanes[i];
                bool shown = head.road >= 0
                    ? lane.approach == head.road && (head.ways.Of(lane.vehicles) & lane.movement) != 0
                    : lane.roadLane && _plan.postOf[i] == post;
                if (!shown) continue;
                groups |= lane.signal.m_GroupMask;
                go |= lane.signal.m_Signal == LaneSignalType.Go;
                allGo &= lane.signal.m_Signal == LaneSignalType.Go;
                stopping |= lane.signal.m_Signal == LaneSignalType.SafeStop;
                // Turn on red gives Yield too.
                opening |= cycle.starting && lane.signal.m_Signal == LaneSignalType.Yield;
            }
            if (head.road >= 0 && !head.mixed && cycle.step >= 0)
            {
                // The green ones are about to end, unless the light is green in the step coming.
                stopping |= go && !allGo && (head.green & (1 << cycle.step)) == 0;
                go &= allGo;
            }
            else go &= !cycle.closed;
            // As in TrafficLightSystem.UpdateTrafficLightState.
            PropState flashing = cycle.levelCrossing ? PropState.Flashing : PropState.None;
            PropState state = go ? PropState.Green
                : stopping ? PropState.Yellow | flashing
                : opening ? PropState.Red | PropState.Yellow | flashing
                : PropState.Red | flashing;
            var light = EntityManager.GetComponentData<TrafficLight>(entity);
            light.m_GroupMask0 = (ushort)groups;
            light.m_State = TrainCrossing.WithPedestrians(state, light.m_State);
            EntityManager.SetComponentData(entity, light);
        }

        /// <summary>The traffic light of this kind that was added at this place before, or a new
        /// one.</summary>
        private Entity PutUp(Entity node, in SignalHeadPlan.Addition addition)
        {
            var em = EntityManager;
            var post = _plan.posts[addition.post];
            float raised = addition.level * kHeadHeightM;
            var transform = post.transform;
            transform.m_Position.y += raised;
            for (int i = 0; i < _added.Count; i++)
            {
                if (_added[i].prefab != addition.prefab || math.distancesq(_added[i].transform.m_Position, transform.m_Position) >= kSamePlaceSq) continue;
                Entity standing = _added[i].entity;
                _added.RemoveAt(i);
                return standing;
            }

            // Through the array overload: the one that takes only an archetype sits beside a
            // ReadOnlySpan overload, which this project's framework cannot compile against.
            var one = new NativeArray<Entity>(1, Allocator.Temp);
            em.CreateEntity(em.GetComponentData<ObjectData>(addition.prefab).m_Archetype, one);
            Entity head = one[0];
            one.Dispose();
            em.AddComponent(head, _ownedTypes);
            em.SetComponentData(head, new Owner(node));
            em.SetComponentData(head, new PrefabRef(addition.prefab));
            em.SetComponentData(head, transform);
            // The game draws a number here for looks that vary; the post's keeps the two alike.
            if (em.HasComponent<PseudoRandomSeed>(head) && em.HasComponent<PseudoRandomSeed>(post.entity))
                em.SetComponentData(head, em.GetComponentData<PseudoRandomSeed>(post.entity));
            // Off the ground: without it the game would set the object down when the terrain
            // changes (GroundHeightSystem).
            var elevation = em.HasComponent<Elevation>(post.entity) ? em.GetComponentData<Elevation>(post.entity) : default;
            elevation.m_Elevation += raised;
            elevation.m_Flags &= ~ElevationFlags.OnGround;
            em.AddComponentData(head, elevation);
            // A light on a mast that is a street light too: off by day.
            if (em.HasComponent<StreetLight>(head) && em.HasComponent<Road>(node))
            {
                var streetLight = em.GetComponentData<StreetLight>(head);
                StreetLightSystem.UpdateStreetLightState(ref streetLight, em.GetComponentData<Road>(node));
                em.SetComponentData(head, streetLight);
            }
            if (em.HasComponent<Native>(node)) em.AddComponent<Native>(head);
            return head;
        }

        /// <summary>As the game removes one (RemoveUnusedOldSubObjects).</summary>
        private void TakeDown(Entity entity)
        {
            EntityManager.RemoveComponent(entity, _changeTags);
            EntityManager.AddComponent<Deleted>(entity);
        }
    }
}
