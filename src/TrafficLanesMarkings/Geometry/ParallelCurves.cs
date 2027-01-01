using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The curves of a road that runs beside a stretch of roads (Edit Network, Parallel), after
    /// Network Tools' Parallel tool. Each road is moved sideways by the distance. At a node
    /// between two roads that meet at an angle the copy turns where the two moved roads would
    /// cross, so it keeps the distance along both. Heights are those of the stretch.
    /// </summary>
    public static class ParallelCurves
    {
        // At a very sharp corner the copy's node is at most four times the distance away.
        private const float kLeastCosine = 0.25f;

        /// <summary>
        /// <paramref name="roads"/> are the curves of the stretch in order, each running from
        /// nodes[i] to nodes[i + 1]. A positive <paramref name="distance"/> is to the right as
        /// seen along the stretch. <paramref name="pieces"/> gets one curve for each road, each
        /// starting exactly where the one before ends. False, and no pieces, when a road is too
        /// short or bends too tightly for the distance: its copy would run backwards.
        /// </summary>
        public static bool TryOffset(List<float3> nodes, List<Bezier4x3> roads, float distance, List<Bezier4x3> pieces)
        {
            pieces.Clear();
            float3 start = OffsetNode(nodes, roads, 0, distance);
            for (int i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                float3 end = OffsetNode(nodes, roads, i + 1, distance);
                if (math.dot(end.xz - start.xz, road.d.xz - road.a.xz) <= 0f)
                {
                    pieces.Clear();
                    return false;
                }
                // The copy leaves its ends in the road's directions. A copy on the outside of a
                // bend is longer than the road, one on the inside shorter, and its handles with it.
                float3 leave = road.b - road.a;
                float3 arrive = road.c - road.d;
                float length = MathUtils.Length(road);
                float scale = length > 0.001f
                    ? MathUtils.Length(new Bezier4x3(start, start + leave, end + arrive, end)) / length
                    : 1f;
                pieces.Add(new Bezier4x3(start, start + leave * scale, end + arrive * scale, end));
                start = end;
            }
            return true;
        }

        private static float3 OffsetNode(List<float3> nodes, List<Bezier4x3> roads, int index, float distance)
        {
            float2 offset;
            if (index == 0) offset = RightAtStart(roads[0]) * distance;
            else if (index == roads.Count) offset = RightAtEnd(roads[index - 1]) * distance;
            else offset = Corner(RightAtEnd(roads[index - 1]), RightAtStart(roads[index]), distance);
            float3 node = nodes[index];
            return new float3(node.x + offset.x, node.y, node.z + offset.y);
        }

        /// <summary>From a node to where the lines beside the two roads cross;
        /// <paramref name="before"/> and <paramref name="after"/> point to the right of each road
        /// and have length one.</summary>
        private static float2 Corner(float2 before, float2 after, float distance)
        {
            float2 middle = before + after;
            float length = math.length(middle);
            // The second road leads straight back.
            if (length < 0.001f) return before * distance;
            middle /= length;
            return middle * (distance / math.max(math.dot(middle, before), kLeastCosine));
        }

        private static float2 RightAtStart(Bezier4x3 road) => Right(road.b.xz - road.a.xz, road);

        private static float2 RightAtEnd(Bezier4x3 road) => Right(road.d.xz - road.c.xz, road);

        private static float2 Right(float2 direction, Bezier4x3 road)
        {
            direction = math.normalizesafe(direction, math.normalizesafe(road.d.xz - road.a.xz));
            return new float2(direction.y, -direction.x);
        }
    }
}
