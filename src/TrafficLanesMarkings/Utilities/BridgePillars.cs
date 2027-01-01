using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Why a pillar cannot be changed.</summary>
    public enum PillarRefusal
    {
        None,
        /// <summary>Its road belongs to a building or another object.</summary>
        Owned,
        /// <summary>It is part of a bridge whose pillars have fixed places, or that opens for
        /// ships.</summary>
        Fixed,
    }

    /// <summary>
    /// The pillars of a bridge and the changes to them, which are <see cref="RoadDressing"/> entries
    /// on the road or node a pillar belongs to. DressedPillarSystem carries the changes out. Main
    /// thread.
    /// </summary>
    public static class BridgePillars
    {
        // A pillar stands where an entry says when it is no further off than this.
        private const float kInPlace = 0.05f;
        // The place the game gives a pillar is the same one after a rebuild within this.
        private const float kSamePlace = 0.3f;

        /// <summary>Whether this is a pillar of a road or track of the city, and what it belongs to:
        /// a road, or the node at its end.</summary>
        public static bool IsPillar(EntityManager em, Entity entity, out Entity owner)
        {
            owner = Entity.Null;
            if (entity == Entity.Null || !em.Exists(entity) || !em.HasComponent<Pillar>(entity) || !em.HasComponent<Aligned>(entity)
                || !em.HasComponent<Owner>(entity) || !em.HasComponent<Transform>(entity)
                || em.HasComponent<Temp>(entity) || em.HasComponent<Deleted>(entity)) return false;
            if (PartOf(em, entity) == PillarPart.None) return false;
            owner = em.GetComponentData<Owner>(entity).m_Owner;
            return em.Exists(owner) && (em.HasComponent<Edge>(owner) || em.HasComponent<Node>(owner))
                   && !em.HasComponent<Temp>(owner) && !em.HasComponent<Deleted>(owner);
        }

        public static PillarPart PartOf(EntityManager em, Entity pillar) => PillarModels.PartOf(em, em.GetComponentData<PrefabRef>(pillar).m_Prefab);

        /// <summary>Lists the pillars that stand below a road or node now.</summary>
        public static void Collect(EntityManager em, Entity owner, List<Entity> pillars)
        {
            pillars.Clear();
            if (!em.HasBuffer<SubObject>(owner)) return;
            var objects = em.GetBuffer<SubObject>(owner, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
                if (IsPillar(em, objects[i].m_SubObject, out Entity its) && its == owner) pillars.Add(objects[i].m_SubObject);
        }

        public static PillarRefusal GetRefusal(EntityManager em, Entity owner, Entity pillar)
        {
            if (BuildingRoads.IsLocked(em, owner)) return PillarRefusal.Owned;
            bool isFixed = em.HasComponent<PointOfInterest>(pillar) || (FlagsOf(em, owner, pillar) & SubObjectFlags.FixedPlacement) != 0;
            return isFixed ? PillarRefusal.Fixed : PillarRefusal.None;
        }

        /// <summary>Whether the pillar stands on a road or something else below, which decides
        /// where (AttachSystem, AttachPositionSystem). It cannot be moved then.</summary>
        public static bool IsAttached(EntityManager em, Entity pillar)
            => em.HasComponent<Attached>(pillar) && em.GetComponentData<Attached>(pillar).m_Parent != Entity.Null;

        /// <summary>How the game places the pillar: what its road type says, and what AlignSystem
        /// adds for the kind of pillar.</summary>
        public static SubObjectFlags FlagsOf(EntityManager em, Entity owner, Entity pillar)
        {
            SubObjectFlags flags = 0;
            Entity type = em.GetComponentData<PrefabRef>(owner).m_Prefab;
            if (em.HasBuffer<Game.Prefabs.SubObject>(type))
            {
                var objects = em.GetBuffer<Game.Prefabs.SubObject>(type, isReadOnly: true);
                if (objects.Length > 0) flags = objects[em.GetComponentData<Aligned>(pillar).m_SubObjectIndex % objects.Length].m_Flags;
            }
            switch (em.GetComponentData<PillarData>(em.GetComponentData<PrefabRef>(pillar).m_Prefab).m_Type)
            {
                case PillarType.Vertical:
                case PillarType.Standalone: return flags | SubObjectFlags.AnchorTop | SubObjectFlags.OnGround;
                case PillarType.Base: return flags | SubObjectFlags.OnGround;
                default: return flags;
            }
        }

        /// <summary>The width across the road that counts for how far a pillar can go
        /// sideways.</summary>
        public static float WidthOf(EntityManager em, Entity pillar)
        {
            Entity prefab = em.GetComponentData<PrefabRef>(pillar).m_Prefab;
            return em.HasComponent<ObjectGeometryData>(prefab) ? em.GetComponentData<ObjectGeometryData>(prefab).m_Size.x : 0f;
        }

        /// <summary>The entry of a pillar as it stands there now, or a new one that changes nothing.
        /// False while its road is not built.</summary>
        public static bool TryRead(EntityManager em, Entity owner, Entity pillar, out RoadDressing entry)
        {
            Transform transform = em.GetComponentData<Transform>(pillar);
            PillarPart part = PartOf(em, pillar);
            entry = default;
            if (em.HasBuffer<RoadDressing>(owner))
            {
                var entries = em.GetBuffer<RoadDressing>(owner, isReadOnly: true);
                for (int i = 0; i < entries.Length; i++)
                {
                    if (!IsFor(entries[i], part) || entries[i].Removed || !IsAt(entries[i], transform.m_Position)) continue;
                    entry = entries[i];
                    return true;
                }
            }
            if (!BridgeDeck.TryRead(em, owner, transform, out BridgeDeck deck)) return false;
            entry = new RoadDressing
            {
                kind = RoadDressingKind.Pillar,
                part = part,
                index = em.GetComponentData<Aligned>(pillar).m_SubObjectIndex,
                place = transform.m_Position,
                stands = transform.m_Position,
                heading = deck.heading,
            };
            return true;
        }

        public static bool IsFor(in RoadDressing entry, PillarPart part) => entry.kind == RoadDressingKind.Pillar && entry.part == part;

        /// <summary>Whether this is where the entry has its pillar stand.</summary>
        public static bool IsAt(in RoadDressing entry, float3 position) => math.distancesq(entry.stands, position) < kInPlace * kInPlace;

        /// <summary>The entry about the pillar the game puts at <paramref name="place"/>.</summary>
        public static bool TryFind(EntityManager em, Entity owner, PillarPart part, float3 place, out RoadDressing entry)
        {
            entry = default;
            if (!em.HasBuffer<RoadDressing>(owner)) return false;
            int at = IndexOf(em.GetBuffer<RoadDressing>(owner, isReadOnly: true), part, place);
            if (at < 0) return false;
            entry = em.GetBuffer<RoadDressing>(owner, isReadOnly: true)[at];
            return true;
        }

        private static int IndexOf(DynamicBuffer<RoadDressing> entries, PillarPart part, float3 place)
        {
            for (int i = 0; i < entries.Length; i++)
                if (IsFor(entries[i], part) && math.distancesq(entries[i].place, place) < kSamePlace * kSamePlace) return i;
            return -1;
        }

        /// <summary>Puts the entry on its road or node, in place of the one about the same pillar,
        /// and has the game build the pillars again. One that changes nothing is taken off.</summary>
        public static void Write(EntityManager em, Entity owner, RoadDressing entry)
        {
            bool changes = entry.Removed || entry.HasModel || !entry.nudge.Equals(float2.zero);
            if (!em.HasBuffer<RoadDressing>(owner))
            {
                if (!changes) return;
                em.AddBuffer<RoadDressing>(owner);
            }
            var entries = em.GetBuffer<RoadDressing>(owner);
            int at = IndexOf(entries, entry.part, entry.place);
            if (!changes)
            {
                if (at < 0) return;
                entries.RemoveAt(at);
                if (entries.Length == 0) em.RemoveComponent<RoadDressing>(owner);
            }
            else if (at >= 0) entries[at] = entry;
            else entries.Add(entry);
            Refresh(em, owner);
        }

        /// <summary>Gives a road or node all its pillars back as the game has them. Returns how many
        /// were changed.</summary>
        public static int Reset(EntityManager em, Entity owner)
        {
            if (!em.HasBuffer<RoadDressing>(owner)) return 0;
            var entries = em.GetBuffer<RoadDressing>(owner);
            int before = entries.Length;
            for (int i = before - 1; i >= 0; i--)
                if (entries[i].kind == RoadDressingKind.Pillar) entries.RemoveAt(i);
            int removed = before - entries.Length;
            if (removed == 0) return 0;
            if (entries.Length == 0) em.RemoveComponent<RoadDressing>(owner);
            Refresh(em, owner);
            return removed;
        }

        /// <summary>Whether any pillar of the road or node was changed.</summary>
        public static bool HasChanges(EntityManager em, Entity owner)
        {
            if (!em.HasBuffer<RoadDressing>(owner)) return false;
            var entries = em.GetBuffer<RoadDressing>(owner, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].kind == RoadDressingKind.Pillar) return true;
            return false;
        }

        private static void Refresh(EntityManager em, Entity owner)
        {
            if (em.HasComponent<Edge>(owner)) SpeedLimitUtils.Refresh(em, owner);
            else TrafficLightUtils.MarkJunctionUpdated(em, owner);
        }
    }
}
