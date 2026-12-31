using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Game.UI;
using Unity.Entities;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Keeps the name the player gave a street when its roads are joined or split. The game
    /// stores the name under the street (the aggregate its roads belong to), and a street that
    /// loses all its roads goes, name included.
    ///
    /// SegmentRuleSystem reads the old street's name in the frame of the change
    /// (Modification4) and leaves it here; TLMUISystem gives it to the new road's street later
    /// in the same frame (UIUpdate). Not at once, because NameSystem.SetCustomName writes
    /// through EndFrameBarrier, which is closed until the modification phases are over. The game
    /// saves after UIUpdate, so the name is in place before a save. That is the normal case: the
    /// new road has its street since Modification2B. Should the street not be there yet, the
    /// name waits a few frames for it, and the log says so if it never comes. Main thread only.
    /// </summary>
    public static class StreetNames
    {
        private const int kMaxTries = 10;

        private static readonly List<(Entity edge, string name, int tries)> s_Waiting = new List<(Entity, string, int)>();

        /// <summary>The name the player gave the road's street, or null.</summary>
        public static string Get(EntityManager em, NameSystem names, Entity edge)
            => em.HasComponent<Aggregated>(edge) && names.TryGetCustomName(em.GetComponentData<Aggregated>(edge).m_Aggregate, out string name)
                ? name
                : null;

        /// <summary>Has the street of a new road named, unless the player named it already.</summary>
        public static void Keep(Entity edge, string name)
        {
            if (name != null) s_Waiting.Add((edge, name, 0));
        }

        /// <summary>Called every frame by TLMUISystem.</summary>
        public static void Apply(EntityManager em, NameSystem names)
        {
            for (int i = 0; i < s_Waiting.Count; i++)
            {
                var (edge, name, tries) = s_Waiting[i];
                if (!TryFinish(em, names, edge, name))
                {
                    if (++tries < kMaxTries)
                    {
                        s_Waiting[i] = (edge, name, tries);
                        continue;
                    }
                    Mod.log.Info($"street names: edge {edge.Index} got no street, the name '{name}' is dropped");
                }
                s_Waiting.RemoveAt(i--);
            }
        }

        /// <summary>False while the road waits for its street. True when that is named, by this
        /// or by the player, or the road is gone.</summary>
        private static bool TryFinish(EntityManager em, NameSystem names, Entity edge, string name)
        {
            if (!em.Exists(edge) || em.HasComponent<Deleted>(edge)) return true;
            if (!em.HasComponent<Aggregated>(edge)) return false;
            Entity street = em.GetComponentData<Aggregated>(edge).m_Aggregate;
            if (street == Entity.Null || !em.Exists(street) || em.HasComponent<Temp>(street) || em.HasComponent<Deleted>(street)) return false;
            if (names.TryGetCustomName(street, out _)) return true;
            names.SetCustomName(street, name);
            Mod.log.Debug($"street names: street {street.Index} of edge {edge.Index} keeps its name");
            return true;
        }
    }
}
