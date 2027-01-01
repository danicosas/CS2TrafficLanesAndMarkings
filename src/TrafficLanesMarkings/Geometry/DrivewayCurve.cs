using Colossal.Mathematics;
using Game.Net;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The short lane between a driveway at a junction and a lane inside the junction, worked out as
    /// the game does it (LaneSystem.CreateNodeLane and CreateNodeConnectionLane): which lane is the
    /// nearest one, and the path to it. Used in the lane system's Burst job and, for the same answer,
    /// before an island is built (IslandLanes).
    /// </summary>
    public static class DrivewayCurve
    {
        /// <summary>How near a lane is to a driveway that points <paramref name="ahead"/> into the
        /// junction, and where on the lane that is: the game joins the nearest one.</summary>
        public static float Distance(Bezier4x3 lane, float3 driveway, float3 ahead, out float place)
        {
            float reach = math.length(MathUtils.Size(MathUtils.Bounds(lane) | driveway));
            float distance = MathUtils.Distance(lane, new Line3.Segment(driveway, driveway + ahead * reach), out float2 t);
            place = t.x;
            return distance + reach * t.y;
        }

        /// <summary>The path from the lane to the driveway. <paramref name="isSource"/>: vehicles come
        /// out of the driveway there and join the lane further along.</summary>
        public static Bezier4x3 Join(Bezier4x3 lane, float place, float3 driveway, float3 ahead, bool isSource)
        {
            float length = math.sqrt(math.distance(driveway, MathUtils.Position(lane, place)));
            if (isSource)
            {
                Bounds1 range = new Bounds1(place, 1f);
                MathUtils.ClampLength(lane, ref range, ref length);
                place = range.max;
            }
            else
            {
                Bounds1 range = new Bounds1(0f, place);
                MathUtils.ClampLengthInverse(lane, ref range, ref length);
                place = range.min;
            }
            float3 position = MathUtils.Position(lane, place);
            if (math.distance(driveway, position) < 0.01f) return NetUtils.StraightCurve(position, driveway);
            float3 tangent = MathUtils.Tangent(lane, place);
            tangent = MathUtils.Normalize(tangent, tangent.xz);
            return NetUtils.FitCurve(position, isSource ? -tangent : tangent, -ahead, driveway);
        }
    }
}
