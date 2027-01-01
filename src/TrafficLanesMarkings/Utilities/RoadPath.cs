using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Unity.Entities;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The shortest way along the roads from one node to another, whichever way their traffic
    /// runs; the search of Road+'s slope tool (SlopeEditor.FindPath). It looks at a limited
    /// number of nodes, so two nodes far apart in a large city do not hold up the game. Main
    /// thread.
    /// </summary>
    public static class RoadPath
    {
        /// <summary>Nodes the search looks at before it gives up, as in Road+.</summary>
        public const int kMaxNodes = 4000;

        // The nearest node last, so taking it off the list moves nothing.
        private static readonly Comparer<(float distance, Entity node)> s_FarFirst =
            Comparer<(float distance, Entity node)>.Create((a, b) => b.distance.CompareTo(a.distance));

        /// <summary>Fills <paramref name="path"/> with the roads between the two nodes, in order
        /// from <paramref name="from"/>. False, and an empty path, when no road leads there within
        /// the limit.</summary>
        public static bool TryFind(EntityManager em, Entity from, Entity to, Route path)
        {
            path.Clear();
            if (from == to) return false;
            var distances = new Dictionary<Entity, float> { [from] = 0f };
            var roadTo = new Dictionary<Entity, Entity>();
            var done = new HashSet<Entity>();
            var open = new List<(float distance, Entity node)> { (0f, from) };

            while (open.Count > 0 && done.Count < kMaxNodes)
            {
                Entity node = open[open.Count - 1].node;
                open.RemoveAt(open.Count - 1);
                if (!done.Add(node)) continue;
                if (node == to) break;
                if (!em.HasBuffer<ConnectedEdge>(node)) continue;

                var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
                for (int i = 0; i < connected.Length; i++)
                {
                    Entity road = connected[i].m_Edge;
                    if (!RouteUtils.IsRoad(em, road) || !em.HasComponent<Curve>(road)) continue;
                    Entity next = OtherEnd(em, road, node);
                    if (next == Entity.Null || done.Contains(next)) continue;
                    float distance = distances[node] + em.GetComponentData<Curve>(road).m_Length;
                    if (distances.TryGetValue(next, out float known) && known <= distance) continue;
                    distances[next] = distance;
                    roadTo[next] = road;
                    var entry = (distance, next);
                    int index = open.BinarySearch(entry, s_FarFirst);
                    open.Insert(index < 0 ? ~index : index, entry);
                }
            }
            if (!done.Contains(to)) return false;

            path.nodes.Add(to);
            for (Entity node = to; node != from;)
            {
                Entity road = roadTo[node];
                node = OtherEnd(em, road, node);
                path.edges.Add(road);
                path.edgeSet.Add(road);
                path.nodes.Add(node);
            }
            path.edges.Reverse();
            path.nodes.Reverse();
            path.length = distances[to];
            return true;
        }

        /// <summary>The node at the other end of the road; Entity.Null when the road only touches
        /// <paramref name="node"/> with its side.</summary>
        internal static Entity OtherEnd(EntityManager em, Entity road, Entity node)
        {
            var ends = em.GetComponentData<Edge>(road);
            Entity other = ends.m_Start == node ? ends.m_End : ends.m_End == node ? ends.m_Start : Entity.Null;
            return em.HasComponent<Deleted>(other) ? Entity.Null : other;
        }
    }
}
