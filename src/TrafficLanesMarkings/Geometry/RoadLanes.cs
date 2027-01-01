using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>A lane vehicles or bicycles drive on, as the road type lays it out.</summary>
    public struct RoadLane
    {
        /// <summary>The game's number of the lane (NetCompositionLane.m_Index).</summary>
        public byte index;
        /// <summary>Its middle, in metres of the road type from the road's middle, positive towards
        /// the edge's right side.</summary>
        public float lateralM;
        public float widthM;
        /// <summary>Traffic runs from the edge's end to its start.</summary>
        public bool against;
    }

    /// <summary>
    /// Places on a road given across and along it: the lanes of its type, and the point at so many
    /// metres from the road's middle and so many from its start. The point is found the way the
    /// game places the objects of a road, its own lane arrows among them
    /// (SecondaryObjectSystem.CreateSecondaryEdgeObjects): a share of the way from one kerb curve to
    /// the other, so it lies on the road's surface at any width, lean and slope. Main thread; reads
    /// only.
    /// </summary>
    public static class RoadLanes
    {
        /// <summary>Two lanes whose middles are closer than this are the same lane, in metres.
        /// Lanes are at least a metre wide.</summary>
        public const float kSameLaneM = 0.5f;

        /// <summary>The road's lanes, left to right as seen from its start. Paths of the two
        /// directions that share one lane count once.</summary>
        public static void Collect(EntityManager em, Entity edge, List<RoadLane> into)
        {
            into.Clear();
            if (!em.HasComponent<Composition>(edge)) return;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasBuffer<NetCompositionLane>(composition)) return;
            var lanes = em.GetBuffer<NetCompositionLane>(composition, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i];
                if ((lane.m_Flags & LaneFlags.Road) == 0) continue;
                if ((lane.m_Flags & (LaneFlags.Master | LaneFlags.Secondary | LaneFlags.Utility)) != 0) continue;
                if (!em.HasComponent<NetLaneData>(lane.m_Lane) || Find(into, lane.m_Position.x) >= 0) continue;
                into.Add(new RoadLane
                {
                    index = lane.m_Index,
                    lateralM = lane.m_Position.x,
                    widthM = em.GetComponentData<NetLaneData>(lane.m_Lane).m_Width,
                    against = (lane.m_Flags & LaneFlags.Invert) != 0,
                });
            }
            into.Sort((a, b) => a.lateralM.CompareTo(b.lateralM));
        }

        /// <summary>The lane whose middle is at <paramref name="lateralM"/>, or -1.</summary>
        public static int Find(List<RoadLane> lanes, float lateralM)
        {
            int best = -1;
            float nearest = kSameLaneM;
            for (int i = 0; i < lanes.Count; i++)
            {
                float distance = math.abs(lanes[i].lateralM - lateralM);
                if (distance >= nearest) continue;
                nearest = distance;
                best = i;
            }
            return best;
        }
    }

    /// <summary>The surface of one road, between its two ends; see <see cref="RoadLanes"/>.</summary>
    public readonly struct RoadSurface
    {
        private readonly EdgeGeometry _geometry;
        private readonly Bezier4x3 _startMiddle;
        private readonly Bezier4x3 _endMiddle;
        private readonly float _startLength;
        private readonly float _typeWidth;

        /// <summary>Metres along the middle of the road, from one end to the other.</summary>
        public readonly float length;

        private RoadSurface(in EdgeGeometry geometry, float typeWidth)
        {
            _geometry = geometry;
            _typeWidth = typeWidth;
            _startMiddle = MathUtils.Lerp(geometry.m_Start.m_Left, geometry.m_Start.m_Right, 0.5f);
            _endMiddle = MathUtils.Lerp(geometry.m_End.m_Left, geometry.m_End.m_Right, 0.5f);
            _startLength = MathUtils.Length(_startMiddle.xz);
            length = _startLength + MathUtils.Length(_endMiddle.xz);
        }

        /// <summary>False for what is no road, and while the game has not built its geometry.</summary>
        public static bool TryGet(EntityManager em, Entity edge, out RoadSurface road)
        {
            road = default;
            if (edge == Entity.Null || !em.Exists(edge) || !em.HasComponent<EdgeGeometry>(edge)) return false;
            if (!MarkingEdgeLineExtractor.TryGetWidth(em, edge, out float typeWidth)) return false;
            road = new RoadSurface(em.GetComponentData<EdgeGeometry>(edge), typeWidth);
            return road.length > 0.1f;
        }

        /// <summary>The point <paramref name="lateralM"/> from the middle of the road type and
        /// <paramref name="distanceM"/> from the road's start.</summary>
        public float3 At(float lateralM, float distanceM)
        {
            Locate(distanceM, out var half, out float t);
            return math.lerp(MathUtils.Position(half.m_Left, t), MathUtils.Position(half.m_Right, t), lateralM / _typeWidth + 0.5f);
        }

        /// <summary>How many times as wide as its type the road is there.</summary>
        public float WidthFactor(float distanceM)
        {
            Locate(distanceM, out var half, out float t);
            return math.distance(MathUtils.Position(half.m_Left, t).xz, MathUtils.Position(half.m_Right, t).xz) / _typeWidth;
        }

        /// <summary>Where a point is across and along the road, the opposite of
        /// <see cref="At"/>. False when it is not between the road's two ends.</summary>
        public bool TryFind(float3 point, out float lateralM, out float distanceM)
        {
            distanceM = 0f;
            if (!MarkingEdgeLineExtractor.TryGetLateral(_geometry, _typeWidth, point, out lateralM, out _)) return false;
            float2 into = math.normalizesafe(MathUtils.Tangent(_startMiddle, 0f).xz);
            float2 onward = math.normalizesafe(MathUtils.Tangent(_endMiddle, 1f).xz);
            if (math.dot(point.xz - _startMiddle.a.xz, into) < 0f || math.dot(point.xz - _endMiddle.d.xz, onward) > 0f) return false;
            float toStart = MathUtils.Distance(_startMiddle.xz, point.xz, out float startAt);
            float toEnd = MathUtils.Distance(_endMiddle.xz, point.xz, out float endAt);
            distanceM = toStart <= toEnd
                ? MathUtils.Length(_startMiddle.xz, new Bounds1(0f, startAt))
                : _startLength + MathUtils.Length(_endMiddle.xz, new Bounds1(0f, endAt));
            return true;
        }

        private void Locate(float distanceM, out Segment half, out float t)
        {
            bool first = distanceM <= _startLength;
            half = first ? _geometry.m_Start : _geometry.m_End;
            float along = math.max(0f, first ? distanceM : distanceM - _startLength);
            var bounds = new Bounds1(0f, 1f);
            t = 0f;
            if (along <= 0f) return;
            MathUtils.ClampLength((first ? _startMiddle : _endMiddle).xz, ref bounds, along);
            t = bounds.max;
        }
    }
}
