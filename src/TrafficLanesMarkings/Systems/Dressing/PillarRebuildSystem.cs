using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Notes for which roads and nodes with a changed pillar the game puts up all pillars anew in
    /// this frame. That is the work of its SubObjectSystem, which takes those tagged Updated at that
    /// moment, so this runs right before it (Modification2B). Later in the frame it could not be
    /// told: a road can be tagged after that system has run, and then a deleted pillar is still
    /// gone. <see cref="DressedPillarSystem"/> reads the list.
    ///
    /// A pillar model can carry objects of its own, such as lamps. Those too are SubObjectSystem's
    /// to put up, and it has run already when DressedPillarSystem puts up a pillar of such a model;
    /// so they are asked for here in the next frame. That takes the game's own request for the
    /// objects of one object (SubObjectsUpdated, as WetnessSystem uses it): SubObjectSystem skips an
    /// object of a road that is only tagged Updated (CheckSubObjectOwnersJob), and AlignSystem would
    /// put the pillar back. The objects of a drawn line (<see cref="LineObject"/>) have theirs put up
    /// here as well.
    /// </summary>
    public partial class PillarRebuildSystem : GameSystemBase
    {
        private readonly List<Entity> _rebuilt = new List<Entity>();
        // New pillars that still miss what their model carries.
        private readonly List<Entity> _bare = new List<Entity>();
        private EntityQuery _query;

        /// <summary>The roads and nodes of this frame.</summary>
        public IReadOnlyList<Entity> Rebuilt => _rebuilt;

        /// <summary>Has the game put up what the model of this new pillar, or object of a line,
        /// carries, in the next frame.</summary>
        public void Complete(Entity pillar) => _bare.Add(pillar);

        protected override void OnCreate()
        {
            base.OnCreate();
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<SubObject>(), ComponentType.ReadOnly<Updated>() },
                Any = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            _rebuilt.Clear();
            if (_bare.Count > 0) RequestObjects();
            if (_query.IsEmptyIgnoreFilter) return;
            using var owners = _query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < owners.Length; i++)
                if (BridgePillars.HasChanges(EntityManager, owners[i])) _rebuilt.Add(owners[i]);
        }

        private void RequestObjects()
        {
            var commands = new EntityCommandBuffer(Allocator.Temp);
            for (int i = 0; i < _bare.Count; i++)
            {
                Entity pillar = _bare[i];
                bool ofLine = EntityManager.Exists(pillar) && EntityManager.HasComponent<LineObject>(pillar) && !EntityManager.HasComponent<Deleted>(pillar);
                if (!ofLine && (!BridgePillars.IsPillar(EntityManager, pillar, out Entity owner) || IsBeingRebuilt(owner))) continue;
                if (!EntityManager.HasBuffer<SubObject>(pillar)) continue;
                // The game deletes such a request at the end of the frame.
                Entity request = commands.CreateEntity();
                commands.AddComponent<Game.Common.Event>(request);
                commands.AddComponent(request, new SubObjectsUpdated(pillar));
            }
            commands.Playback(EntityManager);
            commands.Dispose();
            _bare.Clear();
        }

        /// <summary>Whether the game puts up all pillars of the road or node in this frame anyway,
        /// and deletes this one: because the road is Updated, or a road below that one of its pillars
        /// stands on (SubObjectSystem.CheckSubObjectOwnersJob). DressedPillarSystem then makes a new
        /// one, and asks for that.</summary>
        private bool IsBeingRebuilt(Entity owner)
        {
            if (EntityManager.HasComponent<Updated>(owner)) return true;
            var objects = EntityManager.GetBuffer<SubObject>(owner, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                Entity entity = objects[i].m_SubObject;
                if (!EntityManager.Exists(entity) || !EntityManager.HasComponent<Attached>(entity)) continue;
                Entity parent = EntityManager.GetComponentData<Attached>(entity).m_Parent;
                if (parent != Entity.Null && EntityManager.Exists(parent) && EntityManager.HasComponent<Updated>(parent)) return true;
            }
            return false;
        }
    }
}
