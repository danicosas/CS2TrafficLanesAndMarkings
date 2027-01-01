using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// The per-city store of default speeds per road type (<see cref="RoadTypeSpeed"/>, a
    /// buffer on the game's city entity, where CitySettingsSystem keeps the policies) and what
    /// makes a change take effect.
    ///
    /// Main thread: <c>TryGet(prefab, out speed)</c>, <c>Set(prefab, speed)</c> (null removes
    /// the default), <c>Version</c> (goes up with every change and every load). The lane
    /// system reads the buffer in its job through <c>CityEntity</c> (CustomLaneSystem.Speed.cs).
    ///
    /// A changed default has every road of that type without a limit of its own built again,
    /// a batch per frame; Modification1, so what is tagged is rebuilt the same frame. After a
    /// load the saved names are matched to the installed prefabs once, and after that whenever
    /// a net prefab is created or updated in the running city, which gives it a new entity; a
    /// type that is no longer installed keeps its entry and does nothing. A type that gets
    /// another name takes its entry along (RoadTypeNameSystem).
    /// </summary>
    public partial class RoadTypeSpeedSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const int kBatch = 100;

        private static RoadTypeSpeedSystem s_Instance;
        private static int s_Version = 1;

        private CitySystem _citySystem;
        private PrefabSystem _prefabSystem;
        private EntityQuery _edgeQuery;
        private EntityQuery _netPrefabQuery;
        private EntityQuery _createdPrefabQuery;
        private bool _resolved;
        private readonly List<Entity> _work = new List<Entity>();
        private int _cursor;
        private int _rebuilt;

        public static int Version => s_Version;

        /// <summary>The entity the defaults sit on, or Entity.Null while no city is loaded.</summary>
        public static Entity CityEntity
        {
            get
            {
                RoadTypeSpeedSystem system = s_Instance;
                if (system == null) return Entity.Null;
                Entity city = system._citySystem.City;
                return city != Entity.Null && system.EntityManager.Exists(city) ? city : Entity.Null;
            }
        }

        /// <summary>Whether the city has a default for this road type, and which.</summary>
        public static bool TryGet(Entity prefab, out float speed)
        {
            speed = 0f;
            RoadTypeSpeedSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || prefab == Entity.Null || city == Entity.Null || !system.EntityManager.HasBuffer<RoadTypeSpeed>(city)) return false;
            system.EnsureResolved();
            var defaults = system.EntityManager.GetBuffer<RoadTypeSpeed>(city, isReadOnly: true);
            for (int i = 0; i < defaults.Length; i++)
            {
                if (defaults[i].prefab != prefab) continue;
                speed = defaults[i].speed;
                return true;
            }
            return false;
        }

        /// <summary>Sets the default for a road type, or removes it with null. Returns false
        /// when nothing changed. The roads of that type without a limit of their own are
        /// rebuilt over the following frames.</summary>
        public static bool Set(Entity prefab, float? speed)
        {
            RoadTypeSpeedSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || prefab == Entity.Null || city == Entity.Null) return false;
            if (!system._prefabSystem.TryGetPrefab<PrefabBase>(prefab, out PrefabBase prefabBase) || prefabBase == null) return false;
            system.EnsureResolved();

            EntityManager em = system.EntityManager;
            bool has = em.HasBuffer<RoadTypeSpeed>(city);
            if (!has && speed == null) return false;
            var defaults = has ? em.GetBuffer<RoadTypeSpeed>(city) : em.AddBuffer<RoadTypeSpeed>(city);
            int at = -1;
            for (int i = 0; i < defaults.Length; i++)
            {
                if (defaults[i].prefab == prefab) { at = i; break; }
            }
            bool changed;
            if (speed == null)
            {
                changed = at >= 0;
                if (changed) defaults.RemoveAt(at);
            }
            else if (at >= 0)
            {
                RoadTypeSpeed entry = defaults[at];
                changed = entry.speed != speed.Value;
                entry.speed = speed.Value;
                defaults[at] = entry;
            }
            else
            {
                var entry = new RoadTypeSpeed { speed = speed.Value, prefab = prefab };
                entry.prefabType.CopyFromTruncated(prefabBase.GetType().Name);
                entry.prefabName.CopyFromTruncated(prefabBase.name);
                defaults.Add(entry);
                changed = true;
            }
            if (defaults.Length == 0) em.RemoveComponent<RoadTypeSpeed>(city);
            if (!changed) return false;

            s_Version++;
            system.Collect(prefab);
            log.Info($"road type speed: {prefabBase.name} = {(speed == null ? "road's own" : speed.Value.ToString("0.##") + " m/s")}, {system._work.Count - system._cursor} roads to rebuild");
            return true;
        }

        /// <summary>Every default of the city, those of types that are not installed
        /// included.</summary>
        public static void GetCityEntries(List<RoadTypeSpeed> into)
        {
            into.Clear();
            RoadTypeSpeedSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null || !system.EntityManager.HasBuffer<RoadTypeSpeed>(city)) return;
            var entries = system.EntityManager.GetBuffer<RoadTypeSpeed>(city, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++) into.Add(entries[i]);
        }

        /// <summary>Sets the default for the road type an entry names, in place of the one it has.
        /// A type that is not installed keeps the entry and waits. False when no city is loaded
        /// or this system does not run.</summary>
        public static bool SetByName(in RoadTypeSpeed wanted)
        {
            RoadTypeSpeedSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null) return false;
            system.EnsureResolved();

            EntityManager em = system.EntityManager;
            var defaults = em.HasBuffer<RoadTypeSpeed>(city) ? em.GetBuffer<RoadTypeSpeed>(city) : em.AddBuffer<RoadTypeSpeed>(city);
            int at = 0;
            while (at < defaults.Length && !(defaults[at].prefabName.Equals(wanted.prefabName) && defaults[at].prefabType.Equals(wanted.prefabType))) at++;
            if (at < defaults.Length)
            {
                RoadTypeSpeed entry = defaults[at];
                if (entry.speed == wanted.speed) return true;
                entry.speed = wanted.speed;
                defaults[at] = entry;
            }
            else
            {
                defaults.Add(new RoadTypeSpeed { prefabType = wanted.prefabType, prefabName = wanted.prefabName, speed = wanted.speed });
                system._resolved = false;
                system.EnsureResolved();
            }

            s_Version++;
            Entity prefab = defaults[at].prefab;
            if (prefab != Entity.Null) system.Collect(prefab);
            log.Info($"road type speed: {wanted.prefabName} = {wanted.speed:0.##} m/s, {system._work.Count - system._cursor} roads to rebuild");
            return true;
        }

        /// <summary>A road type has another name now (RoadTypeNameSystem): the city's default for
        /// it goes to the new one, unless that has one already. <paramref name="keep"/>: another
        /// installed type has the old name too, so that keeps its own. The prefab, and with it the
        /// roads to rebuild, is found by <see cref="FollowPrefabs"/> in the same frame. Works
        /// without this system too: while TLM does not build the lanes there is none, but the
        /// defaults are still saved with <paramref name="city"/>.</summary>
        internal static void Renamed(EntityManager em, Entity city, in RoadTypeName from, in RoadTypeName to, bool keep)
        {
            if (city == Entity.Null || !em.HasBuffer<RoadTypeSpeed>(city)) return;
            var defaults = em.GetBuffer<RoadTypeSpeed>(city);
            int old = -1;
            bool has = false;
            for (int i = 0; i < defaults.Length; i++)
            {
                var name = new RoadTypeName(defaults[i]);
                if (name.Equals(from)) old = i;
                else if (name.Equals(to)) has = true;
            }
            if (old < 0) return;
            var entry = new RoadTypeSpeed { prefabType = to.type, prefabName = to.name, speed = defaults[old].speed };
            if (!keep) defaults.RemoveAt(old);
            if (!has) defaults.Add(entry);
            s_Version++;
            log.Info($"road type speed: the default of {from} goes with it to {to}");
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _citySystem = World.GetOrCreateSystemManaged<CitySystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _edgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<SubLane>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<SpeedLimit>() },
            });
            _netPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>());
            _createdPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<Created>(), ComponentType.Exclude<Deleted>());
            s_Instance = this;
        }

        protected override void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Stop();
            _resolved = false;
            s_Version++;
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            Stop();
            _resolved = false;
            EnsureResolved();
            s_Version++;
        }

        private void Stop()
        {
            _work.Clear();
            _cursor = 0;
            _rebuilt = 0;
        }

        /// <summary>Matches the saved type names to the installed net prefabs. Once per load;
        /// a prefab is named in a save by its type name and name (PrefabID), which is what the
        /// game itself stores for a prefab reference.</summary>
        private void EnsureResolved()
        {
            if (_resolved) return;
            Entity city = CityEntity;
            if (city == Entity.Null) return;
            _resolved = true;
            if (!EntityManager.HasBuffer<RoadTypeSpeed>(city)) return;

            var defaults = EntityManager.GetBuffer<RoadTypeSpeed>(city);
            int unresolved = 0;
            for (int i = 0; i < defaults.Length; i++)
            {
                if (defaults[i].prefab == Entity.Null) unresolved++;
            }
            if (unresolved == 0) return;

            using var prefabs = _netPrefabQuery.ToEntityArray(Allocator.Temp);
            for (int p = 0; p < prefabs.Length; p++)
            {
                if (!_prefabSystem.TryGetPrefab<PrefabBase>(prefabs[p], out PrefabBase prefabBase) || prefabBase == null) continue;
                FixedString128Bytes name = default;
                name.CopyFromTruncated(prefabBase.name);
                FixedString64Bytes type = default;
                type.CopyFromTruncated(prefabBase.GetType().Name);
                for (int i = 0; i < defaults.Length; i++)
                {
                    RoadTypeSpeed entry = defaults[i];
                    if (entry.prefab != Entity.Null || !entry.prefabName.Equals(name) || !entry.prefabType.Equals(type)) continue;
                    entry.prefab = prefabs[p];
                    defaults[i] = entry;
                    unresolved--;
                }
            }
            for (int i = 0; i < defaults.Length; i++)
            {
                if (defaults[i].prefab == Entity.Null) log.Warn($"road type speed: no installed road type named '{defaults[i].prefabName}' ({defaults[i].prefabType}); its default speed waits");
            }
            log.Info($"road type speed: {defaults.Length} defaults read from the city, {unresolved} not installed");
        }

        /// <summary>Gives the entries of net prefabs that were created or updated in this frame
        /// the prefab's new entity, and has the roads of those types built again.</summary>
        private void FollowPrefabs()
        {
            if (_createdPrefabQuery.IsEmptyIgnoreFilter) return;
            Entity city = CityEntity;
            if (city == Entity.Null || !EntityManager.HasBuffer<RoadTypeSpeed>(city)) return;
            using var prefabs = _createdPrefabQuery.ToEntityArray(Allocator.Temp);
            var defaults = EntityManager.GetBuffer<RoadTypeSpeed>(city);
            for (int p = 0; p < prefabs.Length; p++)
            {
                if (!_prefabSystem.TryGetPrefab<PrefabBase>(prefabs[p], out PrefabBase prefabBase) || prefabBase == null) continue;
                var name = new RoadTypeName(prefabBase);
                for (int i = 0; i < defaults.Length; i++)
                {
                    RoadTypeSpeed entry = defaults[i];
                    if (entry.prefab == prefabs[p] || !new RoadTypeName(entry).Equals(name)) continue;
                    // Another prefab of the same name that is still there.
                    if (EntityManager.Exists(entry.prefab) && !EntityManager.HasComponent<Deleted>(entry.prefab)) continue;
                    entry.prefab = prefabs[p];
                    defaults[i] = entry;
                    s_Version++;
                    Collect(prefabs[p]);
                }
            }
        }

        private void Collect(Entity prefab)
        {
            using var edges = _edgeQuery.ToEntityArray(Allocator.Temp);
            using var refs = _edgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                if (refs[i].m_Prefab == prefab) _work.Add(edges[i]);
            }
        }

        protected override void OnUpdate()
        {
            EnsureResolved();
            FollowPrefabs();
            if (_cursor >= _work.Count) return;
            int end = System.Math.Min(_work.Count, _cursor + kBatch);
            for (; _cursor < end; _cursor++)
            {
                Entity edge = _work[_cursor];
                if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge) || EntityManager.HasBuffer<SpeedLimit>(edge)) continue;
                SpeedLimitUtils.Refresh(EntityManager, edge);
                _rebuilt++;
            }
            if (_cursor >= _work.Count)
            {
                log.Info($"road type speed: done, {_rebuilt} roads rebuilt");
                Stop();
            }
        }
    }
}
