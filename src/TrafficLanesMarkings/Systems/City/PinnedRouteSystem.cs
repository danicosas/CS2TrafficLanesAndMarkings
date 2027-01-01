using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Net;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// The routes the player pinned in the Adjust Roads window (<see cref="PinnedRoute"/>): the
    /// store, and what a road change makes of them. Main thread only.
    ///
    /// Which new road took the place of which old one is worked out by SegmentRuleSystem for all
    /// the settings of a road; it says so here (<see cref="Replace"/>). Later in the same phase,
    /// while the old roads are still there, this system puts the new roads in their place: a split
    /// road makes way for its pieces, joined ones for the joined road. A road that went for good is
    /// taken out; what is left can be shorter or in several parts, each then a pinned route of its
    /// own, and the player is told (<see cref="DroppedSettings"/>).
    /// </summary>
    public partial class PinnedRouteSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        /// <summary>A pinned route as it is worked on; the city has it in two buffers.</summary>
        private sealed class Pinned
        {
            public int id;
            public string name;
            public List<Entity> roads = new List<Entity>();
        }

        private CitySystem _citySystem;
        private EntityQuery _deletedQuery;
        // The roads of pinned routes that go in this frame, each with what took its place.
        private readonly Dictionary<Entity, List<Entity>> _replaced = new Dictionary<Entity, List<Entity>>();

        /// <summary>Goes up with every change of the pinned routes.</summary>
        public int Version { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            _citySystem = World.GetOrCreateSystemManaged<CitySystem>();
            _deletedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnUpdate()
        {
            if (!_deletedQuery.IsEmptyIgnoreFilter) Settle();
            _replaced.Clear();
        }

        /// <summary>The city's pinned routes in the order they were pinned.</summary>
        public void GetRoutes(List<(int id, string name)> into)
        {
            into.Clear();
            if (!HasRoutes(out Entity city)) return;
            var routes = EntityManager.GetBuffer<PinnedRoute>(city, isReadOnly: true);
            for (int i = 0; i < routes.Length; i++) into.Add((routes[i].id, routes[i].name.ToString()));
        }

        /// <summary>The roads of a pinned route. False when there is no such route, or none of its
        /// roads is left.</summary>
        public bool TryGetRoads(int id, List<Entity> into)
        {
            into.Clear();
            // For a road that went without this system seeing it. While roads are going, what takes
            // their place is not known yet: that waits for the update.
            if (_deletedQuery.IsEmptyIgnoreFilter) Settle();
            Pinned route = Read().Find(other => other.id == id);
            if (route == null) return false;
            into.AddRange(route.roads);
            return true;
        }

        /// <summary>Pins a route under <paramref name="name"/>, or under
        /// <paramref name="defaultName"/> when that is empty. When these very roads are pinned
        /// already, that one gets the name; an empty one leaves it its own. False without a name for
        /// a new one, or without a city.</summary>
        public bool Pin(IReadOnlyCollection<Entity> roads, string name, string defaultName = null)
        {
            if (roads.Count == 0 || CityEntity == Entity.Null) return false;
            List<Pinned> routes = Read();
            var set = new HashSet<Entity>(roads);
            Pinned route = routes.Find(other => set.SetEquals(other.roads));
            if (string.IsNullOrWhiteSpace(name)) name = route != null ? route.name : defaultName;
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (route == null)
            {
                route = new Pinned { id = NewId(routes) };
                route.roads.AddRange(roads);
                routes.Add(route);
            }
            route.name = name.Trim();
            Write(routes);
            log.Info($"pinned routes: {roads.Count} roads pinned as '{route.name}'");
            return true;
        }

        /// <summary>Gives a pinned route another name; an empty one leaves it as it is.</summary>
        public void Rename(int id, string name)
        {
            List<Pinned> routes = Read();
            Pinned route = routes.Find(other => other.id == id);
            if (route == null || string.IsNullOrWhiteSpace(name)) return;
            route.name = name.Trim();
            Write(routes);
        }

        public void Remove(int id)
        {
            List<Pinned> routes = Read();
            if (routes.RemoveAll(other => other.id == id) > 0) Write(routes);
        }

        /// <summary>Whether the road belongs to a pinned route.</summary>
        public bool IsPinned(Entity road)
        {
            if (!HasRoutes(out Entity city) || !EntityManager.HasBuffer<PinnedRoad>(city)) return false;
            var roads = EntityManager.GetBuffer<PinnedRoad>(city, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
                if (roads[i].road == road) return true;
            return false;
        }

        /// <summary>From SegmentRuleSystem: <paramref name="made"/> is what became of
        /// <paramref name="old"/>, which goes in this frame, or a part of it.</summary>
        public void Replace(Entity old, Entity made)
        {
            if (!IsPinned(old)) return;
            if (!_replaced.TryGetValue(old, out List<Entity> roads)) _replaced.Add(old, roads = new List<Entity>());
            if (!roads.Contains(made)) roads.Add(made);
        }

        /// <summary>Puts new roads in the place of those that went, and takes out the ones that have
        /// none.</summary>
        private void Settle()
        {
            if (!HasRoutes(out _)) return;
            List<Pinned> routes = Read();
            bool changed = false;
            // Backwards: the parts a route falls into are put in behind it.
            for (int i = routes.Count - 1; i >= 0; i--)
            {
                Pinned route = routes[i];
                if (route.roads.Count > 0 && route.roads.TrueForAll(road => RouteUtils.IsRoad(EntityManager, road))) continue;
                changed = true;
                bool lost = false;
                var roads = new List<Entity>();
                for (int k = 0; k < route.roads.Count; k++)
                {
                    int before = roads.Count;
                    if (RouteUtils.IsRoad(EntityManager, route.roads[k])) roads.Add(route.roads[k]);
                    else if (_replaced.TryGetValue(route.roads[k], out List<Entity> made)) roads.AddRange(made.FindAll(road => RouteUtils.IsRoad(EntityManager, road)));
                    lost |= roads.Count == before;
                }

                List<Route> parts = RouteUtils.BuildChains(EntityManager, roads);
                log.Info($"pinned routes: '{route.name}' had {route.roads.Count} roads, now {roads.Count} in {parts.Count} part(s)");
                if (parts.Count == 0)
                {
                    routes.RemoveAt(i);
                    DroppedSettings.Add(DroppedKind.PinnedRoute);
                    continue;
                }
                if (lost || parts.Count > 1) DroppedSettings.Add(DroppedKind.PinnedRoutePart);
                // The longest part stays the route; the others get a number.
                route.roads = parts[0].edges;
                for (int p = 1; p < parts.Count; p++)
                    routes.Insert(i + p, new Pinned { id = NewId(routes), name = PartName(routes, route.name), roads = parts[p].edges });
            }
            if (changed) Write(routes);
        }

        /// <summary>The name with the first number, from 2 up, that no pinned route has yet.</summary>
        private static string PartName(List<Pinned> routes, string name)
        {
            int number = 2;
            while (routes.Exists(other => other.name == $"{name} ({number})")) number++;
            return $"{name} ({number})";
        }

        private static int NewId(List<Pinned> routes)
        {
            int id = 1;
            for (int i = 0; i < routes.Count; i++)
                if (routes[i].id >= id) id = routes[i].id + 1;
            return id;
        }

        private Entity CityEntity
        {
            get
            {
                Entity city = _citySystem.City;
                return city != Entity.Null && EntityManager.Exists(city) ? city : Entity.Null;
            }
        }

        private bool HasRoutes(out Entity city)
        {
            city = CityEntity;
            return city != Entity.Null && EntityManager.HasBuffer<PinnedRoute>(city);
        }

        private List<Pinned> Read()
        {
            var result = new List<Pinned>();
            if (!HasRoutes(out Entity city)) return result;
            var byId = new Dictionary<int, Pinned>();
            var routes = EntityManager.GetBuffer<PinnedRoute>(city, isReadOnly: true);
            for (int i = 0; i < routes.Length; i++)
            {
                var route = new Pinned { id = routes[i].id, name = routes[i].name.ToString() };
                result.Add(route);
                byId[route.id] = route;
            }
            if (!EntityManager.HasBuffer<PinnedRoad>(city)) return result;
            var roads = EntityManager.GetBuffer<PinnedRoad>(city, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
                if (byId.TryGetValue(roads[i].route, out Pinned route)) route.roads.Add(roads[i].road);
            return result;
        }

        private void Write(List<Pinned> routes)
        {
            Entity city = CityEntity;
            if (city == Entity.Null) return;
            Version++;
            if (routes.Count == 0)
            {
                EntityManager.RemoveComponent<PinnedRoute>(city);
                EntityManager.RemoveComponent<PinnedRoad>(city);
                return;
            }
            // One buffer after the other: adding the second moves the first in memory.
            var heads = EntityManager.HasBuffer<PinnedRoute>(city) ? EntityManager.GetBuffer<PinnedRoute>(city) : EntityManager.AddBuffer<PinnedRoute>(city);
            heads.Clear();
            for (int i = 0; i < routes.Count; i++)
            {
                var head = new PinnedRoute { id = routes[i].id };
                head.name.CopyFromTruncated(routes[i].name);
                heads.Add(head);
            }
            var roads = EntityManager.HasBuffer<PinnedRoad>(city) ? EntityManager.GetBuffer<PinnedRoad>(city) : EntityManager.AddBuffer<PinnedRoad>(city);
            roads.Clear();
            for (int i = 0; i < routes.Count; i++)
                for (int k = 0; k < routes[i].roads.Count; k++) roads.Add(new PinnedRoad { route = routes[i].id, road = routes[i].roads[k] });
        }
    }
}
