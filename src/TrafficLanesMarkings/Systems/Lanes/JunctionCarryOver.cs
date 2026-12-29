using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the settings of a split road's two end junctions. The junctions keep their entity,
    /// but what is stored there names the road that was cut, so the name is changed to the piece
    /// that now meets the junction. Called by <see cref="SegmentRuleSystem"/>, which pairs the
    /// old road with its pieces, before anything drops entries of roads that are gone.
    ///
    /// The pieces have the old road's type, upgrades and direction, and the game numbers lanes
    /// by the road's composition, so lane indices mean the same lanes. Where the composition
    /// differs after all (a stop that stayed on the other piece), the lane layout stored with
    /// connectors and arrows does not match and LaneConnectorUtils.RemoveStale drops them;
    /// markings, whose dots are numbered by the layout too, keep the old name then.
    /// </summary>
    public static class JunctionCarryOver
    {
        /// <summary>Whether the junction has any setting that names a road.</summary>
        public static bool HasSettings(EntityManager em, Entity node)
        {
            if (!em.Exists(node) || em.HasComponent<Temp>(node) || em.HasComponent<Deleted>(node)) return false;
            return em.HasBuffer<LaneConnector>(node) || em.HasBuffer<LaneArrow>(node) || em.HasBuffer<PrioritySign>(node)
                || em.HasBuffer<JunctionRule>(node) || em.HasBuffer<TrafficLightStepLight>(node)
                || em.HasBuffer<MarkingApproach>(node) || em.HasBuffer<MarkingLine>(node)
                || em.HasBuffer<MarkingAreaVertex>(node) || em.HasBuffer<MarkingPointOffset>(node);
        }

        /// <summary>Hands the settings at the end junction <paramref name="piece"/> shares with
        /// <paramref name="old"/> over to it. A piece between two cuts shares none. Only for a
        /// piece that runs the same way as the old road.</summary>
        public static void Carry(EntityManager em, Entity old, Entity piece)
        {
            var from = em.GetComponentData<Edge>(old);
            var to = em.GetComponentData<Edge>(piece);
            if (from.m_Start == to.m_Start && HasSettings(em, from.m_Start)) Rename(em, from.m_Start, old, piece);
            if (from.m_End == to.m_End && HasSettings(em, from.m_End)) Rename(em, from.m_End, old, piece);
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
            uint signature = LaneConnectorUtils.Signature(em, piece);
            if (signature != 0 && signature == LaneConnectorUtils.Signature(em, old)) RenameMarkings(em, node, old, piece);
        }

        /// <summary>The marking systems (Modification1) have already run this frame. They drop
        /// nothing when a road is gone, and work the junction out again in the next frame,
        /// because its lines changed and the state of its areas is reset here.</summary>
        private static void RenameMarkings(EntityManager em, Entity node, Entity old, Entity piece)
        {
            if (em.HasBuffer<MarkingLine>(node))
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
            if (em.HasBuffer<MarkingPointOffset>(node))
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
