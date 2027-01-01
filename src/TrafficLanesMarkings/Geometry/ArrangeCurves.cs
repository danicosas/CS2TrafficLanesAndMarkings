using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The new curves of a stretch or ring of roads whose nodes are arranged (Edit Network, Even
    /// slope, Line and Circle). What moves and where to is that of the first game's Network
    /// Multitool. All curves run along the stretch, each starting where the one before ends.
    ///
    ///   - Even slope changes heights only: they rise or fall evenly with the distance along the
    ///     road, seen from above.
    ///   - Line and Circle change the place on the map only: every node keeps its height, and the
    ///     roads keep the heights they had between their nodes.
    /// </summary>
    public static class ArrangeCurves
    {
        private const float kTurn = 2f * math.PI;
        // A point this far outside a circle still counts as on it, as a share of the radius.
        private const float kOnCircle = 0.0001f;
        // Two ways to spread the nodes that differ by less than this, in radians, are equally good.
        private const float kSameSpread = 0.0001f;

        /// <summary>One slope from the start of the first road to the end of the last, which both
        /// keep their heights.</summary>
        public static void EvenSlope(List<Bezier4x3> roads, List<Bezier4x3> into)
        {
            into.Clear();
            float total = TotalLength(roads);
            float from = roads[0].a.y;
            float rise = (roads[roads.Count - 1].d.y - from) / total;
            float travelled = 0f;
            for (int i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                float start = from + rise * travelled;
                float low = start + rise * MathUtils.Length(road.xz, new Bounds1(0f, 1f / 3f));
                float high = start + rise * MathUtils.Length(road.xz, new Bounds1(0f, 2f / 3f));
                travelled += MathUtils.Length(road.xz);
                float end = from + rise * travelled;
                road.a.y = start;
                road.d.y = end;
                // The curve through the heights a third and two thirds of the way.
                road.b.y = (18f * low - 9f * high - 5f * start + 2f * end) / 6f;
                road.c.y = (18f * high - 9f * low - 5f * end + 2f * start) / 6f;
                into.Add(road);
            }
        }

        /// <summary>Straight from the start of the first road to the end of the last; each road
        /// takes as large a share of the way as before.</summary>
        public static void Line(List<Bezier4x3> roads, List<Bezier4x3> into)
        {
            into.Clear();
            float total = TotalLength(roads);
            float2 from = roads[0].a.xz;
            float2 way = roads[roads.Count - 1].d.xz - from;
            float travelled = 0f;
            float2 start = from;
            for (int i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                travelled += MathUtils.Length(road.xz);
                float2 end = from + way * (travelled / total);
                road.a.xz = start;
                road.b.xz = math.lerp(start, end, 1f / 3f);
                road.c.xz = math.lerp(start, end, 2f / 3f);
                road.d.xz = end;
                into.Add(road);
                start = end;
            }
        }

        private static float TotalLength(List<Bezier4x3> roads)
        {
            float total = 0f;
            for (int i = 0; i < roads.Count; i++) total += MathUtils.Length(roads[i].xz);
            return math.max(total, 0.001f);
        }

        /// <summary>
        /// The smallest circle around all nodes of a ring; roads[i] leads from nodes[i] to the next
        /// one, the last back to the first. The junctions are spread evenly over the circle, turned
        /// so that they move the least, and the plain nodes evenly between them; without a junction
        /// all nodes are spread evenly. Each road becomes the arc between its nodes.
        /// <paramref name="widest"/>: the largest angle between two nodes, in radians.
        /// </summary>
        public static void Circle(List<float2> nodes, List<bool> junctions, List<Bezier4x3> roads, List<Bezier4x3> into, out float widest)
        {
            into.Clear();
            FindCircle(nodes, out float2 centre, out float radius);
            int count = nodes.Count;

            // Angles grow along the ring, whichever way it runs.
            float area = 0f;
            for (int i = 0; i < count; i++) area += Cross(nodes[i], nodes[(i + 1) % count]);
            float side = area < 0f ? -1f : 1f;
            var angles = new float[count];
            for (int i = 0; i < count; i++) angles[i] = math.atan2(side * (nodes[i].y - centre.y), nodes[i].x - centre.x);

            var fixedNodes = new List<int>();
            for (int i = 0; i < count; i++)
                if (junctions[i]) fixedNodes.Add(i);
            if (fixedNodes.Count == 0)
                for (int i = 0; i < count; i++) fixedNodes.Add(i);
            float step = kTurn / fixedNodes.Count;
            float first = FirstAngle(angles, fixedNodes, step);

            // Angle to the next node.
            var sweeps = new float[count];
            widest = 0f;
            for (int k = 0; k < fixedNodes.Count; k++)
            {
                int from = fixedNodes[k];
                int to = fixedNodes[(k + 1) % fixedNodes.Count];
                int steps = to > from ? to - from : to - from + count;
                float sweep = step / steps;
                widest = math.max(widest, sweep);
                for (int j = 0; j < steps; j++)
                {
                    int node = (from + j) % count;
                    angles[node] = first + step * k + sweep * j;
                    sweeps[node] = sweep;
                }
            }

            var places = new float2[count];
            for (int i = 0; i < count; i++) places[i] = centre + radius * new float2(math.cos(angles[i]), side * math.sin(angles[i]));
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                float handle = 4f / 3f * math.tan(sweeps[i] * 0.25f) * radius;
                var road = roads[i];
                road.a.xz = places[i];
                road.b.xz = places[i] + Along(angles[i], side) * handle;
                road.c.xz = places[next] - Along(angles[next], side) * handle;
                road.d.xz = places[next];
                into.Add(road);
            }
        }

        /// <summary>The direction of the ring at an angle.</summary>
        private static float2 Along(float angle, float side) => new float2(-math.sin(angle), side * math.cos(angle));

        /// <summary>The angle of the first of the nodes when they lie <paramref name="step"/>
        /// apart and all together turn as little as possible away from where they are. Where a
        /// whole range is equally good, the middle of it.</summary>
        private static float FirstAngle(float[] angles, List<int> nodes, float step)
        {
            // Where the first node would be if one of the others stayed. The best place is always
            // one of these.
            var starts = new float[nodes.Count];
            for (int k = 0; k < starts.Length; k++) starts[k] = angles[nodes[k]] - step * k;

            float best = float.MaxValue, first = 0f, last = 0f;
            for (int k = 0; k < starts.Length; k++)
            {
                float turned = Turned(starts, starts[k]);
                if (turned < best - kSameSpread)
                {
                    best = turned;
                    first = last = starts[k];
                }
                else if (turned <= best + kSameSpread)
                {
                    last = starts[k];
                }
            }
            float middle = first + Wrap(last - first) * 0.5f;
            return Turned(starts, middle) <= best + kSameSpread ? middle : first;
        }

        private static float Turned(float[] starts, float start)
        {
            float sum = 0f;
            for (int k = 0; k < starts.Length; k++) sum += math.abs(Wrap(starts[k] - start));
            return sum;
        }

        /// <summary>The same angle between minus and plus half a turn.</summary>
        private static float Wrap(float angle) => angle - kTurn * math.round(angle / kTurn);

        /// <summary>The smallest circle that has all points on or inside it: it is set by two or
        /// three of them.</summary>
        private static void FindCircle(List<float2> points, out float2 centre, out float radius)
        {
            centre = points[0];
            radius = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                if (IsInside(points[i], centre, radius)) continue;
                centre = points[i];
                radius = 0f;
                for (int j = 0; j < i; j++)
                {
                    if (IsInside(points[j], centre, radius)) continue;
                    centre = (points[i] + points[j]) * 0.5f;
                    radius = math.distance(points[i], centre);
                    for (int k = 0; k < j; k++)
                    {
                        if (!IsInside(points[k], centre, radius)) CircleThrough(points[i], points[j], points[k], ref centre, ref radius);
                    }
                }
            }
        }

        private static bool IsInside(float2 point, float2 centre, float radius)
            => math.distance(point, centre) <= radius * (1f + kOnCircle);

        /// <summary>Leaves the circle as it is when the three points are in one line.</summary>
        private static void CircleThrough(float2 a, float2 b, float2 c, ref float2 centre, ref float radius)
        {
            float2 toB = b - a;
            float2 toC = c - a;
            float twice = 2f * Cross(toB, toC);
            if (math.abs(twice) < 0.001f) return;
            float2 offset = new float2(
                toC.y * math.lengthsq(toB) - toB.y * math.lengthsq(toC),
                toB.x * math.lengthsq(toC) - toC.x * math.lengthsq(toB)) / twice;
            centre = a + offset;
            radius = math.length(offset);
        }

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;
    }
}
