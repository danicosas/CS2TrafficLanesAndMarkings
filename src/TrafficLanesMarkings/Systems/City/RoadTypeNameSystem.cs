using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Keeps the city's defaults with a road type that is renamed while the city runs. That is
    /// what Road Builder does with every change to one of its roads: the prefab stays the same
    /// object and gets a new name with a new Guid in it (its NetworkPrefabGenerationUtil), then
    /// PrefabSystem.UpdatePrefab. Nothing it saves stays the same over an edit: the id is that
    /// name, OriginalID follows the id at every save, and the name the player sees need not be the
    /// only one of its kind. So the object is what is followed, and at each new name the defaults
    /// saved under the old one move to it, lines (RoadTypeLineSystem) and speeds
    /// (RoadTypeSpeedSystem).
    ///
    /// The names are taken down once a city has loaded, and of every net prefab created or updated
    /// after that: its entity is then new, with the Created tag, for the rest of the frame. The one
    /// it had is there that long too, with the road as it was, which is how the lines are found
    /// again on a road that got other lanes.
    /// Modification1, before the two systems it tells.
    /// </summary>
    public partial class RoadTypeNameSystem : GameSystemBase
    {
        private PrefabSystem _prefabSystem;
        private EntityQuery _netPrefabQuery;
        private EntityQuery _createdPrefabQuery;
        private readonly Dictionary<PrefabBase, (RoadTypeName name, Entity entity)> _known = new Dictionary<PrefabBase, (RoadTypeName name, Entity entity)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _netPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.Exclude<Deleted>());
            _createdPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<Created>(), ComponentType.Exclude<Deleted>());
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _known.Clear();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _known.Clear();
            using var prefabs = _netPrefabQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < prefabs.Length; i++)
                if (_prefabSystem.TryGetPrefab<PrefabBase>(prefabs[i], out PrefabBase prefab) && prefab != null) _known[prefab] = (new RoadTypeName(prefab), prefabs[i]);
        }

        private bool IsName(RoadTypeName name)
        {
            foreach (var known in _known.Values)
                if (known.name.Equals(name)) return true;
            return false;
        }

        protected override void OnUpdate()
        {
            if (_createdPrefabQuery.IsEmptyIgnoreFilter) return;
            using var prefabs = _createdPrefabQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < prefabs.Length; i++)
            {
                if (!_prefabSystem.TryGetPrefab<PrefabBase>(prefabs[i], out PrefabBase prefab) || prefab == null) continue;
                var name = new RoadTypeName(prefab);
                bool renamed = _known.TryGetValue(prefab, out var before) && !before.name.Equals(name);
                _known[prefab] = (name, prefabs[i]);
                if (!renamed) continue;
                bool keep = IsName(before.name);
                RoadTypeLineSystem.Renamed(before.name, name, before.entity, prefabs[i], keep);
                RoadTypeSpeedSystem.Renamed(EntityManager, RoadTypeLineSystem.CityEntity, before.name, name, keep);
            }
        }
    }
}
