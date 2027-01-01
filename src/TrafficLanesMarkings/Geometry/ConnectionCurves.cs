using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>What came of laying a loop (<see cref="ConnectionCurves.TryLoop"/>).</summary>
    public enum LoopResult
    {
        Built,
        /// <summary>The end point lies inside the loop's circle or hard by it.</summary>
        EndInside,
        /// <summary>Too steep even with the most turns allowed.</summary>
        TooSteep,
        /// <summary>One turn does not climb enough to pass over the one below.</summary>
        TurnsTooClose,
    }

    /// <summary>
    /// The shapes of a road between two points (Edit Network, Connect). The curve is that of
    /// Network Tools' Connect tool (SimpleCurveGenerator), the loop that of Road+'s
    /// (ConnectMath.Spiral). Heights rise evenly from one end to the other.
    /// </summary>
    public static class ConnectionCurves
    {
        /// <summary>Least height between two turns of a loop, in metres, so the road fits under
        /// itself.</summary>
        public const float kClearance = 8f;

        private const int kMaxTurns = 30;
        // How far outside the circle the end point has to be, as a share of the radius.
        private const float kEndMargin = 1.05f;
        // Share of the slope limit a loop uses, so rounding does not carry it over the limit.
        private const float kSlopeMargin = 0.98f;
        // A part of a turn smaller than this, in radians, is none: the end point lies straight
        // ahead.
        private const float kMinTurn = 0.01f;

        // Handle length as a share of the distance: ends that face each other, and ends that
        // look the same way.
        private const float kFacingHandle = 0.33f;
        private const float kTurnedHandle = 0.75f;

        /// <summary>One curve that leaves both points in their direction. Directions point away
        /// from the roads that are there and have length one.</summary>
        public static Bezier4x3 Smooth(float3 start, float3 startDirection, float3 end, float3 endDirection)
        {
            float facing = math.saturate((math.dot(startDirection, -endDirection) + 1f) * 0.5f);
            float handle = math.distance(start, end) * math.lerp(kTurnedHandle, kFacingHandle, facing);
            return new Bezier4x3(start, start + startDirection * handle, end + endDirection * handle, end);
        }

        /// <summary>
        /// Leaves the start in its direction onto a circle, goes round it as many full times as
        /// the slope limit asks for, and leaves it on a straight line to the end point. The
        /// circle is on the side of the end point, or on the other with
        /// <paramref name="otherSide"/>. A slope limit of 0 is no limit.
        ///
        /// <paramref name="pieces"/> gets arcs of at most a quarter turn and the straight, each
        /// starting exactly where the one before ends; it is empty unless the result is
        /// <see cref="LoopResult.Built"/>.
        /// </summary>
        public static LoopResult TryLoop(float3 start, float3 startDirection, float3 end, float maxSlope, float radius, bool otherSide,
            List<Bezier4x3> pieces)
        {
            pieces.Clear();
            float2 toEnd = end.xz - start.xz;
            float2 direction = math.normalizesafe(startDirection.xz, math.normalizesafe(toEnd, new float2(1f, 0f)));
            float2 left = new float2(-direction.y, direction.x);
            float side = math.dot(toEnd, left) >= 0f ? 1f : -1f;
            if (otherSide) side = -side;

            // With the centre on the left the angle around it grows along the way.
            float2 centre = start.xz + left * (radius * side);
            float2 fromCentre = end.xz - centre;
            float distance = math.length(fromCentre);
            if (distance < radius * kEndMargin) return LoopResult.EndInside;

            // Of the two lines from the end point that touch the circle, the one that leaves it
            // in the direction of travel.
            float startAngle = math.atan2(start.z - centre.y, start.x - centre.x);
            float exitAngle = math.atan2(fromCentre.y, fromCentre.x) - side * math.acos(radius / distance);
            float sweep = side * (exitAngle - startAngle);
            sweep -= 2f * math.PI * math.floor(sweep / (2f * math.PI));
            if (sweep < kMinTurn || sweep > 2f * math.PI - kMinTurn) sweep = 0f;
            float straight = math.sqrt(math.max(0f, distance * distance - radius * radius));

            float rise = math.abs(end.y - start.y);
            float limit = maxSlope > 0f ? maxSlope * kSlopeMargin : float.MaxValue;
            int turns = 0;
            while (rise > limit * (radius * (sweep + 2f * math.PI * turns) + straight))
            {
                if (++turns > kMaxTurns) return LoopResult.TooSteep;
            }
            sweep += 2f * math.PI * turns;
            float length = radius * sweep + straight;
            if (turns > 0 && rise / length * 2f * math.PI * radius < kClearance) return LoopResult.TurnsTooClose;

            int arcs = (int)math.ceil(sweep / (math.PI * 0.5f) - 0.0001f);
            float step = sweep / math.max(1, arcs);
            float3 from = start;
            for (int i = 0; i < arcs; i++)
            {
                float nextAngle = startAngle + side * step * (i + 1);
                float3 to = OnCircle(centre, radius, nextAngle, math.lerp(start.y, end.y, radius * step * (i + 1) / length));
                pieces.Add(Arc(from, startAngle + side * step * i, to, side * step, radius));
                from = to;
            }
            // Never without length: the end point is outside the circle.
            pieces.Add(Level(from, math.lerp(from, end, 1f / 3f), math.lerp(from, end, 2f / 3f), end));
            return LoopResult.Built;
        }

        /// <summary>A part of a circle, at most a little over a quarter of it: from a point on it at
        /// <paramref name="fromAngle"/> to one <paramref name="sweep"/> further round. Angles grow
        /// from x to z; a negative sweep goes the other way.</summary>
        public static Bezier4x3 Arc(float3 from, float fromAngle, float3 to, float sweep, float radius)
        {
            float side = sweep < 0f ? -1f : 1f;
            float handle = 4f / 3f * math.tan(math.abs(sweep) * 0.25f) * radius;
            return Level(from, from + Along(fromAngle, side) * handle, to - Along(fromAngle + sweep, side) * handle, to);
        }

        /// <summary>The direction of travel at an angle of the circle.</summary>
        private static float3 Along(float angle, float side) => new float3(-math.sin(angle), 0f, math.cos(angle)) * side;

        internal static float3 OnCircle(float2 centre, float radius, float angle, float height)
            => new float3(centre.x + radius * math.cos(angle), height, centre.y + radius * math.sin(angle));

        /// <summary>The curve with an even slope from end to end.</summary>
        private static Bezier4x3 Level(float3 a, float3 b, float3 c, float3 d)
        {
            b.y = math.lerp(a.y, d.y, 1f / 3f);
            c.y = math.lerp(a.y, d.y, 2f / 3f);
            return new Bezier4x3(a, b, c, d);
        }
    }
}
