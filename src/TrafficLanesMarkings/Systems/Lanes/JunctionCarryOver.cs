using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the settings of the end junctions of a road that was split or joined to another.
    /// The junctions keep their entity, but what is stored there names the old road, so the name
    /// is changed to the piece, or the joined road, that now meets the junction. Called by <see cref="SegmentRuleSystem"/>, which pairs the
    /// old road with the new, before anything drops entries of roads that are gone.
    ///
    /// The pieces have the old road's type, upgrades and direction, and the game numbers lanes
    /// by the road's composition, so lane indices mean the same lanes. Where the composition
    /// differs after all (a stop that stayed on the other piece), the lane layout stored with
    /// connectors and arrows does not match and LaneConnectorUtils.RemoveStale drops them.
    /// Markings are drawn on dots that are numbered by the layout too: they are not handed over
    /// then, and <see cref="MarkingValidationSystem"/> removes and counts them in the same frame.
    /// The kerb corners of fills have no number and are always handed over.
    ///
    /// The same for two roads joined into one: each of the two far junctions kept its entity,
    /// and the joined road takes the place of the old road there. When the old road was drawn
    /// the other way, lanes and dots count from the other side of the road, so their numbers are
    /// changed first to those of the same lanes and dots on the joined road
    /// (<see cref="TurnLanes"/>, <see cref="TurnMarkings"/>). What has no counterpart there is
    /// removed and counted (<see cref="DroppedSettings"/>); a lane that loses one connector so
    /// loses all and goes back to the game's connections (<see cref="FreeLanes"/>), or it could
    /// not reach the joined road any more. Priority signs, junction rules,
    /// signal lights and approach settings are stored for the road as its drivers meet the
    /// junction, so for them the name is all that changes.
    ///
    /// Roads that go to another junction, and a road that is turned round in place, are in
    /// JunctionCarryOver.Move.cs.
    /// </summary>
    public static partial class JunctionCarryOver
    {
        /// <summary>Whether the junction has any setting that names a road.</summary>
        public static bool HasSettings(EntityManager em, Entity node)
        {
            if (!em.Exists(node) || em.HasComponent<Temp>(node) || em.HasComponent<Deleted>(node)) return false;
            return em.HasBuffer<LaneConnector>(node) || em.HasBuffer<LaneArrow>(node) || em.HasBuffer<PrioritySign>(node)
                || em.HasBuffer<JunctionRule>(node) || em.HasBuffer<TrafficLightStepLight>(node)
                || em.HasBuffer<MarkingApproach>(node) || em.HasBuffer<MarkingLine>(node)
                || em.HasBuffer<MarkingAreaVertex>(node) || em.HasBuffer<MarkingPointOffset>(node)
                || em.HasBuffer<MarkingSymbol>(node) || em.HasBuffer<TrainSignalHold>(node);
        }

        /// <summary>Hands the settings at the end junction <paramref name="piece"/> shares with
        /// <paramref name="old"/> over to it. A piece between two cuts shares none. After a split
        /// only for a piece that runs the same way as the old road. After a join the piece is the
        /// joined road, called once for each old road, with <paramref name="sameWay"/> false for
        /// one that ran the other way. The values of Junction Shape are stored on the road itself
        /// and go over in the same way. A symbol of a junction that lies on a piece which does not
        /// meet it goes to that road, but not with <paramref name="moved"/>: then
        /// <see cref="Move"/> takes it along.</summary>
        public static void Carry(EntityManager em, Entity old, Entity piece, bool sameWay = true, bool moved = false)
        {
            JunctionShapeUtils.CarryOver(em, old, piece, sameWay);
            var from = em.GetComponentData<Edge>(old);
            var to = em.GetComponentData<Edge>(piece);
            Entity start = sameWay ? from.m_Start : from.m_End;
            Entity end = sameWay ? from.m_End : from.m_Start;
            if (start == to.m_Start && HasSettings(em, start)) HandOver(em, start, old, piece, sameWay);
            if (end == to.m_End && HasSettings(em, end)) HandOver(em, end, old, piece, sameWay);
            if (moved) return;
            if (start != to.m_Start) MarkingSymbolUtils.LeaveOnRoad(em, start, old, piece, sameWay);
            if (end != to.m_End) MarkingSymbolUtils.LeaveOnRoad(em, end, old, piece, sameWay);
        }

        private static void HandOver(EntityManager em, Entity node, Entity old, Entity piece, bool sameWay)
        {
            if (sameWay)
            {
                Rename(em, node, old, piece);
                uint signature = LaneConnectorUtils.Signature(em, piece);
                RenameMarkings(em, node, old, piece, dots: signature != 0 && signature == LaneConnectorUtils.Signature(em, old));
                return;
            }
            bool mapped = LaneConnectorUtils.TryMirrorLanes(em, old, piece, s_Lanes);
            if (!mapped) Mod.log.Info($"junction settings: node {node.Index}: the lanes of edge {old.Index} have no counterpart on {piece.Index}, what names them is dropped");
            LaneLayout before = new LaneLayout(em, old), after = new LaneLayout(em, piece);
            FreeLanes(em, node, connector => !TurnConnector(ref connector, old, before, after));
            TurnLanes(em, node, old, before, after);
            Rename(em, node, old, piece);
            s_Dots.Clear();
            if (mapped) MarkingRoadDrawing.MapForTurnedEnd(em, old, piece, s_Dots);
            TurnMarkings(em, node, old);
            RenameMarkings(em, node, old, piece, dots: true);
        }

        // Numbers on the old road to numbers on the joined one, for a road that is turned.
        private static readonly Dictionary<int, int> s_Lanes = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> s_Dots = new Dictionary<int, int>();

        /// <summary>Changes the lane numbers of <paramref name="old"/> in connectors, arrows and held train signals to
        /// those of the same lanes of the road that is there now, with its lane layout. Which way
        /// an arrow points is seen by the driver and stays.</summary>
        private static void TurnLanes(EntityManager em, Entity node, Entity old, LaneLayout before, LaneLayout after)
        {
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node);
                for (int i = connectors.Length - 1; i >= 0; i--)
                {
                    var connector = connectors[i];
                    if (TurnConnector(ref connector, old, before, after))
                    {
                        connectors[i] = connector;
                        continue;
                    }
                    connectors.RemoveAt(i);
                    DroppedSettings.Add(DroppedKind.LaneConnector);
                }
                if (connectors.Length == 0) em.RemoveComponent<LaneConnector>(node);
            }
            if (em.HasBuffer<LaneArrow>(node))
            {
                var arrows = em.GetBuffer<LaneArrow>(node);
                for (int i = arrows.Length - 1; i >= 0; i--)
                {
                    var arrow = arrows[i];
                    if (arrow.edge != old || TurnLane(ref arrow.lane, ref arrow.signature, before.road, after.road))
                    {
                        arrows[i] = arrow;
                        continue;
                    }
                    arrows.RemoveAt(i);
                    DroppedSettings.Add(DroppedKind.LaneArrow);
                }
                if (arrows.Length == 0) em.RemoveComponent<LaneArrow>(node);
            }
            if (em.HasBuffer<TrainSignalHold>(node))
            {
                var holds = em.GetBuffer<TrainSignalHold>(node);
                for (int i = holds.Length - 1; i >= 0; i--)
                {
                    var hold = holds[i];
                    if (hold.edge != old || TurnLane(ref hold.lane, ref hold.signature, before.track, after.track))
                    {
                        holds[i] = hold;
                        continue;
                    }
                    holds.RemoveAt(i);
                    DroppedSettings.Add(DroppedKind.TrainSignal);
                }
                if (holds.Length == 0) em.RemoveComponent<TrainSignalHold>(node);
            }
        }

        /// <summary>False when one of its lanes on <paramref name="old"/> has no
        /// counterpart.</summary>
        private static bool TurnConnector(ref LaneConnector connector, Entity old, LaneLayout before, LaneLayout after)
        {
            uint was = before.Of(connector.kind), now = after.Of(connector.kind);
            return (connector.sourceEdge != old || TurnLane(ref connector.sourceLane, ref connector.sourceSignature, was, now))
                   && (connector.targetEdge != old || TurnLane(ref connector.targetLane, ref connector.targetSignature, was, now));
        }

        private static bool TurnLane(ref byte lane, ref uint signature, uint before, uint after)
        {
            if (signature != before || !s_Lanes.TryGetValue(lane, out int turned)) return false;
            lane = (byte)turned;
            signature = after;
            return true;
        }

        /// <summary>The same for the dots of <paramref name="old"/> that lines, fills and dot
        /// offsets of the junction are drawn from. A corner between two roads has no
        /// number.</summary>
        private static void TurnMarkings(EntityManager em, Entity node, Entity old)
        {
            MarkingSymbolUtils.Turn(em, node, old);
            var goneLines = new HashSet<int>();
            var goneAreas = new HashSet<int>();
            if (em.HasBuffer<MarkingLine>(node))
            {
                var lines = em.GetBuffer<MarkingLine>(node);
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if ((line.sourceEdge != old || TurnDot(ref line.sourceGapIndex)) && (line.targetEdge != old || TurnDot(ref line.targetGapIndex)))
                        lines[i] = line;
                    else
                        goneLines.Add(i);
                }
            }
            if (em.HasBuffer<MarkingArea>(node) && em.HasBuffer<MarkingAreaVertex>(node))
            {
                for (int a = em.GetBuffer<MarkingArea>(node, isReadOnly: true).Length - 1; a >= 0; a--)
                    if (!TurnArea(em, node, a, old)) goneAreas.Add(a);
            }
            DroppedSettings.Add(DroppedKind.RoadDrawing, MarkingTopologySystem.RemoveDrawings(em, node, goneLines, goneAreas));
            if (em.HasBuffer<MarkingPointOffset>(node))
            {
                var offsets = em.GetBuffer<MarkingPointOffset>(node);
                for (int i = offsets.Length - 1; i >= 0; i--)
                {
                    var offset = offsets[i];
                    if (offset.edge != old) continue;
                    if (TurnDot(ref offset.gapIndex))
                    {
                        // Counted towards the road's right, which is the other side now.
                        offset.offsetM = -offset.offsetM;
                        offsets[i] = offset;
                    }
                    else
                    {
                        offsets.RemoveAt(i);
                        DroppedSettings.Add(DroppedKind.MovedDot);
                    }
                }
            }
        }

        /// <summary>False when the fill has a corner on a dot without a counterpart.</summary>
        private static bool TurnArea(EntityManager em, Entity node, int areaIndex, Entity old)
        {
            var area = em.GetBuffer<MarkingArea>(node, isReadOnly: true)[areaIndex];
            var vertices = em.GetBuffer<MarkingAreaVertex>(node);
            area.GetVertexRange(vertices.Length, out int first, out int end);
            for (int v = first; v < end; v++)
            {
                var vertex = vertices[v];
                if (vertex.kind != AreaAnchorKind.LaneEndpoint || vertex.refEdgeA != old) continue;
                if (!TurnDot(ref vertex.refGap)) return false;
                vertices[v] = vertex;
            }
            return true;
        }

        private static bool TurnDot(ref int gapIndex)
        {
            if (!s_Dots.TryGetValue(gapIndex, out int turned)) return false;
            gapIndex = turned;
            return true;
        }

        private static void Rename(EntityManager em, Entity node, Entity old, Entity piece)
        {
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node);
                for (int i = 0; i < connectors.Length; i++)
                {
                    var connector = connectors[i];
                    if (connector.sourceEdge == old) connector.sourceEdge = piece;
                    if (connector.targetEdge == old) connector.targetEdge = piece;
                    connectors[i] = connector;
                }
            }
            if (em.HasBuffer<LaneArrow>(node))
            {
                var arrows = em.GetBuffer<LaneArrow>(node);
                for (int i = 0; i < arrows.Length; i++)
                {
                    var arrow = arrows[i];
                    if (arrow.edge == old) arrow.edge = piece;
                    arrows[i] = arrow;
                }
            }
            if (em.HasBuffer<PrioritySign>(node))
            {
                var signs = em.GetBuffer<PrioritySign>(node);
                for (int i = 0; i < signs.Length; i++)
                {
                    var sign = signs[i];
                    if (sign.edge == old) sign.edge = piece;
                    signs[i] = sign;
                }
            }
            if (em.HasBuffer<JunctionRule>(node))
            {
                var rules = em.GetBuffer<JunctionRule>(node);
                for (int i = 0; i < rules.Length; i++)
                {
                    var rule = rules[i];
                    if (rule.edge == old) rule.edge = piece;
                    rules[i] = rule;
                }
            }
            if (em.HasBuffer<TrainSignalHold>(node))
            {
                var holds = em.GetBuffer<TrainSignalHold>(node);
                for (int i = 0; i < holds.Length; i++)
                {
                    var hold = holds[i];
                    if (hold.edge == old) hold.edge = piece;
                    holds[i] = hold;
                }
            }
            if (em.HasBuffer<TrafficLightStepLight>(node))
            {
                var lights = em.GetBuffer<TrafficLightStepLight>(node);
                for (int i = 0; i < lights.Length; i++)
                {
                    var light = lights[i];
                    if (light.edge == old) light.edge = piece;
                    lights[i] = light;
                }
            }
            if (em.HasBuffer<MarkingApproach>(node))
            {
                var approaches = em.GetBuffer<MarkingApproach>(node);
                for (int i = 0; i < approaches.Length; i++)
                {
                    var approach = approaches[i];
                    if (approach.edge == old) approach.edge = piece;
                    approaches[i] = approach;
                }
            }
        }

        /// <summary>Lines, fills and dot offsets; without <paramref name="dots"/> only the kerb
        /// corners of fills. The marking systems (Modification1) have already run this frame. They
        /// work the junction out again in the next frame, because its lines changed and the state
        /// of its areas is reset here. What still names the old road after this is removed by
        /// <see cref="MarkingValidationSystem"/>, later in this phase.</summary>
        private static void RenameMarkings(EntityManager em, Entity node, Entity old, Entity piece, bool dots)
        {
            // Named by their place, not by a dot.
            MarkingSymbolUtils.Rename(em, node, old, piece);
            if (dots && em.HasBuffer<MarkingLine>(node))
            {
                var lines = em.GetBuffer<MarkingLine>(node);
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.sourceEdge == old) line.sourceEdge = piece;
                    if (line.targetEdge == old) line.targetEdge = piece;
                    lines[i] = line;
                }
            }
            if (dots && em.HasBuffer<MarkingPointOffset>(node))
            {
                var offsets = em.GetBuffer<MarkingPointOffset>(node);
                for (int i = 0; i < offsets.Length; i++)
                {
                    var offset = offsets[i];
                    if (offset.edge == old) offset.edge = piece;
                    offsets[i] = offset;
                }
            }
            if (em.HasBuffer<MarkingAreaVertex>(node))
            {
                var vertices = em.GetBuffer<MarkingAreaVertex>(node);
                for (int i = 0; i < vertices.Length; i++)
                {
                    var vertex = vertices[i];
                    if (vertex.refEdgeA != old && vertex.refEdgeB != old) continue;
                    if (!dots && vertex.kind != AreaAnchorKind.NodeCorner) continue;
                    if (vertex.refEdgeA == old) vertex.refEdgeA = piece;
                    if (vertex.refEdgeB == old) vertex.refEdgeB = piece;
                    // A corner's two roads are kept in the order the extractor names them.
                    if (vertex.refEdgeB != Entity.Null && vertex.refEdgeA.Index > vertex.refEdgeB.Index)
                        (vertex.refEdgeA, vertex.refEdgeB) = (vertex.refEdgeB, vertex.refEdgeA);
                    vertices[i] = vertex;
                }
                if (em.HasComponent<MarkingAreaTopologyState>(node))
                    em.SetComponentData(node, new MarkingAreaTopologyState { combinedHash = 0 });
            }
        }
    }
}
