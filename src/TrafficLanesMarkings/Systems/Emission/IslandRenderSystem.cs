using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Rendering;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Draws the raised islands (<see cref="MarkingFillKind.Island"/>): a block on the road with a kerb
    /// and a surface (<see cref="IslandMesh"/>, <see cref="IslandMaterials"/>), by Graphics.DrawMesh, as
    /// RoadSignRenderSystem draws the signs. No prefab, and nothing in the city. Median Controller, which
    /// draws such blocks too, puts them into the tables of the game's own batch drawing
    /// (BatchManagerSystem); this needs no hold on a game system.
    ///
    /// The block lies on the road and hides what is painted there: as in the first game's Intersection
    /// Marking Tool a crosswalk that runs over it ends at its kerb on both sides. Pedestrians follow
    /// their lane, which stays at the height of the road.
    ///
    /// A mesh is built when an island first comes into view and again when its fill changed. What is
    /// drawn: the islands inside the camera's view that are larger than <see cref="kSmallestPx"/>. One in
    /// a tunnel is drawn on the layer of the game's tunnels (ManagedBatchSystem), which its
    /// UndergroundPass shows when tunnels are shown; the others are left out of the underground view.
    /// Rendering, after the game has moved the camera. Idle while there are no fills.
    /// </summary>
    public partial class IslandRenderSystem : GameSystemBase
    {
        // An island that is this many pixels large is not drawn any more.
        private const float kSmallestPx = 4f;

        private sealed class Island
        {
            public Entity owner;
            public bool inTunnel;
            /// <summary>The outline on the road, as MarkingAreaPiece has it.</summary>
            public float3[] ring;
            public float height;
            public float kerbWidth;
            public IslandSurface surface;
            public ulong hash;
            public Mesh mesh;
            /// <summary>Pictures of the surface in a metre the mesh was built with.</summary>
            public float pictures;
            public float3 origin;
            public Bounds bounds;
            public float size;
        }

        private CameraUpdateSystem _cameras;
        private UndergroundViewSystem _underground;
        private EntityQuery _owners;
        private EntityQuery _changedAreas;
        private EntityQuery _changedPieces;
        private readonly IslandMaterials _materials = new IslandMaterials();
        private readonly List<Island> _islands = new List<Island>();
        private readonly List<Island> _before = new List<Island>();
        private readonly Plane[] _viewSides = new Plane[6];
        private int _ownerCount = -1;
        private int _tunnelLayer;
        private bool _failed;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cameras = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            _underground = World.GetOrCreateSystemManaged<UndergroundViewSystem>();
            _tunnelLayer = LayerMask.NameToLayer("Tunnel");
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _owners = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingArea>(), ComponentType.ReadOnly<MarkingAreaPiece>(), ComponentType.ReadOnly<MarkingAreaPieceVertex>() },
                Any = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Edge>() },
                None = notTempDeleted,
            });
            // A change-filtered query needs a component set of its own (see the fill emission).
            _changedAreas = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<MarkingArea>() }, None = notTempDeleted });
            _changedAreas.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingArea>());
            _changedPieces = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<MarkingAreaPiece>() }, None = notTempDeleted });
            _changedPieces.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingAreaPiece>());
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _ownerCount = -1;
        }

        protected override void OnDestroy()
        {
            for (int i = 0; i < _islands.Count; i++) DropMesh(_islands[i]);
            _islands.Clear();
            _materials.Destroy();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            int owners = _owners.CalculateEntityCount();
            if (owners != _ownerCount || !_changedAreas.IsEmpty || !_changedPieces.IsEmpty)
            {
                _ownerCount = owners;
                Collect();
            }
            if (_islands.Count == 0 || _failed || !_cameras.TryGetLODParameters(out LODParameters view)) return;
            if (!_materials.TryMake())
            {
                _failed = true;
                return;
            }
            _materials.FollowTheme();
            GeometryUtility.CalculateFrustumPlanes(_cameras.activeCamera, _viewSides);
            // Metres at which something one metre large is as small as is still drawn.
            float reach = view.cameraPixelHeight / (2f * math.tan(math.radians(view.fieldOfView * 0.5f)) * kSmallestPx);
            for (int i = 0; i < _islands.Count; i++)
            {
                Island island = _islands[i];
                if (island.inTunnel ? !_underground.tunnelsOn : _underground.undergroundOn) continue;
                if (math.distance(island.origin, view.cameraPosition) > island.size * reach || !GeometryUtility.TestPlanesAABB(_viewSides, island.bounds)) continue;
                float pictures = IslandMaterials.PicturesPerMetre(island.surface);
                if (island.mesh == null || island.pictures != pictures)
                {
                    DropMesh(island);
                    island.pictures = pictures;
                    island.mesh = IslandMesh.Build(island.ring, island.origin, island.height, island.kerbWidth, 1f / IslandMaterials.kKerbTileM, pictures);
                }
                Matrix4x4 place = Matrix4x4.Translate(island.origin);
                int layer = island.inTunnel ? _tunnelLayer : 0;
                Graphics.DrawMesh(island.mesh, place, _materials.Kerb, layer, null, IslandMesh.kKerb, null, ShadowCastingMode.On, true, null, LightProbeUsage.BlendProbes);
                Graphics.DrawMesh(island.mesh, place, _materials.Of(island.surface), layer, null, IslandMesh.kSurface, null, ShadowCastingMode.On, true, null, LightProbeUsage.BlendProbes);
            }
        }

        /// <summary>Lists the islands of the city. One that is as it was keeps its mesh.</summary>
        private void Collect()
        {
            _before.Clear();
            _before.AddRange(_islands);
            _islands.Clear();
            using (var owners = _owners.ToEntityArray(Allocator.Temp))
            {
                for (int n = 0; n < owners.Length; n++) Collect(owners[n]);
            }
            for (int i = 0; i < _before.Count; i++) DropMesh(_before[i]);
            _before.Clear();
        }

        private void Collect(Entity owner)
        {
            var areas = EntityManager.GetBuffer<MarkingArea>(owner, isReadOnly: true);
            var pieces = EntityManager.GetBuffer<MarkingAreaPiece>(owner, isReadOnly: true);
            var vertices = EntityManager.GetBuffer<MarkingAreaPieceVertex>(owner, isReadOnly: true);
            bool inTunnel = SpeedLimitUtils.IsInTunnel(EntityManager, owner);
            for (int p = 0; p < pieces.Length; p++)
            {
                MarkingAreaPiece piece = pieces[p];
                if (!piece.visible || piece.vertexCount < 3 || piece.firstVertex < 0 || piece.firstVertex + piece.vertexCount > vertices.Length
                    || piece.areaIndex < 0 || piece.areaIndex >= areas.Length || !areas[piece.areaIndex].IsIsland) continue;
                MarkingArea area = areas[piece.areaIndex];
                var hash = Fnv1a.Create();
                hash.Add(area.islandHeightM);
                hash.Add(area.kerbWidthM);
                hash.Add((uint)area.islandSurface);
                var ring = new float3[piece.vertexCount];
                for (int v = 0; v < ring.Length; v++)
                {
                    ring[v] = vertices[piece.firstVertex + v].position;
                    hash.Add(ring[v].x);
                    hash.Add(ring[v].y);
                    hash.Add(ring[v].z);
                }

                int known = _before.FindIndex(island => island.owner == owner && island.hash == hash.Value);
                if (known >= 0)
                {
                    _before[known].inTunnel = inTunnel;
                    _islands.Add(_before[known]);
                    _before.RemoveAt(known);
                    continue;
                }
                float3 low = ring[0], high = ring[0];
                for (int v = 1; v < ring.Length; v++)
                {
                    low = math.min(low, ring[v]);
                    high = math.max(high, ring[v]);
                }
                high.y += area.islandHeightM;
                _islands.Add(new Island
                {
                    owner = owner,
                    inTunnel = inTunnel,
                    ring = ring,
                    height = area.islandHeightM,
                    kerbWidth = area.kerbWidthM,
                    surface = area.islandSurface,
                    hash = hash.Value,
                    origin = 0.5f * (low + high),
                    bounds = new Bounds(0.5f * (low + high), high - low),
                    size = math.length(high - low),
                });
            }
        }

        private static void DropMesh(Island island)
        {
            if (island.mesh == null) return;
            Object.Destroy(island.mesh);
            island.mesh = null;
        }
    }
}
