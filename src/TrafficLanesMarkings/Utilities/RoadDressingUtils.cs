using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Why a road cannot be dressed.</summary>
    public enum RoadDressingRefusal
    {
        None,
        /// <summary>A path, a track or a preview.</summary>
        NotRoad,
        /// <summary>It belongs to a building or another object.</summary>
        Owned,
        /// <summary>Its lights hang on the walls of the tunnel.</summary>
        Tunnel,
    }

    /// <summary>Reading and writing <see cref="RoadDressing"/>. Main thread only.</summary>
    public static class RoadDressingUtils
    {
        public const float kMinSpacing = 5f;
        public const float kMaxSpacing = 100f;
        /// <summary>What the game's own roads have.</summary>
        public const int kDefaultSpacing = 40;

        /// <summary>Whether a road can have what is set on it, and if not, why. For what may be
        /// set on it now see <see cref="GetChangeRefusal"/>.</summary>
        public static RoadDressingRefusal GetRefusal(EntityManager em, Entity edge)
        {
            if (!SpeedLimitUtils.IsEligible(em, edge) || !em.HasComponent<Road>(edge) || !em.HasBuffer<SubObject>(edge)
                || !em.HasComponent<Composition>(edge) || !em.HasComponent<EdgeGeometry>(edge)) return RoadDressingRefusal.NotRoad;
            // A road of a building keeps what was put on it while its roads were open to the tools.
            if (BuildingRoads.IsLocked(em, edge) && !em.HasBuffer<RoadDressing>(edge)) return RoadDressingRefusal.Owned;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (!em.HasComponent<NetCompositionData>(composition)) return RoadDressingRefusal.NotRoad;
            return (em.GetComponentData<NetCompositionData>(composition).m_Flags.m_General & CompositionFlags.General.Tunnel) != 0
                ? RoadDressingRefusal.Tunnel : RoadDressingRefusal.None;
        }

        /// <summary>The same for the tools: a building's road that kept its dressing is closed to
        /// them all the same (<see cref="BuildingRoads.IsLocked"/>).</summary>
        public static RoadDressingRefusal GetChangeRefusal(EntityManager em, Entity edge)
        {
            var refusal = GetRefusal(em, edge);
            return refusal != RoadDressingRefusal.NotRoad && BuildingRoads.IsLocked(em, edge) ? RoadDressingRefusal.Owned : refusal;
        }

        public static bool TryGet(EntityManager em, Entity edge, RoadDressingKind kind, out RoadDressing dressing)
        {
            dressing = default;
            if (!em.HasBuffer<RoadDressing>(edge)) return false;
            var entries = em.GetBuffer<RoadDressing>(edge, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].kind != kind) continue;
                dressing = entries[i];
                return true;
            }
            return false;
        }

        /// <summary>The guardrail or fence on one side, <paramref name="side"/> being Left or
        /// Right.</summary>
        public static bool TryGetEdging(EntityManager em, Entity edge, RoadSides side, out RoadDressing dressing)
        {
            var wanted = new RoadDressing { kind = RoadDressingKind.Edging, side = (byte)side };
            dressing = default;
            if (!em.HasBuffer<RoadDressing>(edge)) return false;
            var entries = em.GetBuffer<RoadDressing>(edge, isReadOnly: true);
            int at = IndexOf(entries, wanted);
            if (at < 0) return false;
            dressing = entries[at];
            return true;
        }

        /// <summary>Puts the entry on the road, in place of the one of its kind, for edging of its
        /// side. Not for pillars, which BridgePillars writes. Returns false when it was there
        /// already.</summary>
        public static bool Set(EntityManager em, Entity edge, RoadDressing dressing)
        {
            // Without lights there is no model or distance to remember, and two such roads are the same.
            if (dressing.kind == RoadDressingKind.Streetlights && dressing.side == (byte)StreetlightSide.None)
                dressing = new RoadDressing { kind = dressing.kind, side = dressing.side, spacing = kDefaultSpacing };
            var entries = em.HasBuffer<RoadDressing>(edge) ? em.GetBuffer<RoadDressing>(edge) : em.AddBuffer<RoadDressing>(edge);
            int at = IndexOf(entries, dressing);
            if (at >= 0 && entries[at].Same(dressing)) return false;
            if (at >= 0) entries[at] = dressing;
            else entries.Add(dressing);
            SpeedLimitUtils.Refresh(em, edge);
            return true;
        }

        /// <summary>Gives the road back what its type has of this kind. Returns false when it had
        /// that already.</summary>
        public static bool Remove(EntityManager em, Entity edge, RoadDressingKind kind)
        {
            if (!TryGet(em, edge, kind, out _)) return false;
            var entries = em.GetBuffer<RoadDressing>(edge);
            RemoveKind(entries, kind);
            if (entries.Length == 0) em.RemoveComponent<RoadDressing>(edge);
            SpeedLimitUtils.Refresh(em, edge);
            return true;
        }

        /// <summary>Takes the guardrail or fence off one side or both. Returns false when there was
        /// none.</summary>
        public static bool RemoveEdging(EntityManager em, Entity edge, RoadSides sides)
        {
            if (!em.HasBuffer<RoadDressing>(edge)) return false;
            var entries = em.GetBuffer<RoadDressing>(edge);
            int before = entries.Length;
            for (int i = before - 1; i >= 0; i--)
                if (entries[i].kind == RoadDressingKind.Edging && ((RoadSides)entries[i].side & sides) != 0) entries.RemoveAt(i);
            if (entries.Length == before) return false;
            if (entries.Length == 0) em.RemoveComponent<RoadDressing>(edge);
            SpeedLimitUtils.Refresh(em, edge);
            return true;
        }

        private static void RemoveKind(DynamicBuffer<RoadDressing> entries, RoadDressingKind kind)
        {
            for (int i = entries.Length - 1; i >= 0; i--)
                if (entries[i].kind == kind) entries.RemoveAt(i);
        }

        /// <summary>Where the entry is that this one would replace, or -1. Edging has one for each
        /// side.</summary>
        private static int IndexOf(DynamicBuffer<RoadDressing> entries, in RoadDressing dressing)
        {
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].kind == dressing.kind && (dressing.kind != RoadDressingKind.Edging || entries[i].side == dressing.side)) return i;
            return -1;
        }

        /// <summary>What the notice calls an entry of this kind that was dropped.</summary>
        public static DroppedKind DroppedAs(RoadDressingKind kind)
        {
            switch (kind)
            {
                case RoadDressingKind.Pillar: return DroppedKind.BridgePillar;
                case RoadDressingKind.Edging: return DroppedKind.RoadEdging;
                case RoadDressingKind.Wires: return DroppedKind.OverheadWires;
                default: return DroppedKind.RoadDressing;
            }
        }

        /// <summary>The entry as it is for the same road seen the other way. One for a pillar says
        /// itself which way the road ran.</summary>
        public static RoadDressing Turned(RoadDressing dressing)
        {
            // Edging uses the same two values for the sides.
            if (dressing.kind != RoadDressingKind.Streetlights && dressing.kind != RoadDressingKind.Edging) return dressing;
            if (dressing.side == (byte)StreetlightSide.Left) dressing.side = (byte)StreetlightSide.Right;
            else if (dressing.side == (byte)StreetlightSide.Right) dressing.side = (byte)StreetlightSide.Left;
            return dressing;
        }

        /// <summary>Copies all a road has to a piece of it, or to the road that took its place, if
        /// that has nothing of its own yet. All but the pillars: DressedPillarSystem hands those over
        /// when the game has put up the new ones.</summary>
        public static void Copy(EntityManager em, Entity from, Entity to, bool sameWay)
        {
            if (!em.HasBuffer<RoadDressing>(from) || em.HasBuffer<RoadDressing>(to)) return;
            // AddBuffer moves the road in memory, so the entries are taken out first.
            var entries = em.GetBuffer<RoadDressing>(from, isReadOnly: true).ToNativeArray(Unity.Collections.Allocator.Temp);
            int count = 0;
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].kind != RoadDressingKind.Pillar) entries[count++] = sameWay ? entries[i] : Turned(entries[i]);
            if (count > 0)
            {
                var target = em.AddBuffer<RoadDressing>(to);
                for (int i = 0; i < count; i++) target.Add(entries[i]);
            }
            entries.Dispose();
        }
    }
}
