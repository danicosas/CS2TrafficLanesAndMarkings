using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The guardrails, fences and walls that are installed, the game's and those of asset packs, as
    /// far as they can follow a road: lanes with a mesh that the game bends along a curve and
    /// repeats at the mesh's own length. Those are the fences of the game (UtilityLaneData, Fence)
    /// and the bare "netlane" models of packs, which are lanes without any use of their own. Left
    /// out: painted ones, those that lie flat, and stand-ins, which the game replaces with one of
    /// several models. Main thread.
    /// </summary>
    public sealed class EdgingModels : DressingModels
    {
        // Metres. A model that is lower lies on the road.
        private const float kMinHeight = 0.2f;

        private readonly float _minHeight;
        private readonly PrefabSystem _prefabs;
        private readonly EntityQuery _fences;
        // The fence of the game's menu a lane is part of; it has the name and the picture.
        private readonly Dictionary<PrefabBase, PrefabBase> _fenceOf = new Dictionary<PrefabBase, PrefabBase>();

        /// <summary>For the system's GetEntityQuery.</summary>
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetLaneData>(), ComponentType.ReadOnly<NetLaneGeometryData>(),
                ComponentType.ReadOnly<NetLaneArchetypeData>(),
            },
            None = new[]
            {
                ComponentType.ReadOnly<SecondaryLaneData>(), ComponentType.ReadOnly<CarLaneData>(), ComponentType.ReadOnly<TrackLaneData>(),
                ComponentType.ReadOnly<ParkingLaneData>(), ComponentType.ReadOnly<PedestrianLaneData>(), ComponentType.ReadOnly<PlaceholderObjectElement>(),
            },
        };

        /// <summary>The fences the player can draw, for the second query.</summary>
        public static EntityQueryDesc FenceQuery => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<PrefabData>() },
            Any = new[] { ComponentType.ReadOnly<NetFenceData>(), ComponentType.ReadOnly<FenceData>() },
        };

        /// <param name="query">Made from <see cref="Query"/>.</param>
        /// <param name="fences">Made from <see cref="FenceQuery"/>.</param>
        /// <param name="minHeight">Metres; models that are lower are left out.</param>
        public EdgingModels(EntityManager em, PrefabSystem prefabs, EntityQuery query, EntityQuery fences, float minHeight = kMinHeight) : base(em, prefabs, query)
        {
            _minHeight = minHeight;
            _prefabs = prefabs;
            _fences = fences;
        }

        /// <summary>Whether a lane is a guardrail or fence RoadEdgingSystem put up. It has the
        /// game's mark for lanes that are built anew with their road, which a fence of the game has
        /// not, and other lanes with that mark have a model made for it.</summary>
        public static bool IsEdging(EntityManager em, Entity lane)
            => em.HasComponent<Game.Net.SecondaryLane>(lane) && em.HasComponent<PrefabRef>(lane)
               && !em.HasComponent<SecondaryLaneData>(em.GetComponentData<PrefabRef>(lane).m_Prefab);

        protected override bool CanPlace(Entity prefab)
        {
            if (prefab == Entity.Null || !_em.Exists(prefab) || !_em.HasComponent<PrefabData>(prefab) || !_em.IsComponentEnabled<PrefabData>(prefab)
                || !_em.HasComponent<NetLaneGeometryData>(prefab) || !_em.HasComponent<NetLaneArchetypeData>(prefab)
                || _em.HasComponent<SecondaryLaneData>(prefab)) return false;
            if (_em.HasComponent<UtilityLaneData>(prefab) && (_em.GetComponentData<UtilityLaneData>(prefab).m_UtilityTypes & UtilityTypes.Fence) == 0) return false;
            return _em.GetComponentData<NetLaneGeometryData>(prefab).m_Size.y >= _minHeight
                   && _em.GetComponentData<NetLaneArchetypeData>(prefab).m_LaneArchetype.Valid;
        }

        protected override bool IsOffered(PrefabBase model)
        {
            if (!(model is NetLaneGeometryPrefab lane) || lane.m_Meshes == null || lane.m_Meshes.Length == 0) return false;
            for (int i = 0; i < lane.m_Meshes.Length; i++)
                if (lane.m_Meshes[i].m_Mesh == null || lane.m_Meshes[i].m_Mesh.Has<DecalProperties>()) return false;
            return true;
        }

        protected override PrefabBase ShownAs(PrefabBase model) => _fenceOf.TryGetValue(model, out PrefabBase fence) ? fence : model;

        /// <summary>The models to pick from, by name.</summary>
        public List<RoadTypeChoice> Collect()
        {
            ReadFences();
            return Collect(null);
        }

        private void ReadFences()
        {
            _fenceOf.Clear();
            using var fences = _fences.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < fences.Length; i++)
            {
                if (!_prefabs.TryGetPrefab(fences[i], out PrefabBase prefab) || !(prefab is NetGeometryPrefab fence) || fence.m_Sections == null) continue;
                foreach (NetSectionInfo section in fence.m_Sections)
                {
                    if (section.m_Section == null || section.m_Section.m_Pieces == null) continue;
                    foreach (NetPieceInfo piece in section.m_Section.m_Pieces)
                    {
                        if (piece.m_Piece == null || !piece.m_Piece.TryGet(out NetPieceLanes lanes) || lanes.m_Lanes == null) continue;
                        foreach (NetLaneInfo lane in lanes.m_Lanes)
                            if (lane.m_Lane != null && !_fenceOf.ContainsKey(lane.m_Lane)) _fenceOf.Add(lane.m_Lane, fence);
                    }
                }
            }
        }
    }
}
