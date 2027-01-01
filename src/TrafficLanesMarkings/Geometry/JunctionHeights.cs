using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>A sloping plane: its height at a place on the map.</summary>
    public struct HeightPlane
    {
        public float2 centre;
        public float height;
        /// <summary>Metres up per metre, along x and z.</summary>
        public float2 rise;

        public float At(float2 place) => height + math.dot(place - centre, rise);
    }

    /// <summary>The heights of one road end, seen from the junction.</summary>
    public struct RoadEndHeight
    {
        /// <summary>Where the road without values begins, and the way it leaves the
        /// junction.</summary>
        public float2 place;
        public float2 direction;
        /// <summary>The slope the road itself has there, in metres up per metre; where the height
        /// is left to the game, the one the game built (JunctionShapeUtils.ReadHeight).</summary>
        public float slope;
        public RoadEndValues values;

        /// <summary>What <see cref="JunctionHeights.Solve"/> works out: the planes the left and
        /// the right edge of the road end lie on, and the slope along the road before the added
        /// degrees.</summary>
        public HeightPlane left;
        public HeightPlane right;
        public float baseSlope;
    }

    /// <summary>
    /// How the road ends of a junction meet it in height, by the rules of the first game's Node
    /// Controller (its CalculateCorner patch and SegmentEndData.ApplyCornerAdjustments):
    ///
    ///   - a road end that follows its slope lies on the slope the road itself has at the
    ///     junction, measured from the middle of the junction;
    ///   - a flat one lies at the height of the junction;
    ///   - one that meets the junction: its left edge lies on the slope of the road to its left,
    ///     its right edge on that of the road to its right. That is the slope the road beside it
    ///     has by itself, also when it is set to something else;
    ///   - the added degrees tilt any of the three further, along the road.
    ///
    /// A road end whose height is left to the game keeps what the game built.
    /// </summary>
    public static class JunctionHeights
    {
        /// <summary>The steepest road end, in degrees. The first game's slider goes on to 180, but
        /// from 89 on its road end stands upright and then turns over; here left and right follow
        /// from the way the curve runs on the map, so that would swap the sides.</summary>
        public const float kMaxSlope = 89f;

        /// <summary>Metres up per metre a handle of a curve rises at most. As in the first game a
        /// steeper one would throw the road beyond the junction up or down.</summary>
        public const float kMaxHandleRise = 2f;

        // An arm of a curve shorter than this says nothing about the way the road leaves.
        private const float kShortArm = 0.1f;
        // Two roads that run on into each other this straight have no side to meet.
        private const float kStraight = 0.999f;

        /// <summary>One end of <paramref name="road"/>, the road without values.</summary>
        public static RoadEndHeight Read(Bezier4x3 road, bool atStart, in RoadEndValues values)
        {
            float3 point = atStart ? road.a : road.d;
            float3 arm = (atStart ? road.b : road.c) - point;
            if (math.length(arm.xz) < kShortArm) arm = (atStart ? road.c : road.b) - point;
            float length = math.length(arm.xz);
            return new RoadEndHeight
            {
                place = point.xz,
                direction = math.normalizesafe(arm.xz),
                slope = length >= kShortArm ? math.clamp(arm.y / length, -1f, 1f) : 0f,
                values = values,
            };
        }

        /// <summary>The height for the handle of the road's curve at <paramref name="place"/>, as
        /// far as the road alone decides it: a road end that meets the junction counts as
        /// flat.</summary>
        public static float HeightAlong(Bezier4x3 road, bool atStart, in RoadEndValues values, float2 place)
        {
            var end = Read(road, atStart, values);
            float rise = Tilt(values.level == RoadEndLevel.Own ? end.slope : 0f, values.slope);
            return (atStart ? road.a.y : road.d.y) + math.clamp(rise, -kMaxHandleRise, kMaxHandleRise) * math.dot(place - end.place, end.direction);
        }

        /// <summary>Works out the planes of all road ends of a junction;
        /// <paramref name="centre"/> is its middle, at the height the game gives it.</summary>
        public static void Solve(List<RoadEndHeight> ends, float3 centre)
        {
            for (int i = 0; i < ends.Count; i++)
            {
                FindNeighbours(ends, i, out int left, out int right);
                var end = ends[i];
                end.left = PlaneOf(ends, i, left, centre, out float leftSlope);
                end.right = PlaneOf(ends, i, right, centre, out float rightSlope);
                end.baseSlope = (leftSlope + rightSlope) * 0.5f;
                ends[i] = end;
            }
        }

        /// <summary>Whether there is a slope beside the road end for it to meet, as in the first
        /// game's SegmentEndData.CanTwist.</summary>
        public static bool CanMeet(List<RoadEndHeight> ends, int index)
        {
            FindNeighbours(ends, index, out int left, out int right);
            if (left < 0) return false;
            if (ends.Count == 2 && math.abs(math.dot(ends[0].direction, ends[1].direction)) > kStraight) return false;
            return IsSloped(ends[left].values.level) || IsSloped(ends[right].values.level);
        }

        private static bool IsSloped(RoadEndLevel level) => level == RoadEndLevel.Own || level == RoadEndLevel.Game;

        public static float ToDegrees(float slope) => math.degrees(math.atan(slope));

        private static float Tilt(float slope, float degrees)
            => degrees == 0f ? slope : math.tan(math.radians(math.clamp(ToDegrees(slope) + degrees, -kMaxSlope, kMaxSlope)));

        private static HeightPlane PlaneOf(List<RoadEndHeight> ends, int index, int neighbour, float3 centre, out float along)
        {
            var end = ends[index];
            var plane = new HeightPlane { centre = centre.xz, height = centre.y };
            int source = -1;
            if (IsSloped(end.values.level)) source = index;
            else if (end.values.level == RoadEndLevel.Meet) source = neighbour;
            if (source >= 0) Add(ref plane, ends[source].place, ends[source].direction * ends[source].slope);

            along = math.dot(plane.rise, end.direction);
            if (end.values.slope != 0f) Add(ref plane, end.place, end.direction * (Tilt(along, end.values.slope) - along));
            return plane;
        }

        /// <summary>Tilts the plane; its height at <paramref name="place"/> stays.</summary>
        private static void Add(ref HeightPlane plane, float2 place, float2 rise)
        {
            plane.rise += rise;
            plane.height += math.dot(plane.centre - place, rise);
        }

        /// <summary>The next road ends to the left and to the right, seen from the junction; the
        /// same one twice where only two roads meet, -1 where the road simply ends.</summary>
        private static void FindNeighbours(List<RoadEndHeight> ends, int index, out int left, out int right)
        {
            left = right = -1;
            float2 forward = ends[index].direction;
            float2 toLeft = new float2(-forward.y, forward.x);
            float nearest = float.MaxValue, furthest = float.MinValue;
            for (int i = 0; i < ends.Count; i++)
            {
                if (i == index) continue;
                float angle = math.atan2(math.dot(ends[i].direction, toLeft), math.dot(ends[i].direction, forward));
                if (angle <= 0f) angle += math.PI * 2f;
                if (angle < nearest)
                {
                    nearest = angle;
                    left = i;
                }
                if (angle > furthest)
                {
                    furthest = angle;
                    right = i;
                }
            }
        }
    }
}
