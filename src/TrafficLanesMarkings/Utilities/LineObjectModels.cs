using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The objects of one kind that a line can have: all installed props, all trees and bushes, or
    /// all decals, the game's and those of asset packs. Left out are buildings and their parts, which the
    /// game does not count as props either (ModTags.IsProp), stand-ins, which it replaces with one of
    /// several models that are in the list, and markers, which cannot be seen and which the first game's
    /// Intersection Marking Tool leaves out too. Those that do something in the game, a mailbox or a
    /// traffic light for example, are put up as copies that only stand there
    /// (<see cref="Systems.Prefabs.ScaledModelSystem"/>). Main thread.
    /// </summary>
    public sealed class LineObjectModels : DressingModels
    {
        private readonly MarkingStyle _kind;

        /// <summary>For the system's GetEntityQuery; all kinds have the same.</summary>
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<StaticObjectData>(), ComponentType.ReadOnly<ObjectData>(),
                ComponentType.ReadOnly<ObjectGeometryData>(), ComponentType.ReadOnly<SubMesh>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<BuildingExtensionData>(), ComponentType.ReadOnly<ServiceUpgradeData>(),
                ComponentType.ReadOnly<PlaceholderObjectData>(), ComponentType.ReadOnly<PlaceholderObjectElement>(), ComponentType.ReadOnly<ScaledModel>(),
            },
        };

        /// <param name="query">Made from <see cref="Query"/>.</param>
        /// <param name="kind">Props, Trees or Decals.</param>
        public LineObjectModels(EntityManager em, PrefabSystem prefabs, EntityQuery query, MarkingStyle kind) : base(em, prefabs, query)
        {
            _kind = kind;
        }

        protected override bool CanPlace(Entity prefab)
            => prefab != Entity.Null && _em.Exists(prefab) && _em.HasComponent<PrefabData>(prefab) && _em.IsComponentEnabled<PrefabData>(prefab)
               && _em.HasComponent<ObjectGeometryData>(prefab) && _em.HasBuffer<SubMesh>(prefab)
               && (_em.GetComponentData<ObjectGeometryData>(prefab).m_Flags & Game.Objects.GeometryFlags.Marker) == 0
               && _em.HasComponent<ObjectData>(prefab) && _em.GetComponentData<ObjectData>(prefab).m_Archetype.Valid
               && KindOf(prefab) == _kind;

        private MarkingStyle KindOf(Entity prefab)
        {
            if (_em.HasComponent<PlantData>(prefab)) return MarkingStyle.Trees;
            var meshes = _em.GetBuffer<SubMesh>(prefab, isReadOnly: true);
            for (int i = 0; i < meshes.Length; i++)
            {
                Entity mesh = meshes[i].m_SubMesh;
                if (!_em.HasComponent<MeshData>(mesh) || (_em.GetComponentData<MeshData>(mesh).m_State & MeshFlags.Decal) == 0) return MarkingStyle.Props;
            }
            return meshes.Length > 0 ? MarkingStyle.Decals : MarkingStyle.Solid;
        }

        protected override bool IsOffered(PrefabBase model) => model is StaticObjectPrefab;

        /// <summary>The models to pick from, by name.</summary>
        public List<RoadTypeChoice> Collect() => Collect(null);

        /// <summary>How many colours an object or lane of this model comes in, and whether it can
        /// have one of the player's: the game takes one colour set for the whole object then, and a
        /// model of several meshes needs one for each.</summary>
        public static int ColoursOf(EntityManager em, Entity prefab, out bool ownColour)
        {
            ownColour = false;
            int colours = 0;
            if (!em.HasBuffer<SubMesh>(prefab) || em.HasComponent<PlantData>(prefab)) return 0;
            var meshes = em.GetBuffer<SubMesh>(prefab, isReadOnly: true);
            for (int i = 0; i < meshes.Length; i++)
            {
                if (!em.HasBuffer<ColorVariation>(meshes[i].m_SubMesh)) continue;
                ownColour = meshes.Length == 1;
                var variations = em.GetBuffer<ColorVariation>(meshes[i].m_SubMesh, isReadOnly: true);
                for (int v = 0; v < variations.Length; v++)
                    if (variations[v].m_SourceIndex >= colours) colours = variations[v].m_SourceIndex + 1;
            }
            return colours;
        }
    }
}
