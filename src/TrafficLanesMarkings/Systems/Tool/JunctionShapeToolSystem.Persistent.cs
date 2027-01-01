using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: a ring around each junction near the camera that has a node type or a
    // road end set by the player.
    public partial class JunctionShapeToolSystem
    {
        private const int kMaxChanged = 120;

        private EntityQuery _changedQuery;
        private NearbyChanges _changed;
        private readonly List<Entity> _changedJunctions = new List<Entity>();

        public override void CollectPersistentRings(float3 cameraPosition, List<HoverRing> rings)
        {
            if (_changed == null)
            {
                _changed = new NearbyChanges(IsShaped, kMaxChanged);
                _changedQuery = GetEntityQuery(new EntityQueryDesc
                {
                    Any = new[] { ComponentType.ReadOnly<JunctionType>(), ComponentType.ReadOnly<RoadEndShape>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
            }
            if (_changed.Refresh(EntityManager, _changedQuery, cameraPosition))
            {
                _changedJunctions.Clear();
                for (int i = 0; i < _changed.Entities.Count; i++) AddShapedJunctions(_changed.Entities[i]);
            }
            for (int i = 0; i < _changedJunctions.Count; i++)
            {
                Entity node = _changedJunctions[i];
                // Ringed by the tool itself; both are null while it is not active.
                if (node == _selected || node == _hoveredJunction) continue;
                if (!EntityManager.HasComponent<Node>(node)) continue;
                rings.Add(new HoverRing
                {
                    position = EntityManager.GetComponentData<Node>(node).m_Position,
                    diameter = JunctionUtils.RingDiameter(EntityManager, node),
                    style = HoverRingStyle.Selected,
                });
            }
        }

        private bool IsShaped(Entity entity)
            => EntityManager.HasComponent<JunctionType>(entity)
               || (EntityManager.HasComponent<Edge>(entity) && !EntityManager.GetComponentData<RoadEndShape>(entity).IsDefault);

        /// <summary>The junction itself, or those at the changed ends of a road.</summary>
        private void AddShapedJunctions(Entity entity)
        {
            if (!EntityManager.HasComponent<Edge>(entity))
            {
                AddShapedJunction(entity);
                return;
            }
            var ends = EntityManager.GetComponentData<Edge>(entity);
            var shape = EntityManager.GetComponentData<RoadEndShape>(entity);
            if (!shape.start.IsDefault) AddShapedJunction(ends.m_Start);
            if (!shape.end.IsDefault) AddShapedJunction(ends.m_End);
        }

        private void AddShapedJunction(Entity node)
        {
            if (!_changedJunctions.Contains(node)) _changedJunctions.Add(node);
        }
    }
}
