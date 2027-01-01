using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;
using CarLane = Game.Net.CarLane;
using Composition = Game.Net.Composition;
using Edge = Game.Net.Edge;
using ParkingLane = Game.Net.ParkingLane;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Where a post can stand. A place is tested against all roads and tracks there, not only those of
    /// the sign's junction: against their surface, which the game keeps for each road and for its share
    /// of the junctions at its ends, with the tests the game makes for its own round posts
    /// (Net.ValidationHelpers, CheckOverlap3D and CheckOverlap2D), and against the lanes on them. Main
    /// thread only.
    /// </summary>
    internal sealed class SignGround
    {
        // What a road is that a sign must not stand on.
        private const CompositionState kInUse = CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes
            | CompositionState.HasForwardTrackLanes | CompositionState.HasBackwardTrackLanes | CompositionState.HasPedestrianLanes;
        private const CompositionState kNoSurface = CompositionState.Marker | CompositionState.Airspace;
        // Metres at both ends of a crossing that lie on the pavement.
        private const float kPavement = 2.5f;
        // Metres above and below a place in which roads on the ground are looked for: all there are.
        private const float kAnyHeight = 10000f;

        private readonly EntityManager _em;
        private readonly Game.Net.SearchSystem _search;
        private readonly TerrainSystem _terrain;
        private readonly List<Entity> _nets = new List<Entity>();

        /// <summary>Around all places asked about since <see cref="Forget"/>.</summary>
        public Bounds2 Seen { get; private set; }

        public SignGround(EntityManager em, Game.Net.SearchSystem search, TerrainSystem terrain)
        {
            _em = em;
            _search = search;
            _terrain = terrain;
            Forget();
        }

        public void Forget() => Seen = new Bounds2(float.MaxValue, float.MinValue);

        /// <summary>The height of the ground.</summary>
        public float Height(float3 place)
        {
            TerrainHeightData heights = _terrain.GetHeightData();
            return TerrainUtils.SampleHeight(ref heights, place);
        }

        /// <summary>Whether nothing a road or track consists of is within so many metres of the place,
        /// between these heights in the world.</summary>
        /// <param name="onGround">What is asked about stands on the ground. A road that lies on the
        /// ground too is then in its way at any height, as for the game: the height of the ground is not
        /// exact beside a road in a cutting or on a bank, and is the old one for a while after a road is
        /// built.</param>
        public bool IsOffRoad(float3 place, float radius, Bounds1 heights, bool onGround)
        {
            Seen |= new Bounds2(place.xz - radius, place.xz + radius);
            Collect(place, radius, heights, onGround ? kAnyHeight : 0f);
            var bounds = new Bounds3(new float3(place.x - radius, heights.min, place.z - radius), new float3(place.x + radius, heights.max, place.z + radius));
            var post = new Cylinder3 { circle = new Circle2(radius, place.xz), height = heights, rotation = quaternion.identity };
            for (int i = 0; i < _nets.Count; i++)
                if (MeetsSurface(_nets[i], post, bounds, onGround)) return false;
            return IsOffLanes(place, radius, heights);
        }

        /// <summary>Whether no vehicle drives or parks and nobody crosses the road within so many
        /// metres of the place. For a sign on the pavement, which is part of the road.</summary>
        /// <param name="node">The junction the place is at.</param>
        public bool IsOffLanes(Entity node, float3 place, float radius, Bounds1 heights)
        {
            if (MeetsLane(node, place, radius, heights)) return false;
            Collect(place, radius, heights, 0f);
            _nets.Remove(node);
            return IsOffLanes(place, radius, heights);
        }

        private bool IsOffLanes(float3 place, float radius, Bounds1 heights)
        {
            for (int i = 0; i < _nets.Count; i++)
                if (MeetsLane(_nets[i], place, radius, heights)) return false;
            return true;
        }

        /// <param name="further">Metres above and below these heights that are looked at too.</param>
        private void Collect(float3 place, float radius, Bounds1 heights, float further)
        {
            float reach = math.max(radius, (heights.max - heights.min) * 0.5f);
            NearbyNets.Collect(_search, new Bounds3(new float3(place.x - reach, heights.min - further, place.z - reach),
                new float3(place.x + reach, heights.max + further, place.z + reach)), _nets);
        }

        private bool MeetsSurface(Entity net, in Cylinder3 post, in Bounds3 bounds, bool onGround)
        {
            if (!_em.TryGetComponent(net, out Composition composition) || _em.HasComponent<Deleted>(net)
                || !_em.TryGetComponent(net, out Edge ends) || !_em.TryGetComponent(net, out EdgeGeometry road)
                || !_em.TryGetComponent(net, out StartNodeGeometry start) || !_em.TryGetComponent(net, out EndNodeGeometry end)
                || !_em.TryGetComponent(composition.m_Edge, out NetCompositionData roadPiece)
                || !_em.TryGetComponent(composition.m_StartNode, out NetCompositionData startPiece)
                || !_em.TryGetComponent(composition.m_EndNode, out NetCompositionData endPiece)) return false;
            if ((roadPiece.m_State & kInUse) == 0 || (roadPiece.m_State & kNoSurface) != 0) return false;
            // Medians that could be built on count as road.
            DynamicBuffer<NetCompositionArea> noAreas = default;
            Bounds3 where = default;
            Bounds2 whereOnGround = default;
            return (onGround && IsOnGround(roadPiece)
                       ? Game.Net.ValidationHelpers.Intersect(ends, Entity.Null, road, float2.zero, post.circle, bounds.xz, roadPiece, noAreas, ref whereOnGround)
                       : Game.Net.ValidationHelpers.Intersect(ends, Entity.Null, road, float3.zero, post, bounds, roadPiece, noAreas, ref where))
                   || MeetsEnd(ends.m_Start, start.m_Geometry, startPiece, post, bounds, onGround)
                   || MeetsEnd(ends.m_End, end.m_Geometry, endPiece, post, bounds, onGround);
        }

        /// <summary>The same for the road's share of the junction at one of its ends.</summary>
        private static bool MeetsEnd(Entity node, in EdgeNodeGeometry surface, in NetCompositionData piece, in Cylinder3 post, in Bounds3 bounds, bool onGround)
        {
            DynamicBuffer<NetCompositionArea> noAreas = default;
            Bounds3 where = default;
            Bounds2 whereOnGround = default;
            return onGround && IsOnGround(piece)
                ? Game.Net.ValidationHelpers.Intersect(node, Entity.Null, surface, float2.zero, post.circle, bounds.xz, piece, noAreas, ref whereOnGround)
                : Game.Net.ValidationHelpers.Intersect(node, Entity.Null, surface, float3.zero, post, bounds, piece, noAreas, ref where);
        }

        /// <summary>Not on a bridge or in a tunnel: nothing else on the ground may share its
        /// place.</summary>
        private static bool IsOnGround(in NetCompositionData piece) => CommonUtils.ExclusiveGroundCollision(NetUtils.GetCollisionMask(piece, true), CollisionMask.OnGround);

        private bool MeetsLane(Entity net, float3 place, float radius, Bounds1 heights)
        {
            if (!_em.HasBuffer<SubLane>(net)) return false;
            DynamicBuffer<SubLane> lanes = _em.GetBuffer<SubLane>(net, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!_em.TryGetComponent(lane, out Curve curve) || _em.HasComponent<Deleted>(lane) || !IsInUse(lane, out bool isCrossing)
                    || !_em.TryGetComponent(lane, out PrefabRef prefab) || !_em.TryGetComponent(prefab.m_Prefab, out NetLaneData data)) continue;
                float reach = data.m_Width * 0.5f + radius;
                if (_em.TryGetComponent(lane, out NodeLane widened)) reach += math.max(math.cmax(widened.m_WidthOffset), 0f) * 0.5f;
                Bezier4x3 line = curve.m_Bezier;
                // The curve lies between its four points.
                float2 min = math.min(math.min(line.a.xz, line.b.xz), math.min(line.c.xz, line.d.xz)) - reach;
                float2 max = math.max(math.max(line.a.xz, line.b.xz), math.max(line.c.xz, line.d.xz)) + reach;
                if (math.any(place.xz < min) || math.any(place.xz > max)) continue;
                if (MathUtils.Distance(line.xz, place.xz, out float t) >= reach) continue;
                float3 nearest = MathUtils.Position(line, t);
                if (nearest.y < heights.min || nearest.y > heights.max) continue;
                if (isCrossing && math.min(math.distance(nearest, line.a), math.distance(nearest, line.d)) < kPavement) continue;
                return true;
            }
            return false;
        }

        private bool IsInUse(Entity lane, out bool isCrossing)
        {
            isCrossing = _em.TryGetComponent(lane, out PedestrianLane onFoot) && (onFoot.m_Flags & PedestrianLaneFlags.Crosswalk) != 0;
            // A master lane stands for the lanes beside it.
            return isCrossing || _em.HasComponent<TrackLane>(lane) || _em.HasComponent<ParkingLane>(lane)
                   || (_em.HasComponent<CarLane>(lane) && !_em.HasComponent<MasterLane>(lane));
        }
    }
}
