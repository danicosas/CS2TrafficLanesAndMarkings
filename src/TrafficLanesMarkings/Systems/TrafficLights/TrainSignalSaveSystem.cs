using System.Collections.Generic;
using Game;
using Game.Common;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Keeps the posts of the train signals out of the save. They are worked out from the tracks
    /// after every load (<see cref="TrainSignalSystem"/>), and a city that is played on without TLM
    /// has none left standing. The same goes for the objects and network lanes of the drawn lines
    /// (<see cref="LineObject"/>, LineObjectSystem), with what stands on them.
    ///
    /// The game saves every object but those tagged Deleted (SerializerSystem.CreateQuery,
    /// SerializerSystem.cs:200-212). So the posts have that tag while the save is written: this
    /// runs as the first and once more as the last system of the phase Serialize, which the game
    /// goes through in one piece (SaveGameSystem). Nothing that acts on the tag runs in between, and
    /// the lists of a road's objects are not saved but made again on load (SubObject). The method
    /// is that of Railway Signals.
    /// </summary>
    public partial class TrainSignalSaveSystem : GameSystemBase
    {
        private EntityQuery _postQuery;
        private EntityQuery _carryingQuery;
        private NativeList<Entity> _hidden;
        private readonly List<Entity> _children = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _postQuery = GetEntityQuery(new EntityQueryDesc
            {
                Any = new[] { ComponentType.ReadOnly<TrainSignalPost>(), ComponentType.ReadOnly<LineObject>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _carryingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<LineObject>(), ComponentType.ReadOnly<Game.Objects.SubObject>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _hidden = new NativeList<Entity>(64, Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            _hidden.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (_hidden.Length == 0)
            {
                using var posts = _postQuery.ToEntityArray(Allocator.Temp);
                _hidden.AddRange(posts);
                using var carrying = _carryingQuery.ToEntityArray(Allocator.Temp);
                _children.Clear();
                for (int i = 0; i < carrying.Length; i++) RoadObjects.CollectChildren(EntityManager, carrying[i], _children);
                for (int i = 0; i < _children.Count; i++) _hidden.Add(_children[i]);
                EntityManager.AddComponent<Deleted>(_hidden.AsArray());
                return;
            }
            // Only those: others can have been removed for good in this frame.
            EntityManager.RemoveComponent<Deleted>(_hidden.AsArray());
            _hidden.Clear();
        }
    }
}
