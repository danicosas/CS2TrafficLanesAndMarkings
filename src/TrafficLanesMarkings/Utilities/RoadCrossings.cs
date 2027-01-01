using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>A place where two roads run across each other, seen from above, without a
    /// junction.</summary>
    public struct RoadCrossing
    {
        public Entity first;
        public Entity second;
        /// <summary>Where on each road's curve, from 0 to 1.</summary>
        public float firstPosition;
        public float secondPosition;
        /// <summary>Halfway between the heights of the two.</summary>
        public float3 point;
        /// <summary>Width of the wider road, in metres.</summary>
        public float width;
    }

    /// <summary>Finds places where two roads cross without a junction (Edit Network, Intersect).
    /// Main thread.</summary>
    public static class RoadCrossings
    {
        // How far from the roads' surface the cursor may be, in metres; the reach the tools use
        // for picking a junction (TLMToolSystemBase).
        private const float kReach = 8f;
        // Roads further from the cursor than this, in metres, are not looked at: half the width
        // of the widest roads and the reach.
        private const float kSearchRange = 30f;
        // BezierIntersection is made for lines of a few metres and stops within a metre or so of
        // where two roads cross; these steps find the place itself.
        private const int kRefineSteps = 8;
        // Curves that stay further apart than this, in metres, do not cross; two finds closer
        // than this are one crossing.
        private const float kMeetDistance = 0.05f;
        // Sine of the smallest angle between two roads that cross. Less is a road that lies on
        // another.
        private const float kLeastSine = 0.001f;

        private static readonly List<Entity> s_Nearby = new List<Entity>();
        private static readonly List<Entity> s_Roads = new List<Entity>();
        private static readonly List<float2> s_Places = new List<float2>();

        /// <summary>The crossing nearest to the cursor, or false when there is none by it. With
        /// <paramref name="underground"/>, for the underground view, two roads that both lie on the
        /// surface are passed over.</summary>
        public static bool TryFind(EntityManager em, Game.Net.SearchSystem search, float3 cursor, bool underground, out RoadCrossing crossing)
        {
            crossing = default;
            CollectRoads(em, search, cursor);
            float nearest = float.MaxValue;
            for (int i = 0; i < s_Roads.Count; i++)
            {
                for (int k = i + 1; k < s_Roads.Count; k++)
                {
                    Entity first = s_Roads[i], second = s_Roads[k];
                    if (underground && !SpeedLimitUtils.IsUnderground(em, first) && !SpeedLimitUtils.IsUnderground(em, second)) continue;
                    float width = math.max(WidthOf(em, first), WidthOf(em, second));
                    var firstCurve = em.GetComponentData<Curve>(first).m_Bezier;
                    var secondCurve = em.GetComponentData<Curve>(second).m_Bezier;
                    CollectPlaces(firstCurve, secondCurve);
                    for (int p = 0; p < s_Places.Count; p++)
                    {
                        float2 place = s_Places[p];
                        float3 point = (MathUtils.Position(firstCurve, place.x) + MathUtils.Position(secondCurve, place.y)) * 0.5f;
                        if (math.distance(point.xz, cursor.xz) > width * 0.5f + kReach) continue;
                        // Of roads above each other the ones the cursor is on.
                        float distance = math.distance(point, cursor);
                        if (distance >= nearest || IsAtSharedNode(em, first, second, point)) continue;
                        nearest = distance;
                        crossing = new RoadCrossing
                        {
                            first = first,
                            second = second,
                            firstPosition = place.x,
                            secondPosition = place.y,
                            point = point,
                            width = width,
                        };
                    }
                }
            }
            return crossing.first != Entity.Null;
        }

        /// <summary>Puts where the two curves cross, seen from above, into
        /// <see cref="s_Places"/>: the positions on the first and on the second. Each crossing is
        /// there once, whichever way the cursor came.</summary>
        private static void CollectPlaces(Bezier4x3 first, Bezier4x3 second)
        {
            s_Places.Clear();
            var hits = BezierIntersection.Intersect(first, second);
            for (int h = 0; h < hits.Count; h++)
            {
                var place = new float2(hits[h].tA, hits[h].tB);
                if (!TryRefine(first, second, ref place)) continue;
                float2 point = MathUtils.Position(first, place.x).xz;
                bool known = false;
                for (int i = 0; i < s_Places.Count && !known; i++)
                    known = math.distance(MathUtils.Position(first, s_Places[i].x).xz, point) <= kMeetDistance;
                if (!known) s_Places.Add(place);
            }
        }

        /// <summary>Moves the two positions to where the curves cross (Newton's method); false
        /// when they do not cross there.</summary>
        private static bool TryRefine(Bezier4x3 first, Bezier4x3 second, ref float2 place)
        {
            for (int i = 0; i < kRefineSteps; i++)
            {
                float2 gap = MathUtils.Position(first, place.x).xz - MathUtils.Position(second, place.y).xz;
                float2 alongFirst = MathUtils.Tangent(first, place.x).xz;
                float2 alongSecond = MathUtils.Tangent(second, place.y).xz;
                float turn = Cross(alongFirst, alongSecond);
                if (math.abs(turn) <= kLeastSine * math.length(alongFirst) * math.length(alongSecond)) return false;
                place = math.saturate(place + new float2(-Cross(gap, alongSecond), Cross(alongFirst, gap)) / turn);
            }
            return math.distance(MathUtils.Position(first, place.x).xz, MathUtils.Position(second, place.y).xz) <= kMeetDistance;
        }

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;

        /// <summary>A node both roads end at, or Entity.Null.</summary>
        public static Entity SharedNode(EntityManager em, Entity first, Entity second)
        {
            var ends = em.GetComponentData<Edge>(first);
            if (RouteUtils.Touches(em, second, ends.m_Start)) return ends.m_Start;
            return RouteUtils.Touches(em, second, ends.m_End) ? ends.m_End : Entity.Null;
        }

        /// <summary>The curves of two roads that end at one junction meet there.</summary>
        private static bool IsAtSharedNode(EntityManager em, Entity first, Entity second, float3 point)
        {
            Entity node = SharedNode(em, first, second);
            return node != Entity.Null
                   && math.distance(em.GetComponentData<Node>(node).m_Position.xz, point.xz) <= JunctionUtils.RingDiameter(em, node) * 0.5f;
        }

        private static void CollectRoads(EntityManager em, Game.Net.SearchSystem search, float3 cursor)
        {
            s_Roads.Clear();
            NearbyNets.Collect(search, cursor, kSearchRange, s_Nearby);
            for (int i = 0; i < s_Nearby.Count; i++)
            {
                Entity road = s_Nearby[i];
                if (RouteUtils.IsRoad(em, road) && em.HasComponent<Curve>(road)) s_Roads.Add(road);
            }
        }

        private static float WidthOf(EntityManager em, Entity road)
        {
            Entity prefab = em.GetComponentData<PrefabRef>(road).m_Prefab;
            return em.HasComponent<NetGeometryData>(prefab) ? em.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth : 0f;
        }
    }
}
