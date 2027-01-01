using Colossal.Mathematics;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>The curve of a road when one of its ends goes to another node (Edit Network, Join
    /// nodes and Split node).</summary>
    public static class MovedRoadCurve
    {
        // A road whose two ends are closer together than this, in metres, has no direction from
        // one to the other that could be turned.
        private const float kShortChord = 1f;

        /// <summary>Puts one end of <paramref name="road"/> at <paramref name="place"/>. As in the
        /// first game's Network Multitool (BaseMode.RelinkSegment), both ends of the road turn by
        /// as much as the line between them does, so a straight road stays straight and a bend
        /// keeps its shape. The heights change evenly from the end that stays to the one that
        /// moves.</summary>
        public static Bezier4x3 MoveEnd(Bezier4x3 road, bool atStart, float3 place)
        {
            if (atStart) return MathUtils.Invert(MoveEnd(MathUtils.Invert(road), false, place));
            float2 before = road.d.xz - road.a.xz;
            float2 after = place.xz - road.a.xz;
            float rise = place.y - road.d.y;
            var moved = road;
            if (math.length(before) < kShortChord)
            {
                moved.c.xz += place.xz - road.d.xz;
            }
            else
            {
                // The turn and the stretch that take the one line to the other.
                float2 turn = new float2(math.dot(before, after), before.x * after.y - before.y * after.x) / math.lengthsq(before);
                moved.b.xz = road.a.xz + Turn(road.b.xz - road.a.xz, turn);
                moved.c.xz = road.a.xz + Turn(road.c.xz - road.a.xz, turn);
            }
            moved.b.y += rise / 3f;
            moved.c.y += rise * 2f / 3f;
            moved.d = place;
            return moved;
        }

        private static float2 Turn(float2 arm, float2 turn)
            => new float2(arm.x * turn.x - arm.y * turn.y, arm.x * turn.y + arm.y * turn.x);
    }
}
