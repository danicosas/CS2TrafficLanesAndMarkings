using System.Collections.Generic;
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
    /// does before it compares two roads (NodeReductionSystem.CanMove). Used by Remove node to
    /// make the join and by SegmentRuleSystem to hand the settings over. Main thread.
    /// </summary>
    public readonly struct JoinedPart
    {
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

        /// <summary>Whether the zoning grid is shifted by half a cell at that end.</summary>
        public bool IsHalfAligned(EntityManager em, bool atStart)
            => (em.GetComponentData<Road>(edge).m_Flags & (atStart != turned ? Game.Net.RoadFlags.StartHalfAligned : Game.Net.RoadFlags.EndHalfAligned)) != 0;

        /// <summary>The lanes of a turned road and those of the joined road in the same place:
        /// see <see cref="LaneConnectorUtils.TryMirrorLanes"/>. A road that runs the joined
        /// road's way needs no map, its lanes have the same numbers.</summary>
        public bool TryMapLanes(EntityManager em, Entity joined, Dictionary<int, int> lanes)
            => LaneConnectorUtils.TryMirrorLanes(em, edge, joined, lanes);
    }
}
