using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Why a side of a road cannot get a sound barrier.</summary>
    public enum SoundBarrierRefusal
    {
        None,
        /// <summary>This type of road has none.</summary>
        RoadType,
        /// <summary>The road is on a bridge or in a tunnel, or raised or lowered there, where the
        /// game takes it away again (CompositionSelectSystem.GetEdgeFlags).</summary>
        Raised,
    }

    /// <summary>
    /// The game's own sound barriers, one side of a road at a time. They are an upgrade of the road
    /// (CompositionFlags.Side.SoundBarrier in <see cref="Upgraded"/>), as TrafficLightUtils and
    /// CrosswalkUtils write others: the mod stores nothing, the game builds the barrier, saves it
    /// and carries it over to the roads that take this one's place, and its own tool can put it up
    /// and take it down too. Main thread.
    /// </summary>
    public static class SoundBarriers
    {
        private const CompositionFlags.Side kBarrier = CompositionFlags.Side.SoundBarrier;

        // What the game's own upgrade takes away on a side it puts a barrier on, such as trees. Read
        // once; it is the same for every road.
        private static CompositionFlags.Side s_Replaces;
        private static bool s_ReplacesKnown;

        public static RoadSides Get(EntityManager em, Entity edge)
        {
            if (!em.HasComponent<Upgraded>(edge)) return RoadSides.None;
            CompositionFlags flags = em.GetComponentData<Upgraded>(edge).m_Flags;
            return ((flags.m_Left & kBarrier) != 0 ? RoadSides.Left : RoadSides.None) | ((flags.m_Right & kBarrier) != 0 ? RoadSides.Right : RoadSides.None);
        }

        public static SoundBarrierRefusal GetRefusal(EntityManager em, Entity edge, RoadSides sides)
        {
            Entity type = em.GetComponentData<PrefabRef>(edge).m_Prefab;
            if (!em.HasComponent<NetData>(type) || (em.GetComponentData<NetData>(type).m_SideFlagMask & kBarrier) == 0) return SoundBarrierRefusal.RoadType;
            CompositionFlags flags = em.GetComponentData<NetCompositionData>(em.GetComponentData<Composition>(edge).m_Edge).m_Flags;
            const CompositionFlags.Side kOffGround = CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered;
            bool offGround = (flags.m_General & (CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel)) != 0
                             || (!KeepsWhenRaised(em, type)
                                 && (((sides & RoadSides.Left) != 0 && (flags.m_Left & kOffGround) != 0)
                                     || ((sides & RoadSides.Right) != 0 && (flags.m_Right & kOffGround) != 0)));
            return offGround ? SoundBarrierRefusal.Raised : SoundBarrierRefusal.None;
        }

        /// <summary>Whether the game leaves the sides of this road type as they are where it is
        /// raised or lowered: a type that is raised instead of getting a bridge.</summary>
        private static bool KeepsWhenRaised(EntityManager em, Entity type)
            => em.HasComponent<NetGeometryData>(type)
               && (em.GetComponentData<NetGeometryData>(type).m_Flags & (Game.Net.GeometryFlags.RequireElevated | Game.Net.GeometryFlags.ElevatedIsRaised))
               == Game.Net.GeometryFlags.ElevatedIsRaised;

        /// <summary>Puts barriers up or takes them down on one side or both and has the road built
        /// again. Returns false when nothing changed.</summary>
        public static bool Set(EntityManager em, Entity edge, RoadSides sides, bool on)
        {
            RoadSides now = Get(em, edge);
            if ((on ? now | sides : now & ~sides) == now) return false;
            Upgraded upgraded = em.HasComponent<Upgraded>(edge) ? em.GetComponentData<Upgraded>(edge) : default;
            CompositionFlags.Side replaces = on ? Replaces(em) : 0;
            if ((sides & RoadSides.Left) != 0) upgraded.m_Flags.m_Left = Changed(upgraded.m_Flags.m_Left, replaces, on);
            if ((sides & RoadSides.Right) != 0) upgraded.m_Flags.m_Right = Changed(upgraded.m_Flags.m_Right, replaces, on);
            if (em.HasComponent<Upgraded>(edge)) em.SetComponentData(edge, upgraded);
            else em.AddComponentData(edge, upgraded);
            SpeedLimitUtils.Refresh(em, edge);
            return true;
        }

        private static CompositionFlags.Side Changed(CompositionFlags.Side flags, CompositionFlags.Side replaces, bool on)
            => on ? (flags & ~replaces) | kBarrier : flags & ~kBarrier;

        private static CompositionFlags.Side Replaces(EntityManager em)
        {
            if (s_ReplacesKnown) return s_Replaces;
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<PlaceableNetData>(), ComponentType.ReadOnly<PrefabData>());
            using var upgrades = query.ToComponentDataArray<PlaceableNetData>(Allocator.Temp);
            for (int i = 0; i < upgrades.Length; i++)
            {
                CompositionFlags sets = upgrades[i].m_SetUpgradeFlags;
                if (((sets.m_Left | sets.m_Right) & kBarrier) == 0) continue;
                s_Replaces = ((sets.m_Left & kBarrier) != 0 ? upgrades[i].m_UnsetUpgradeFlags.m_Left : upgrades[i].m_UnsetUpgradeFlags.m_Right) & ~kBarrier;
                s_ReplacesKnown = true;
                break;
            }
            return s_Replaces;
        }
    }
}
