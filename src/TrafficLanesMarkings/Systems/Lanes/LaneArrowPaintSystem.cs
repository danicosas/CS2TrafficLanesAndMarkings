using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Policies;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>One lane arrow TLM paints itself, where the game would have put its own.</summary>
    public struct PaintedArrow
    {
        /// <summary>The lane, and how far from the road's start (<see cref="MarkingSymbol"/>).</summary>
        public float lateralM;
        public float distanceM;
        /// <summary>A name of <see cref="Prefabs.SymbolPictures"/>, without the colour.</summary>
        public string picture;
    }

    /// <summary>
    /// Has the arrow painted on a lane show the merges and U-turns TLM's connectors and rules make.
    ///
    /// The game paints a lane's arrow from the lane's own flags (SecondaryObjectSystem,
    /// CreateSecondaryEdgeObjects): the turns of the junction lanes it leads into, and for a lane
    /// that leads nowhere itself the side it merges to; it takes the arrow object that comes
    /// closest. LaneOverlapSystem puts the flags on the lane and leaves out every junction lane
    /// marked unsafe, which is what an allowed U-turn is, and the spare lane where arrows of the
    /// player's send two lanes into one; and it knows no merge between two lanes that both lead on,
    /// as connectors make them. So those never reached the paint.
    ///
    /// Right before the game chooses the arrows this gives such lanes the flags they should be
    /// painted by, and <see cref="LaneArrowRestoreSystem"/> puts the old ones back right after: the
    /// flags mean more to vehicles and to path-finding. The game has an arrow for every merge and
    /// for a U-turn alone, but none for a U-turn together with another way (and would paint a left
    /// turn for it). On an approach with such a lane the game's arrows are left out, and TLM paints
    /// those of all its lanes, in the places the game uses
    /// (<see cref="Emission.MarkingSymbolEmissionSystem"/>).
    ///
    /// What a lane shows: with arrows of the player's (Lane Arrows) those, and no merge; otherwise
    /// what it leads to. A U-turn is added where a connector makes it or a junction rule or the
    /// city's policy allows it. Where a connector leads two lanes of a road into the same one, one of
    /// them keeps it, whichever has the connector: the one that lies straight before it, or as the
    /// game pairs lanes the one nearest the middle, on a right turn the one nearest the kerb. A lane
    /// that keeps none of the lanes it leads into merges.
    ///
    /// Modification4B, right before SecondaryObjectSystem: after the lanes and their flags are
    /// final. Only with TLM's own lane system. Main thread; idle on roads without such settings.
    /// </summary>
    public partial class LaneArrowPaintSystem : GameSystemBase
    {
        private const CarLaneFlags kLeft = CarLaneFlags.TurnLeft | CarLaneFlags.GentleTurnLeft;
        private const CarLaneFlags kRight = CarLaneFlags.TurnRight | CarLaneFlags.GentleTurnRight;
        private const CarLaneFlags kUTurn = CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
        private const CarLaneFlags kTurns = kLeft | kRight | kUTurn | CarLaneFlags.Forward;
        private const SlaveLaneFlags kMerge = SlaveLaneFlags.MergeLeft | SlaveLaneFlags.MergeRight;
        // The game looks for the lane of an arrow this near to it (GetClosestCarLane).
        private const float kNearArrowM = 1f;
        // Two lanes this much apart in how straight they lead into a third lead as straight.
        private const float kAsStraightM = 0.5f;
        // Roads looked at per frame after a load.
        private const int kRoadsPerFrame = 64;
        // How long a road may take to get its geometry then. One whose asset is missing never does.
        private const float kPostLoadWaitSeconds = 30f;

        /// <summary>What one lane that leads into a junction should show.</summary>
        private struct Wish
        {
            public Entity edge;
            public LaneEnd end;
            public ArrowDirection directions;
            /// <summary>-1 to the left, 1 to the right, 0 none.</summary>
            public int uTurn;
            public int merge;
            /// <summary>The same as flags for the game.</summary>
            public CarLaneFlags turns;
            public SlaveLaneFlags merges;
            /// <summary>The game would paint something else.</summary>
            public bool changed;
            /// <summary>The game has no arrow for it, or no flag.</summary>
            public bool isOwn;
        }

        /// <summary>The road's lanes with other flags than the game gave them, and TLM's
        /// arrows.</summary>
        private sealed class RoadArrows
        {
            public Fnv1a hash = Fnv1a.Create();
            public readonly List<(Entity lane, CarLaneFlags turns, SlaveLaneFlags merges)> lanes = new List<(Entity, CarLaneFlags, SlaveLaneFlags)>();
            public readonly List<PaintedArrow> arrows = new List<PaintedArrow>();
        }

        /// <summary>Set once, when TLM's lane system runs and with it this one.</summary>
        public static bool IsRegistered { get; set; }

        /// <summary>Roads are still to be looked at after a load, by the flags of their
        /// lanes.</summary>
        public bool IsReading => _loadPending || _unread.Count > 0;

        private EntityQuery _changedRoads;
        private EntityQuery _policyChanges;
        private EntityQuery _ruledJunctions;
        private EntityQuery _junctions;
        private EntityQuery _paintedRoads;
        private CityConfigurationSystem _cityConfig;
        private bool _loadPending;
        private float _waitUntil;

        private readonly Dictionary<Entity, RoadArrows> _roads = new Dictionary<Entity, RoadArrows>();
        private readonly HashSet<Entity> _repaint = new HashSet<Entity>();
        private readonly HashSet<Entity> _rebuild = new HashSet<Entity>();
        private readonly HashSet<Entity> _unread = new HashSet<Entity>();
        private readonly List<Entity> _batch = new List<Entity>(kRoadsPerFrame);
        private readonly HashSet<Entity> _edges = new HashSet<Entity>();
        // The junctions read in this update.
        private readonly Dictionary<Entity, List<Wish>> _wishes = new Dictionary<Entity, List<Wish>>();
        private readonly List<LaneEnd> _ends = new List<LaneEnd>();
        private readonly List<LaneLink> _links = new List<LaneLink>();
        private readonly List<ArrowLane> _lanes = new List<ArrowLane>();
        private readonly List<RoadLane> _roadLanes = new List<RoadLane>(16);

        /// <summary>The flags to put back, for <see cref="LaneArrowRestoreSystem"/>.</summary>
        internal readonly List<(Entity lane, CarLaneFlags car, SlaveLaneFlags slave)> restore = new List<(Entity, CarLaneFlags, SlaveLaneFlags)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            // Those for which the game chooses arrows in this frame.
            _changedRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<SubLane>() },
                Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Game.Areas.ChangedDistrict>() },
                None = notTempDeleted,
            });
            // A district policy that changes can add any road at its border.
            _policyChanges = GetEntityQuery(ComponentType.ReadOnly<Modify>());
            _ruledJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>() },
                Any = new[] { ComponentType.ReadOnly<LaneConnector>(), ComponentType.ReadOnly<LaneArrow>(), ComponentType.ReadOnly<JunctionRule>() },
                None = notTempDeleted,
            });
            _junctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadOnly<SubLane>() },
                None = notTempDeleted,
            });
            _paintedRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<LaneArrowPaint>() },
                None = notTempDeleted,
            });
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Entity indices are reused between saves.
            _roads.Clear();
            _repaint.Clear();
            _rebuild.Clear();
            _unread.Clear();
            restore.Clear();
            _loadPending = true;
            _waitUntil = UnityEngine.Time.realtimeSinceStartup + kPostLoadWaitSeconds;
        }

        /// <summary>TLM's own arrows on the road; null when it has none.</summary>
        public List<PaintedArrow> ArrowsOf(Entity edge) => _roads.TryGetValue(edge, out var road) && road.arrows.Count > 0 ? road.arrows : null;

        /// <summary>What was painted on the road, or 0 when all of it is the game's choice.</summary>
        private int HashOf(Entity edge) => _roads.TryGetValue(edge, out var road) ? road.hash.Value32 : 0;

        /// <summary>For <see cref="Emission.MarkingSymbolEmissionSystem"/>, at the start of a frame:
        /// the roads whose arrows may have changed since the last call, into
        /// <paramref name="changed"/>. Notes on each what was painted, and has the roads built again
        /// that were saved with other arrows than they should have.</summary>
        public void Take(HashSet<Entity> changed)
        {
            foreach (Entity edge in _repaint)
            {
                changed.Add(edge);
                if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge)) { _roads.Remove(edge); continue; }
                int hash = HashOf(edge);
                bool noted = EntityManager.HasComponent<LaneArrowPaint>(edge);
                if (hash != 0 && !noted) EntityManager.AddComponentData(edge, new LaneArrowPaint { hash = hash });
                else if (hash != 0) EntityManager.SetComponentData(edge, new LaneArrowPaint { hash = hash });
                else if (noted) EntityManager.RemoveComponent<LaneArrowPaint>(edge);
            }
            _repaint.Clear();
            foreach (Entity edge in _rebuild)
                if (EntityManager.Exists(edge) && !EntityManager.HasComponent<Deleted>(edge)) EntityManager.MarkUpdated(edge);
            if (_rebuild.Count > 0) Mod.log.Info($"lane arrows: {_rebuild.Count} road(s) painted again");
            _rebuild.Clear();
        }

        protected override void OnUpdate()
        {
            _wishes.Clear();
            if (_loadPending)
            {
                _loadPending = false;
                CollectAll();
            }

            _edges.Clear();
            if (!_changedRoads.IsEmptyIgnoreFilter)
            {
                using var roads = _changedRoads.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < roads.Length; i++) _edges.Add(roads[i]);
            }
            if (_roads.Count > 0 && !_policyChanges.IsEmptyIgnoreFilter)
            {
                foreach (Entity edge in _roads.Keys)
                    if (EntityManager.Exists(edge) && !EntityManager.HasComponent<Deleted>(edge)) _edges.Add(edge);
            }
            foreach (Entity edge in _edges)
            {
                _unread.Remove(edge);
                if (!Read(edge, out var road)) continue;
                for (int i = 0; i < road.lanes.Count; i++) Paint(road.lanes[i]);
            }
            if (_unread.Count > 0) ReadBatch();
        }

        // ---- After a load ----

        private void CollectAll()
        {
            CollectRoads(_ruledJunctions);
            if (JunctionRuleUtils.AllowsUTurnsEverywhere) CollectRoads(_junctions);
            using var painted = _paintedRoads.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < painted.Length; i++) _unread.Add(painted[i]);
        }

        private void CollectRoads(EntityQuery junctions)
        {
            using var nodes = junctions.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                var edges = EntityManager.GetBuffer<ConnectedEdge>(nodes[i], isReadOnly: true);
                for (int e = 0; e < edges.Length; e++)
                    if (LaneConnectorUtils.EdgeMeetsNode(EntityManager, nodes[i], edges[e].m_Edge)) _unread.Add(edges[e].m_Edge);
            }
        }

        /// <summary>The game saves the arrows it painted, not what they were painted by, and TLM's
        /// own are painted anew. A road that shows something else than it should was saved before
        /// TLM had a say in its arrows, or its rules changed outside the city.</summary>
        private void ReadBatch()
        {
            _batch.Clear();
            foreach (Entity edge in _unread)
            {
                _batch.Add(edge);
                if (_batch.Count >= kRoadsPerFrame) break;
            }
            for (int i = 0; i < _batch.Count; i++)
            {
                Entity edge = _batch[i];
                bool isReady = !MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, edge);
                if (!isReady && UnityEngine.Time.realtimeSinceStartup < _waitUntil) continue;
                _unread.Remove(edge);
                if (!isReady || !EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge) || !EntityManager.HasBuffer<SubLane>(edge)) continue;
                Read(edge, out _);
                int noted = EntityManager.HasComponent<LaneArrowPaint>(edge) ? EntityManager.GetComponentData<LaneArrowPaint>(edge).hash : 0;
                if (noted != HashOf(edge)) _rebuild.Add(edge);
            }
        }

        // ---- One road ----

        /// <summary>Works out what the lanes of a road should show and notes it. False when all of
        /// it is the game's choice.</summary>
        private bool Read(Entity edge, out RoadArrows road)
        {
            road = null;
            var ends = EntityManager.GetComponentData<Edge>(edge);
            ReadEnd(edge, ends.m_Start, ref road);
            ReadEnd(edge, ends.m_End, ref road);
            if (road != null)
            {
                _roads[edge] = road;
                _repaint.Add(edge);
                return true;
            }
            if (_roads.Remove(edge) || EntityManager.HasComponent<LaneArrowPaint>(edge)) _repaint.Add(edge);
            return false;
        }

        private void ReadEnd(Entity edge, Entity node, ref RoadArrows road)
        {
            var wishes = WishesAt(node);
            bool any = false, own = false;
            for (int i = 0; i < wishes.Count; i++)
            {
                if (wishes[i].edge != edge) continue;
                any |= wishes[i].changed;
                own |= wishes[i].isOwn;
            }
            if (!any && !own) return;

            road ??= new RoadArrows();
            for (int i = 0; i < wishes.Count; i++)
            {
                Wish wish = wishes[i];
                if (wish.edge != edge || (!own && !wish.changed)) continue;
                string picture = own ? PictureOf(wish) : "";
                road.lanes.Add((wish.end.lane, own ? 0 : wish.turns, own ? 0 : wish.merges));
                road.hash.Add((int)wish.end.laneIndex);
                road.hash.Add((uint)wish.turns);
                road.hash.Add((uint)wish.merges);
                for (int c = 0; c < picture.Length; c++) road.hash.Add((int)picture[c]);
                if (picture.Length > 0) AddPlaces(edge, wish.end, picture, road.arrows);
            }
        }

        private static string PictureOf(in Wish wish)
            => wish.merge != 0 ? RoadSymbolLayout.MergePicture(wish.merge < 0)
                : wish.directions != ArrowDirection.None || wish.uTurn != 0 ? RoadSymbolLayout.ArrowPicture(wish.directions, wish.uTurn)
                : "";

        private void Paint((Entity lane, CarLaneFlags turns, SlaveLaneFlags merges) change)
        {
            var car = EntityManager.GetComponentData<CarLane>(change.lane);
            bool isSlave = EntityManager.HasComponent<SlaveLane>(change.lane);
            var slave = isSlave ? EntityManager.GetComponentData<SlaveLane>(change.lane) : default;
            restore.Add((change.lane, car.m_Flags, slave.m_Flags));
            car.m_Flags = (car.m_Flags & ~kTurns) | change.turns;
            EntityManager.SetComponentData(change.lane, car);
            if (!isSlave) return;
            slave.m_Flags = (slave.m_Flags & ~kMerge) | change.merges;
            EntityManager.SetComponentData(change.lane, slave);
        }

        // ---- One junction ----

        /// <summary>Whether any setting of TLM can change the arrows at the junction.</summary>
        private bool HasSettings(Entity node)
            => EntityManager.HasBuffer<LaneConnector>(node) || EntityManager.HasBuffer<LaneArrow>(node)
               || EntityManager.HasBuffer<JunctionRule>(node) || JunctionRuleUtils.AllowsUTurnsEverywhere;

        private List<Wish> WishesAt(Entity node)
        {
            if (_wishes.TryGetValue(node, out var wishes)) return wishes;
            wishes = new List<Wish>();
            _wishes[node] = wishes;
            if (!HasSettings(node) || !LaneConnectorUtils.CollectLaneEnds(EntityManager, node, _ends)) return wishes;
            LaneConnectorUtils.CollectLinks(EntityManager, node, _ends, _links);
            LaneArrowUtils.Collect(EntityManager, node, _ends, _links, _lanes);
            bool connectors = CitySettingsSystem.IsOn(Feature.LaneConnectors);
            for (int i = 0; i < _lanes.Count; i++) wishes.Add(WishOf(node, _lanes[i], connectors));
            return wishes;
        }

        private Wish WishOf(Entity node, in ArrowLane lane, bool connectors)
        {
            bool byConnectors = connectors && lane.locked;
            var end = _ends[lane.end];
            // As the game would paint the lane.
            CarLaneFlags game = EntityManager.GetComponentData<CarLane>(end.lane).m_Flags & kTurns;
            bool isSlave = EntityManager.HasComponent<SlaveLane>(end.lane);
            SlaveLaneFlags gameMerge = isSlave ? EntityManager.GetComponentData<SlaveLane>(end.lane).m_Flags & kMerge : 0;

            // Everything it leads into, the lanes the game left out too.
            CarLaneFlags built = 0;
            for (int i = 0; i < _links.Count; i++)
                if (_links[i].source == lane.end && !_links[i].forbidden) built |= _links[i].flags & kTurns;

            bool byArrows = lane.isSet && !byConnectors && lane.current != ArrowDirection.None;
            CarLaneFlags uTurn = byConnectors || JunctionRuleUtils.AllowsUTurn(EntityManager, node, end.edge) ? built & kUTurn : 0;
            var wish = new Wish { edge = end.edge, end = end };
            wish.turns = (byArrows ? FlagsOf(lane.current, built | game) : game & ~kUTurn) | uTurn | (game & kUTurn);
            // The game does not see the U-turn, and has a lane that leads nowhere else merge.
            wish.merges = byArrows || uTurn != 0 ? 0 : gameMerge;
            if (connectors && !byArrows && (wish.turns & kUTurn) == 0)
            {
                int side = MergeOf(lane.end);
                if (side != 0)
                {
                    wish.turns = 0;
                    wish.merges = side < 0 ? SlaveLaneFlags.MergeLeft : SlaveLaneFlags.MergeRight;
                }
            }

            wish.directions = ((wish.turns & kLeft) != 0 ? ArrowDirection.Left : 0)
                | ((wish.turns & CarLaneFlags.Forward) != 0 ? ArrowDirection.Forward : 0)
                | ((wish.turns & kRight) != 0 ? ArrowDirection.Right : 0);
            wish.uTurn = (wish.turns & kUTurn) == 0 ? 0
                : (wish.turns & kUTurn) == kUTurn ? (_cityConfig.leftHandTraffic ? 1 : -1)
                : (wish.turns & CarLaneFlags.UTurnLeft) != 0 ? -1 : 1;
            // The game paints a turn over a merge.
            wish.merge = wish.turns != 0 || wish.merges == 0 ? 0 : (wish.merges & SlaveLaneFlags.MergeLeft) != 0 ? -1 : 1;
            wish.changed = !Seen(wish.turns, wish.merges).Equals(Seen(game, gameMerge));
            wish.isOwn = (uTurn != 0 && wish.directions != ArrowDirection.None) || (wish.changed && wish.merge != 0 && !isSlave);
            return wish;
        }

        /// <summary>What the game reads out of the flags, in the order in which it lets one win over
        /// another (SecondaryObjectSystem, after GetClosestCarLane).</summary>
        private static int3 Seen(CarLaneFlags turns, SlaveLaneFlags merges)
        {
            int left = (turns & CarLaneFlags.TurnLeft) != 0 ? 4 : (turns & CarLaneFlags.GentleTurnLeft) != 0 ? 3
                : (turns & CarLaneFlags.UTurnLeft) != 0 ? 2 : (merges & SlaveLaneFlags.MergeLeft) != 0 ? 1 : 0;
            int right = (turns & CarLaneFlags.TurnRight) != 0 ? 4 : (turns & CarLaneFlags.GentleTurnRight) != 0 ? 3
                : (turns & CarLaneFlags.UTurnRight) != 0 ? 2 : (merges & SlaveLaneFlags.MergeRight) != 0 ? 1 : 0;
            return new int3(left, (turns & CarLaneFlags.Forward) != 0 ? 1 : 0, right);
        }

        /// <summary>The player's arrows as flags; gentle where the turn is.</summary>
        private static CarLaneFlags FlagsOf(ArrowDirection directions, CarLaneFlags built)
        {
            CarLaneFlags flags = 0;
            if ((directions & ArrowDirection.Left) != 0) flags |= (built & kLeft) == CarLaneFlags.GentleTurnLeft ? CarLaneFlags.GentleTurnLeft : CarLaneFlags.TurnLeft;
            if ((directions & ArrowDirection.Right) != 0) flags |= (built & kRight) == CarLaneFlags.GentleTurnRight ? CarLaneFlags.GentleTurnRight : CarLaneFlags.TurnRight;
            if ((directions & ArrowDirection.Forward) != 0) flags |= CarLaneFlags.Forward;
            return flags;
        }

        /// <summary>The side a lane merges to (-1 left, 1 right) where connectors lead it and others
        /// into the same lanes, or 0 when it keeps a lane it leads into, or no connector has a part
        /// in it.</summary>
        private int MergeOf(int source)
        {
            int side = 0;
            bool byConnector = HasConnectors(source);
            for (int i = 0; i < _links.Count; i++)
            {
                if (_links[i].source != source || !Leads(_links[i])) continue;
                int keeper = KeeperOf(_links[i], source);
                if (keeper == source) return 0;
                byConnector |= HasConnectors(keeper);
                side = Aside(source, _ends[keeper].position) < 0f ? -1 : 1;
            }
            return byConnector ? side : 0;
        }

        /// <summary>A way on for the lane, as the game counts them: not the extra ones it marks
        /// unsafe (spare lanes, lane changes), nor one round a ban. A connector's never is.</summary>
        private static bool Leads(in LaneLink link) => (link.flags & (CarLaneFlags.Unsafe | CarLaneFlags.Forbidden)) == 0;

        /// <summary>Whether the player's connectors decide where the lane leads.</summary>
        private bool HasConnectors(int end)
        {
            for (int i = 0; i < _lanes.Count; i++)
                if (_lanes[i].end == end) return _lanes[i].locked;
            return false;
        }

        /// <summary>Which of the lanes of one road that lead into the same lane goes on in it.</summary>
        private int KeeperOf(in LaneLink link, int source)
        {
            bool turnsLeft = (link.flags & kLeft) != 0, turnsRight = (link.flags & kRight) != 0;
            // From which side of the row the lanes pair up: as TlmApplyArrows in
            // CustomLaneSystem.Connectors.cs does it.
            bool fromLeft = turnsLeft || (!turnsRight && !_cityConfig.leftHandTraffic);
            int best = source;
            float bestOff = OffStraight(source, link.target, turnsLeft || turnsRight);
            for (int i = 0; i < _links.Count; i++)
            {
                int other = _links[i].source;
                if (_links[i].target != link.target || !Leads(_links[i]) || other == best) continue;
                if (_ends[other].edge != _ends[source].edge || _ends[other].edgeEnd != _ends[source].edgeEnd) continue;
                float off = OffStraight(other, link.target, turnsLeft || turnsRight);
                bool wins = math.abs(off - bestOff) >= kAsStraightM ? off < bestOff
                    : Aside(best, _ends[other].position) < 0f == fromLeft;
                if (!wins) continue;
                best = other;
                bestOff = off;
            }
            return best;
        }

        /// <summary>How far a lane going straight on would miss the other; a turn has no such
        /// measure.</summary>
        private float OffStraight(int source, int target, bool isTurn) => isTurn ? 0f : math.abs(Aside(source, _ends[target].position));

        /// <summary>How far a place lies to the right of a lane, as its driver sees it.</summary>
        private float Aside(int source, float3 place)
        {
            float2 heading = math.normalizesafe(_ends[source].direction.xz);
            return math.dot(place.xz - _ends[source].position.xz, new float2(heading.y, -heading.x));
        }

        // ---- Where the game puts arrows ----

        /// <summary>Adds the places at which the game would paint an arrow on the lane: the objects
        /// of the road type that are arrows, spaced along the road as SecondaryObjectSystem spaces
        /// them, but always in the middle of the stretch it varies them in.</summary>
        private void AddPlaces(Entity edge, in LaneEnd end, string picture, List<PaintedArrow> into)
        {
            var composition = EntityManager.GetComponentData<Composition>(edge);
            if (!EntityManager.HasBuffer<NetCompositionObject>(composition.m_Edge) || !RoadSurface.TryGet(EntityManager, edge, out var road)) return;
            RoadLanes.Collect(EntityManager, edge, _roadLanes);
            int laneIndex = end.laneIndex;
            int lane = _roadLanes.FindIndex(l => l.index == laneIndex);
            if (lane < 0) return;
            var curve = EntityManager.GetComponentData<Curve>(end.lane).m_Bezier;
            var objects = EntityManager.GetBuffer<NetCompositionObject>(composition.m_Edge, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                var item = objects[i];
                if (!EntityManager.HasComponent<LaneDirectionData>(item.m_Prefab)) continue;
                int count = CountAlong(edge, composition, item, out float first, out float step);
                for (int k = 0; k < count; k++)
                {
                    float distance = first + step * k;
                    // The road is in pieces where another one joins from the side: only the last
                    // piece leads into the junction.
                    if (MathUtils.Distance(curve, road.At(item.m_Position.x, distance), out _) >= kNearArrowM) continue;
                    into.Add(new PaintedArrow { lateralM = _roadLanes[lane].lateralM, distanceM = distance, picture = picture });
                }
            }
        }

        /// <summary>How often the game places an object of the road type along a road of this length
        /// (CreateSecondaryEdgeObjects): the distance of the first from the road's start, and from
        /// one to the next.</summary>
        private int CountAlong(Entity edge, in Composition composition, in NetCompositionObject item, out float first, out float step)
        {
            var geometry = EntityManager.GetComponentData<EdgeGeometry>(edge);
            float length = geometry.m_Start.middleLength + geometry.m_End.middleLength;
            float from = item.m_Position.y;
            bool even = (item.m_Flags & SubObjectFlags.EvenSpacing) != 0;
            if (even)
            {
                float before = NodeStretch(composition.m_StartNode, EntityManager.GetComponentData<StartNodeGeometry>(edge).m_Geometry, item);
                length += before + NodeStretch(composition.m_EndNode, EntityManager.GetComponentData<EndNodeGeometry>(edge).m_Geometry, item);
                from -= before;
            }
            first = step = 0f;
            if (length < item.m_MinLength) return 0;
            int count = 1;
            if (item.m_Spacing > 0.1f)
            {
                count = Spaces(length, item.m_Spacing, even);
                // Another object is spaced along the same line, and this one avoids its places.
                if (item.m_AvoidSpacing > 0.1f && (count & 1) == (Spaces(length, item.m_AvoidSpacing, even) & 1))
                {
                    int2 near = count + new int2(-1, 1);
                    float2 off = math.abs((float2)near * item.m_Spacing - length);
                    count = off.y < off.x || near.x == 0 ? near.y : near.x;
                }
            }
            if (count <= 0) return 0;
            step = length / (even ? count + 1 : count);
            first = (math.lerp(item.m_CurveOffsetRange.x, item.m_CurveOffsetRange.y, 0.5f) + (even ? 0.5f : 0f)) * step + from;
            return count;
        }

        private static int Spaces(float length, float spacing, bool even)
        {
            int count = (int)math.floor(length / spacing + 0.5f);
            if (even) return count - 1;
            return count == 0 && length > spacing * 0.1f ? 1 : count;
        }

        /// <summary>Evenly spaced objects are spaced some way into the junctions too.</summary>
        private float NodeStretch(Entity composition, in EdgeNodeGeometry node, in NetCompositionObject item)
        {
            if ((EntityManager.GetComponentData<NetCompositionData>(composition).m_Flags.m_General & item.m_SpacingIgnore) != 0) return 0f;
            return math.min((node.m_Left.middleLength + node.m_Right.middleLength) * 0.5f, item.m_Spacing / 3f);
        }
    }

    /// <summary>Puts the flags <see cref="LaneArrowPaintSystem"/> changed back, right after the game
    /// has chosen the arrows by them. Writing them waits for the game's job.</summary>
    public partial class LaneArrowRestoreSystem : GameSystemBase
    {
        private LaneArrowPaintSystem _paint;

        protected override void OnCreate()
        {
            base.OnCreate();
            _paint = World.GetOrCreateSystemManaged<LaneArrowPaintSystem>();
        }

        protected override void OnUpdate()
        {
            var restore = _paint.restore;
            if (restore.Count == 0) return;
            for (int i = 0; i < restore.Count; i++)
            {
                var (lane, carFlags, slaveFlags) = restore[i];
                var car = EntityManager.GetComponentData<CarLane>(lane);
                car.m_Flags = carFlags;
                EntityManager.SetComponentData(lane, car);
                if (!EntityManager.HasComponent<SlaveLane>(lane)) continue;
                var slave = EntityManager.GetComponentData<SlaveLane>(lane);
                slave.m_Flags = slaveFlags;
                EntityManager.SetComponentData(lane, slave);
            }
            restore.Clear();
        }
    }
}
