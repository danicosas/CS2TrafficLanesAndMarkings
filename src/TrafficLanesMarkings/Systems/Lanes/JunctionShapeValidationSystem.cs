using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// What a road change leaves of Junction Shape. Registered in Modification4 after
    /// <see cref="SegmentRuleSystem"/>, which hands the values of a split, joined or replaced road
    /// over to the new one, and after the game has built the junctions of this frame:
    ///
    ///   - values still on a road that is being removed go with it and are counted
    ///     (<see cref="DroppedSettings"/>);
    ///   - a junction that is now one the game keeps flat or at a fixed size, or where a road with
    ///     an offset now simply ends, is reported to <see cref="JunctionShapeSystem"/>, which
    ///     takes the values back;
    ///   - a junction with a node type is reported to <see cref="JunctionTypeSystem"/>, and a type
    ///     on a junction that is being removed is counted;
    ///   - what is drawn at a reshaped junction is marked to be worked out again in the next
    ///     frame: the outlines of fills, which are kept as places on the map, and the places
    ///     where drawn lines cross, which are kept as places along each line. The lines
    ///     themselves are built from the roads whenever the game rebuilds the junction.
    /// </summary>
    public partial class JunctionShapeValidationSystem : GameSystemBase
    {
        private EntityQuery _deletedQuery;
        private EntityQuery _updatedQuery;
        private EntityQuery _deletedTypeQuery;
        private EntityQuery _updatedTypeQuery;
        private JunctionShapeSystem _shapeSystem;
        private JunctionTypeSystem _typeSystem;
        private readonly List<Entity> _reshaped = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _shapeSystem = World.GetOrCreateSystemManaged<JunctionShapeSystem>();
            _typeSystem = World.GetOrCreateSystemManaged<JunctionTypeSystem>();
            _deletedTypeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<JunctionType>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _updatedTypeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<JunctionType>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _deletedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadEndShape>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadEndShape>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            if (!_deletedQuery.IsEmptyIgnoreFilter) CountRemoved();
            if (!_updatedQuery.IsEmptyIgnoreFilter) CheckJunctions();
            if (!_deletedTypeQuery.IsEmptyIgnoreFilter) DroppedSettings.Add(DroppedKind.JunctionType, _deletedTypeQuery.CalculateEntityCount());
            if (!_updatedTypeQuery.IsEmptyIgnoreFilter) CheckTypes();

            JunctionShapeUtils.DrainReshaped(_reshaped);
            for (int i = 0; i < _reshaped.Count; i++)
            {
                if (EntityManager.Exists(_reshaped[i])) MarkingTopologySystem.Invalidate(EntityManager, _reshaped[i]);
            }
            _reshaped.Clear();
        }

        private void CountRemoved()
        {
            using var shapes = _deletedQuery.ToComponentDataArray<RoadEndShape>(Allocator.Temp);
            int dropped = 0;
            for (int i = 0; i < shapes.Length; i++) dropped += JunctionShapeUtils.CountEnds(shapes[i]);
            if (dropped == 0) return;
            DroppedSettings.Add(DroppedKind.RoadEndShape, dropped);
            Mod.log.Info($"junction shape: values of {dropped} road ends dropped with their roads");
        }

        private void CheckJunctions()
        {
            using var edges = _updatedQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                var ends = EntityManager.GetComponentData<Edge>(edges[i]);
                var shape = EntityManager.GetComponentData<RoadEndShape>(edges[i]);
                if (!shape.start.IsDefault && HasNoPlace(ends.m_Start)) _shapeSystem.Drop(ends.m_Start);
                if (!shape.end.IsDefault && HasNoPlace(ends.m_End)) _shapeSystem.Drop(ends.m_End);
            }
        }

        private void CheckTypes()
        {
            using var nodes = _updatedTypeQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++) _typeSystem.Check(nodes[i]);
        }

        private bool HasNoPlace(Entity node)
            => JunctionShapeUtils.IsForced(EntityManager, node) || JunctionShapeUtils.HasLooseOffset(EntityManager, node);
    }
}
