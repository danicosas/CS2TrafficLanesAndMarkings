using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Junction Shape: lining roads up. The actions are those of Node Controller for this game:
    /// "Align segment ends" (<see cref="LineUp"/>), "Make straight" (<see cref="Square"/>), and the
    /// three that shift a road through the nodes in the middle of it, "Shift by nearby", "Shift by
    /// intersections" and "Shift between intersections" (<see cref="ShiftAlong"/>). All of them only
    /// set the values the player could type as well. Main thread only.
    /// </summary>
    public static class JunctionAlignUtils
    {
        // Corners that sit back this much differently, in metres, make a slanted end.
        private const float kSlanted = 0.1f;

        /// <summary>One way along a road, away from the node it began at.</summary>
        private sealed class Way
        {
            public readonly List<Entity> nodes = new List<Entity>();
            public readonly List<Entity> edges = new List<Entity>();
        }

        /// <summary>Shifts a road end sideways until its left or right edge, seen from the
        /// junction, is in line with the edge of <paramref name="target"/> across the junction.
        /// With Entity.Null as the target it is lined up with the other end of its own
        /// road.</summary>
        public static RoadEndChange LineUp(EntityManager em, Entity node, Entity road, Entity target, bool leftEdge)
        {
            if (!JunctionShapeUtils.IsRoadEnd(em, road, node, out bool atStart)) return RoadEndChange.Unchanged;
            if (JunctionShapeUtils.GetChangeLock(em, road) != RoadEndLock.None) return RoadEndChange.Locked;
            // The same road, seen from its other end.
            bool targetAtStart = !atStart;
            if (target == Entity.Null) target = road;
            else if (!JunctionShapeUtils.IsRoadEnd(em, target, node, out targetAtStart)) return RoadEndChange.Unchanged;
            // Left of a road that leaves the junction is right of the one across, and of the same
            // road seen from its other end.
            if (!JunctionShapeUtils.TryGetCorners(em, road, atStart, out float3 left, out float3 right)
                || !JunctionShapeUtils.TryGetCorners(em, target, targetAtStart, out float3 targetLeft, out float3 targetRight)) return RoadEndChange.Unchanged;

            var shape = JunctionShapeUtils.Read(em, road);
            float gap = math.dot(leftEdge ? targetRight.xz - left.xz : targetLeft.xz - right.xz, RoadEndCurve.ShiftAxis(shape, atStart));
            float shift = (atStart ? shape.start : shape.end).shift + gap;
            var change = JunctionShapeUtils.SetValue(em, node, road, RoadEndValue.Shift, shift);
            return math.abs(shift) > JunctionShapeUtils.kMaxShift ? RoadEndChange.AtShiftLimit : change;
        }

        /// <summary>Has the road end cut straight across the road: no rotation, and set back to
        /// where its further corner is now. <paramref name="again"/>: only the rotation could be
        /// taken back yet; the corners tell the rest once the game has built the junction, so the
        /// caller has to come back in the next frame.</summary>
        public static RoadEndChange Square(EntityManager em, Entity node, Entity road, bool canSitBack, out bool again)
        {
            again = false;
            if (!JunctionShapeUtils.IsRoadEnd(em, road, node, out bool atStart)) return RoadEndChange.Unchanged;
            if (JunctionShapeUtils.GetChangeLock(em, road) != RoadEndLock.None) return RoadEndChange.Locked;
            var shape = JunctionShapeUtils.Read(em, road);
            if ((atStart ? shape.start : shape.end).rotation != 0f)
            {
                again = true;
                return JunctionShapeUtils.SetValue(em, node, road, RoadEndValue.Rotation, 0f);
            }
            if (!canSitBack || !JunctionShapeUtils.TryGetCorners(em, road, atStart, out float3 left, out float3 right)) return RoadEndChange.Unchanged;
            float leftBack = RoadEndCurve.DistanceAlong(shape.road, left, atStart);
            float rightBack = RoadEndCurve.DistanceAlong(shape.road, right, atStart);
            if (math.abs(leftBack - rightBack) <= kSlanted) return RoadEndChange.Unchanged;
            var change = JunctionShapeUtils.SetValue(em, node, road, RoadEndValue.Offset, math.max(leftBack, rightBack));
            return change == RoadEndChange.AtClosest ? RoadEndChange.Unchanged : change;
        }

        /// <summary>
        /// Shifts a road through the nodes in the middle of it, where only two roads meet, starting
        /// from <paramref name="node"/>, one of them.
        ///
        /// Not <paramref name="same"/>: the nodes between the first and the last one get shifts
        /// that lead evenly from the shift the road has at the first to the one it has at the
        /// last, by distance. <paramref name="nearby"/>: those two are the next nodes on either
        /// side; otherwise the next junctions or ends of the road.
        ///
        /// <paramref name="same"/>: every node up to and including the next junctions gets the
        /// shift the road has at <paramref name="node"/>, read from <paramref name="source"/>, or
        /// with Entity.Null from the road that has one there.
        ///
        /// Returns how many road ends changed.
        /// </summary>
        public static int ShiftAlong(EntityManager em, Entity node, bool nearby, bool same, Entity source)
        {
            if (!TryGetTwoRoads(em, node, out Entity back, out Entity ahead)) return 0;
            var visited = new HashSet<Entity> { node };
            Way backward = Walk(em, node, back, nearby, visited);
            Way forward = Walk(em, node, ahead, nearby, visited);

            // From the far end behind the node to the far end ahead; edges[i] leads from nodes[i]
            // to nodes[i + 1].
            backward.nodes.Reverse();
            backward.edges.Reverse();
            var nodes = backward.nodes;
            var edges = backward.edges;
            nodes.Add(node);
            nodes.AddRange(forward.nodes);
            edges.AddRange(forward.edges);
            if (edges.Count == 0) return 0;

            // To the right as seen when driving that way.
            float first, last;
            if (same)
            {
                if (source == Entity.Null) source = ShiftOf(em, ahead, node) == 0f ? back : ahead;
                first = last = source == back ? -ShiftOf(em, back, node) : ShiftOf(em, ahead, node);
            }
            else
            {
                first = ShiftOf(em, edges[0], nodes[0]);
                last = -ShiftOf(em, edges[edges.Count - 1], nodes[nodes.Count - 1]);
            }

            float length = 0f;
            for (int i = 0; i < edges.Count; i++) length += em.GetComponentData<Curve>(edges[i]).m_Length;
            int changed = 0;
            float gone = 0f;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (i > 0) gone += em.GetComponentData<Curve>(edges[i - 1]).m_Length;
                bool outer = i == 0 || i == nodes.Count - 1;
                if ((outer && !same) || JunctionShapeUtils.GetChangeRefusal(em, nodes[i]) != JunctionShapeRefusal.None) continue;
                float shift = math.lerp(first, last, length > 0f ? gone / length : 0.5f);
                if (i > 0 && JunctionShapeUtils.SetValue(em, nodes[i], edges[i - 1], RoadEndValue.Shift, -shift) == RoadEndChange.Changed) changed++;
                if (i < edges.Count && JunctionShapeUtils.SetValue(em, nodes[i], edges[i], RoadEndValue.Shift, shift) == RoadEndChange.Changed) changed++;
            }
            return changed;
        }

        private static Way Walk(EntityManager em, Entity node, Entity edge, bool nearby, HashSet<Entity> visited)
        {
            var way = new Way();
            while (true)
            {
                var ends = em.GetComponentData<Edge>(edge);
                Entity next = ends.m_Start == node ? ends.m_End : ends.m_Start;
                // A ring ends where the walk comes round.
                if (!visited.Add(next)) return way;
                way.nodes.Add(next);
                way.edges.Add(edge);
                if (nearby || !TryGetTwoRoads(em, next, out Entity one, out Entity other)) return way;
                node = next;
                edge = one == edge ? other : one;
            }
        }

        /// <summary>The two roads of a node in the middle of a road; false for a junction and
        /// where the road ends.</summary>
        private static bool TryGetTwoRoads(EntityManager em, Entity node, out Entity first, out Entity second)
        {
            first = second = Entity.Null;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!JunctionShapeUtils.IsRoadEnd(em, edge, node, out _)) continue;
                if (first == Entity.Null) first = edge;
                else if (second == Entity.Null) second = edge;
                else return false;
            }
            return second != Entity.Null;
        }

        private static bool IsStart(EntityManager em, Entity edge, Entity node) => em.GetComponentData<Edge>(edge).m_Start == node;

        private static float ShiftOf(EntityManager em, Entity edge, Entity node)
        {
            var shape = JunctionShapeUtils.Read(em, edge);
            return (IsStart(em, edge, node) ? shape.start : shape.end).shift;
        }
    }
}
