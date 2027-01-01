using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps the node types of Junction Shape in step with the roads.
    /// <see cref="JunctionShapeValidationSystem"/> hands over the junctions with a type of the
    /// player's that the game built, and this looks at them in the next frame:
    ///
    ///   - a type its roads no longer allow is taken back with what it set, and counted
    ///     (<see cref="DroppedSettings"/>), as the first game's Node Controller resets such a node
    ///     (NodeManager.OnBeforeCalculateNodePatch);
    ///   - where a new road, the game's own road tool or a reset of the traffic rules took a
    ///     crossing, a U-turn, the offset or the open median of the type away, it is put back.
    ///
    /// Roads that Edit Network led from a junction with a type to another one leave behind what the
    /// type set for them (<see cref="LeaveBehind"/>): it was no choice of the player's.
    ///
    /// Modification1, so the game builds what is tagged here in the same frame.
    /// </summary>
    public partial class JunctionTypeSystem : GameSystemBase
    {
        private CityConfigurationSystem _cityConfigurationSystem;
        private readonly HashSet<Entity> _check = new HashSet<Entity>();
        private readonly List<Entity> _work = new List<Entity>();
        // Put right in the update before: when something is still missing now, the game does not
        // allow it there, and asking again would build the junction in every frame.
        private readonly HashSet<Entity> _restored = new HashSet<Entity>();
        // Roads that went to another junction, and the type of the one they were at.
        private readonly List<(Entity road, Entity node, JunctionTypeKind kind)> _moved = new List<(Entity road, Entity node, JunctionTypeKind kind)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Of the city before.
            _check.Clear();
            _restored.Clear();
            _moved.Clear();
        }

        /// <summary>Has the junction looked at in the next update.</summary>
        public void Check(Entity node) => _check.Add(node);

        /// <summary>For roads that end at <paramref name="to"/> now instead of
        /// <paramref name="from"/> (<see cref="JunctionCarryOver"/>). Carried out in the next
        /// update.</summary>
        public void LeaveBehind(Entity from, Entity to, IEnumerable<Entity> roads)
        {
            if (!EntityManager.HasComponent<JunctionType>(from)) return;
            var kind = EntityManager.GetComponentData<JunctionType>(from).kind;
            foreach (Entity road in roads) _moved.Add((road, to, kind));
        }

        protected override void OnUpdate()
        {
            if (_check.Count == 0 && _moved.Count == 0) return;
            bool leftHandTraffic = _cityConfigurationSystem.leftHandTraffic;
            for (int i = 0; i < _moved.Count; i++)
            {
                var (road, node, kind) = _moved[i];
                if (!JunctionShapeUtils.IsRoadEnd(EntityManager, road, node, out _) || EntityManager.HasComponent<Deleted>(node)) continue;
                JunctionTypeUtils.Release(EntityManager, node, road, kind, leftHandTraffic);
                JunctionShapeUtils.MarkUpdated(EntityManager, node);
            }
            _moved.Clear();

            _work.Clear();
            _work.AddRange(_check);
            _check.Clear();
            for (int i = 0; i < _work.Count; i++)
            {
                Entity node = _work[i];
                bool tried = _restored.Remove(node);
                if (!EntityManager.Exists(node) || EntityManager.HasComponent<Deleted>(node) || !JunctionTypeUtils.IsChosen(EntityManager, node)) continue;
                if (!JunctionTypeUtils.IsStillAllowed(EntityManager, node))
                {
                    JunctionTypeUtils.Reset(EntityManager, node, leftHandTraffic);
                    DroppedSettings.Add(DroppedKind.JunctionType);
                    Mod.log.Info($"junction shape: node {node.Index}: node type dropped, the roads there do not allow it any more");
                }
                else if (!tried && JunctionTypeUtils.Restore(EntityManager, node, leftHandTraffic))
                {
                    _restored.Add(node);
                    Mod.log.Debug($"junction shape: node {node.Index}: what its type sets put back");
                }
            }
        }
    }
}
