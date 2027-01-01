using System;
using System.Collections.Generic;
using Game.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The installed models of one kind of <see cref="RoadDressing"/>, the game's and those of asset
    /// packs: named in an entry, found again by that name, and listed for the player to pick from.
    /// What counts as a model is up to the class for the kind. Main thread.
    /// </summary>
    public abstract class DressingModels
    {
        protected readonly EntityManager _em;
        private readonly PrefabSystem _prefabs;
        private readonly EntityQuery _query;
        // By name; filled again when a name is not in it and the number of installed ones changed.
        private readonly Dictionary<(FixedString64Bytes, FixedString128Bytes), Entity> _byName = new Dictionary<(FixedString64Bytes, FixedString128Bytes), Entity>();
        private int _namedCount = -1;

        /// <param name="query">All prefabs that can be one of these models.</param>
        protected DressingModels(EntityManager em, PrefabSystem prefabs, EntityQuery query)
        {
            _em = em;
            _prefabs = prefabs;
            _query = query;
        }

        /// <summary>Whether TLM can put this one up.</summary>
        protected abstract bool CanPlace(Entity prefab);

        /// <summary>Whether the player can pick this one.</summary>
        protected virtual bool IsOffered(PrefabBase model) => true;

        /// <summary>The prefab whose name and picture stand for the model in the list.</summary>
        protected virtual PrefabBase ShownAs(PrefabBase model) => model;

        /// <summary>Names the model in the entry; Entity.Null for that of the road type.</summary>
        public void Name(ref RoadDressing dressing, Entity prefab)
        {
            dressing.modelType = default;
            dressing.modelName = default;
            if (prefab == Entity.Null || !_prefabs.TryGetPrefab(prefab, out PrefabBase model)) return;
            dressing.modelType.CopyFromTruncated(model.GetType().Name);
            dressing.modelName.CopyFromTruncated(model.name);
        }

        /// <summary>The model an entry names, or Entity.Null when it is not installed.</summary>
        public Entity Find(in RoadDressing dressing)
        {
            var name = (dressing.modelType, dressing.modelName);
            if (_byName.TryGetValue(name, out Entity known) && CanPlace(known)) return known;
            int count = _query.CalculateEntityCount();
            if (count == _namedCount && known == Entity.Null) return Entity.Null;
            _namedCount = count;
            _byName.Clear();
            using (var entities = _query.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!CanPlace(entities[i])) continue;
                    var entry = new RoadDressing();
                    Name(ref entry, entities[i]);
                    if (entry.HasModel) _byName[(entry.modelType, entry.modelName)] = entities[i];
                }
            }
            return _byName.TryGetValue(name, out known) ? known : Entity.Null;
        }

        /// <summary>The models to pick from, by name.</summary>
        /// <param name="wanted">Only these; null for all.</param>
        protected List<RoadTypeChoice> Collect(Func<Entity, bool> wanted)
        {
            var choices = new List<RoadTypeChoice>();
            var names = GameManager.instance.localizationManager.activeDictionary;
            using (var entities = _query.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!CanPlace(entities[i]) || (wanted != null && !wanted(entities[i]))) continue;
                    if (!_prefabs.TryGetPrefab(entities[i], out PrefabBase model) || !IsOffered(model)) continue;
                    PrefabBase shown = ShownAs(model);
                    string name = names.TryGetValue($"Assets.NAME[{shown.name}]", out string title) ? title : shown.name;
                    string icon = ImageSystem.GetThumbnail(shown) ?? "";
                    // What the game shows for a model without a picture.
                    if (icon.Contains("Placeholder.svg")) icon = "";
                    choices.Add(new RoadTypeChoice(entities[i], name, icon));
                }
            }
            choices.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCulture));
            return choices;
        }
    }
}
