using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// A road that is joined with another into one, as seen in the direction of the joined
    /// road. A road drawn the other way is <see cref="turned"/>: its ends, its curve, its left
    /// and right and its lanes are then given as if it ran the joined road's way, as the game
    /// does before it compares two roads (NodeReductionSystem.CanMove). Used by Remove node and the
    /// Roundabout builder to make the join and by SegmentRuleSystem to hand the settings over. Main
    /// thread.
    /// </summary>
    public readonly struct JoinedPart
    {
        // What the game compares when it asks whether two roads are raised alike.
        private static readonly CompositionFlags s_HeightKinds = new CompositionFlags(
            CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel,
            CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered,
            CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered);

        public readonly Entity edge;
        public readonly bool turned;

        public JoinedPart(Entity edge, bool turned)
        {
            this.edge = edge;
            this.turned = turned;
        }

        public bool Exists => edge != Entity.Null;

        public Entity StartNode(EntityManager em)
        {
            var ends = em.GetComponentData<Edge>(edge);
            return turned ? ends.m_End : ends.m_Start;
        }

        public Entity EndNode(EntityManager em)
        {
            var ends = em.GetComponentData<Edge>(edge);
            return turned ? ends.m_Start : ends.m_End;
        }

        public Bezier4x3 Curve(EntityManager em)
        {
            var curve = em.GetComponentData<Curve>(edge).m_Bezier;
            return turned ? MathUtils.Invert(curve) : curve;
        }

        /// <summary>Upgrades, or any other flags with a left and a right.</summary>
        public CompositionFlags Seen(CompositionFlags flags)
            => turned ? NetCompositionHelpers.InvertCompositionFlags(flags) : flags;

        /// <summary>Trees or another replaced part of the road; the side counts from -1 for
        /// left to 1 for right (SubReplacementSide), and the game turns it the same way
        /// (GenerateEdgesSystem.GenerateEdge).</summary>
        public SubReplacement Seen(SubReplacement part)
        {
            if (turned) part.m_Side = (SubReplacementSide)(-(sbyte)part.m_Side);
            return part;
        }

        /// <summary>A value for the left and one for the right.</summary>
        public float2 Seen(float2 sides) => turned ? sides.yx : sides;

        /// <summary>Whether the zoning grid is shifted by half a cell at that end. Never for a
        /// track or path, which has none.</summary>
        public bool IsHalfAligned(EntityManager em, bool atStart)
            => em.HasComponent<Road>(edge) && (em.GetComponentData<Road>(edge).m_Flags & (atStart != turned ? Game.Net.RoadFlags.StartHalfAligned : Game.Net.RoadFlags.EndHalfAligned)) != 0;

        /// <summary>Whether the road is on the ground, raised, lowered, a bridge or a tunnel;
        /// raised and lowered for each side.</summary>
        public CompositionFlags HeightKind(EntityManager em, NetGeometryData geometry)
        {
            var ends = em.GetComponentData<Edge>(edge);
            em.TryGetComponent(ends.m_Start, out Elevation start);
            em.TryGetComponent(edge, out Elevation middle);
            em.TryGetComponent(ends.m_End, out Elevation end);
            return Seen(NetCompositionHelpers.GetElevationFlags(start, middle, end, geometry)) & s_HeightKinds;
        }

        /// <summary>Same upgrades, and the same trees and other replaced parts, on the same side
        /// as seen along the joined road.</summary>
        public bool HasSameUpgrades(EntityManager em, JoinedPart other)
        {
            em.TryGetComponent(edge, out Upgraded a);
            em.TryGetComponent(other.edge, out Upgraded b);
            if (Seen(a.m_Flags) != other.Seen(b.m_Flags)) return false;

            bool hasA = em.TryGetBuffer(edge, true, out DynamicBuffer<SubReplacement> partsA);
            bool hasB = em.TryGetBuffer(other.edge, true, out DynamicBuffer<SubReplacement> partsB);
            int count = hasA ? partsA.Length : 0;
            if (count != (hasB ? partsB.Length : 0)) return false;
            for (int i = 0; i < count; i++)
            {
                bool found = false;
                for (int j = 0; j < count && !found; j++) found = Seen(partsA[i]).Equals(other.Seen(partsB[j]));
                if (!found) return false;
            }
            return true;
        }

        /// <summary>The lanes of a turned road and those of the joined road in the same place:
        /// see <see cref="LaneConnectorUtils.TryMirrorLanes"/>. A road that runs the joined
        /// road's way needs no map, its lanes have the same numbers.</summary>
        public bool TryMapLanes(EntityManager em, Entity joined, Dictionary<int, int> lanes)
            => LaneConnectorUtils.TryMirrorLanes(em, edge, joined, lanes);
    }
}
