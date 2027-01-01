using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Logging;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>What decides which signs there are and how they look.</summary>
    internal struct SignOptions
    {
        public bool guide;
        public bool exit;
        public bool street;
        public bool isAmerican;
        public bool leftHandTraffic;
        public TLMSetting.SignDensityEnum density;

        public readonly bool Any => guide || exit || street;

        public readonly bool Same(in SignOptions other)
            => guide == other.guide && exit == other.exit && street == other.street && isAmerican == other.isAmerican
               && leftHandTraffic == other.leftHandTraffic && density == other.density;
    }

    /// <summary>
    /// The signs that stand by themselves: guide signs before the exits of highways and signs at them
    /// (<see cref="GuideSignPlanner"/>), and the street names at junctions
    /// (<see cref="StreetSignPlanner"/>), in the style of the city's theme. This system keeps the
    /// list of them in step with the city; <see cref="RoadSignRenderSystem"/> draws it. The method of
    /// the mod Smart Road Signs, but following what changes instead of looking at everything now and
    /// then.
    ///
    /// Nothing of a sign is in the city. What is saved is only what the player changed
    /// (<see cref="RoadSignEdit"/>), and the mark of the game's own street signs that are hidden where
    /// one of TLM's stands (<see cref="HiddenStreetSigns"/>).
    ///
    /// It looks at the junctions the game has built again in the frame, which a change of a road, a lane
    /// connector, a lane arrow or a junction rule does, and at those of a street that got another name.
    /// An exit can lead to a street far away, so a change of anything one of the highway signs was
    /// worked out from has all of them worked out again. The signs of an exit stand on open ground beside
    /// the roads: a road that is built or taken away there (<see cref="FollowRoads"/>) can take or free
    /// their place, and the game reshapes the ground only after a road is built
    /// (<see cref="FollowGround"/>). After a load, and when an option changes, a Burst job finds the
    /// junctions that can have signs, and every one of them is worked out. The work is spread over frames,
    /// <see cref="kMillisecondsPerFrame"/> in each.
    ///
    /// ModificationEnd: after the lanes, the objects and the street names of a rebuilt junction are in
    /// place. Main thread, idle while nothing changes. Never on previews (Temp).
    /// </summary>
    public partial class RoadSignSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const double kMillisecondsPerFrame = 1.0;
        // Frames after a change of the ground in which the game has its new heights, with room to spare.
        private const int kGroundFrames = 30;
        private static readonly Bounds2 s_Nowhere = new Bounds2(float.MaxValue, float.MinValue);

        [Flags]
        private enum PlaceKinds : byte
        {
            None = 0,
            /// <summary>Three highways or more meet here, so one can be an exit.</summary>
            Exit = 1,
            /// <summary>Streets with different names meet here.</summary>
            Street = 2,
        }

        private struct Place
        {
            public Entity node;
            public PlaceKinds kinds;
        }

        private PrefabSystem _prefabSystem;
        private CityConfigurationSystem _city;
        private TerrainSystem _terrain;
        private EntityQuery _nodeQuery;
        private EntityQuery _updatedQuery;
        private EntityQuery _deletedQuery;
        private EntityQuery _streetQuery;
        private EntityQuery _roadQuery;
        private EntityTypeHandle _entityType;
        private BufferTypeHandle<ConnectedEdge> _connectedType;
        private ComponentLookup<Edge> _edges;
        private ComponentLookup<Road> _roadLookup;
        private ComponentLookup<Aggregated> _aggregated;
        private ComponentLookup<PrefabRef> _prefabRefs;
        private ComponentLookup<RoadData> _roadData;
        private NativeList<Place> _places;

        private SignLayout _layout;
        private SignRoads _highways;
        private GuideSignPlanner _guides;
        private StreetSignPlanner _streets;
        private HiddenStreetSigns _gameSigns;

        private SignOptions _options;
        private bool _lookAtAll = true;
        private bool _exitsChanged;
        // Where the ground was reshaped: since _groundFrames frames, and in the kGroundFrames before.
        private Bounds2 _reshaped = s_Nowhere;
        private Bounds2 _settling = s_Nowhere;
        private int _groundFrames;

        private readonly Dictionary<Entity, List<RoadSign>> _exitSigns = new Dictionary<Entity, List<RoadSign>>();
        private readonly Dictionary<Entity, List<RoadSign>> _streetSigns = new Dictionary<Entity, List<RoadSign>>();
        private readonly HashSet<Entity> _exits = new HashSet<Entity>();
        // Around the places looked at for the signs of each, also where none could stand.
        private readonly Dictionary<Entity, Bounds2> _exitGrounds = new Dictionary<Entity, Bounds2>();
        private readonly Queue<Entity> _exitQueue = new Queue<Entity>();
        private readonly HashSet<Entity> _exitPending = new HashSet<Entity>();
        private readonly Queue<Entity> _streetWork = new Queue<Entity>();
        private readonly HashSet<Entity> _streetPending = new HashSet<Entity>();

        // Scratch, reused.
        private readonly List<RoadSign> _planned = new List<RoadSign>();
        private readonly List<Bounds2> _roadAreas = new List<Bounds2>();
        // The game's street signs to hide, and those to show again.
        private readonly List<Entity> _replaced = new List<Entity>();
        private readonly List<Entity> _returned = new List<Entity>();
        private readonly Stopwatch _watch = new Stopwatch();

        /// <summary>Goes up with every change of the signs.</summary>
        public int Version { get; private set; }

        /// <summary>Signs are switched on in this city.</summary>
        public bool IsOn { get; private set; }

        /// <summary>The lettering, which the painter of the signs uses too.</summary>
        internal SignLetters Letters { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            var names = World.GetOrCreateSystemManaged<NameSystem>();
            Letters = new SignLetters(World.GetOrCreateSystemManaged<OverlayRenderSystem>());
            _layout = new SignLayout(Letters);
            _highways = new SignRoads(EntityManager, names, _prefabSystem);
            var ground = new SignGround(EntityManager, World.GetOrCreateSystemManaged<Game.Net.SearchSystem>(), _terrain);
            _guides = new GuideSignPlanner(EntityManager, _highways, _layout, ground);
            _streets = new StreetSignPlanner(EntityManager, _prefabSystem, new SignRoads(EntityManager, names, _prefabSystem), _layout, ground);
            _gameSigns = new HiddenStreetSigns(ref CheckedStateRef, World,
                GetEntityQuery(HiddenStreetSigns.Query), GetEntityQuery(HiddenStreetSigns.LostQuery));

            var nodes = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() };
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _nodeQuery = GetEntityQuery(new EntityQueryDesc { All = nodes, None = notTempDeleted });
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            _deletedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            // BatchesUpdated: how the game marks a street that got another name (NameSystem.SetCustomName).
            _streetQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Aggregate>(), ComponentType.ReadOnly<AggregateElement>() },
                Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<BatchesUpdated>() },
                None = notTempDeleted,
            });
            _roadQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<EdgeGeometry>(), ComponentType.ReadOnly<StartNodeGeometry>(), ComponentType.ReadOnly<EndNodeGeometry>() },
                Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _entityType = GetEntityTypeHandle();
            _connectedType = GetBufferTypeHandle<ConnectedEdge>(isReadOnly: true);
            _edges = GetComponentLookup<Edge>(isReadOnly: true);
            _roadLookup = GetComponentLookup<Road>(isReadOnly: true);
            _aggregated = GetComponentLookup<Aggregated>(isReadOnly: true);
            _prefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true);
            _roadData = GetComponentLookup<RoadData>(isReadOnly: true);
            _places = new NativeList<Place>(Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            Clear();
            _places.Dispose();
            base.OnDestroy();
        }

        // The old city's junctions mean nothing in the next one.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Clear();
            RoadSignUtils.Changed.Clear();
            _options = default;
            IsOn = false;
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            Clear();
            _streets.Forget();
            _lookAtAll = true;
        }

        protected override void OnUpdate()
        {
            SignOptions options = ReadOptions();
            IsOn = options.Any;
            if (_lookAtAll || !options.Same(_options))
            {
                _lookAtAll = false;
                _options = options;
                _layout.Style = options.isAmerican ? SignStyle.American : SignStyle.European;
                _highways.LeftHandTraffic = options.leftHandTraffic;
                Clear();
                if (!options.street) _gameSigns.ShowAll(ref CheckedStateRef);
                RoadSignUtils.Changed.Clear();
                if (!options.Any) return;
                // After a load the heights are at first those of the map without its roads.
                _reshaped = new Bounds2(float.MinValue, float.MaxValue);
                Find(_nodeQuery, all: false);
                for (int i = 0; i < _places.Length; i++) Enqueue(_places[i].node, _places[i].kinds);
                log.Info($"road signs: {_exits.Count} junctions of highways and {_streetWork.Count} street junctions to sign, {(options.isAmerican ? "American" : "European")} style");
            }
            else if (options.Any) Follow();
            if (options.street) _gameSigns.KeepHidden(ref CheckedStateRef);
            if (options.Any) Work();
        }

        private SignOptions ReadOptions()
        {
            TLMSetting settings = Mod.Settings;
            if (settings == null || !GameManager.instance.gameMode.IsGame() || !CitySettingsSystem.HasCity || !CitySettingsSystem.IsOn(Feature.RoadSigns)) return default;
            return new SignOptions
            {
                guide = settings.GuideSignsEnabled,
                exit = settings.ExitSignsEnabled,
                street = settings.StreetNameSignsEnabled,
                density = settings.SignDensity,
                isAmerican = settings.SignStyle == TLMSetting.SignStyleEnum.CityTheme
                    ? MarkingSublanes.IsNATheme(_prefabSystem, _city)
                    : settings.SignStyle == TLMSetting.SignStyleEnum.American,
                leftHandTraffic = _city.leftHandTraffic,
            };
        }

        // ----- what changed -----------------------------------------------------------

        private void Follow()
        {
            if (!_deletedQuery.IsEmptyIgnoreFilter)
            {
                using var deleted = _deletedQuery.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < deleted.Length; i++) Forget(deleted[i]);
            }
            if (!_updatedQuery.IsEmptyIgnoreFilter)
            {
                Find(_updatedQuery, all: true);
                for (int i = 0; i < _places.Length; i++)
                {
                    Entity node = _places[i].node;
                    PlaceKinds kinds = _places[i].kinds;
                    if ((kinds & PlaceKinds.Exit) == 0) LeaveExit(node);
                    if ((kinds & PlaceKinds.Street) == 0) LeaveStreet(node);
                    if (_highways.HasRead(node)) _exitsChanged = true;
                    Enqueue(node, kinds);
                }
            }
            if (!_streetQuery.IsEmptyIgnoreFilter) FollowNames();
            FollowRoads();
            FollowGround();
            if (RoadSignUtils.Changed.Count == 0) return;
            // At once: the player looks at it.
            foreach (Entity node in RoadSignUtils.Changed)
            {
                if (_exits.Contains(node)) PlanExit(node);
                if (_streetSigns.ContainsKey(node)) PlanStreet(node);
            }
            RoadSignUtils.Changed.Clear();
        }

        /// <summary>The junctions along the streets that were changed or renamed.</summary>
        private void FollowNames()
        {
            using var streets = _streetQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < streets.Length; i++)
            {
                if (_highways.HasRead(streets[i])) _exitsChanged = true;
                if (!_options.street) continue;
                var elements = EntityManager.GetBuffer<AggregateElement>(streets[i], isReadOnly: true);
                for (int k = 0; k < elements.Length; k++)
                {
                    if (!EntityManager.HasComponent<Edge>(elements[k].m_Edge)) continue;
                    var ends = EntityManager.GetComponentData<Edge>(elements[k].m_Edge);
                    QueueStreet(ends.m_Start);
                    QueueStreet(ends.m_End);
                }
            }
        }

        /// <summary>Works out the signs of exits again where a road or track was built, changed or taken
        /// away, which need not be one the signs are about.</summary>
        private void FollowRoads()
        {
            // Otherwise all of them are worked out again anyway.
            if (_exitsChanged || _exitGrounds.Count == 0 || _roadQuery.IsEmptyIgnoreFilter) return;
            using (var roads = _roadQuery.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < roads.Length; i++)
                    _roadAreas.Add((EntityManager.GetComponentData<EdgeGeometry>(roads[i]).m_Bounds
                                    | EntityManager.GetComponentData<StartNodeGeometry>(roads[i]).m_Geometry.m_Bounds
                                    | EntityManager.GetComponentData<EndNodeGeometry>(roads[i]).m_Geometry.m_Bounds).xz);
            foreach (var entry in _exitGrounds)
                if (_roadAreas.Exists(area => MathUtils.Intersect(area, entry.Value))) QueueExit(entry.Key);
            _roadAreas.Clear();
        }

        /// <summary>Works out the signs of exits again where the ground was reshaped, by a new road, a
        /// building or terraforming. The game does that on the graphics card, after this system, and has
        /// the heights for others some frames later (TerrainSystem.UpdateGPUReadback), so a place waits
        /// one to two times <see cref="kGroundFrames"/>. A junction whose signs stay the same keeps
        /// them.</summary>
        private void FollowGround()
        {
            // This slice covers the whole map: the camera alone does not have it drawn again.
            if (_terrain.heightMapSliceUpdated[TerrainSystem.baseLod])
            {
                float4 area = _terrain.lastCullArea;
                _reshaped |= new Bounds2(area.xy, area.zw);
            }
            if (++_groundFrames < kGroundFrames) return;
            _groundFrames = 0;
            // Otherwise all of them are worked out again anyway.
            if (!_exitsChanged)
                foreach (var entry in _exitGrounds)
                    if (MathUtils.Intersect(_settling, entry.Value)) QueueExit(entry.Key);
            _settling = _reshaped;
            _reshaped = s_Nowhere;
        }

        private void Enqueue(Entity node, PlaceKinds kinds)
        {
            if ((kinds & PlaceKinds.Exit) != 0 && (_options.guide || _options.exit))
            {
                _exits.Add(node);
                _exitsChanged = true;
            }
            if ((kinds & PlaceKinds.Street) != 0) QueueStreet(node);
        }

        private void QueueExit(Entity node)
        {
            if (_exitPending.Add(node)) _exitQueue.Enqueue(node);
        }

        private void QueueStreet(Entity node)
        {
            if (_options.street && _streetPending.Add(node)) _streetWork.Enqueue(node);
        }

        private void LeaveExit(Entity node)
        {
            if (!_exits.Remove(node)) return;
            _exitGrounds.Remove(node);
            Store(_exitSigns, node, null);
            _exitsChanged = true;
        }

        /// <summary>A junction that has street signs is worked out once more: the game's own are
        /// shown again there.</summary>
        private void LeaveStreet(Entity node)
        {
            if (_streetSigns.ContainsKey(node)) QueueStreet(node);
        }

        private void Forget(Entity node)
        {
            LeaveExit(node);
            Store(_streetSigns, node, null);
        }

        // ----- working them out -------------------------------------------------------

        private void Work()
        {
            _watch.Restart();
            // A new round over the highway junctions once the last one is through.
            if (_exitsChanged && _exitQueue.Count == 0)
            {
                _exitsChanged = false;
                _highways.Forget();
                foreach (Entity node in _exits) QueueExit(node);
            }
            // The streets wait no longer than that for the highways.
            double share = _streetWork.Count > 0 ? kMillisecondsPerFrame * 0.5 : kMillisecondsPerFrame;
            while (_exitQueue.Count > 0 && _watch.Elapsed.TotalMilliseconds < share)
            {
                Entity node = _exitQueue.Dequeue();
                _exitPending.Remove(node);
                if (_exits.Contains(node)) PlanExit(node);
            }
            _replaced.Clear();
            _returned.Clear();
            while (_streetWork.Count > 0 && _watch.Elapsed.TotalMilliseconds < kMillisecondsPerFrame)
            {
                Entity node = _streetWork.Dequeue();
                _streetPending.Remove(node);
                PlanStreet(node);
            }
            if (_replaced.Count > 0 || _returned.Count > 0) _gameSigns.Change(ref CheckedStateRef, _replaced, _returned);
        }

        private void PlanExit(Entity node)
        {
            _planned.Clear();
            if (IsThere(node))
            {
                _guides.Plan(node, _options, _planned);
                _exitGrounds[node] = _guides.Seen;
            }
            Store(_exitSigns, node, _planned);
        }

        private void PlanStreet(Entity node)
        {
            _planned.Clear();
            int replaced = _replaced.Count;
            if (IsThere(node)) _streets.Plan(node, _options, _planned, _replaced);
            if (_planned.Count == 0)
            {
                _replaced.RemoveRange(replaced, _replaced.Count - replaced);
                _gameSigns.CollectAt(node, _returned);
            }
            Store(_streetSigns, node, _planned);
        }

        private bool IsThere(Entity node) => EntityManager.Exists(node) && !EntityManager.HasComponent<Deleted>(node);

        /// <summary>Puts the signs of a junction in place of those it had. One that is still the same
        /// stays, with its mesh.</summary>
        private void Store(Dictionary<Entity, List<RoadSign>> signs, Entity node, List<RoadSign> planned)
        {
            bool had = signs.TryGetValue(node, out List<RoadSign> old);
            int count = planned?.Count ?? 0;
            if (!had && count == 0) return;
            bool same = had && old.Count == count;
            for (int i = 0; i < count && same; i++) same = old[i].hash == planned[i].hash;
            if (same) return;
            Version++;
            if (had)
                for (int i = 0; i < old.Count; i++) old[i].DropMesh();
            if (count == 0) signs.Remove(node);
            else signs[node] = new List<RoadSign>(planned);
        }

        private void Clear()
        {
            Drop(_exitSigns);
            Drop(_streetSigns);
            _exits.Clear();
            _exitGrounds.Clear();
            _exitQueue.Clear();
            _exitPending.Clear();
            _streetWork.Clear();
            _streetPending.Clear();
            _highways.Forget();
            _exitsChanged = false;
            _reshaped = s_Nowhere;
            _settling = s_Nowhere;
            _groundFrames = 0;
            Version++;
        }

        private static void Drop(Dictionary<Entity, List<RoadSign>> signs)
        {
            foreach (List<RoadSign> list in signs.Values)
                for (int i = 0; i < list.Count; i++) list[i].DropMesh();
            signs.Clear();
        }

        // ----- for those who use them ---------------------------------------------------

        /// <summary>Adds all signs there are, hidden ones too.</summary>
        internal void CollectSigns(List<RoadSign> into)
        {
            foreach (List<RoadSign> list in _exitSigns.Values) into.AddRange(list);
            foreach (List<RoadSign> list in _streetSigns.Values) into.AddRange(list);
        }

        /// <summary>The sign as it is now, or null when it is gone.</summary>
        internal RoadSign Find(in RoadSignId id)
        {
            if (!(id.kind == RoadSignKind.Street ? _streetSigns : _exitSigns).TryGetValue(id.node, out List<RoadSign> signs)) return null;
            for (int i = 0; i < signs.Count; i++)
                if (signs[i].id.Is(id)) return signs[i];
            return null;
        }

        // ----- finding junctions --------------------------------------------------------

        /// <summary>Fills <see cref="_places"/>.</summary>
        /// <param name="all">Also with the junctions that have no sign.</param>
        private void Find(EntityQuery query, bool all)
        {
            _entityType.Update(this);
            _connectedType.Update(this);
            _edges.Update(this);
            _roadLookup.Update(this);
            _aggregated.Update(this);
            _prefabRefs.Update(this);
            _roadData.Update(this);
            _places.Clear();
            JobChunkExtensions.Schedule(new FindPlacesJob
            {
                m_EntityType = _entityType,
                m_ConnectedType = _connectedType,
                m_Edges = _edges,
                m_Roads = _roadLookup,
                m_Aggregated = _aggregated,
                m_PrefabRefs = _prefabRefs,
                m_RoadData = _roadData,
                m_All = all,
                m_Places = _places,
            }, query, Dependency).Complete();
        }

        [BurstCompile]
        private struct FindPlacesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public BufferTypeHandle<ConnectedEdge> m_ConnectedType;
            [ReadOnly] public ComponentLookup<Edge> m_Edges;
            [ReadOnly] public ComponentLookup<Road> m_Roads;
            [ReadOnly] public ComponentLookup<Aggregated> m_Aggregated;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
            [ReadOnly] public ComponentLookup<RoadData> m_RoadData;
            public bool m_All;
            public NativeList<Place> m_Places;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> nodes = chunk.GetNativeArray(m_EntityType);
                BufferAccessor<ConnectedEdge> connected = chunk.GetBufferAccessor(ref m_ConnectedType);
                for (int i = 0; i < nodes.Length; i++)
                {
                    PlaceKinds kinds = Look(nodes[i], connected[i]);
                    if (m_All || kinds != PlaceKinds.None) m_Places.Add(new Place { node = nodes[i], kinds = kinds });
                }
            }

            private PlaceKinds Look(Entity node, DynamicBuffer<ConnectedEdge> connected)
            {
                int roads = 0, highways = 0;
                Entity street = Entity.Null;
                bool differ = false;
                for (int i = 0; i < connected.Length; i++)
                {
                    Entity edge = connected[i].m_Edge;
                    if (!m_Roads.HasComponent(edge) || !m_Edges.TryGetComponent(edge, out Edge ends) || (ends.m_Start != node && ends.m_End != node)) continue;
                    roads++;
                    if (m_PrefabRefs.TryGetComponent(edge, out PrefabRef prefab) && m_RoadData.TryGetComponent(prefab.m_Prefab, out RoadData data)
                        && (data.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0)
                    {
                        highways++;
                        continue;
                    }
                    if (!m_Aggregated.TryGetComponent(edge, out Aggregated aggregated)) continue;
                    differ |= street != Entity.Null && street != aggregated.m_Aggregate;
                    street = aggregated.m_Aggregate;
                }
                if (roads < 3) return PlaceKinds.None;
                return (highways >= 3 ? PlaceKinds.Exit : PlaceKinds.None) | (differ ? PlaceKinds.Street : PlaceKinds.None);
            }
        }
    }
}
