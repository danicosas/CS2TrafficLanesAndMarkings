using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The line a guardrail or fence follows along one side of a road: just inside the road's edge,
    /// and round the road's part of the corner at the junctions at both ends, so that it meets the
    /// one of the road beside it. The rules are those of the mod Highway Guardrails.
    /// </summary>
    internal static class RoadEdgeCurves
    {
        // How far inside the edge, in metres, and at most this part of the road's width.
        private const float kInset = 0.42f;
        private const float kMaxInset = 0.09f;
        // A corner begins no further from the end of the road's edge than this.
        private const float kMeets = 1.5f;
        // A piece shorter than this has no room for the model once; the piece beside it reaches over
        // it instead.
        private const float kShort = 1.5f;

        /// <summary>Adds the curves of one side, one after the other as the road runs.</summary>
        /// <param name="left">The side, as seen along the road.</param>
        public static void Collect(EntityManager em, Entity edge, bool left, List<Bezier4x3> curves)
        {
            var road = em.GetComponentData<EdgeGeometry>(edge);
            float share = Share(road, left);
            Add(MathUtils.Lerp(road.m_Start.m_Left, road.m_Start.m_Right, share), curves);
            Add(MathUtils.Lerp(road.m_End.m_Left, road.m_End.m_Right, share), curves);
            if (curves.Count == 0) return;

            var ends = em.GetComponentData<Edge>(edge);
            if (em.HasComponent<StartNodeGeometry>(edge)
                && TryGetCorner(em, ends.m_Start, em.GetComponentData<StartNodeGeometry>(edge).m_Geometry, road.m_Start.m_Left.a, road.m_Start.m_Right.a, left, out Bezier4x3 before))
            {
                // It was read from the road into the junction.
                if (MathUtils.Length(before) >= kShort) curves.Insert(0, MathUtils.Invert(before));
                else curves[0] = StartAt(curves[0], before.d);
            }
            if (em.HasComponent<EndNodeGeometry>(edge)
                && TryGetCorner(em, ends.m_End, em.GetComponentData<EndNodeGeometry>(edge).m_Geometry, road.m_End.m_Left.d, road.m_End.m_Right.d, left, out Bezier4x3 after))
            {
                if (MathUtils.Length(after) >= kShort) curves.Add(after);
                else curves[curves.Count - 1] = MathUtils.Invert(StartAt(MathUtils.Invert(curves[curves.Count - 1]), after.d));
            }
        }

        /// <summary>Where across the road the line is, from 0 at its left edge to 1 at its
        /// right.</summary>
        public static float Share(in EdgeGeometry road, bool left)
        {
            float width = math.distance(road.m_Start.m_Left.a, road.m_Start.m_Right.a);
            float inset = math.min(kInset / math.max(0.01f, width), kMaxInset);
            return left ? inset : 1f - inset;
        }

        private static void Add(Bezier4x3 curve, List<Bezier4x3> curves)
        {
            float length = MathUtils.Length(curve);
            if (length < 0.01f) return;
            if (length < kShort && curves.Count > 0) curves[curves.Count - 1] = MathUtils.Invert(StartAt(MathUtils.Invert(curves[curves.Count - 1]), curve.d));
            else if (curves.Count > 0 && MathUtils.Length(curves[curves.Count - 1]) < kShort) curves[curves.Count - 1] = StartAt(curve, curves[curves.Count - 1].a);
            else curves.Add(curve);
        }

        /// <summary>The curve with its start moved.</summary>
        private static Bezier4x3 StartAt(Bezier4x3 curve, float3 start)
        {
            curve.b += start - curve.a;
            curve.a = start;
            return curve;
        }

        /// <summary>The line round the road's part of a junction, from the road into it. None at a
        /// dead end.</summary>
        /// <param name="edgeLeft">Where the road's own left edge ends at the junction, and
        /// <paramref name="edgeRight"/> its right one.</param>
        private static bool TryGetCorner(EntityManager em, Entity node, in EdgeNodeGeometry junction, float3 edgeLeft, float3 edgeRight, bool left, out Bezier4x3 corner)
        {
            corner = default;
            if (!em.HasBuffer<ConnectedEdge>(node) || em.GetBuffer<ConnectedEdge>(node, isReadOnly: true).Length < 2) return false;
            // The outer two of the four lines the surface is made of. At a roundabout the first
            // half has both.
            Bezier4x3 one = junction.m_Left.m_Left;
            Bezier4x3 two = junction.m_MiddleRadius > 0f ? junction.m_Left.m_Right : junction.m_Right.m_Right;
            // They are left and right as seen into the junction, which at the start of a road is the
            // other way round.
            if (Gap(one, edgeRight) + Gap(two, edgeLeft) < Gap(one, edgeLeft) + Gap(two, edgeRight)) (one, two) = (two, one);
            one = From(one, edgeLeft);
            two = From(two, edgeRight);
            if (math.distance(left ? one.a : two.a, left ? edgeLeft : edgeRight) > kMeets) return false;
            float width = math.distance(edgeLeft, edgeRight);
            float inset = math.min(kInset / math.max(0.01f, width), kMaxInset);
            corner = MathUtils.Lerp(one, two, left ? inset : 1f - inset);
            return MathUtils.Length(corner) > 0.01f;
        }

        /// <summary>The distance to the nearer end of a curve.</summary>
        private static float Gap(in Bezier4x3 curve, float3 point) => math.min(math.distance(curve.a, point), math.distance(curve.d, point));

        /// <summary>The curve in the direction that begins nearer to a point.</summary>
        private static Bezier4x3 From(in Bezier4x3 curve, float3 point)
            => math.distancesq(curve.d, point) < math.distancesq(curve.a, point) ? MathUtils.Invert(curve) : curve;
    }
}
