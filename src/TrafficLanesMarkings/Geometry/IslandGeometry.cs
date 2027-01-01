using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Collections;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The shape of a raised island on the map, height aside: its rounded outline, the line along
    /// which the kerb meets the surface, and whether a lane crosses it. <see cref="Crosses"/> also runs
    /// in the lane system's Burst job.
    /// </summary>
    public static class IslandGeometry
    {
        // A corner that turns by less is part of a curve and stays as it is.
        private const float kSmallestTurn = 0.05f;
        // Radians between two points of a rounded corner.
        private const float kTurnPerStep = 0.18f;
        // Points of an outline that lie closer together than this are one.
        private const float kSamePointM = 0.01f;

        /// <summary>Rounds the corners of an outline. <paramref name="corners"/> are the places in
        /// <paramref name="ring"/> where two of its sides meet, in order; the points between them are
        /// those of curved sides and stay. Each corner is cut off at the distance at which a circle of
        /// this radius touches both sides, at most half a side, so a large radius on a short side ends
        /// in the middle of it.</summary>
        public static List<float3> RoundCorners(List<float3> ring, List<int> corners, float radius)
        {
            int count = corners.Count;
            if (radius <= 0f || count < 3) return ring;

            var sides = new List<float3>[count];
            var lengths = new float[count];
            for (int c = 0; c < count; c++)
            {
                sides[c] = new List<float3>();
                int last = corners[(c + 1) % count];
                for (int i = corners[c]; ; i = (i + 1) % ring.Count)
                {
                    sides[c].Add(ring[i]);
                    if (i == last) break;
                }
                for (int i = 1; i < sides[c].Count; i++) lengths[c] += math.distance(sides[c][i - 1].xz, sides[c][i].xz);
            }

            var cuts = new float[count];
            var turns = new float[count];
            for (int c = 0; c < count; c++)
            {
                List<float3> before = sides[(c + count - 1) % count], after = sides[c];
                float2 into = math.normalizesafe(before[before.Count - 1].xz - before[before.Count - 2].xz);
                float2 from = math.normalizesafe(after[1].xz - after[0].xz);
                turns[c] = math.acos(math.clamp(math.dot(into, from), -1f, 1f));
                if (turns[c] < kSmallestTurn) continue;
                float half = 0.5f * math.min(lengths[(c + count - 1) % count], lengths[c]);
                cuts[c] = math.min(half, radius * math.tan(math.min(0.5f * turns[c], 1.5f)));
            }

            var result = new List<float3>(ring.Count + count * 8);
            for (int c = 0; c < count; c++)
            {
                List<float3> before = sides[(c + count - 1) % count], after = sides[c];
                float3 corner = after[0];
                if (cuts[c] <= kSamePointM)
                {
                    Add(result, corner);
                }
                else
                {
                    float3 from = At(before, lengths[(c + count - 1) % count] - cuts[c]);
                    float3 to = At(after, cuts[c]);
                    // The part of a circle between the two, as a weighted curve: exact where both sides
                    // are straight.
                    float weight = math.cos(0.5f * turns[c]);
                    int steps = math.clamp((int)math.ceil(turns[c] / kTurnPerStep), 2, 20);
                    for (int s = 0; s <= steps; s++)
                    {
                        float t = s / (float)steps;
                        float a = (1f - t) * (1f - t), b = 2f * t * (1f - t) * weight, d = t * t;
                        Add(result, (from * a + corner * b + to * d) / (a + b + d));
                    }
                }
                // What the two cuts leave of a curved side.
                float along = 0f, end = lengths[c] - cuts[(c + 1) % count];
                for (int i = 1; i < after.Count - 1; i++)
                {
                    along += math.distance(after[i - 1].xz, after[i].xz);
                    if (along > cuts[c] + kSamePointM && along < end - kSamePointM) Add(result, after[i]);
                }
            }
            if (result.Count > 1 && math.distance(result[0].xz, result[result.Count - 1].xz) < kSamePointM) result.RemoveAt(result.Count - 1);
            return result.Count >= 3 ? result : ring;
        }

        private static void Add(List<float3> ring, float3 point)
        {
            if (ring.Count == 0 || math.distance(ring[ring.Count - 1].xz, point.xz) >= kSamePointM) ring.Add(point);
        }

        /// <summary>The point this far along a line of points.</summary>
        private static float3 At(List<float3> line, float distance)
        {
            for (int i = 1; i < line.Count; i++)
            {
                float length = math.distance(line[i - 1].xz, line[i].xz);
                if (distance <= length || i == line.Count - 1) return math.lerp(line[i - 1], line[i], math.saturate(distance / math.max(length, 1e-6f)));
                distance -= length;
            }
            return line[0];
        }

        /// <summary>For each point of an outline the one this far inside it, seen from both of its
        /// sides. Where the island is narrower than twice the distance, the point stops halfway to the
        /// other side, so the lines from both sides meet there.</summary>
        public static float3[] Inset(float3[] ring, float distance)
        {
            bool left = PolygonUtils.SignedAreaXZ(new List<float3>(ring)) > 0f;
            var inner = new float3[ring.Length];
            for (int i = 0; i < ring.Length; i++)
            {
                float2 into = math.normalizesafe(ring[i].xz - ring[(i + ring.Length - 1) % ring.Length].xz);
                float2 from = math.normalizesafe(ring[(i + 1) % ring.Length].xz - ring[i].xz);
                float2 inwards = Inwards(into, left) + Inwards(from, left);
                // A point of no width: the two sides run back into each other.
                float2 towards = math.lengthsq(inwards) < 1e-4f ? -into : math.normalize(inwards);
                // How much nearer to the middle one metre along that line is, from either side.
                float rise = math.max(0.02f, math.dot(towards, Inwards(from, left)));
                float far = distance / rise, near = 0f;
                if (!IsFree(ring, ring[i].xz + towards * far, far * rise))
                {
                    for (int step = 0; step < 16; step++)
                    {
                        float middle = 0.5f * (near + far);
                        if (IsFree(ring, ring[i].xz + towards * middle, middle * rise)) near = middle;
                        else far = middle;
                    }
                    far = near;
                }
                float2 place = ring[i].xz + towards * far;
                inner[i] = new float3(place.x, HeightAt(ring, place), place.y);
            }
            return inner;
        }

        private static float2 Inwards(float2 direction, bool left) => left ? new float2(-direction.y, direction.x) : new float2(direction.y, -direction.x);

        /// <summary>Whether no side of the outline is nearer to the point than this.</summary>
        private static bool IsFree(float3[] ring, float2 point, float distance)
        {
            for (int i = 0; i < ring.Length; i++)
                if (Distance(point, ring[i].xz, ring[(i + 1) % ring.Length].xz) < distance * 0.995f - 0.002f) return false;
            return true;
        }

        /// <summary>The height of the outline beside a place inside it.</summary>
        private static float HeightAt(float3[] ring, float2 point)
        {
            float sum = 0f, weights = 0f;
            for (int i = 0; i < ring.Length; i++)
            {
                float2 a = ring[i].xz, side = ring[(i + 1) % ring.Length].xz - a;
                float t = math.saturate(math.dot(point - a, side) / math.max(math.lengthsq(side), 1e-6f));
                float weight = 1f / (0.01f + math.distancesq(point, a + side * t));
                sum += weight * math.lerp(ring[i].y, ring[(i + 1) % ring.Length].y, t);
                weights += weight;
            }
            return sum / weights;
        }

        private static float Distance(float2 point, float2 a, float2 b)
        {
            float2 side = b - a;
            return math.distance(point, a + side * math.saturate(math.dot(point - a, side) / math.max(math.lengthsq(side), 1e-9f)));
        }

        // ----- lanes ------------------------------------------------------------------

        /// <summary>An island may come this near to the edge of a lane, on the lane's side: the dots lie
        /// on the edges of the lanes.</summary>
        public const float kLaneEdgeM = 0.3f;
        // A lane inside a junction that is shorter than this only joins two that touch.
        private const float kShortestLaneM = 0.2f;
        private const float kStepM = 0.5f;

        /// <summary>How near an island may come to the middle line of a lane this wide.</summary>
        public static float LaneReach(float width) => math.max(0.1f, 0.5f * width - kLaneEdgeM);

        /// <summary>Whether a lane this wide inside a junction crosses the island.</summary>
        public static bool CrossesLane(Bezier4x3 curve, float width, NativeArray<float3> ring)
        {
            float length = MathUtils.Length(curve);
            if (length < kShortestLaneM) return false;
            // The ends are cut off by what the reach adds there, or an island that borders on the
            // lane's end, from the road the lane comes from, would count too.
            float reach = LaneReach(width);
            float end = math.min(0.25f, reach / length);
            return Crosses(MathUtils.Cut(curve, new float2(end, 1f - end)), ring, reach);
        }

        /// <summary>Whether a curve comes nearer to the area inside the outline than
        /// <paramref name="reach"/>; with 0, whether it enters it.</summary>
        public static bool Crosses(Bezier4x3 curve, NativeArray<float3> ring, float reach)
        {
            float2 low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < ring.Length; i++)
            {
                low = math.min(low, ring[i].xz);
                high = math.max(high, ring[i].xz);
            }
            low -= reach;
            high += reach;

            int steps = math.clamp((int)math.ceil(MathUtils.Length(curve) / kStepM), 4, 128);
            float2 from = curve.a.xz;
            for (int s = 1; s <= steps; s++)
            {
                float2 to = MathUtils.Position(curve, s / (float)steps).xz;
                if (math.all(math.max(from, to) >= low) && math.all(math.min(from, to) <= high) && Touches(from, to, ring, reach)) return true;
                from = to;
            }
            return false;
        }

        private static bool Touches(float2 from, float2 to, NativeArray<float3> ring, float reach)
        {
            bool inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                float2 a = ring[j].xz, b = ring[i].xz;
                if (Cross(from, to, a, b)) return true;
                if (reach > 0f && math.min(math.min(Distance(from, a, b), Distance(to, a, b)), math.min(Distance(a, from, to), Distance(b, from, to))) < reach) return true;
                // Ray casting, as PolygonUtils.ContainsXZ.
                if ((a.y > from.y) != (b.y > from.y) && from.x < (a.x - b.x) * (from.y - b.y) / (a.y - b.y) + b.x) inside = !inside;
            }
            return inside;
        }

        private static bool Cross(float2 a, float2 b, float2 c, float2 d)
            => Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;

        private static float Side(float2 a, float2 b, float2 point) => (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
    }
}
