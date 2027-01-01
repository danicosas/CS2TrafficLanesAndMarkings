using System.Collections.Generic;
using Unity.Entities;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Pinned routes: what the window asks for. The routes themselves are in PinnedRouteSystem.
    public partial class AdjustRoadsToolSystem
    {
        public const string kMsgPinned = "adjustRoads.pinned";
        public const string kMsgPinLost = "adjustRoads.pinLost";

        private PinnedRouteSystem _pinnedRoutes;
        // The pinned route to pick in the next update; 0 for none.
        private int _pendingPinned;

        /// <summary>Pins the route under the name typed, if any (<see cref="PinnedRouteSystem.Pin"/>).</summary>
        public void PinRoute(string name, string defaultName)
        {
            if (_route.IsEmpty || !RouteUtils.IsIntact(EntityManager, _route)) return;
            if (_pinnedRoutes.Pin(_route.edges, name, defaultName)) ShowMessage(kMsgPinned);
        }

        /// <summary>A pinned route of the window's list. Picked at the start of the tool's next
        /// update, as a bundle is carried out.</summary>
        public void RequestPinned(int id) => _pendingPinned = id;

        private void PickPinned(int id)
        {
            var roads = new List<Entity>();
            var route = new Route();
            if (!_pinnedRoutes.TryGetRoads(id, roads) || !RouteUtils.Build(EntityManager, roads, route))
            {
                ShowMessage(kMsgPinLost);
                return;
            }
            ForgetEndDrag();
            GroupStretches(route, new List<List<Entity>>());
            Commit(route);
            log.Debug($"AdjustRoadsToolSystem: pinned route {id} of {_route.edges.Count} roads");
        }
    }
}
