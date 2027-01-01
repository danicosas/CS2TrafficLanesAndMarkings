using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The curves of a ring built round a junction (Roundabout builder), after the first game's
    /// Roundabout Builder: a road is cut where it crosses the circle, and the ring runs as arcs from
    /// one cut to the next, with nodes in between where that is too far for one road.
    /// </summary>
    public static class RingCurves
    {
        private const float kTurn = 2f * math.PI;
        // In how many steps a road is searched for the circle, and how often the step that crosses
        // it is halved.
        private const int kSearchSteps = 32;
        private const int kHalvings = 20;

        /// <summary>A place on the ring where one road of it ends and the next begins.</summary>
        public struct Stop
        {
            public float3 place;
            /// <summary>Half of what the road that ends here takes up along the ring, in metres; 0
            /// for a plain node.</summary>
            public float half;
        }

        /// <summary>Where a road leaves the circle for good, as seen on the way to its end outside:
        /// the end when <paramref name="outsideIsEnd"/>, otherwise the start. False when that end is
        /// not outside or the road never comes in.</summary>
        public static bool TryCut(Bezier4x3 road, float2 centre, float radius, bool outsideIsEnd, out float cut)
        {
            cut = 0f;
            float outside = outsideIsEnd ? 1f : 0f;
            if (!IsOutside(road, outside, centre, radius)) return false;
            for (int i = 1; i <= kSearchSteps; i++)
            {
                float inside = outsideIsEnd ? 1f - (float)i / kSearchSteps : (float)i / kSearchSteps;
                if (IsOutside(road, inside, centre, radius))
                {
                    outside = inside;
                    continue;
                }
                for (int k = 0; k < kHalvings; k++)
                {
                    float middle = (inside + outside) * 0.5f;
                    if (IsOutside(road, middle, centre, radius)) outside = middle;
                    else inside = middle;
                }
                cut = outside;
                return true;
            }
            return false;
        }

        private static bool IsOutside(Bezier4x3 road, float t, float2 centre, float radius)
            => math.distance(MathUtils.Position(road, t).xz, centre) > radius;

        /// <summary>
        /// Puts the stops in the order of the ring and adds nodes between two that are further
        /// apart than <paramref name="longest"/> metres or a little over a quarter turn.
        /// <paramref name="side"/>: 1 for a ring that runs from x to z, -1 for the other way.
        /// <paramref name="sweeps"/>: the angle from each stop to the next, with that sign. A ring
        /// without a road that meets it gets one node to begin at.
        /// </summary>
        public static void Divide(List<Stop> stops, float3 centre, float radius, float side, float longest, List<float> sweeps)
        {
            if (stops.Count == 0) stops.Add(new Stop { place = ConnectionCurves.OnCircle(centre.xz, radius, 0f, centre.y) });
            stops.Sort((a, b) => (side * AngleOf(a.place, centre)).CompareTo(side * AngleOf(b.place, centre)));

            float widest = math.min(math.PI * 0.5f + 0.1f, longest / radius);
            sweeps.Clear();
            int count = stops.Count;
            var all = new List<Stop>(count * 2);
            for (int i = 0; i < count; i++)
            {
                float from = AngleOf(stops[i].place, centre);
                float sweep = count == 1 ? kTurn : side * (AngleOf(stops[(i + 1) % count].place, centre) - from);
                if (sweep < 0f) sweep += kTurn;
                int pieces = math.max(1, (int)math.ceil(sweep / widest));
                all.Add(stops[i]);
                for (int k = 0; k < pieces; k++)
                {
                    if (k > 0) all.Add(new Stop { place = ConnectionCurves.OnCircle(centre.xz, radius, from + side * sweep * k / pieces, centre.y) });
                    sweeps.Add(side * sweep / pieces);
                }
            }
            stops.Clear();
            stops.AddRange(all);
        }

        /// <summary>The angle round the centre, growing from x to z.</summary>
        public static float AngleOf(float3 place, float3 centre) => math.atan2(place.z - centre.z, place.x - centre.x);
    }
}
