using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the values of Junction Shape applied. The game carries a road's curve through every
    /// rebuild (GenerateEdgesSystem, ApplyNetSystem), and with it the values that are worked into
    /// it; this looks at the roads with values the game rebuilds, and at all of them after a
    /// load, follows what the game changed and applies the values again where a curve came back
    /// without them (<see cref="JunctionShapeUtils.Refresh"/>).
    ///
    /// A junction that became one the game keeps flat or at a fixed size loses its values, and a
    /// road that simply ends now loses its offset there, as in the first game's Node Controller:
    /// <see cref="JunctionShapeValidationSystem"/> finds them.
    ///
    /// A split, joined or replaced road gets its values after the game has built the junction, so
    /// one with a slope, a stretch or a twist is built once more in the next frame, with what the
    /// curve does not carry (<see cref="JunctionHeightSystem"/>).
    ///
    /// Modification1, so the game builds what is tagged here in the same frame.
    /// </summary>
    public partial class JunctionShapeSystem : GameSystemBase
    {
        private EntityQuery _updatedQuery;
        private EntityQuery _allQuery;
        private bool _checkAll;
        private readonly List<Entity> _refused = new List<Entity>();
        private readonly List<Entity> _rebuild = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<RoadEndShape>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _allQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<RoadEndShape>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _checkAll = true;
            _refused.Clear();
            // Of the city before.
            JunctionShapeUtils.DrainRebuild(_rebuild);
            _rebuild.Clear();
        }

        /// <summary>Has the values that have no place at the junction any more taken back on the
        /// next update.</summary>
        public void Drop(Entity node)
        {
            if (!_refused.Contains(node)) _refused.Add(node);
        }

        protected override void OnUpdate()
        {
            for (int i = 0; i < _refused.Count; i++)
            {
                // It may have changed once more, or be gone.
                if (!JunctionShapeUtils.IsForced(EntityManager, _refused[i]))
                {
                    if (!JunctionShapeUtils.DropLooseOffset(EntityManager, _refused[i])) continue;
                    DroppedSettings.Add(DroppedKind.RoadEndShape);
                    Mod.log.Info($"junction shape: node {_refused[i].Index}: offset dropped, the road ends here now");
                    continue;
                }
                int dropped = JunctionShapeUtils.ResetJunction(EntityManager, _refused[i]);
                DroppedSettings.Add(DroppedKind.RoadEndShape, dropped);
                Mod.log.Info($"junction shape: node {_refused[i].Index}: values of {dropped} roads dropped, the game keeps this junction flat or at a fixed size now");
            }
            _refused.Clear();

            JunctionShapeUtils.DrainRebuild(_rebuild);
            for (int i = 0; i < _rebuild.Count; i++)
            {
                if (JunctionShapeUtils.GetRefusal(EntityManager, _rebuild[i]) == JunctionShapeRefusal.None)
                    JunctionShapeUtils.MarkUpdated(EntityManager, _rebuild[i]);
            }
            _rebuild.Clear();

            var query = _checkAll ? _allQuery : _updatedQuery;
            _checkAll = false;
            if (query.IsEmptyIgnoreFilter) return;
            using var edges = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++) JunctionShapeUtils.Refresh(EntityManager, edges[i]);
        }
    }
}
