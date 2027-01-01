using Colossal.Mathematics;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The curve of a road with the values of its two ends (<see cref="RoadEndShape"/>). The game
    /// builds a road's edges and the junction's surface from that curve alone, so for the first
    /// three this is the whole of what the values do:
    ///
    ///   - offset: the curve begins further along the road. The road end keeps the height of the
    ///     junction, and the slope it leaves with;
    ///   - shift: the end moves sideways and keeps its direction;
    ///   - rotation: the end turns on the spot. The game cuts a road square to its direction, so
    ///     the cut turns with it and the road bends into the new direction;
    ///   - slope: the road leaves the junction flat, or steeper than it would. What the game makes
    ///     of that is corrected to the exact heights once it has built the junction
    ///     (<see cref="JunctionHeights"/>).
    ///
    /// Stretch and twist are not in the curve: see <see cref="RoadEndSection"/>.
    /// </summary>
    public static class RoadEndCurve
    {
        /// <summary>What two offsets leave of a road at least, in metres.</summary>
        public const float kMinLeft = 1f;

        // Two curves are the same when no point of one is further than this from the other's.
        private const float kSameDistance = 0.01f;

        /// <summary>The curve of <paramref name="road"/> with the values.</summary>
        public static Bezier4x3 Apply(Bezier4x3 road, in RoadEndValues start, in RoadEndValues end)
        {
            if (start.IsDefault && end.IsDefault) return road;
            Bezier4x3 curve = Cut(road, start.offset, end.offset);
            MoveEnd(ref curve.a, ref curve.b, start);
            MoveEnd(ref curve.d, ref curve.c, end);
            if (start.HasSlope) curve.b.y = JunctionHeights.HeightAlong(road, true, start, curve.b.xz);
            if (end.HasSlope) curve.c.y = JunctionHeights.HeightAlong(road, false, end, curve.c.xz);
            return curve;
        }

        /// <summary>The way a shift moves the road end: to the right as seen from the
        /// junction.</summary>
        public static float2 ShiftAxis(in RoadEndShape shape, bool atStart)
        {
            Bezier4x3 curve = Cut(shape.road, shape.start.offset, shape.end.offset);
            return RightOf(atStart ? curve.b.xz - curve.a.xz : curve.c.xz - curve.d.xz);
        }

        private static float2 RightOf(float2 arm)
        {
            float2 direction = math.normalizesafe(arm);
            return new float2(direction.y, -direction.x);
        }

        private static Bezier4x3 Cut(Bezier4x3 road, float startOffset, float endOffset)
        {
            if (startOffset <= 0f && endOffset <= 0f) return road;
            // A road that got shorter since the values were set keeps its middle.
            float room = math.max(0f, Length(road) - kMinLeft);
            float scale = math.min(1f, room / (startOffset + endOffset));
            float2 range = new float2(0f, 1f);
            if (startOffset > 0f)
            {
                var t = new Bounds1(0f, 1f);
                MathUtils.ClampLength(road.xz, ref t, startOffset * scale);
                range.x = t.max;
            }
            if (endOffset > 0f)
            {
                var t = new Bounds1(0f, 1f);
                MathUtils.ClampLengthInverse(road.xz, ref t, endOffset * scale);
                range.y = t.min;
            }

            Bezier4x3 curve = MathUtils.Cut(road, range);
            float startHeight = road.a.y - curve.a.y;
            float endHeight = road.d.y - curve.d.y;
            curve.a.y = road.a.y;
            curve.b.y += startHeight;
            curve.d.y = road.d.y;
            curve.c.y += endHeight;
            // An end that is not cut keeps its exact place.
            if (startOffset <= 0f) curve.a = road.a;
            if (endOffset <= 0f) curve.d = road.d;
            return curve;
        }

        /// <summary>Shift, then rotation, of one end; <paramref name="handle"/> is the control
        /// point next to <paramref name="point"/>.</summary>
        private static void MoveEnd(ref float3 point, ref float3 handle, in RoadEndValues values)
        {
            float2 arm = handle.xz - point.xz;
            point.xz += RightOf(arm) * values.shift;
            handle.xz = point.xz + MarkingFillGeometry.Rotate(arm, math.radians(values.rotation));
        }

        /// <summary>The game (or another mod) changed the curve of a road with values: takes
        /// <paramref name="now"/> as the curve with the values, and changes the one without
        /// them by as much.</summary>
        public static void Follow(ref RoadEndShape shape, Bezier4x3 now)
        {
            FollowEnd(ref shape.road.a, ref shape.road.b, shape.applied.a, shape.applied.b, now.a, now.b, shape.start);
            FollowEnd(ref shape.road.d, ref shape.road.c, shape.applied.d, shape.applied.c, now.d, now.c, shape.end);
            shape.applied = now;
        }

        /// <summary>One end of <see cref="Follow"/>: <paramref name="point"/> and
        /// <paramref name="handle"/> are the end without values, the others the end with them
        /// before and after the change.</summary>
        private static void FollowEnd(ref float3 point, ref float3 handle, float3 pointBefore, float3 handleBefore, float3 pointNow, float3 handleNow, in RoadEndValues values)
        {
            float3 arm = handle - point;
            float3 change = (handleNow - pointNow) - (handleBefore - pointBefore);
            change.xz = MarkingFillGeometry.Rotate(change.xz, -math.radians(values.rotation));
            point += pointNow - pointBefore;
            handle = point + arm + change;
            // The road's own slope is another than the one worked into the curve: what the game
            // did to that slope, it does to its own. A split only shortens the arm and changes
            // neither.
            if (values.HasSlope) handle.y = point.y + (Slope(arm) + Slope(handleNow - pointNow) - Slope(handleBefore - pointBefore)) * math.distance(handle.xz, point.xz);
        }

        private static float Slope(float3 arm) => arm.y / math.max(kSameDistance, math.length(arm.xz));

        /// <summary>For a road the game rebuilt, whose curve is <paramref name="now"/>: whether
        /// the values are gone from it. Where only the slope of the ends was changed, the curve
        /// with the values lies on the map like the one without, and the heights tell.</summary>
        public static bool IsWithoutValues(in RoadEndShape shape, Bezier4x3 now)
            => IsSameOnMap(shape.road, now)
               && (!IsSameOnMap(shape.road, shape.applied) || HeightGap(shape.road, now) < HeightGap(shape.applied, now));

        private static float HeightGap(Bezier4x3 a, Bezier4x3 b)
            => math.abs(a.a.y - b.a.y) + math.abs(a.b.y - b.b.y) + math.abs(a.c.y - b.c.y) + math.abs(a.d.y - b.d.y);

        /// <summary>Gives a piece of a road, or a longer road made of it, the values of that
        /// road's start: <paramref name="to"/> has its own curve as <see cref="RoadEndShape.applied"/>
        /// and keeps it, and gets the start without values that goes with it.</summary>
        public static void TakeStart(ref RoadEndShape to, in RoadEndShape from)
        {
            to.start = from.start;
            to.road.a = from.road.a;
            to.road.b = from.road.b;
            FollowEnd(ref to.road.a, ref to.road.b, from.applied.a, from.applied.b, to.applied.a, to.applied.b, from.start);
        }

        /// <summary>The same for the end.</summary>
        public static void TakeEnd(ref RoadEndShape to, in RoadEndShape from)
        {
            to.end = from.end;
            to.road.d = from.road.d;
            to.road.c = from.road.c;
            FollowEnd(ref to.road.d, ref to.road.c, from.applied.d, from.applied.c, to.applied.d, to.applied.c, from.end);
        }

        /// <summary>The same shape for a road drawn the other way.</summary>
        public static RoadEndShape Turned(in RoadEndShape shape) => new RoadEndShape
        {
            start = shape.end,
            end = shape.start,
            road = MathUtils.Invert(shape.road),
            applied = MathUtils.Invert(shape.applied),
        };

        /// <summary>Whether <paramref name="now"/> runs against <paramref name="before"/>: the
        /// game turns a road round in place when a one-way street is reversed.</summary>
        public static bool IsTurned(Bezier4x3 before, Bezier4x3 now)
            => math.distance(before.a.xz, now.d.xz) + math.distance(before.d.xz, now.a.xz)
               < math.distance(before.a.xz, now.a.xz) + math.distance(before.d.xz, now.d.xz);

        public static bool IsSame(Bezier4x3 a, Bezier4x3 b)
            => math.distance(a.a, b.a) < kSameDistance && math.distance(a.b, b.b) < kSameDistance
               && math.distance(a.c, b.c) < kSameDistance && math.distance(a.d, b.d) < kSameDistance;

        /// <summary>The same, seen from above.</summary>
        public static bool IsSameOnMap(Bezier4x3 a, Bezier4x3 b)
            => math.distance(a.a.xz, b.a.xz) < kSameDistance && math.distance(a.b.xz, b.b.xz) < kSameDistance
               && math.distance(a.c.xz, b.c.xz) < kSameDistance && math.distance(a.d.xz, b.d.xz) < kSameDistance;

        /// <summary>Length on the map, in metres.</summary>
        public static float Length(Bezier4x3 road) => MathUtils.Length(road.xz);

        /// <summary>How far along the road, from its start or its end, a point beside it
        /// is.</summary>
        public static float DistanceAlong(Bezier4x3 road, float3 point, bool fromStart)
        {
            MathUtils.Distance(road.xz, point.xz, out float t);
            return MathUtils.Length(road.xz, fromStart ? new Bounds1(0f, t) : new Bounds1(t, 1f));
        }
    }
}
