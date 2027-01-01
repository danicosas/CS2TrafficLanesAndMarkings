using System.Collections.Generic;
using Game.Common;
using Game.Tools;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Roads that end at another node than before (Edit Network, Join nodes and Split node). The
    /// game deletes such a road and makes it again, and nothing in the city says which new road is
    /// which old one, so the tool that has them made says it: it knows the roads of its preview,
    /// which become the roads of the city when it is applied (ApplyNetSystem.Create).
    /// <see cref="SegmentRuleSystem"/> hands the settings over in that same frame.
    /// </summary>
    public sealed class RoadMove
    {
        /// <summary>The node the roads leave, and the one they end at now.</summary>
        public readonly Entity from;
        public readonly Entity to;
        /// <summary>The road between the two that goes, or Entity.Null.</summary>
        public readonly Entity removed;
        /// <summary>Each old road with the one that took its place. Both run the same way.</summary>
        public readonly Dictionary<Entity, Entity> roads = new Dictionary<Entity, Entity>();

        public RoadMove(Entity from, Entity to, Entity removed)
        {
            this.from = from;
            this.to = to;
            this.removed = removed;
        }

        /// <summary>Whether the game has done it: every old road is being deleted and every new one
        /// is a road of the city.</summary>
        public bool IsDone(EntityManager em)
        {
            foreach (var road in roads)
            {
                if (!em.Exists(road.Key) || !em.HasComponent<Deleted>(road.Key)) return false;
                if (!em.Exists(road.Value) || em.HasComponent<Temp>(road.Value) || em.HasComponent<Deleted>(road.Value)) return false;
            }
            return roads.Count > 0 && em.Exists(to) && !em.HasComponent<Temp>(to);
        }

        public bool Removes(Entity edge) => edge == removed || roads.ContainsKey(edge);

        public bool Makes(Entity edge) => roads.ContainsValue(edge);
    }
}
