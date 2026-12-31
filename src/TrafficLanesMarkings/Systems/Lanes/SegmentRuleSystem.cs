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
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the rules stored on edges (<see cref="SpeedLimit"/>, <see cref="ParkingBan"/>,
    /// <see cref="VehicleRestriction"/>) in step with the roads.
    ///
    /// Split: when a road is cut by a new junction, the game deletes the edge and creates two
    /// new ones, copying the components it knows (GenerateEdgesSystem.SplitEdge) and nothing
    /// of a mod's. The deleted edge and its pieces exist together for this one frame, so the
    /// rules are copied here: to every new edge of the same road type that lies on the
    /// deleted edge's curve. The settings stored at the two end junctions, which name the
    /// deleted edge, are handed over to the piece that meets the junction
    /// (<see cref="JunctionCarryOver"/>).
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
    /// Street names: a street the player named that loses its roads to a split or a join passes
    /// its name on to the street of the new road (<see cref="StreetNames"/>).
    ///
    /// Upgrade: an edge keeps its entity when the road is replaced by another type, so a
    /// whole-road rule stays; rules for single lanes are dropped when the lane layout changed.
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

        // The old roads of the join being worked on, from the start of the joined road to its
        // end.
        private readonly List<JoinedPart> _parts = new List<JoinedPart>();
        // For the one of them that is turned and being read: its lanes on the joined road (empty
        // when they have no counterpart there), and the lane layouts of the two.
        private readonly Dictionary<int, int> _lanes = new Dictionary<int, int>();
        private uint _layoutBefore;
        private uint _layoutAfter;

        protected override void OnCreate()
        {
            base.OnCreate();
            _nameSystem = World.GetOrCreateSystemManaged<NameSystem>();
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
            if (!_deletedQuery.IsEmptyIgnoreFilter && !_createdQuery.IsEmptyIgnoreFilter) CarryOver();
            if (!_updatedQuery.IsEmptyIgnoreFilter) DropStale();
        }

        private void CarryOver()
        {
            using var deleted = _deletedQuery.ToEntityArray(Allocator.Temp);
            using var created = _createdQuery.ToEntityArray(Allocator.Temp);
            for (int d = 0; d < deleted.Length; d++)
            {
                Entity old = deleted[d];
                var ends = EntityManager.GetComponentData<Edge>(old);
                bool atJunctions = JunctionCarryOver.HasSettings(EntityManager, ends.m_Start) || JunctionCarryOver.HasSettings(EntityManager, ends.m_End);
                string street = StreetNames.Get(EntityManager, _nameSystem, old);
                if (!atJunctions && !HasRoadSettings(old) && street == null) continue;
                Entity prefab = EntityManager.GetComponentData<PrefabRef>(old).m_Prefab;
                var oldCurve = EntityManager.GetComponentData<Curve>(old).m_Bezier;
                int drawn = MarkingRoadDrawing.CountDrawn(EntityManager, old);
                bool split = false;

                for (int c = 0; c < created.Length; c++)
                {
                    Entity piece = created[c];
                    if (EntityManager.GetComponentData<PrefabRef>(piece).m_Prefab != prefab) continue;
                    var curve = EntityManager.GetComponentData<Curve>(piece).m_Bezier;
                    if (!LiesOn(oldCurve, curve, out float t)) continue;

                    // Lane indices describe the road as seen along the edge, so they only
                    // carry over to a piece that runs the same way.
                    bool sameWay = math.dot(MathUtils.Tangent(oldCurve, t).xz, curve.d.xz - curve.a.xz) > 0f;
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
                    // Lane indices again: only to a piece that runs the same way. Its lanes
                    // are new, so they reach path-finding with the restriction this frame.
                    if (sameWay && EntityManager.HasBuffer<VehicleRestriction>(old) && !EntityManager.HasBuffer<VehicleRestriction>(piece))
                    {
                        _restrictionScratch.Clear();
                        var source = EntityManager.GetBuffer<VehicleRestriction>(old, isReadOnly: true);
                        for (int i = 0; i < source.Length; i++) _restrictionScratch.Add(source[i]);
                        var target = EntityManager.AddBuffer<VehicleRestriction>(piece);
                        for (int i = 0; i < _restrictionScratch.Count; i++) target.Add(_restrictionScratch[i]);
                    }
                    // The road's settings for the game's lines, and what was drawn on it
                    // (marking editor).
                    drawn -= MarkingEdgeLines.CarryOver(EntityManager, old, piece, sameWay);
                    if (atJunctions && sameWay) JunctionCarryOver.Carry(EntityManager, old, piece);
                    StreetNames.Keep(piece, street);
                    split = true;
                    Mod.log.Debug($"segment rules: carried from edge {old.Index} to its piece {piece.Index}");
                }
                // Lines and fills across a cut are on no piece.
                if (split) DroppedSettings.Add(DroppedKind.RoadDrawing, drawn);
            }
            for (int c = 0; c < created.Length; c++) CarryOverJoin(deleted, created[c]);
        }

        /// <summary>Hands the settings of the roads that were joined into
        /// <paramref name="joined"/> over to it, if it is a joined road. The old roads need not
        /// lie on its curve, which can shift on a bend.</summary>
        private void CarryOverJoin(NativeArray<Entity> deleted, Entity joined)
        {
            JoinedPart first = FindJoinedPart(deleted, joined, atStart: true);
            JoinedPart last = FindJoinedPart(deleted, joined, atStart: false);
            if (!first.Exists && !last.Exists) return;

            // Not whole when one end of the new road was built just now: then there is a part
            // that did not have the rule.
            bool isWhole = CollectParts(deleted, first, last, joined);

            int drawn = 0;
            for (int i = 0; i < _parts.Count; i++) drawn += CarryOverPart(_parts[i], joined);
            DroppedSettings.Add(DroppedKind.RoadDrawing, drawn);
            KeepSharedRules(isWhole, joined);
            KeepStreetName(joined);
            Mod.log.Debug($"segment rules: edges {first.edge.Index}{(first.turned ? " (turned)" : "")} and {last.edge.Index}{(last.turned ? " (turned)" : "")} joined into {joined.Index}, parts: {_parts.Count}, whole: {isWhole}");
        }

        /// <summary>The deleted road that <paramref name="joined"/> replaces at its start or
        /// end: same type, same junction and heading there, whichever way it was drawn, and its
        /// other node gone too. None when there is none.</summary>
        private JoinedPart FindJoinedPart(NativeArray<Entity> deleted, Entity joined, bool atStart)
        {
            var ends = EntityManager.GetComponentData<Edge>(joined);
            var curve = EntityManager.GetComponentData<Curve>(joined).m_Bezier;
            Entity junction = atStart ? ends.m_Start : ends.m_End;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(joined).m_Prefab;
            float2 heading = Heading(curve, atStart);
            JoinedPart best = default;
            float bestDot = kSameHeading;
            for (int d = 0; d < deleted.Length; d++)
            {
                var oldEnds = EntityManager.GetComponentData<Edge>(deleted[d]);
                bool sameWay = (atStart ? oldEnds.m_Start : oldEnds.m_End) == junction;
                if (!sameWay && (atStart ? oldEnds.m_End : oldEnds.m_Start) != junction) continue;
                var part = new JoinedPart(deleted[d], turned: !sameWay);
                if (!EntityManager.HasComponent<Deleted>(atStart ? part.EndNode(EntityManager) : part.StartNode(EntityManager))) continue;
                if (EntityManager.GetComponentData<PrefabRef>(part.edge).m_Prefab != prefab) continue;
                var oldCurve = part.Curve(EntityManager);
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
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(joined).m_Prefab;
            for (int d = 0; d < deleted.Length; d++)
            {
                var ends = EntityManager.GetComponentData<Edge>(deleted[d]);
                if ((ends.m_Start != node && ends.m_End != node) || deleted[d] == last.edge || IsPart(deleted[d])) continue;
                var part = new JoinedPart(deleted[d], turned: ends.m_End == node);
                if (!EntityManager.HasComponent<Deleted>(part.EndNode(EntityManager))) continue;
                if (EntityManager.GetComponentData<PrefabRef>(part.edge).m_Prefab != prefab) continue;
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

        /// <summary>The far junction's settings and what was drawn on one of the old roads.
        /// Returns how many of its lines and fills the joined road did not get.</summary>
        private int CarryOverPart(JoinedPart part, Entity joined)
        {
            JunctionCarryOver.Carry(EntityManager, part.edge, joined, sameWay: !part.turned);
            int dropped = MarkingRoadDrawing.CountDrawn(EntityManager, part.edge)
                          - MarkingRoadDrawing.CarryOver(EntityManager, part.edge, joined, sameWay: !part.turned, join: true);
            // The record of the lane layout drawn lines belong to. The joined road's own, also
            // when only one of the roads had it or nothing is drawn any more, as on a road whose
            // lines were removed one by one.
            if (EntityManager.HasComponent<MarkingRoadSettings>(part.edge)) MarkingEdgeLines.EnsureLayout(EntityManager, joined);
            return dropped;
        }

        /// <summary>The name of the old roads' street, first of one that ran the joined road's
        /// way.</summary>
        private void KeepStreetName(Entity joined)
        {
            for (int turned = 0; turned < 2; turned++)
            {
                for (int i = 0; i < _parts.Count; i++)
                {
                    if (_parts[i].turned != (turned == 1)) continue;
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
                (ref SpeedLimit a) => a.lane == SpeedLimit.kWholeRoad || TurnLane(ref a.lane, ref a.signature));
            KeepShared<VehicleRestriction>(isWhole, joined,
                (a, b) => a.lane == b.lane && a.banned == b.banned && a.signature == b.signature,
                a => DroppedKind.VehicleRestriction,
                (ref VehicleRestriction a) => TurnLane(ref a.lane, ref a.signature));
            KeepShared<MarkingEdgeLine>(isWhole, joined,
                (a, b) => math.abs(a.lateralM - b.lateralM) < MarkingEdgeLine.kMatchM && a.mode == b.mode
                          && (a.mode != MarkingEdgeLineMode.Restyled || a.style == b.style) && a.signature == b.signature,
                a => DroppedKind.RoadLine,
                (ref MarkingEdgeLine a) =>
                {
                    if (_lanes.Count == 0 || a.signature != _layoutBefore) return false;
                    a.lateralM = -a.lateralM;
                    a.signature = _layoutAfter;
                    return true;
                });

            // Each side of a parking ban counts on its own.
            RoadSides shared = isWhole ? RoadSides.Both : RoadSides.None;
            for (int i = 0; i < _parts.Count; i++) shared &= BannedSides(_parts[i]);
            if (shared != RoadSides.None && !EntityManager.HasComponent<ParkingBan>(joined))
                EntityManager.AddComponentData(joined, new ParkingBan { sides = shared });
            for (int i = 0; i < _parts.Count; i++)
                DroppedSettings.Add(DroppedKind.ParkingBan, math.countbits((uint)(BannedSides(_parts[i]) & ~shared)));

            // The switch that hides all of the game's lines on the road.
            int hidden = 0;
            for (int i = 0; i < _parts.Count; i++)
                if (MarkingEdgeLines.IsHiddenWhole(EntityManager, _parts[i].edge)) hidden++;
            if (!isWhole || hidden < _parts.Count)
                DroppedSettings.Add(DroppedKind.RoadLine, hidden);
            else if (!EntityManager.HasComponent<MarkingOverride>(joined))
                EntityManager.AddComponentData(joined, EntityManager.GetComponentData<MarkingOverride>(_parts[0].edge));
        }

        /// <summary>Changes a rule of a turned road to what it is on the joined road; false when
        /// it names a lane without a counterpart there.</summary>
        private delegate bool Turn<T>(ref T rule);

        private void KeepShared<T>(bool isWhole, Entity joined, Func<T, T, bool> same, Func<T, DroppedKind> kind, Turn<T> turn)
            where T : unmanaged, IBufferElementData
        {
            var rules = new List<List<T>>();
            for (int i = 0; i < _parts.Count; i++) rules.Add(ReadRules(_parts[i], joined, kind, turn));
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
        private List<T> ReadRules<T>(JoinedPart part, Entity joined, Func<T, DroppedKind> kind, Turn<T> turn) where T : unmanaged, IBufferElementData
        {
            var rules = new List<T>();
            if (!EntityManager.HasBuffer<T>(part.edge)) return rules;
            if (part.turned)
            {
                part.TryMapLanes(EntityManager, joined, _lanes);
                _layoutBefore = LaneConnectorUtils.Signature(EntityManager, part.edge);
                _layoutAfter = LaneConnectorUtils.Signature(EntityManager, joined);
            }
            var source = EntityManager.GetBuffer<T>(part.edge, isReadOnly: true);
            for (int i = 0; i < source.Length; i++)
            {
                T rule = source[i];
                if (!part.turned || turn(ref rule)) rules.Add(rule);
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
               || EntityManager.HasComponent<MarkingOverride>(edge) || EntityManager.HasComponent<MarkingRoadSettings>(edge);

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
                removed = VehicleRestrictionUtils.RemoveStale(EntityManager, edges[i]);
                DroppedSettings.Add(DroppedKind.VehicleRestriction, removed);
                if (removed > 0)
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: {removed} vehicle restrictions dropped, the road's lanes changed");
                removed = MarkingEdgeLines.RemoveStale(EntityManager, edges[i]);
                DroppedSettings.Add(DroppedKind.RoadLine, removed);
                if (removed > 0)
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: {removed} road line markings dropped, the road's lanes changed");
                int drawn = MarkingRoadDrawing.CountDrawn(EntityManager, edges[i]);
                if (MarkingEdgeLines.RemoveStaleDrawn(EntityManager, edges[i]))
                {
                    DroppedSettings.Add(DroppedKind.RoadDrawing, drawn);
                    Mod.log.Info($"segment rules: edge {edges[i].Index}: lines and fills drawn on the road dropped, the road's lanes changed");
                }
            }
        }
    }
}
