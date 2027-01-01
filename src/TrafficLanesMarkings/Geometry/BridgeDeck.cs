using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Geometry
{
    /// <summary>
    /// The bridge deck above one pillar, as a line the pillar can be moved along: how far it goes
    /// both ways, how wide it is, and where a place on it is. For a pillar of a road that is the road
    /// between its junctions; for one of a node it is the two raised roads that go on from there,
    /// each to its far end. Everything is measured from the pillar.
    /// </summary>
    internal struct BridgeDeck
    {
        // A road goes on the way its node faces within some 45 degrees.
        private const float kGoesOn = 0.7f;

        /// <summary>One road of the deck, seen from the pillar.</summary>
        private struct Leg
        {
            public bool exists;
            public EdgeGeometry geometry;
            public float width;
            public float length;
            /// <summary>The road starts at the pillar's side.</summary>
            public bool fromStart;
            /// <summary>Metres from the node to where the road begins.</summary>
            public float gap;
        }

        /// <summary>The way the deck runs at the pillar.</summary>
        public float2 heading;
        /// <summary>Metres the pillar stands to the right of the deck's middle.</summary>
        public float across;
        /// <summary>How far the deck goes back (negative) and forward from the pillar.</summary>
        public float back;
        public float forward;
        /// <summary>Half the width of the deck, the narrower of two roads.</summary>
        public float halfWidth;

        private Leg _ahead;
        private Leg _behind;
        private float3 _node;
        // Of a pillar of a road: how far along the road it stands. Negative for one of a node.
        private float _distance;

        /// <summary>False when what the pillar belongs to is not built yet.</summary>
        public static bool TryRead(EntityManager em, Entity owner, in Transform pillar, out BridgeDeck deck)
        {
            deck = default;
            if (em.HasComponent<Edge>(owner))
            {
                if (!TryReadLeg(em, owner, out deck._ahead, out _)) return false;
                deck._distance = StreetlightPlaces.DistanceTo(deck._ahead.geometry, pillar.m_Position.xz);
                deck.back = -deck._distance;
                deck.forward = math.max(0f, deck._ahead.length - deck._distance);
                deck.halfWidth = deck._ahead.width * 0.5f;
                float3 middle = StreetlightPlaces.Point(deck._ahead.geometry, deck._ahead.width, deck._distance, 0f, out deck.heading);
                deck.across = math.dot(pillar.m_Position.xz - middle.xz, MathUtils.Right(deck.heading));
                return true;
            }
            if (!em.HasComponent<Node>(owner) || !em.HasComponent<NodeGeometry>(owner) || !em.HasBuffer<ConnectedEdge>(owner)) return false;
            deck._distance = -1f;
            var node = em.GetComponentData<Node>(owner);
            deck._node = node.m_Position;
            deck._node.y = em.GetComponentData<NodeGeometry>(owner).m_Position;
            deck.heading = math.normalizesafe(math.forward(node.m_Rotation).xz, new float2(0f, 1f));
            deck.across = math.dot(pillar.m_Position.xz - deck._node.xz, MathUtils.Right(deck.heading));
            deck.halfWidth = float.MaxValue;
            FindLegs(em, owner, ref deck);
            if (deck._ahead.exists) deck.forward = deck._ahead.gap + deck._ahead.length;
            if (deck._behind.exists) deck.back = -(deck._behind.gap + deck._behind.length);
            if (deck.halfWidth == float.MaxValue) deck.halfWidth = 0f;
            return true;
        }

        private static void FindLegs(EntityManager em, Entity node, ref BridgeDeck deck)
        {
            float bestAhead = kGoesOn, bestBehind = kGoesOn;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!em.HasComponent<Edge>(edge)) continue;
                var ends = em.GetComponentData<Edge>(edge);
                if ((ends.m_Start != node && ends.m_End != node) || !TryReadLeg(em, edge, out Leg leg, out bool raised)) continue;
                deck.halfWidth = math.min(deck.halfWidth, leg.width * 0.5f);
                if (!raised) continue;
                leg.fromStart = ends.m_Start == node;
                leg.gap = math.distance(deck._node.xz, StreetlightPlaces.End(leg.geometry, leg.fromStart).xz);
                StreetlightPlaces.Point(leg.geometry, leg.width, leg.fromStart ? 0f : leg.length, 0f, out float2 along);
                float same = math.dot(leg.fromStart ? along : -along, deck.heading);
                if (same > bestAhead)
                {
                    bestAhead = same;
                    deck._ahead = leg;
                }
                else if (-same > bestBehind)
                {
                    bestBehind = -same;
                    deck._behind = leg;
                }
            }
        }

        private static bool TryReadLeg(EntityManager em, Entity edge, out Leg leg, out bool raised)
        {
            leg = default;
            raised = false;
            if (!em.HasComponent<EdgeGeometry>(edge) || !em.HasComponent<Composition>(edge)) return false;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (!em.HasComponent<NetCompositionData>(composition)) return false;
            var data = em.GetComponentData<NetCompositionData>(composition);
            leg.exists = true;
            leg.geometry = em.GetComponentData<EdgeGeometry>(edge);
            leg.width = data.m_Width;
            leg.length = StreetlightPlaces.Length(leg.geometry);
            leg.fromStart = true;
            raised = (data.m_Flags.m_General & CompositionFlags.General.Elevated) != 0;
            return leg.length > 0f;
        }

        /// <summary>The metres a pillar can go to the left (negative) and right and stay below the
        /// deck. Nothing for one as wide as the deck, such as a beam across all of it.</summary>
        public Bounds1 Sideways(float pillarWidth)
        {
            float room = math.max(0f, halfWidth - pillarWidth * 0.5f);
            return new Bounds1(math.min(0f, -room - across), math.max(0f, room - across));
        }

        /// <summary>The nudge that stays below the deck.</summary>
        public float2 Clamp(float2 nudge, float pillarWidth)
        {
            Bounds1 sideways = Sideways(pillarWidth);
            return new float2(math.clamp(nudge.x, sideways.min, sideways.max), math.clamp(nudge.y, back, forward));
        }

        /// <summary>Moves the pillar <paramref name="nudge"/> metres to the right and forward along
        /// the deck: it follows the deck's curves and its slope.</summary>
        public Transform Move(in Transform pillar, float2 nudge)
        {
            float3 from = Point(0f, across, out float2 before);
            float3 to = Point(nudge.y, across + nudge.x, out float2 after);
            float turn = math.atan2(after.x, after.y) - math.atan2(before.x, before.y);
            return new Transform(pillar.m_Position + to - from, math.mul(quaternion.RotateY(turn), pillar.m_Rotation));
        }

        /// <summary>The place on the deck <paramref name="along"/> metres on from the pillar and
        /// <paramref name="sideways"/> metres to the right of the deck's middle.</summary>
        private float3 Point(float along, float sideways, out float2 direction)
        {
            if (_distance >= 0f) return StreetlightPlaces.Point(_ahead.geometry, _ahead.width, _distance + along, sideways, out direction);

            Leg leg = along >= 0f ? _ahead : _behind;
            float distance = math.abs(along);
            var right = new float3(heading.y, 0f, -heading.x);
            if (!leg.exists || distance <= leg.gap)
            {
                direction = heading;
                float3 middle = _node;
                if (leg.exists) middle = math.lerp(_node, StreetlightPlaces.End(leg.geometry, leg.fromStart), distance / math.max(0.01f, leg.gap));
                return middle + right * sideways;
            }
            distance -= leg.gap;
            // Whether the road was drawn the way the deck is seen here.
            bool sameWay = leg.fromStart == along >= 0f;
            float3 place = StreetlightPlaces.Point(leg.geometry, leg.width, leg.fromStart ? distance : leg.length - distance, sameWay ? sideways : -sideways, out direction);
            if (!sameWay) direction = -direction;
            return place;
        }
    }
}
