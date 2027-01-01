using Colossal.Collections;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using Marker = Game.Objects.Marker;
using Owner = Game.Common.Owner;
using UtilityLane = Game.Net.UtilityLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// What goes with putting the game's Overridden tag on a lane or an object, or taking it off, at
    /// a moment when the game's search systems have run already: the game does not draw what has the
    /// tag, but the camera culling reads that from the entry in the search tree. So the entry's
    /// layers are rewritten here as SearchSystem and OverrideSystem.AddTreeAction of Game.Net and
    /// Game.Objects work them out: none with the tag, "not overridden" and the layers of the mesh
    /// without it. Nothing else about the entry changes, so what looks a lane up there still finds
    /// it. The tag itself, and Updated, are the caller's. Used by CrosswalkPaintSystem and
    /// OverheadWireSystem.
    ///
    /// Main thread. Create it in the system's OnCreate and call <see cref="Update"/> before use.
    /// </summary>
    public struct OverriddenTag
    {
        private ComponentLookup<PrefabRef> _prefabRefs;
        private ComponentLookup<Owner> _owners;
        private ComponentLookup<Curve> _curves;
        private ComponentLookup<UtilityLane> _utilityLanes;
        private ComponentLookup<Marker> _markers;
        private ComponentLookup<NetLaneGeometryData> _laneGeometries;
        private ComponentLookup<ObjectGeometryData> _objectGeometries;
        private ComponentLookup<NetData> _netData;
        private ComponentLookup<NetGeometryData> _netGeometryData;

        public OverriddenTag(ref SystemState state)
        {
            _prefabRefs = state.GetComponentLookup<PrefabRef>(isReadOnly: true);
            _owners = state.GetComponentLookup<Owner>(isReadOnly: true);
            _curves = state.GetComponentLookup<Curve>(isReadOnly: true);
            _utilityLanes = state.GetComponentLookup<UtilityLane>(isReadOnly: true);
            _markers = state.GetComponentLookup<Marker>(isReadOnly: true);
            _laneGeometries = state.GetComponentLookup<NetLaneGeometryData>(isReadOnly: true);
            _objectGeometries = state.GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            _netData = state.GetComponentLookup<NetData>(isReadOnly: true);
            _netGeometryData = state.GetComponentLookup<NetGeometryData>(isReadOnly: true);
        }

        public void Update(ref SystemState state)
        {
            _prefabRefs.Update(ref state);
            _owners.Update(ref state);
            _curves.Update(ref state);
            _utilityLanes.Update(ref state);
            _markers.Update(ref state);
            _laneGeometries.Update(ref state);
            _objectGeometries.Update(ref state);
            _netData.Update(ref state);
            _netGeometryData.Update(ref state);
        }

        /// <summary>Rewrites the entry of a lane. One without a mesh does not depend on the
        /// tag.</summary>
        /// <param name="tree">Game.Net.SearchSystem's lanes, every job on it done.</param>
        public void UpdateLane(NativeQuadTree<Entity, QuadTreeBoundsXZ> tree, Entity lane, bool hide, bool editor)
        {
            if (!_prefabRefs.TryGetComponent(lane, out PrefabRef prefabRef) || !_laneGeometries.TryGetComponent(prefabRef.m_Prefab, out NetLaneGeometryData geometry)) return;
            BoundsMask mask = default;
            if (!hide)
            {
                mask = BoundsMask.NotOverridden;
                if (_curves.TryGetComponent(lane, out Curve curve) && curve.m_Length > 0.1f)
                    mask |= LayersOf(lane, editor ? geometry.m_EditorLayers : geometry.m_GameLayers);
            }
            Write(tree, lane, mask);
        }

        /// <summary>Rewrites the entry of an object.</summary>
        /// <param name="tree">Game.Objects.SearchSystem's static objects, every job on it done.</param>
        public void UpdateObject(NativeQuadTree<Entity, QuadTreeBoundsXZ> tree, Entity entity, bool hide, bool editor)
        {
            if (!_prefabRefs.TryGetComponent(entity, out PrefabRef prefabRef) || !_objectGeometries.TryGetComponent(prefabRef.m_Prefab, out ObjectGeometryData geometry)) return;
            BoundsMask mask = default;
            if (!hide)
            {
                mask = BoundsMask.NotOverridden;
                if (editor || !_markers.HasComponent(entity)) mask |= LayersOf(entity, geometry.m_Layers);
            }
            Write(tree, entity, mask);
        }

        private BoundsMask LayersOf(Entity entity, MeshLayer layers)
        {
            _owners.TryGetComponent(entity, out Owner owner);
            _utilityLanes.TryGetComponent(entity, out UtilityLane utility);
            return CommonUtils.GetBoundsMask(Game.Net.SearchSystem.GetLayers(owner, utility, layers, ref _prefabRefs, ref _netData, ref _netGeometryData));
        }

        private static void Write(NativeQuadTree<Entity, QuadTreeBoundsXZ> tree, Entity entity, BoundsMask mask)
        {
            if (!tree.TryGet(entity, out QuadTreeBoundsXZ bounds)) return;
            bounds.m_Mask = (bounds.m_Mask & ~(BoundsMask.AllLayers | BoundsMask.NotOverridden)) | mask;
            tree.Update(entity, bounds);
        }
    }
}
