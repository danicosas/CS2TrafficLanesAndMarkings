using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Net;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Overlay of the Adjust Roads tool, drawn through the vanilla
    /// <see cref="OverlayRenderSystem"/>: a band along every road of the route, a handle at each
    /// of its two ends, filled while the cursor is on it or drags it, and the roads a click
    /// would add (green), take off (red), select (light) or not take (orange). The junctions along
    /// the route get the shared selection rings (AdjustRoadsToolSystem.CollectRings).
    /// </summary>
    public partial class AdjustRoadsOverlaySystem : GameSystemBase
    {
        // The band covers this share of the road's width.
        private const float kBandShare = 0.55f;
        private const float kMinBand = 2.5f;
        private const float kOutline = 0.25f;
        private const float kHandleOutline = 0.6f;

        private static readonly Color kRoute = new Color(0.30f, 0.95f, 1.00f, 0.85f);
        private static readonly Color kRouteFill = new Color(0.30f, 0.95f, 1.00f, 0.22f);
        private static readonly Color kHandleFill = new Color(0.30f, 0.95f, 1.00f, 0.60f);
        private static readonly Color kSelect = new Color(1.00f, 1.00f, 1.00f, 0.75f);
        private static readonly Color kSelectFill = new Color(1.00f, 1.00f, 1.00f, 0.12f);
        private static readonly Color kAdd = new Color(0.45f, 1.00f, 0.50f, 0.90f);
        private static readonly Color kAddFill = new Color(0.45f, 1.00f, 0.50f, 0.25f);
        private static readonly Color kRemove = new Color(1.00f, 0.30f, 0.25f, 0.90f);
        private static readonly Color kRemoveFill = new Color(1.00f, 0.30f, 0.25f, 0.28f);
        private static readonly Color kRefused = new Color(1.00f, 0.64f, 0.18f, 0.85f);
        private static readonly Color kRefusedFill = new Color(1.00f, 0.64f, 0.18f, 0.12f);

        private ToolSystem _toolSystem;
        private AdjustRoadsToolSystem _tool;
        private OverlayRenderSystem _overlayRenderSystem;
        private TerrainSystem _terrainSystem;
        private OverlayHeight _height;

        protected override void OnCreate()
        {
            base.OnCreate();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _tool = World.GetOrCreateSystemManaged<AdjustRoadsToolSystem>();
            _overlayRenderSystem = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
        }

        protected override void OnUpdate()
        {
            bool active = _toolSystem.activeTool == _tool;
            if (IsPersistent) DrawPinned(active);
            if (!active) return;
            var route = _tool.Route;
            var hover = _tool.HoverEdges;
            if (route.IsEmpty && hover.Count == 0) return;

            _height = new OverlayHeight(_terrainSystem);
            var buffer = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            // Drawing happens on the main thread, so jobs still writing to the buffer finish first.
            deps.Complete();

            Color hoverLine, hoverFill;
            switch (_tool.Hover)
            {
                case AdjustRoadsToolSystem.HoverKind.Add: hoverLine = kAdd; hoverFill = kAddFill; break;
                case AdjustRoadsToolSystem.HoverKind.Remove: hoverLine = kRemove; hoverFill = kRemoveFill; break;
                case AdjustRoadsToolSystem.HoverKind.Refused: hoverLine = kRefused; hoverFill = kRefusedFill; break;
                default: hoverLine = kSelect; hoverFill = kSelectFill; break;
            }
            bool replacing = _tool.Hover == AdjustRoadsToolSystem.HoverKind.Select;

            for (int i = 0; i < route.edges.Count; i++)
            {
                // A new selection under the cursor is drawn over the old route, which fades.
                bool covered = Contains(hover, route.edges[i]);
                if (covered && !replacing) continue;
                DrawEdge(buffer, route.edges[i], replacing ? WithAlpha(kRoute, 0.35f) : kRoute, replacing ? WithAlpha(kRouteFill, 0.08f) : kRouteFill);
            }
            for (int i = 0; i < hover.Count; i++) DrawEdge(buffer, hover[i], hoverLine, hoverFill);

            DrawHandle(buffer, AdjustRoadsToolSystem.RouteEnd.First);
            DrawHandle(buffer, AdjustRoadsToolSystem.RouteEnd.Last);

            _overlayRenderSystem.AddBufferWriter(Dependency);
        }

        private static bool Contains(IReadOnlyList<Entity> list, Entity edge)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == edge) return true;
            }
            return false;
        }

        private void DrawEdge(OverlayRenderSystem.Buffer buffer, Entity edge, Color line, Color fill)
        {
            if (!EntityManager.HasComponent<Curve>(edge)) return;
            Bezier4x3 curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            float width = math.max(kMinBand, SpeedLimitUtils.Width(EntityManager, edge) * kBandShare);
            buffer.DrawCurve(line, fill, kOutline, _height.StyleAt(MathUtils.Position(curve, 0.5f)), curve, width, new float2(1f, 1f));
        }

        private void DrawHandle(OverlayRenderSystem.Buffer buffer, AdjustRoadsToolSystem.RouteEnd end)
        {
            if (!_tool.TryGetHandle(end, out float3 position, out float diameter)) return;
            Color fill = _tool.HoverEnd == end ? kHandleFill : kRouteFill;
            buffer.DrawCircle(kRoute, fill, kHandleOutline, _height.StyleAt(position), new float2(0f, 1f), position, diameter);
        }

        private static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    }
}
