using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The junctions to check for settings that name a road which is gone or changed: those the
    /// game rebuilds this frame, and the ends of the roads it rebuilds or deletes. The second
    /// part matters where the game deletes a road without tagging its junctions: a building that
    /// is replaced tags only the junctions that belong to it (BuildingConstructionSystem,
    /// ReplacePrefabSystem). Shared by the validation systems. Main thread.
    /// </summary>
    public static class ChangedJunctions
    {
        /// <summary>For the system's GetEntityQuery: the roads the game rebuilds or deletes this
        /// frame, previews left out.</summary>
        public static EntityQueryDesc Roads => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Edge>() },
            Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
            None = new[] { ComponentType.ReadOnly<Temp>() },
        };

        /// <summary>Fills <paramref name="into"/> with the junctions of
        /// <paramref name="changed"/>, and with the ends of <paramref name="roads"/> that match
        /// <paramref name="eligible"/>, the system's query for every junction it looks after.
        /// Each junction is in it once.</summary>
        public static void Collect(EntityManager em, EntityQuery changed, EntityQuery roads, EntityQuery eligible, HashSet<Entity> into)
        {
            into.Clear();
            if (!changed.IsEmptyIgnoreFilter)
            {
                using var nodes = changed.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) into.Add(nodes[i]);
            }
            if (roads.IsEmptyIgnoreFilter) return;
            using var ends = roads.ToComponentDataArray<Edge>(Allocator.Temp);
            for (int i = 0; i < ends.Length; i++)
            {
                AddEnd(em, ends[i].m_Start, eligible, into);
                AddEnd(em, ends[i].m_End, eligible, into);
            }
        }

        private static void AddEnd(EntityManager em, Entity node, EntityQuery eligible, HashSet<Entity> into)
        {
            if (em.Exists(node) && eligible.Matches(node)) into.Add(node);
        }
    }
}
