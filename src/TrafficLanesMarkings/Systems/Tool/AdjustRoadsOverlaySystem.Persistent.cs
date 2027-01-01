using System.Collections.Generic;
using Game.Net;
using Game.Rendering;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.UI;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: the pinned routes, the one thing this tool keeps of its own, as a band
    // along their roads near the camera.
    public partial class AdjustRoadsOverlaySystem
    {
        private const float kPinnedMaxDistance = 1000f;

        private static readonly Color kPinned = new Color(0.30f, 0.95f, 1.00f, 0.55f);
        private static readonly Color kPinnedFill = new Color(0.30f, 0.95f, 1.00f, 0.14f);

        private TLMUISystem _uiSystem;
        private PinnedRouteSystem _pinnedRoutes;
        private int _pinnedVersion = -1;
        private float _nextPinnedTime;
        private readonly HashSet<Entity> _pinnedRoads = new HashSet<Entity>();

        private bool IsPersistent
        {
            get
            {
                if (_uiSystem == null) _uiSystem = World.GetOrCreateSystemManaged<TLMUISystem>();
                return _uiSystem.ToolboxOpen && PersistentOverlays.IsOn(AdjustRoadsToolSystem.kToolKey);
            }
        }

        /// <param name="active">Whether the tool is active: its route and the roads under the cursor
        /// are then drawn by it, and not as pinned.</param>
        private void DrawPinned(bool active)
        {
            var camera = Camera.main;
            if (camera == null) return;
            RefreshPinned();
            if (_pinnedRoads.Count == 0) return;

            float3 center = camera.transform.position;
            _height = new OverlayHeight(_terrainSystem);
            var buffer = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            // Drawing happens on the main thread, so jobs still writing to the buffer finish first.
            deps.Complete();
            foreach (Entity road in _pinnedRoads)
            {
                if (active && (Contains(_tool.Route.edges, road) || Contains(_tool.HoverEdges, road))) continue;
                if (!EntityManager.HasComponent<Curve>(road) || !TLMToolSystemBase.IsInView(EntityManager, road)) continue;
                if (math.distancesq(SpeedLimitUtils.Midpoint(EntityManager, road), center) > kPinnedMaxDistance * kPinnedMaxDistance) continue;
                DrawEdge(buffer, road, kPinned, kPinnedFill);
            }
            _overlayRenderSystem.AddBufferWriter(Dependency);
        }

        // Now and then too: another city has other routes, and a road can be replaced by another.
        private void RefreshPinned()
        {
            if (_pinnedRoutes == null) _pinnedRoutes = World.GetOrCreateSystemManaged<PinnedRouteSystem>();
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (_pinnedVersion == _pinnedRoutes.Version && now < _nextPinnedTime) return;
            _pinnedVersion = _pinnedRoutes.Version;
            _nextPinnedTime = now + 1f;

            _pinnedRoads.Clear();
            var routes = new List<(int id, string name)>();
            _pinnedRoutes.GetRoutes(routes);
            var roads = new List<Entity>();
            for (int i = 0; i < routes.Count; i++)
                if (_pinnedRoutes.TryGetRoads(routes[i].id, roads)) _pinnedRoads.UnionWith(roads);
        }
    }
}
