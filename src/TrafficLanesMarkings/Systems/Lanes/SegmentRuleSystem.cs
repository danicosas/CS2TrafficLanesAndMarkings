using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the rules stored on edges (<see cref="SpeedLimit"/>, <see cref="ParkingBan"/>,
    /// <see cref="VehicleRestriction"/>, <see cref="RoadDressing"/>) in step with the roads.
    ///
    /// Split: when a road is cut by a new junction, the game deletes the edge and creates two
    /// new ones, copying the components it knows (GenerateEdgesSystem.SplitEdge) and nothing
    /// of a mod's. The deleted edge and its pieces exist together for this one frame, so the
    /// rules are copied here: to every new edge of the same road type that lies on the
    /// deleted edge's curve. The settings stored at the two end junctions, which name the
    /// deleted edge, are handed over to the piece that meets the junction
    /// (<see cref="JunctionCarryOver"/>). Two roads that cross can be split at one point in one
    /// frame (Edit Network, Intersect); each piece goes with the road whose junction it meets.
    ///
    /// Join: when the node between two roads goes (Edit Network, or the game dissolving a
    /// needless node), both roads are deleted and a longer one is created: the game also marks
    /// the road it keeps as Deleted and makes its preview the new road (TempFlags.Combine,
    /// ApplyNetSystem). It is paired with them by the junctions that stay: an old road is part
    /// of it when it left the same junction with the same heading and lost its other node. One of
    /// them can have been drawn the other way; it is then read as if it ran the joined road's
    /// way (<see cref="JoinedPart"/>). Junction settings are handed over as after a split; a rule
    /// of the road itself is kept only when both old roads had the same.
    ///
    /// Move: a road that ends at another node now is deleted and made again (Edit Network, Join
    /// nodes and Split node). The tool says which new road is which old one
    /// (<see cref="RoadMove"/>), because the new one need not lie anywhere near the old. All its
    /// own rules go over, and what is stored at the junction it left goes to the one it ends at
    /// (JunctionCarryOver.Move).
    ///
    /// Cut: roads that end at a ring built round their junction now (Roundabout builder,
    /// <see cref="RoadCut"/>). The tool says what is what here too. Each gets what a piece of a
    /// split road gets, and what was stored at the junction and on the roads that went is counted.
    ///
    /// Flip: a road turned round in place keeps its entity; its rules are changed to what they are
    /// seen the other way (<see cref="RoadFlip"/>).
    ///
    /// Street names: a street the player named that loses its roads to a split or a join passes
    /// its name on to the street of the new road (<see cref="StreetNames"/>).
    ///
    /// Pinned routes: the new roads take the place of the old ones in the routes pinned in the
    /// Adjust Roads window (<see cref="PinnedRouteSystem"/>).
    ///
    /// Upgrade: an edge keeps its entity when the road is replaced by another type, so a
    /// whole-road rule stays; rules for single lanes are dropped when the lane layout changed.
    /// Where the two types differ in zoning or in carrying electricity, the game makes a new edge
    /// instead (TempFlags.Replace, GenerateEdgesSystem) from the old one's curve. What holds for the
    /// road as a whole goes over to it, with the values of Junction Shape, which are worked into
    /// that curve, and what the road is dressed with; what is set for its lanes and lines, or drawn
    /// on it, is counted (<see cref="CarryOverReplaced"/>). When the node to the next road is
    /// needless with the new type, the game replaces and joins in one change; the old road is then
    /// a part of the joined one like any other, of which only those settings can go over.
    ///
    /// Runs before <see cref="LaneConnectorValidationSystem"/>, <see cref="CustomLaneSystem"/> and
    /// <see cref="MarkingValidationSystem"/> in the same phase, so nothing at the junctions that
    /// can be handed over is dropped for naming the deleted edge, and the lanes of the pieces are
    /// built with the rules already in place.
    /// </summary>
    public partial class SegmentRuleSystem : GameSystemBase
    {
        private const float kOnCurveDistance = 1f;
        private const float kOnCurveHeight = 2f;
        // Two roads leave a junction the same way when the cosine between them is above this.
        private const float kSameHeading = 0.99f;

        private EntityQuery _updatedQuery;
        private EntityQuery _deletedQuery;
        private EntityQuery _createdQuery;
        private readonly List<SpeedLimit> _scratch = new List<SpeedLimit>();
        private readonly List<VehicleRestriction> _restrictionScratch = new List<VehicleRestriction>();
        private NameSystem _nameSystem;
        private PinnedRouteSystem _pinnedRoutes;
        private IslandCheckSystem _islandCheck;

        // The old roads of the join being worked on, from the start of the joined road to its
        // end.
        private readonly List<JoinedPart> _parts = new List<JoinedPart>();
        // For the one of them that is being read, if it is turned or of another road type: its lanes
        // on the joined road (empty when they have no counterpart there), and the lane layouts of
        // the two.
        private readonly Dictionary<int, int> _lanes = new Dictionary<int, int>();
        private uint _layoutBefore;
        private uint _layoutAfter;

        // Deleted roads and nodes whose settings went to a new road, or were counted.
        private readonly HashSet<Entity> _settled = new HashSet<Entity>();

        // What a tool of TLM's has the game do in this frame, or null.
        private RoadMove _move;
        private RoadFlip _flip;
        private RoadCut _cut;

        // The old roads and nodes of such a move or cut.
        private readonly HashSet<Entity> _taken = new HashSet<Entity>();

        /// <summary>Whether this road or node, which goes in this frame, was moved or replaced by a
        /// tool of TLM's, so that what was set there and has no place on the new roads is to be
        /// counted. For DressedPillarSystem, which runs later in the frame.</summary>
        public bool IsTaken(Entity old) => _taken.Contains(old);

        /// <summary>From the tool, in the frame it has the preview applied.</summary>
        public void Expect(RoadMove move) => _move = move;
        public void Expect(RoadFlip flip) => _flip = flip;
        public void Expect(RoadCut cut) => _cut = cut;

        protected override void OnCreate()
        {
            base.OnCreate();
            _nameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            _pinnedRoutes = World.GetOrCreateSystemManaged<PinnedRouteSystem>();
            _islandCheck = World.GetOrCreateSystemManaged<IslandCheckSystem>();
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Updated>() },
                Any = new[] { ComponentType.ReadOnly<SpeedLimit>(), ComponentType.ReadOnly<VehicleRestriction>(), ComponentType.ReadOnly<MarkingEdgeLine>(), ComponentType.ReadOnly<MarkingRoadSettings>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _deletedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _createdQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Curve>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            _taken.Clear();
            if (_move != null && !_move.IsDone(EntityManager)) _move = null;
            if (_move != null) CarryOverMove();
            if (_cut != null && !_cut.IsDone(EntityManager)) _cut = null;
            if (_cut != null) CarryOverCut();
            if (!_deletedQuery.IsEmptyIgnoreFilter && !_createdQuery.IsEmptyIgnoreFilter) CarryOver();
            _move = null;
            _cut = null;
            if (_flip != null && _flip.IsDone(EntityManager)) _flip.Apply(EntityManager);
            _flip = null;
            if (!_updatedQuery.IsEmptyIgnoreFilter) DropStale();
        }

        private void CarryOver()
        {
            using var deleted = _deletedQuery.ToEntityArray(Allocator.Temp);
            using var created = _createdQuery.ToEntityArray(Allocator.Temp);
            _settled.Clear();
            for (int d = 0; d < deleted.Length; d++)
            {
                Entity old = deleted[d];
                if (IsToolsOwn(old)) continue;
                var ends = EntityManager.GetComponentData<Edge>(old);
                bool atJunctions = JunctionCarryOver.HasSettings(EntityManager, ends.m_Start) || JunctionCarryOver.HasSettings(EntityManager, ends.m_End)
                                   || EntityManager.HasComponent<RoadEndShape>(old);
                string street = StreetNames.Get(EntityManager, _nameSystem, old);
                bool pinned = _pinnedRoutes.IsPinned(old);
                if (!atJunctions && !HasRoadSettings(old) && street == null && !pinned) continue;
                Entity replacement = FindReplacement(EntityManager, old, ends, created, out bool replacedSameWay, IsToolsNew);
                int drawn = 0, dots = 0, lines = 0;
                bool split = false;

                for (int c = 0; c < created.Length; c++)
                {
                    Entity piece = created[c];
                    if (IsToolsNew(piece)) continue;
                    // The whole road drawn the other way is no piece.
                    if (piece == replacement && !replacedSameWay) continue;
                    // Lane indices describe the road as seen along the edge, so they only
                    // carry over to a piece that runs the same way.
                    if (!IsPiece(EntityManager, old, piece, out bool sameWay) || IsPieceOfAnother(deleted, old, piece)) continue;
                    drawn += CarryRules(old, piece, sameWay, moved: false);
                    dots += MarkingRoadDrawing.CountMovedDots(EntityManager, piece);
                    lines = math.max(lines, MarkingEdgeLines.Count(EntityManager, piece));
                    if (atJunctions && sameWay) JunctionCarryOver.Carry(EntityManager, old, piece);
                    StreetNames.Keep(piece, street);
                    if (pinned) _pinnedRoutes.Replace(old, piece);
                    split = true;
                    Mod.log.Debug($"segment rules: carried from edge {old.Index} to its piece {piece.Index}");
                }
                if (split)
                {
                    // Lines and fills across a cut are on no piece. A changed road line is on each
                    // piece that has the line.
                    CountNotDrawn(old, drawn, dots);
                    CountLostLines(old, lines);
                }
                else if (replacement != Entity.Null)
                {
                    CarryOverReplaced(old, replacement, replacedSameWay);
                }
                if (split || replacement != Entity.Null) _settled.Add(old);
            }
            for (int c = 0; c < created.Length; c++)
                if (!IsToolsNew(created[c])) CarryOverJoin(deleted, created[c]);
            CountBuiltOver(deleted, created);
        }

        /// <summary>Whether a tool of TLM's said what becomes of this old road.</summary>
        private bool IsToolsOwn(Entity old) => (_move != null && _move.Removes(old)) || (_cut != null && _cut.Contains(old));

        /// <summary>Whether a tool of TLM's said which old road this new one is.</summary>
        private bool IsToolsNew(Entity road) => (_move != null && _move.Makes(road)) || (_cut != null && _cut.Contains(road));

        /// <summary>Copies the rules of a road to a piece of it, or to the road that was made again
        /// from it with an end somewhere else (<paramref name="moved"/>). Returns how many of the
        /// lines and fills drawn on it the other road got.</summary>
        private int CarryRules(Entity old, Entity piece, bool sameWay, bool moved)
        {
            if (EntityManager.HasBuffer<SpeedLimit>(old) && !EntityManager.HasBuffer<SpeedLimit>(piece))
            {
                _scratch.Clear();
                var source = EntityManager.GetBuffer<SpeedLimit>(old, isReadOnly: true);
                for (int i = 0; i < source.Length; i++)
                {
                    if (sameWay || source[i].lane == SpeedLimit.kWholeRoad) _scratch.Add(source[i]);
                }
                if (_scratch.Count > 0)
                {
                    var target = EntityManager.AddBuffer<SpeedLimit>(piece);
                    for (int i = 0; i < _scratch.Count; i++) target.Add(_scratch[i]);
                }
            }
            // The piece's parking lanes are new and tagged Updated, so ParkingBanSystem
            // flags them at the end of this frame.
            if (EntityManager.HasComponent<ParkingBan>(old) && !EntityManager.HasComponent<ParkingBan>(piece))
            {
                var sides = EntityManager.GetComponentData<ParkingBan>(old).sides;
                EntityManager.AddComponentData(piece, new ParkingBan { sides = sameWay ? sides : ParkingRestrictionUtils.Flip(sides) });
            }
            // Lane indices again: only to a piece that runs the same way; a private street is one
            // either way. The piece's lanes are new, so they reach path-finding with the
            // restriction this frame.
            if (EntityManager.HasBuffer<VehicleRestriction>(old) && !EntityManager.HasBuffer<VehicleRestriction>(piece))
            {
                _restrictionScratch.Clear();
                var source = EntityManager.GetBuffer<VehicleRestriction>(old, isReadOnly: true);
                for (int i = 0; i < source.Length; i++)
                {
                    if (sameWay || source[i].lane == VehicleRestriction.kWholeRoad) _restrictionScratch.Add(source[i]);
                }
                if (_restrictionScratch.Count > 0)
                {
                    var target = EntityManager.AddBuffer<VehicleRestriction>(piece);
                    for (int i = 0; i < _restrictionScratch.Count; i++) target.Add(_restrictionScratch[i]);
                }
            }
            RoadDressingUtils.Copy(EntityManager, old, piece, sameWay);
            // The road's settings for the game's lines, and what was drawn on it
            // (marking editor).
            return MarkingEdgeLines.CarryOver(EntityManager, old, piece, sameWay, moved);
        }

        /// <summary>Counts what was drawn on a road that went, and its moved dots, less what other
        /// roads got of it.</summary>
        private void CountNotDrawn(Entity old, int drawnKept, int dotsKept)
        {
            DroppedSettings.Add(DroppedKind.RoadDrawing, MarkingRoadDrawing.CountDrawn(EntityManager, old) - drawnKept);
            DroppedSettings.Add(DroppedKind.MovedDot, MarkingRoadDrawing.CountMovedDots(EntityManager, old) - dotsKept);
        }

        /// <summary>Counts the changed road lines of a road that went, less the
        /// <paramref name="kept"/> ones: a road made in its place has only the lines of its own
        /// lanes, which an upgrade or a stop can have changed.</summary>
        private void CountLostLines(Entity old, int kept)
            => DroppedSettings.Add(DroppedKind.RoadLine, MarkingEdgeLines.Count(EntityManager, old) - kept);

        /// <summary>Hands the settings of roads that end at another node now over to the roads that
        /// took their place, and what was stored for them at the junction they left to the one they
        /// end at.</summary>
        private void CarryOverMove()
        {
            foreach (var road in _move.roads)
            {
                Entity old = road.Key, made = road.Value;
                _taken.Add(old);
                int drawn = CarryRules(old, made, sameWay: true, moved: true);
                CountNotDrawn(old, drawn, MarkingRoadDrawing.CountMovedDots(EntityManager, made));
                CountLostLines(old, MarkingEdgeLines.Count(EntityManager, made));
                JunctionShapeUtils.CarryOverMoved(EntityManager, old, made, _move.to);
                // The junction at the end that stays.
                JunctionCarryOver.Carry(EntityManager, old, made, moved: true);
                StreetNames.Keep(made, StreetNames.Get(EntityManager, _nameSystem, old));
                _pinnedRoutes.Replace(old, made);
            }
            JunctionCarryOver.Move(EntityManager, _move);
            _taken.Add(_move.from);
            _taken.Add(_move.removed);

            // The road between the two nodes went with all it had.
            if (_move.removed != Entity.Null) CountRemoved(_move.removed);
            Mod.log.Debug($"segment rules: {_move.roads.Count} road(s) moved from node {_move.from.Index} to node {_move.to.Index}");
        }

        /// <summary>Hands the settings of roads that end at a ring now over to their pieces beyond
        /// it, and counts those of the junction and the roads that went.</summary>
        private void CarryOverCut()
        {
            for (int i = 0; i < _cut.pieces.Count; i++)
            {
                RoadCut.Piece piece = _cut.pieces[i];
                for (int k = 0; k < piece.parts.Length; k++)
                {
                    _taken.Add(piece.parts[k].edge);
                    _pinnedRoutes.Replace(piece.parts[k].edge, piece.made);
                }
                if (piece.parts.Length == 1)
                {
                    Entity old = piece.parts[0].edge;
                    int drawn = CarryRules(old, piece.made, sameWay: true, moved: false);
                    CountNotDrawn(old, drawn, MarkingRoadDrawing.CountMovedDots(EntityManager, piece.made));
                    CountLostLines(old, MarkingEdgeLines.Count(EntityManager, piece.made));
                    JunctionCarryOver.Carry(EntityManager, old, piece.made);
                    StreetNames.Keep(piece.made, StreetNames.Get(EntityManager, _nameSystem, old));
                    continue;
                }
                _parts.Clear();
                _parts.AddRange(piece.parts);
                for (int k = 0; k < _parts.Count; k++) CarryOverPart(_parts[k], piece.made);
                KeepSharedRules(isWhole: true, piece.made);
                KeepStreetName(piece.made);
            }
            _taken.UnionWith(_cut.roads);
            _taken.UnionWith(_cut.nodes);
            for (int i = 0; i < _cut.roads.Count; i++) CountRemoved(_cut.roads[i]);
            for (int i = 0; i < _cut.nodes.Count; i++)
                if (RoadCut.IsGoing(EntityManager, _cut.nodes[i])) JunctionCarryOver.CountRemoved(EntityManager, _cut.nodes[i]);
            Mod.log.Debug($"segment rules: {_cut.pieces.Count} road(s) cut at a ring, {_cut.roads.Count} road(s) and {_cut.nodes.Count} node(s) removed");
        }

        /// <summary>Counts the rules of a road that went and what was drawn on it.</summary>
        private void CountRemoved(Entity road)
        {
            _parts.Clear();
            _parts.Add(new JoinedPart(road, turned: false));
            KeepSharedRules(isWhole: false, Entity.Null);
            CountNotDrawn(road, 0, 0);
        }

        /// <summary>The road that took the place of <paramref name="old"/> between the same two
        /// junctions, whatever its type and whichever way it was drawn, or Entity.Null. A replacement
        /// can lie to one side of the old road, so of several roads between the two junctions the
        /// nearest is taken. Roads for which <paramref name="isOther"/> is true are left out. Shared
        /// with CrosswalkPaintSystem, which asks for the roads of a preview: those end at copies of the
        /// junctions, and <paramref name="junctionOf"/> tells which junction such a copy will
        /// be.</summary>
        internal static Entity FindReplacement(EntityManager em, Entity old, Edge ends, NativeArray<Entity> created, out bool sameWay, Func<Entity, bool> isOther = null, Func<Entity, Entity> junctionOf = null)
        {
            float3 middle = MathUtils.Position(em.GetComponentData<Curve>(old).m_Bezier, 0.5f);
            Entity replacement = Entity.Null;
            sameWay = false;
            float nearest = float.MaxValue;
            for (int c = 0; c < created.Length; c++)
            {
                if (isOther != null && isOther(created[c])) continue;
                var to = em.GetComponentData<Edge>(created[c]);
                if (junctionOf != null) to = new Edge { m_Start = junctionOf(to.m_Start), m_End = junctionOf(to.m_End) };
                bool same = to.m_Start == ends.m_Start && to.m_End == ends.m_End;
                if (!same && (to.m_Start != ends.m_End || to.m_End != ends.m_Start)) continue;
                float distance = math.distance(middle, MathUtils.Position(em.GetComponentData<Curve>(created[c]).m_Bezier, 0.5f));
                if (distance >= nearest) continue;
                nearest = distance;
                replacement = created[c];
                sameWay = same;
            }
            return replacement;
        }

        /// <summary>Hands the settings of a road over to the one the game made in its place. To a road
        /// of the same type all of them, changed to what they are seen the other way where it was
        /// drawn so. To one of another type what holds for the road as a whole, and what is stored
        /// for it at the two junctions; the rest is counted.</summary>
        private void CarryOverReplaced(Entity old, Entity made, bool sameWay)
        {
            _parts.Clear();
            _parts.Add(new JoinedPart(old, turned: !sameWay));
            CarryOverPart(_parts[0], made);
            FitEntries(_parts[0], made);
            KeepSharedRules(isWhole: true, made);
            KeepStreetName(made);
            _pinnedRoutes.Replace(old, made);
            Mod.log.Debug($"segment rules: edge {old.Index} replaced by {made.Index}{(sameWay ? "" : " (turned)")}");
        }

        /// <summary>Takes what is stored at the junctions for the traffic the old road brought in away
        /// where the new one brings none (<see cref="JunctionCarryOver.FitEntry"/>), at the ends
        /// where the two meet the same junction.</summary>
        private void FitEntries(JoinedPart part, Entity made)
        {
            var ends = EntityManager.GetComponentData<Edge>(made);
            if (part.StartNode(EntityManager) == ends.m_Start) FitEntry(part.edge, ends.m_Start, made);
            if (part.EndNode(EntityManager) == ends.m_End) FitEntry(part.edge, ends.m_End, made);
        }

        private void FitEntry(Entity old, Entity junction, Entity made)
        {
            RouteUtils.TryGetVehiclesTo(EntityManager, old, junction, out SignalVehicles before);
            JunctionCarryOver.FitEntry(EntityManager, junction, made, before);
        }

        /// <summary>Counts the settings of the old roads that went to no new one although one was
        /// built in their place, which is then no replacement between the same two junctions and no
        /// joined road they could be told to be a part of. Not of roads that were only
        /// removed.</summary>
        private void CountBuiltOver(NativeArray<Entity> deleted, NativeArray<Entity> created)
        {
            for (int d = 0; d < deleted.Length; d++)
            {
                Entity old = deleted[d];
                if (IsToolsOwn(old) || _settled.Contains(old) || !HasRoadSettings(old) || !IsBuiltOver(old, created)) continue;
                CountRemoved(old);
                Mod.log.Info($"segment rules: settings of edge {old.Index} dropped, no new road could be told to be its replacement");
            }
        }

        /// <summary>Whether a new road runs along the old one, or leaves a junction of its the same
        /// way: a joined road can shift on a bend.</summary>
        private bool IsBuiltOver(Entity old, NativeArray<Entity> created)
        {
            var ends = EntityManager.GetComponentData<Edge>(old);
            var curve = EntityManager.GetComponentData<Curve>(old).m_Bezier;
            for (int c = 0; c < created.Length; c++)
            {
                if (IsToolsNew(created[c])) continue;
                var to = EntityManager.GetComponentData<Edge>(created[c]);
                var over = EntityManager.GetComponentData<Curve>(created[c]).m_Bezier;
                if (LiesOn(over, curve, out _) || LeavesAlike(ends.m_Start, curve, atStart: true, to, over) || LeavesAlike(ends.m_End, curve, atStart: false, to, over)) return true;
            }
            return false;
        }

        private static bool LeavesAlike(Entity junction, Bezier4x3 curve, bool atStart, Edge to, Bezier4x3 over)
        {
            bool overStarts = to.m_Start == junction;
            if (!overStarts && to.m_End != junction) return false;
            float dot = math.dot(Heading(curve, atStart), Heading(over, overStarts));
            return (atStart == overStarts ? dot : -dot) > kSameHeading;
        }

        /// <summary>Hands the settings of the roads that were joined into
        /// <paramref name="joined"/> over to it, if it is a joined road. The old roads need not
        /// lie on its curve, which can shift on a bend.</summary>
        private void CarryOverJoin(NativeArray<Entity> deleted, Entity joined)
        {
            var ends = EntityManager.GetComponentData<Edge>(joined);
            JoinedPart first = FindJoinedPart(EntityManager, deleted, joined, ends.m_Start, atStart: true, node => EntityManager.HasComponent<Deleted>(node), anyType: true);
            JoinedPart last = FindJoinedPart(EntityManager, deleted, joined, ends.m_End, atStart: false, node => EntityManager.HasComponent<Deleted>(node), anyType: true);
            if (!first.Exists && !last.Exists) return;

            // Not whole when one end of the new road was built just now: then there is a part
            // that did not have the rule.
            bool isWhole = CollectParts(deleted, first, last, joined);

            for (int i = 0; i < _parts.Count; i++)
            {
                CarryOverPart(_parts[i], joined);
                if (IsOtherType(_parts[i], joined)) FitEntries(_parts[i], joined);
                _pinnedRoutes.Replace(_parts[i].edge, joined);
                _settled.Add(_parts[i].edge);
            }
            for (int i = 0; i < _parts.Count; i++)
            {
                CountDissolved(_parts[i].StartNode(EntityManager));
                CountDissolved(_parts[i].EndNode(EntityManager));
            }
            KeepSharedRules(isWhole, joined);
            KeepStreetName(joined);
            Mod.log.Debug($"segment rules: edges {first.edge.Index}{(first.turned ? " (turned)" : "")} and {last.edge.Index}{(last.turned ? " (turned)" : "")} joined into {joined.Index}, parts: {_parts.Count}, whole: {isWhole}");
        }

        /// <summary>Counts what is stored at a node that went when its two roads were joined, once,
        /// and not where a tool of TLM's has seen to it.</summary>
        private void CountDissolved(Entity node)
        {
            if (EntityManager.HasComponent<Deleted>(node) && !_taken.Contains(node) && _settled.Add(node))
                JunctionCarryOver.CountRemoved(EntityManager, node);
        }

        /// <summary>Whether the game made the old road into one of another type when it joined or
        /// replaced it. What is set for its lanes and lines, or drawn on it, does not go over
        /// then. Never without a new road.</summary>
        private bool IsOtherType(JoinedPart part, Entity made)
            => made != Entity.Null && EntityManager.GetComponentData<PrefabRef>(part.edge).m_Prefab != EntityManager.GetComponentData<PrefabRef>(made).m_Prefab;

        /// <summary>Whether <paramref name="road"/> is a piece of <paramref name="old"/>: the same
        /// type, on its curve. <paramref name="sameWay"/> is false for one drawn the other way.</summary>
        internal static bool IsPiece(EntityManager em, Entity old, Entity road, out bool sameWay)
        {
            sameWay = false;
            if (em.GetComponentData<PrefabRef>(road).m_Prefab != em.GetComponentData<PrefabRef>(old).m_Prefab) return false;
            var oldCurve = em.GetComponentData<Curve>(old).m_Bezier;
            var curve = em.GetComponentData<Curve>(road).m_Bezier;
            if (!LiesOn(oldCurve, curve, out float t)) return false;
            sameWay = math.dot(MathUtils.Tangent(oldCurve, t).xz, curve.d.xz - curve.a.xz) > 0f;
            return true;
        }

        /// <summary>Whether <paramref name="piece"/>, which lies on <paramref name="old"/>, is a
        /// piece of another deleted road: it meets an end junction of that one and none of
        /// <paramref name="old"/>. Of two roads split where they cross at a small angle, a short
        /// piece lies close enough to both.</summary>
        private bool IsPieceOfAnother(NativeArray<Entity> deleted, Entity old, Entity piece)
        {
            if (deleted.Length < 2 || MeetsEndOf(old, piece)) return false;
            for (int d = 0; d < deleted.Length; d++)
                if (deleted[d] != old && MeetsEndOf(deleted[d], piece) && IsPiece(EntityManager, deleted[d], piece, out _)) return true;
            return false;
        }

        private bool MeetsEndOf(Entity old, Entity piece)
        {
            var ends = EntityManager.GetComponentData<Edge>(old);
            return RouteUtils.Touches(EntityManager, piece, ends.m_Start) || RouteUtils.Touches(EntityManager, piece, ends.m_End);
        }

        /// <summary>The one of the <paramref name="deleted"/> roads that <paramref name="joined"/>
        /// replaces at its start or end, which is at <paramref name="junction"/>: same type, same
        /// junction and heading there, whichever way it was drawn, and its other node gone too
        /// (<paramref name="isGone"/>). With <paramref name="anyType"/> also one of another type,
        /// which the game replaced and joined in one change. None when there is none. Shared with
        /// CrosswalkPaintSystem, which asks for the roads of a preview.</summary>
        internal static JoinedPart FindJoinedPart(EntityManager em, NativeArray<Entity> deleted, Entity joined, Entity junction, bool atStart, Func<Entity, bool> isGone, bool anyType = false)
        {
            var curve = em.GetComponentData<Curve>(joined).m_Bezier;
            Entity prefab = em.GetComponentData<PrefabRef>(joined).m_Prefab;
            float2 heading = Heading(curve, atStart);
            JoinedPart best = default;
            float bestDot = kSameHeading;
            for (int d = 0; d < deleted.Length; d++)
            {
                var oldEnds = em.GetComponentData<Edge>(deleted[d]);
                bool sameWay = (atStart ? oldEnds.m_Start : oldEnds.m_End) == junction;
                if (!sameWay && (atStart ? oldEnds.m_End : oldEnds.m_Start) != junction) continue;
                var part = new JoinedPart(deleted[d], turned: !sameWay);
                if (!isGone(atStart ? part.EndNode(em) : part.StartNode(em))) continue;
                if (!anyType && em.GetComponentData<PrefabRef>(part.edge).m_Prefab != prefab) continue;
                var oldCurve = part.Curve(em);
                // A piece of the old road, not a longer one: carried over as a split.
                if (LiesOn(oldCurve, curve, out _)) continue;
                float dot = math.dot(heading, Heading(oldCurve, atStart));
                if (dot <= bestDot) continue;
                bestDot = dot;
                best = part;
            }
            return best;
        }

        /// <summary>Fills <see cref="_parts"/> with the old roads of the joined one. True when
        /// they make up all of it. The game can dissolve several needless nodes in a row at once
        /// (a road that touched them was removed); the roads between those nodes lie on the
        /// joined road.</summary>
        private bool CollectParts(NativeArray<Entity> deleted, JoinedPart first, JoinedPart last, Entity joined)
        {
            _parts.Clear();
            if (first.Exists) _parts.Add(first);
            bool isWhole = false;
            if (first.Exists && last.Exists)
            {
                Entity to = last.StartNode(EntityManager);
                Entity node = first.EndNode(EntityManager);
                while (node != to)
                {
                    JoinedPart next = FindMiddlePart(deleted, node, last, joined);
                    if (!next.Exists) break;
                    _parts.Add(next);
                    node = next.EndNode(EntityManager);
                }
                isWhole = node == to;
            }
            if (last.Exists) _parts.Add(last);
            return isWhole;
        }

        /// <summary>The deleted road that went on from <paramref name="node"/> along the joined
        /// road, or none.</summary>
        private JoinedPart FindMiddlePart(NativeArray<Entity> deleted, Entity node, JoinedPart last, Entity joined)
        {
            var curve = EntityManager.GetComponentData<Curve>(joined).m_Bezier;
            for (int d = 0; d < deleted.Length; d++)
            {
                var ends = EntityManager.GetComponentData<Edge>(deleted[d]);
                if ((ends.m_Start != node && ends.m_End != node) || deleted[d] == last.edge || IsPart(deleted[d])) continue;
                var part = new JoinedPart(deleted[d], turned: ends.m_End == node);
                if (!EntityManager.HasComponent<Deleted>(part.EndNode(EntityManager))) continue;
                if (LiesOn(curve, part.Curve(EntityManager), out _)) return part;
            }
            return default;
        }

        private bool IsPart(Entity edge)
        {
            for (int i = 0; i < _parts.Count; i++)
                if (_parts[i].edge == edge) return true;
            return false;
        }

        private static float2 Heading(Bezier4x3 curve, bool atStart)
            => math.normalizesafe((atStart ? MathUtils.StartTangent(curve) : MathUtils.EndTangent(curve)).xz);

        /// <summary>The far junction's settings and what was drawn on one of the old roads; what the
        /// joined road did not get of that is counted.</summary>
        private void CarryOverPart(JoinedPart part, Entity joined)
        {
            JunctionCarryOver.Carry(EntityManager, part.edge, joined, sameWay: !part.turned);
            if (IsOtherType(part, joined))
            {
                CountNotDrawn(part.edge, 0, 0);
                return;
            }
            int dots = MarkingRoadDrawing.CountMovedDots(EntityManager, joined);
            int drawn = MarkingRoadDrawing.CarryOver(EntityManager, part.edge, joined, sameWay: !part.turned, join: true);
            CountNotDrawn(part.edge, drawn, MarkingRoadDrawing.CountMovedDots(EntityManager, joined) - dots);
            // The record of the lane layout drawn lines belong to. The joined road's own, also
            // when only one of the roads had it or nothing is drawn any more, as on a road whose
            // lines were removed one by one.
            if (EntityManager.HasComponent<MarkingRoadSettings>(part.edge)) MarkingEdgeLines.EnsureLayout(EntityManager, joined);
        }

        /// <summary>The name of the old roads' street, first of one that ran the joined road's
        /// way. Not of one of another type: whether the new road belongs to the same street is then
        /// the game's to say (AggregateSystem).</summary>
        private void KeepStreetName(Entity joined)
        {
            for (int turned = 0; turned < 2; turned++)
            {
                for (int i = 0; i < _parts.Count; i++)
                {
                    if (_parts[i].turned != (turned == 1) || IsOtherType(_parts[i], joined)) continue;
                    string street = StreetNames.Get(EntityManager, _nameSystem, _parts[i].edge);
                    if (street == null) continue;
                    StreetNames.Keep(joined, street);
                    return;
                }
            }
        }

        /// <summary>Gives the joined road the rules all its old roads had, and counts the others
        /// as dropped; every rule is when the old roads do not make up the whole road.</summary>
        private void KeepSharedRules(bool isWhole, Entity joined)
        {
            KeepShared<SpeedLimit>(isWhole, joined,
                (a, b) => a.lane == b.lane && a.speed == b.speed && a.signature == b.signature,
                a => a.lane == SpeedLimit.kWholeRoad ? DroppedKind.SpeedLimit : DroppedKind.LaneSpeedLimit,
                (ref SpeedLimit a, bool _) => a.lane == SpeedLimit.kWholeRoad || TurnLane(ref a.lane, ref a.signature));
            KeepShared<VehicleRestriction>(isWhole, joined,
                (a, b) => a.lane == b.lane && a.banned == b.banned && a.discouraged == b.discouraged && a.signature == b.signature && a.privateStreet == b.privateStreet,
                a => a.lane == VehicleRestriction.kWholeRoad ? DroppedKind.PrivateStreet : DroppedKind.VehicleRestriction,
                (ref VehicleRestriction a, bool _) => a.lane == VehicleRestriction.kWholeRoad || TurnLane(ref a.lane, ref a.signature));
            KeepShared<MarkingEdgeLine>(isWhole, joined,
                (a, b) => math.abs(a.lateralM - b.lateralM) < MarkingEdgeLine.kMatchM
                          && MarkingEdgeLine.SamePaint(a.mode, a.style, a.look, b.mode, b.style, b.look) && a.signature == b.signature,
                a => DroppedKind.RoadLine,
                (ref MarkingEdgeLine a, bool _) =>
                {
                    if (_lanes.Count == 0 || a.signature != _layoutBefore) return false;
                    a.lateralM = -a.lateralM;
                    a.signature = _layoutAfter;
                    return true;
                });

            KeepShared<RoadDressing>(isWhole, joined,
                (a, b) => a.Same(b),
                a => RoadDressingUtils.DroppedAs(a.kind),
                (ref RoadDressing a, bool turned) =>
                {
                    if (turned) a = RoadDressingUtils.Turned(a);
                    return true;
                },
                // DressedPillarSystem hands these over, and counts them.
                a => a.kind == RoadDressingKind.Pillar);

            // Each side of a parking ban counts on its own.
            RoadSides shared = isWhole ? RoadSides.Both : RoadSides.None;
            for (int i = 0; i < _parts.Count; i++) shared &= BannedSides(_parts[i]);
            if (shared != RoadSides.None && !EntityManager.HasComponent<ParkingBan>(joined))
                EntityManager.AddComponentData(joined, new ParkingBan { sides = shared });
            for (int i = 0; i < _parts.Count; i++)
                DroppedSettings.Add(DroppedKind.ParkingBan, math.countbits((uint)(BannedSides(_parts[i]) & ~shared)));

            // The switch that hides all of the game's lines on the road: those of its type.
            int hidden = 0;
            bool sameType = true;
            for (int i = 0; i < _parts.Count; i++)
            {
                if (MarkingEdgeLines.IsHiddenWhole(EntityManager, _parts[i].edge)) hidden++;
                sameType &= !IsOtherType(_parts[i], joined);
            }
            if (!isWhole || !sameType || hidden < _parts.Count)
                DroppedSettings.Add(DroppedKind.RoadLine, hidden);
            else if (!EntityManager.HasComponent<MarkingOverride>(joined))
                EntityManager.AddComponentData(joined, EntityManager.GetComponentData<MarkingOverride>(_parts[0].edge));
        }

        /// <summary>Changes a rule of a turned road, or of one of another type, to what it is on the
        /// joined road; false when it names a lane without a counterpart there.</summary>
        private delegate bool Turn<T>(ref T rule, bool turned);

        /// <param name="skip">Rules another system hands over; null for none.</param>
        private void KeepShared<T>(bool isWhole, Entity joined, Func<T, T, bool> same, Func<T, DroppedKind> kind, Turn<T> turn, Func<T, bool> skip = null)
            where T : unmanaged, IBufferElementData
        {
            var rules = new List<List<T>>();
            for (int i = 0; i < _parts.Count; i++) rules.Add(ReadRules(_parts[i], joined, kind, turn, skip));
            var kept = new List<T>();
            for (int i = 0; i < rules.Count; i++)
            {
                for (int k = 0; k < rules[i].Count; k++)
                {
                    T rule = rules[i][k];
                    if (!isWhole || !AllHave(rules, rule, same)) DroppedSettings.Add(kind(rule));
                    else if (i == 0) kept.Add(rule);
                }
            }
            if (kept.Count == 0 || EntityManager.HasBuffer<T>(joined)) return;
            var target = EntityManager.AddBuffer<T>(joined);
            for (int i = 0; i < kept.Count; i++) target.Add(kept[i]);
        }

        private static bool AllHave<T>(List<List<T>> rules, T rule, Func<T, T, bool> same)
        {
            for (int i = 0; i < rules.Count; i++)
                if (!rules[i].Exists(other => same(rule, other))) return false;
            return true;
        }

        /// <summary>The rules of an old road as they are on the joined road. One that cannot be
        /// told there is counted as dropped.</summary>
        private List<T> ReadRules<T>(JoinedPart part, Entity joined, Func<T, DroppedKind> kind, Turn<T> turn, Func<T, bool> skip) where T : unmanaged, IBufferElementData
        {
            var rules = new List<T>();
            if (!EntityManager.HasBuffer<T>(part.edge)) return rules;
            bool otherType = IsOtherType(part, joined);
            if (part.turned || otherType)
            {
                if (otherType) _lanes.Clear();
                else part.TryMapLanes(EntityManager, joined, _lanes);
                _layoutBefore = LaneConnectorUtils.Signature(EntityManager, part.edge);
                _layoutAfter = LaneConnectorUtils.Signature(EntityManager, joined);
            }
            var source = EntityManager.GetBuffer<T>(part.edge, isReadOnly: true);
            for (int i = 0; i < source.Length; i++)
            {
                T rule = source[i];
                if (skip != null && skip(rule)) continue;
                if ((!part.turned && !otherType) || turn(ref rule, part.turned)) rules.Add(rule);
                else DroppedSettings.Add(kind(rule));
            }
            return rules;
        }

        private bool TurnLane(ref int lane, ref uint signature)
        {
            if (signature != _layoutBefore || !_lanes.TryGetValue(lane, out int turned)) return false;
            lane = turned;
            signature = _layoutAfter;
            return true;
        }

        private RoadSides BannedSides(JoinedPart part)
        {
            RoadSides sides = ParkingRestrictionUtils.Get(EntityManager, part.edge) & RoadSides.Both;
            return part.turned ? ParkingRestrictionUtils.Flip(sides) : sides;
        }

        private bool HasRoadSettings(Entity edge)
            => EntityManager.HasBuffer<SpeedLimit>(edge) || EntityManager.HasComponent<ParkingBan>(edge)
               || EntityManager.HasBuffer<VehicleRestriction>(edge) || EntityManager.HasBuffer<MarkingEdgeLine>(edge)
               || EntityManager.HasComponent<MarkingOverride>(edge) || EntityManager.HasComponent<MarkingRoadSettings>(edge)
               || EntityManager.HasBuffer<RoadDressing>(edge);

        /// <summary>Whether a road lies on an old one along its whole length;
        /// <paramref name="middle"/> is where its middle is on the old one.</summary>
        private static bool LiesOn(Bezier4x3 old, Bezier4x3 piece, out float middle)
        {
            middle = 0f;
            return IsOn(old, piece.a, out _) && IsOn(old, piece.d, out _)
                   && IsOn(old, MathUtils.Position(piece, 0.5f), out middle);
        }

        private static bool IsOn(Bezier4x3 curve, float3 point, out float t)
        {
            if (MathUtils.Distance(curve.xz, point.xz, out t) > kOnCurveDistance) return false;
            return math.abs(MathUtils.Position(curve, t).y - point.y) <= kOnCurveHeight;
        }

        private void DropStale()
        {
            using var edges = _updatedQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                int removed = SpeedLimitUtils.RemoveStale(EntityManager, edges[i]);
                DroppedSettings.Add(DroppedKind.LaneSpeedLimit, removed);
                if (removed > 0)
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: {removed} lane speed limits dropped, the road's lanes changed");
                removed = VehicleRestrictionUtils.RemoveStale(EntityManager, edges[i], out bool privateDropped);
                DroppedSettings.Add(DroppedKind.VehicleRestriction, removed);
                if (privateDropped)
                {
                    DroppedSettings.Add(DroppedKind.PrivateStreet);
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: no private street any more, the road has no lanes for cars");
                }
                if (removed > 0)
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: {removed} vehicle restrictions dropped, the road's lanes changed");
                removed = MarkingEdgeLines.RemoveStale(EntityManager, edges[i]);
                DroppedSettings.Add(DroppedKind.RoadLine, removed);
                if (removed > 0)
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: {removed} road line markings dropped, the road's lanes changed");
                int drawn = MarkingRoadDrawing.CountDrawn(EntityManager, edges[i]), dots = MarkingRoadDrawing.CountMovedDots(EntityManager, edges[i]);
                if (MarkingEdgeLines.RemoveStaleDrawn(EntityManager, edges[i]))
                {
                    DroppedSettings.Add(DroppedKind.RoadDrawing, drawn);
                    DroppedSettings.Add(DroppedKind.MovedDot, dots);
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: lines and fills drawn on the road dropped, the road's lanes changed");
                }
                // Its raised islands, once the lanes are there.
                _islandCheck.Rebuilt(edges[i]);
            }
        }
    }
}
