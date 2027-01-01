using System.Collections.Generic;
using Game.Common;
using Game.Tools;
using Unity.Entities;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// A junction that makes way for a ring of roads (Roundabout builder), with what lay inside
    /// the ring: its roads are cut where they meet the ring and made again from there on, and the
    /// rest goes. The cut ends lie at the height of the ring, which need not be that of the old
    /// road, so the tool says which new road is which old one; it knows the roads of its preview,
    /// which become the roads of the city when it is applied (ApplyNetSystem.Create).
    /// <see cref="SegmentRuleSystem"/> hands the settings over in that same frame.
    /// </summary>
    public sealed class RoadCut
    {
        /// <summary>A road that begins or ends at the ring.</summary>
        public readonly struct Piece
        {
            /// <summary>The old road it is a piece of; two when what was left of the first one was
            /// too short and it was made into one road with the next. From the start of the new
            /// road to its end.</summary>
            public readonly JoinedPart[] parts;
            public readonly Entity made;

            public Piece(JoinedPart[] parts, Entity made)
            {
                this.parts = parts;
                this.made = made;
            }
        }

        public readonly List<Piece> pieces = new List<Piece>();
        /// <summary>The roads that go as a whole, and the junctions and other nodes.</summary>
        public readonly List<Entity> roads = new List<Entity>();
        public readonly List<Entity> nodes = new List<Entity>();

        /// <summary>Whether the game has done it: every old road is being deleted and every new
        /// one is a road of the city.</summary>
        public bool IsDone(EntityManager em)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                Entity made = pieces[i].made;
                if (!em.Exists(made) || em.HasComponent<Temp>(made) || em.HasComponent<Deleted>(made)) return false;
                for (int k = 0; k < pieces[i].parts.Length; k++)
                    if (!IsGoing(em, pieces[i].parts[k].edge)) return false;
            }
            return roads.TrueForAll(road => IsGoing(em, road));
        }

        internal static bool IsGoing(EntityManager em, Entity entity) => em.Exists(entity) && em.HasComponent<Deleted>(entity);

        /// <summary>Whether the road is one of these, old or new.</summary>
        public bool Contains(Entity edge)
            => roads.Contains(edge) || pieces.Exists(piece => piece.made == edge || System.Array.Exists(piece.parts, part => part.edge == edge));
    }
}
