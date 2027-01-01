using System.Collections.Generic;
using Colossal.Collections;
using Game;
using Game.Common;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Hides the game's own street signs where TLM's stand, and shows them again: with the game's
    /// Overridden tag, as OverheadWireSystem does with wires and poles. Nothing is taken away. The game
    /// takes the tag off again when something is built beside such a sign, so every update asks
    /// <see cref="KeepHidden"/>. Main thread, in ModificationEnd.
    /// </summary>
    internal sealed class HiddenStreetSigns
    {
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<HiddenStreetSign>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        };

        /// <summary>Those the game has shown again on its own.</summary>
        public static EntityQueryDesc LostQuery => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<HiddenStreetSign>(), ComponentType.ReadOnly<Updated>() },
            None = new[] { ComponentType.ReadOnly<Overridden>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        };

        private readonly EntityManager _em;
        private readonly Game.Objects.SearchSystem _searchSystem;
        private readonly ToolSystem _toolSystem;
        private EntityQuery _query;
        private EntityQuery _lostQuery;
        private OverriddenTag _tag;
        private readonly List<(Entity sign, bool hide)> _changes = new List<(Entity, bool)>();

        public HiddenStreetSigns(ref SystemState state, World world, EntityQuery query, EntityQuery lostQuery)
        {
            _em = world.EntityManager;
            _searchSystem = world.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            _toolSystem = world.GetOrCreateSystemManaged<ToolSystem>();
            _query = query;
            _lostQuery = lostQuery;
            _tag = new OverriddenTag(ref state);
        }

        /// <summary>Adds the signs of a junction that are hidden.</summary>
        public void CollectAt(Entity node, List<Entity> into)
        {
            if (_query.IsEmptyIgnoreFilter || !_em.Exists(node) || !_em.HasBuffer<SubObject>(node)) return;
            var objects = _em.GetBuffer<SubObject>(node, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
                if (_em.HasComponent<HiddenStreetSign>(objects[i].m_SubObject)) into.Add(objects[i].m_SubObject);
        }

        public void Change(ref SystemState state, List<Entity> hide, List<Entity> show)
        {
            for (int i = 0; i < hide.Count; i++)
                if (!_em.HasComponent<HiddenStreetSign>(hide[i]) || !_em.HasComponent<Overridden>(hide[i])) _changes.Add((hide[i], true));
            for (int i = 0; i < show.Count; i++) _changes.Add((show[i], false));
            Apply(ref state);
        }

        public void KeepHidden(ref SystemState state) => Add(ref state, _lostQuery, hide: true);

        public void ShowAll(ref SystemState state) => Add(ref state, _query, hide: false);

        private void Add(ref SystemState state, EntityQuery query, bool hide)
        {
            if (query.IsEmptyIgnoreFilter) return;
            using (var signs = query.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < signs.Length; i++) _changes.Add((signs[i], hide));
            Apply(ref state);
        }

        private void Apply(ref SystemState state)
        {
            if (_changes.Count == 0) return;
            for (int i = 0; i < _changes.Count; i++)
            {
                Entity sign = _changes[i].sign;
                if (_changes[i].hide)
                {
                    _em.AddComponent<Overridden>(sign);
                    _em.AddComponent<HiddenStreetSign>(sign);
                }
                else
                {
                    _em.RemoveComponent<Overridden>(sign);
                    _em.RemoveComponent<HiddenStreetSign>(sign);
                }
                _em.MarkUpdated(sign);
            }

            // As in OverheadWireSystem.Apply: every job on the tree has to be done, and the lookups come
            // after the tags, which move the entities.
            _tag.Update(ref state);
            bool editor = _toolSystem.actionMode.IsEditor();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = _searchSystem.GetStaticSearchTree(readOnly: false, out JobHandle jobs);
            jobs.Complete();
            for (int i = 0; i < _changes.Count; i++) _tag.UpdateObject(tree, _changes[i].sign, _changes[i].hide, editor);
            _changes.Clear();
        }
    }
}
