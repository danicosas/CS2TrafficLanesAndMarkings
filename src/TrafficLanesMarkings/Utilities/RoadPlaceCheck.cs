using Colossal.Collections;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Whether a road may lie where it lies: inside the city's map tiles and the map, and out of
    /// the water. The game checks this itself for a road it builds or changes, but not for one
    /// that is only made again on another curve, as in the preview of an arrangement
    /// (ValidationHelpers.ValidateEdge looks at the Temp flags, which GenerateEdgesSystem leaves
    /// empty then). The rules are those of ValidateEdge. Works for a road in the city and for one
    /// of a preview. Main thread only.
    /// </summary>
    public sealed class RoadPlaceCheck
    {
        // Water less deep than this, in metres, does not count (ValidationHelpers.CheckSurface).
        private const float kWaterDepth = 0.2f;
        // How far a road may stick out over the edge of the map (ValidateWorldBounds).
        private const float kMapMargin = 0.1f;
        // A junction shorter than this has no surface of its own (ValidateEdge).
        private const float kNodeLength = 0.05f;

        /// <summary>The surface of a road with its share of the junctions at both ends.</summary>
        private struct Surface
        {
            public EdgeGeometry road;
            public EdgeNodeGeometry start;
            public EdgeNodeGeometry end;
            public NetCompositionData roadPiece;
            public NetCompositionData startPiece;
            public NetCompositionData endPiece;
        }

        /// <summary>Looks for a map tile the city does not own under the road.</summary>
        private struct ForeignTiles : INativeQuadTreeIterator<Game.Areas.AreaSearchItem, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Game.Areas.AreaSearchItem, QuadTreeBoundsXZ>
        {
            public EntityManager em;
            public Surface surface;
            public Bounds3 bounds;
            public bool found;

            public bool Intersect(QuadTreeBoundsXZ other) => !found && MathUtils.Intersect(other.m_Bounds.xz, bounds.xz);

            public void Iterate(QuadTreeBoundsXZ other, Game.Areas.AreaSearchItem item)
            {
                if (!Intersect(other) || !em.HasComponent<Native>(item.m_Area)) return;
                if (!em.TryGetComponent(em.GetComponentData<PrefabRef>(item.m_Area).m_Prefab, out AreaGeometryData area)
                    || area.m_Type != Game.Areas.AreaType.MapTile) return;
                var nodes = em.GetBuffer<Game.Areas.Node>(item.m_Area, true);
                var triangles = em.GetBuffer<Game.Areas.Triangle>(item.m_Area, true);
                Triangle2 tile = Game.Areas.AreaUtils.GetTriangle3(nodes, triangles[item.m_Triangle]).xz;
                Bounds3 where = default;
                found = Game.Net.ValidationHelpers.Intersect(default(Edge), item.m_Area, surface.road, tile, other.m_Bounds, surface.roadPiece, ref where)
                        || Game.Net.ValidationHelpers.Intersect(Entity.Null, item.m_Area, surface.start, tile, other.m_Bounds, surface.startPiece, ref where)
                        || Game.Net.ValidationHelpers.Intersect(Entity.Null, item.m_Area, surface.end, tile, other.m_Bounds, surface.endPiece, ref where);
            }
        }

        private readonly TerrainSystem _terrainSystem;
        private readonly WaterSystem _waterSystem;
        private readonly Game.Areas.SearchSystem _areaSearchSystem;

        public RoadPlaceCheck(World world)
        {
            _terrainSystem = world.GetOrCreateSystemManaged<TerrainSystem>();
            _waterSystem = world.GetOrCreateSystemManaged<WaterSystem>();
            _areaSearchSystem = world.GetOrCreateSystemManaged<Game.Areas.SearchSystem>();
        }

        /// <summary>Whether a part of the road lies on a map tile the city does not own, or beyond
        /// the edge of the map.</summary>
        public bool LeavesCity(EntityManager em, Entity road)
        {
            if (!TryGetSurface(em, road, out var surface)) return false;
            var bounds = surface.road.m_Bounds;
            if (HasLength(surface.start)) bounds |= surface.start.m_Bounds;
            if (HasLength(surface.end)) bounds |= surface.end.m_Bounds;

            var heights = _terrainSystem.GetHeightData();
            var map = TerrainUtils.GetBounds(ref heights);
            if (math.any(bounds.min.xz < map.min.xz - kMapMargin) || math.any(bounds.max.xz > map.max.xz + kMapMargin)) return true;

            if ((surface.roadPiece.m_State & CompositionState.Airspace) != 0) return false;
            var tiles = _areaSearchSystem.GetSearchTree(readOnly: true, out JobHandle writers);
            writers.Complete();
            var search = new ForeignTiles { em = em, surface = surface, bounds = bounds };
            tiles.Iterate(ref search);
            return search.found;
        }

        /// <summary>Whether water stands over a part of the road, for a type that is built on
        /// land.</summary>
        public bool IsInWater(EntityManager em, Entity road)
        {
            const PlacementFlags kPlaces = PlacementFlags.OnGround | PlacementFlags.Floating | PlacementFlags.ShoreLine;
            if (!em.TryGetComponent(em.GetComponentData<PrefabRef>(road).m_Prefab, out PlaceableNetData placeable)
                || (placeable.m_PlacementFlags & kPlaces) != PlacementFlags.OnGround
                || !TryGetSurface(em, road, out var surface)) return false;
            var water = _waterSystem.GetSurfaceData(out JobHandle writers);
            writers.Complete();
            var ground = _terrainSystem.GetHeightData();
            return IsInWater(surface.road.m_Start, surface.roadPiece, ref water, ref ground)
                   || IsInWater(surface.road.m_End, surface.roadPiece, ref water, ref ground)
                   || IsInWater(surface.start.m_Left, surface.startPiece, ref water, ref ground)
                   || IsInWater(surface.start.m_Right, surface.startPiece, ref water, ref ground)
                   || IsInWater(surface.end.m_Left, surface.endPiece, ref water, ref ground)
                   || IsInWater(surface.end.m_Right, surface.endPiece, ref water, ref ground);
        }

        private static bool IsInWater(Segment part, NetCompositionData piece, ref WaterSurfaceData<SurfaceWater> water, ref TerrainHeightData ground)
        {
            if ((piece.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0) return false;
            float step = WaterUtils.GetSampleInterval(ref water);
            int along = (int)math.ceil(part.middleLength / step);
            for (int i = 0; i < along; i++)
            {
                float t = (i + 0.5f) / along;
                float3 left = MathUtils.Position(part.m_Left, t);
                float3 right = MathUtils.Position(part.m_Right, t);
                int across = (int)math.ceil(math.distance(left, right) / step);
                for (int j = 0; j < across; j++)
                {
                    float3 point = math.lerp(left, right, (j + 0.5f) / across);
                    float height = WaterUtils.SampleHeight(ref water, ref ground, point, out float depth);
                    if (depth >= kWaterDepth && height > point.y + piece.m_HeightRange.min) return true;
                }
            }
            return false;
        }

        private static bool TryGetSurface(EntityManager em, Entity road, out Surface surface)
        {
            surface = default;
            if (!em.TryGetComponent(road, out Composition composition)
                || !em.TryGetComponent(road, out surface.road)
                || !em.TryGetComponent(road, out StartNodeGeometry start)
                || !em.TryGetComponent(road, out EndNodeGeometry end)
                || !em.TryGetComponent(composition.m_Edge, out surface.roadPiece)
                || !em.TryGetComponent(composition.m_StartNode, out surface.startPiece)
                || !em.TryGetComponent(composition.m_EndNode, out surface.endPiece)) return false;
            surface.start = start.m_Geometry;
            surface.end = end.m_Geometry;
            return true;
        }

        private static bool HasLength(EdgeNodeGeometry node) => math.any(node.m_Left.m_Length > kNodeLength) || math.any(node.m_Right.m_Length > kNodeLength);
    }
}
