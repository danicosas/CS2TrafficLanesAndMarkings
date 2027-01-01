using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The bridge pillars that are installed, the game's and those of asset packs: every object
    /// with the game's Pillar Object part (PillarData). Left out: stand-ins, which the game replaces
    /// with one of several models, and the lifting parts of a bridge that opens. Main thread.
    /// </summary>
    public sealed class PillarModels : DressingModels
    {
        /// <summary>For the system's GetEntityQuery.</summary>
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<PillarData>(), ComponentType.ReadOnly<ObjectData>(),
                ComponentType.ReadOnly<ObjectGeometryData>(),
            },
            None = new[] { ComponentType.ReadOnly<PlaceholderObjectData>(), ComponentType.ReadOnly<MoveableBridgeData>() },
        };

        /// <param name="query">Made from <see cref="Query"/>.</param>
        public PillarModels(EntityManager em, PrefabSystem prefabs, EntityQuery query) : base(em, prefabs, query)
        {
        }

        /// <summary>What a pillar of this model is of its support; a pillar can only change to a
        /// model of the same part. None for an object that is no pillar.</summary>
        public static PillarPart PartOf(EntityManager em, Entity prefab)
        {
            if (!em.HasComponent<PillarData>(prefab)) return PillarPart.None;
            switch (em.GetComponentData<PillarData>(prefab).m_Type)
            {
                case PillarType.Vertical:
                case PillarType.Standalone: return PillarPart.Column;
                case PillarType.Horizontal: return PillarPart.Beam;
                case PillarType.Base: return PillarPart.Base;
                default: return PillarPart.None;
            }
        }

        protected override bool CanPlace(Entity prefab)
            => prefab != Entity.Null && _em.Exists(prefab) && _em.HasComponent<PrefabData>(prefab) && _em.IsComponentEnabled<PrefabData>(prefab)
               && PartOf(_em, prefab) != PillarPart.None && _em.HasComponent<ObjectGeometryData>(prefab)
               && _em.HasComponent<ObjectData>(prefab) && _em.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;

        /// <summary>The models a pillar of this part can have, by name.</summary>
        public List<RoadTypeChoice> Collect(PillarPart part) => Collect(prefab => PartOf(_em, prefab) == part);
    }
}
