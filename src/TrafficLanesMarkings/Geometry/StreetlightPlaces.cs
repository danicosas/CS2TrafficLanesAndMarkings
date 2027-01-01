using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// Where a streetlight can stand on a road. Across the road that is where the parts of the
    /// road type have a place for one (the objects of its net pieces, NetPieceObject), also where
    /// the game leaves it out because the light of the other side is near; along the road it is
    /// worked out the way SecondaryObjectSystem places the objects of a road.
    /// </summary>
    internal static class StreetlightPlaces
    {
        public const int kLeft = -1;
        public const int kMedian = 0;
        public const int kRight = 1;

        // Closer to the middle than this is the middle.
        private const float kMiddle = 0.25f;
        // From the edge of a road that has no place for a light on either side.
        private const float kFromEdge = 0.75f;
        private const float kMinRoadWidth = 2f;
        private const float kMinMedianWidth = 1f;
        private const float kBesideLane = 0.3f;
        // A place for the lamps of a path counts only when there is no other.
        private const float kPathLampRank = 1000f;

        /// <summary>The place across the road for one side of an edge: metres from its middle, to
        /// the right, and the height above the road. A side without a place of its own takes that
        /// of the other side mirrored, or stands at the edge of the road. False only for a median
        /// the road does not have.</summary>
        /// <param name="light">The light the road type has at that place, mostly a stand-in;
        /// Entity.Null when neither side has one.</param>
        public static bool TryGetPlace(EntityManager em, Entity composition, int side, out float2 place, out Entity light)
        {
            place = default;
            light = Entity.Null;
            if (!em.HasComponent<NetCompositionData>(composition) || !em.HasBuffer<NetCompositionPiece>(composition)) return false;
            var road = em.GetComponentData<NetCompositionData>(composition);
            if (!(road.m_Width >= kMinRoadWidth)) return false;

            float2 other = default;
            Entity otherLight = Entity.Null;
            float best = float.MaxValue, otherBest = float.MaxValue;
            var pieces = em.GetBuffer<NetCompositionPiece>(composition, isReadOnly: true);
            for (int i = 0; i < pieces.Length; i++)
            {
                NetCompositionPiece piece = pieces[i];
                if (!em.HasBuffer<NetPieceObject>(piece.m_Piece)) continue;
                bool inverted = (piece.m_SectionFlags & NetSectionFlags.Invert) != 0;
                bool median = (piece.m_SectionFlags & NetSectionFlags.Median) != 0;
                CompositionFlags flags = inverted ? NetCompositionHelpers.InvertCompositionFlags(road.m_Flags) : road.m_Flags;
                var objects = em.GetBuffer<NetPieceObject>(piece.m_Piece, isReadOnly: true);
                for (int k = 0; k < objects.Length; k++)
                {
                    NetPieceObject item = objects[k];
                    if (!em.HasComponent<StreetLightData>(item.m_Prefab) || !NetCompositionHelpers.TestObjectFlags(item, flags, piece.m_SectionFlags)) continue;
                    var at = new float2(piece.m_Offset.x + (inverted ? -item.m_Position.x : item.m_Position.x),
                        piece.m_Offset.y + item.m_Position.y + item.m_Offset.y);
                    float rank = math.abs(at.x) + (em.GetComponentData<StreetLightData>(item.m_Prefab).m_Layer == StreetLightLayer.Default ? 0f : kPathLampRank);
                    int itsSide = median || math.abs(at.x) <= kMiddle ? kMedian : at.x < 0f ? kLeft : kRight;
                    if (itsSide == side)
                    {
                        if (rank < best) { best = rank; place = at; light = item.m_Prefab; }
                    }
                    else if (itsSide != kMedian && rank < otherBest)
                    {
                        otherBest = rank;
                        other = at;
                        otherLight = item.m_Prefab;
                    }
                }
            }
            if (best < float.MaxValue) return true;
            light = otherLight;
            if (side == kMedian)
            {
                if (!TryGetBareMedian(em, composition, pieces, out place.x)) return false;
                place.y = other.y;
                return true;
            }
            place = otherBest < float.MaxValue ? new float2(-other.x, other.y) : new float2(side * (road.m_Width * 0.5f - kFromEdge), 0f);
            return true;
        }

        /// <summary>The middle of a median the road type has no light on: wide enough, and with no
        /// lane there.</summary>
        private static bool TryGetBareMedian(EntityManager em, Entity composition, DynamicBuffer<NetCompositionPiece> pieces, out float x)
        {
            x = 0f;
            int section = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < pieces.Length; i++)
            {
                if ((pieces[i].m_SectionFlags & NetSectionFlags.Median) == 0 || pieces[i].m_Size.x <= 0f || math.abs(pieces[i].m_Offset.x) >= nearest) continue;
                nearest = math.abs(pieces[i].m_Offset.x);
                section = pieces[i].m_SectionIndex;
            }
            if (nearest == float.MaxValue) return false;

            float from = float.MaxValue, to = float.MinValue;
            for (int i = 0; i < pieces.Length; i++)
            {
                if ((pieces[i].m_SectionFlags & NetSectionFlags.Median) == 0 || pieces[i].m_SectionIndex != section || pieces[i].m_Size.x <= 0f) continue;
                from = math.min(from, pieces[i].m_Offset.x - pieces[i].m_Size.x * 0.5f);
                to = math.max(to, pieces[i].m_Offset.x + pieces[i].m_Size.x * 0.5f);
            }
            if (to - from < kMinMedianWidth) return false;
            x = (from + to) * 0.5f;

            if (!em.HasBuffer<NetCompositionLane>(composition)) return true;
            var lanes = em.GetBuffer<NetCompositionLane>(composition, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                if ((lanes[i].m_Flags & LaneFlags.Master) != 0 || (lanes[i].m_Flags & (LaneFlags.Road | LaneFlags.Track | LaneFlags.Parking)) == 0) continue;
                if (!em.HasComponent<NetLaneData>(lanes[i].m_Lane)) continue;
                if (math.abs(lanes[i].m_Position.x - x) < em.GetComponentData<NetLaneData>(lanes[i].m_Lane).m_Width * 0.5f + kBesideLane) return false;
            }
            return true;
        }

        /// <summary>The length of the road between the junctions at its ends, as the game measures
        /// it to place objects.</summary>
        public static float Length(in EdgeGeometry road) => road.m_Start.middleLength + road.m_End.middleLength;

        /// <summary>The middle of the road where a junction begins.</summary>
        public static float3 End(in EdgeGeometry road, bool atStart)
            => atStart ? (road.m_Start.m_Left.a + road.m_Start.m_Right.a) * 0.5f : (road.m_End.m_Left.d + road.m_End.m_Right.d) * 0.5f;

        /// <summary>A light <paramref name="distance"/> metres along the road, upright, with its
        /// arm reaching over the road.</summary>
        /// <param name="place">From <see cref="TryGetPlace"/> for <paramref name="side"/>.</param>
        /// <param name="armAngle">StreetlightModels.ArmAngle of the model.</param>
        public static Transform At(in EdgeGeometry road, float width, float distance, float2 place, int side, float armAngle)
        {
            float3 position = Point(road, width, distance, place.x, out float2 along);
            position.y += place.y;
            var right = new float3(along.y, 0f, -along.x);
            quaternion facing = quaternion.LookRotationSafe(side == kRight ? -right : right, math.up());
            return new Transform(position, math.mul(facing, quaternion.RotateY(-armAngle)));
        }

        /// <summary>The place on a road <paramref name="distance"/> metres along it and
        /// <paramref name="across"/> metres to the right of its middle, and the way the road runs
        /// there.</summary>
        public static float3 Point(in EdgeGeometry road, float width, float distance, float across, out float2 along)
        {
            float first = road.m_Start.middleLength;
            bool secondHalf = distance > first;
            var half = secondHalf ? road.m_End : road.m_Start;
            float within = secondHalf ? distance - first : distance;
            var t = new Bounds1(0f, 1f);
            if (within > 0.001f) MathUtils.ClampLength(MathUtils.Lerp(half.m_Left, half.m_Right, 0.5f).xz, ref t, within);
            else t.max = 0f;

            Bezier4x3 curve = MathUtils.Lerp(half.m_Left, half.m_Right, across / math.max(1f, width) + 0.5f);
            along = math.normalizesafe(MathUtils.Tangent(curve, t.max).xz, new float2(0f, 1f));
            return MathUtils.Position(curve, t.max);
        }

        /// <summary>How far along a road, as <see cref="Point"/> counts it, a place is.</summary>
        public static float DistanceTo(in EdgeGeometry road, float2 place)
        {
            Bezier4x2 first = MathUtils.Lerp(road.m_Start.m_Left, road.m_Start.m_Right, 0.5f).xz;
            Bezier4x2 second = MathUtils.Lerp(road.m_End.m_Left, road.m_End.m_Right, 0.5f).xz;
            float toFirst = MathUtils.Distance(first, place, out float t1);
            float toSecond = MathUtils.Distance(second, place, out float t2);
            return toFirst <= toSecond
                ? MathUtils.Length(first, new Bounds1(0f, t1))
                : road.m_Start.middleLength + MathUtils.Length(second, new Bounds1(0f, t2));
        }
    }
}
