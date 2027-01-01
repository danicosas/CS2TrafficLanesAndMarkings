using Colossal.Mathematics;
using Game.Net;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// Stretch and twist of a road end (<see cref="RoadEndValues"/>), worked into the edges the
    /// game built: the road's curve cannot carry them. The rules are those of the first game's
    /// Node Controller (SegmentEndData.ApplyCornerAdjustments):
    ///
    ///   - stretch moves both corners of the road end away from its middle, or towards it;
    ///   - twist turns the end about its own middle line, so on the map it gets narrower;
    ///   - between its two ends the road goes evenly from the one's values to the other's.
    ///
    /// Everything that lies between the two edges, the surface, the lanes and what is painted
    /// along them, is placed by the game as a share of the way from one edge to the other and
    /// goes along.
    /// </summary>
    public static class RoadEndSection
    {
        /// <summary>Limits of the stretch: 1 to 200 percent of the width. The first game's slider
        /// begins at 0, where the two edges are one line; the game tells the lanes of a road apart
        /// by where they cross the line between its corners (LaneSystem.GetNodeConnectPositions,
        /// decomp\Game\Game\Net\LaneSystem.cs 5339).</summary>
        public const float kMinStretch = -99f;
        public const float kMaxStretch = 100f;

        /// <summary>The strongest twist, in degrees. The first game's slider goes on to 180, but
        /// at 90 the two edges are one line on the map, and beyond it they change sides: the same
        /// line of LaneSystem is the limit.</summary>
        public const float kMaxTwist = 89f;

        // Share of its width a road end keeps on the map, whatever the two add up to.
        private const float kNarrowest = 0.01f;

        /// <summary>How far stretch and twist move the right corner of a road end; the left one
        /// moves as far the other way. A positive twist raises the right corner.</summary>
        public static float3 MoveRight(float3 left, float3 right, float stretch, float twist)
        {
            float2 half = (right.xz - left.xz) * 0.5f;
            float width = 1f + stretch * 0.01f;
            math.sincos(math.radians(twist), out float sin, out float cos);
            float2 sideways = half * (math.max(kNarrowest, width * cos) - 1f);
            return new float3(sideways.x, math.length(half) * width * sin, sideways.y);
        }

        /// <summary>Works the values of both ends into the edges of a road. Lengths and bounds are
        /// left to the caller.</summary>
        public static void Apply(ref EdgeGeometry road, in RoadEndValues start, in RoadEndValues end)
        {
            // Seen along the road: from its end, left and right are the other way round.
            float2 from = new float2(start.stretch, start.twist);
            float2 to = new float2(end.stretch, -end.twist);
            // The game builds a road in two halves. Over both, the values follow the curve that
            // begins and ends without a change; these are the control points of its two halves.
            float half = road.m_Start.middleLength;
            half /= math.max(kNarrowest, half + road.m_End.middleLength);
            float2 middle = math.lerp(from, to, half * half * (3f - 2f * half));
            float2 rate = (to - from) * (2f * half * (1f - half));
            Move(ref road.m_Start, from, from, middle - rate * half, middle);
            Move(ref road.m_End, middle, middle + rate * (1f - half), to, to);
        }

        private static void Move(ref Segment half, float2 a, float2 b, float2 c, float2 d)
        {
            Move(ref half.m_Left.a, ref half.m_Right.a, a);
            Move(ref half.m_Left.b, ref half.m_Right.b, b);
            Move(ref half.m_Left.c, ref half.m_Right.c, c);
            Move(ref half.m_Left.d, ref half.m_Right.d, d);
        }

        private static void Move(ref float3 left, ref float3 right, float2 section)
        {
            float3 move = MoveRight(left, right, section.x, section.y);
            left -= move;
            right += move;
        }

        /// <summary>Whether the road is level across and as wide as its type is built
        /// everywhere.</summary>
        public static bool IsPlain(in EdgeGeometry road, float typeWidth)
            => At(road.m_Start, 0f).IsPlain(typeWidth) && At(road.m_Start, 1f).IsPlain(typeWidth) && At(road.m_End, 1f).IsPlain(typeWidth);

        /// <summary>The cross-section of the road beside a place.</summary>
        public static RoadCrossSection At(in EdgeGeometry road, float2 place)
        {
            float toStart = MathUtils.Distance(MiddleOf(road.m_Start), place, out float startAt);
            float toEnd = MathUtils.Distance(MiddleOf(road.m_End), place, out float endAt);
            return toStart <= toEnd ? At(road.m_Start, startAt) : At(road.m_End, endAt);
        }

        /// <summary>The same for a half of a road, at <paramref name="t"/> of its curves.</summary>
        public static RoadCrossSection At(in Segment half, float t)
        {
            float3 width = MathUtils.Position(half.m_Right, t) - MathUtils.Position(half.m_Left, t);
            float3 along = MathUtils.Tangent(half.m_Left, t) + MathUtils.Tangent(half.m_Right, t);
            float2 ahead = math.normalizesafe(along.xz);
            var section = new RoadCrossSection { across = MathUtils.Right(ahead) };
            section.width = math.max(0f, math.dot(width.xz, section.across));
            float length = math.length(along.xz);
            if (section.width >= kNarrowest && length >= kNarrowest)
                section.rise = (width.y - math.dot(width.xz, ahead) * along.y / length) / section.width;
            return section;
        }

        private static Bezier4x2 MiddleOf(in Segment half) => MathUtils.Lerp(half.m_Left.xz, half.m_Right.xz, 0.5f);
    }

    /// <summary>
    /// A road across, at one place: how wide it is there and how it leans. The game puts the
    /// middle of a lane at its share of the way from one edge to the other, but takes the sides of
    /// the lane from the fixed width of the lane, level with the middle. Those meet the lane beside
    /// it only on a road that is level and as wide as its type is built;
    /// <see cref="Fit"/> puts them where they belong on any other.
    /// </summary>
    public struct RoadCrossSection
    {
        // Metres up per metre: less than this is a level road.
        private const float kLevel = 0.01f;
        // Share of its width a road may differ from its type and still counts as built that wide.
        private const float kSameWidth = 0.02f;

        /// <summary>The way to the road's right.</summary>
        public float2 across;
        /// <summary>Metres on the map, square to the road.</summary>
        public float width;
        /// <summary>Metres up per metre to the right. The slope along the road does not
        /// count.</summary>
        public float rise;

        /// <summary>Level, and as wide as the road type is built; <paramref name="typeWidth"/> is
        /// the width the game places the lanes by (LaneSystem.CreateEdgeLane: at least 1).</summary>
        public bool IsPlain(float typeWidth) => math.abs(rise) <= kLevel && math.abs(width / typeWidth - 1f) <= kSameWidth;

        /// <summary>Where a place beside a lane comes to lie on the road's surface:
        /// <paramref name="place"/> is measured from the middle of the lane,
        /// <paramref name="lane"/>, in the metres of the road type and level with it. Only the way
        /// across the road changes.</summary>
        public float3 Fit(float3 lane, float3 place, float typeWidth)
        {
            float aside = math.dot(place.xz - lane.xz, across);
            float there = aside * width / typeWidth;
            place.xz += across * (there - aside);
            place.y += rise * there;
            return place;
        }
    }
}
