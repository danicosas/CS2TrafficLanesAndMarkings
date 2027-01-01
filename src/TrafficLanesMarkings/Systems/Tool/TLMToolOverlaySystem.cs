using System.Collections.Generic;
using Game;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Systems.UI;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Ground overlay every TLM tool shares: the rings around whatever the active tool is
    /// hovering or has selected (<see cref="TLMToolSystemBase.CollectRings"/>) and, while the tool
    /// box is open, those around what the player changed with each tool whose switch is on
    /// (<see cref="TLMToolSystemBase.CollectPersistentRings"/>). Drawn through the vanilla
    /// <see cref="OverlayRenderSystem"/>. A tool with more to draw keeps its own overlay
    /// system next to this one, as the marking tool does.
    /// </summary>
    public partial class TLMToolOverlaySystem : GameSystemBase
    {
        private const float kOutlineWidth = 0.35f;
        private const float kPressedOutlineWidth = 0.6f;

        private static readonly Color kNormal = new Color(0.30f, 0.95f, 1.00f, 0.80f);
        private static readonly Color kPressed = new Color(1.00f, 1.00f, 1.00f, 0.95f);
        private static readonly Color kLocked = new Color(1.00f, 0.64f, 0.18f, 0.85f);
        private static readonly Color kNormalFill = new Color(0.30f, 0.95f, 1.00f, 0.06f);
        private static readonly Color kPressedFill = new Color(1.00f, 1.00f, 1.00f, 0.14f);
        private static readonly Color kLockedFill = new Color(1.00f, 0.64f, 0.18f, 0.08f);
        private static readonly Color kSelected = new Color(0.62f, 0.89f, 0.99f, 0.55f);
        private static readonly Color kSelectedFill = new Color(0.62f, 0.89f, 0.99f, 0.03f);

        private ToolSystem _toolSystem;
        private OverlayRenderSystem _overlayRenderSystem;
        private TerrainSystem _terrainSystem;
        private TLMUISystem _uiSystem;
        private readonly List<HoverRing> _rings = new List<HoverRing>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _overlayRenderSystem = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _uiSystem = World.GetOrCreateSystemManaged<TLMUISystem>();
        }

        private void CollectPersistentRings()
        {
            var camera = Camera.main;
            if (camera == null) return;
            float3 cameraPosition = camera.transform.position;
            var tools = TLMToolSystemBase.Tools;
            for (int i = 0; i < tools.Count; i++)
                if (PersistentOverlays.IsOn(tools[i].ToolKey)) tools[i].CollectPersistentRings(cameraPosition, _rings);
        }

        protected override void OnUpdate()
        {
            _rings.Clear();
            if (_uiSystem.ToolboxOpen) CollectPersistentRings();
            if (_toolSystem.activeTool is TLMToolSystemBase tool) tool.CollectRings(_rings);
            if (_rings.Count == 0) return;

            var buffer = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            // Drawing happens on the main thread, so jobs still writing to the buffer finish first.
            deps.Complete();
            var height = new OverlayHeight(_terrainSystem);

            for (int i = 0; i < _rings.Count; i++)
            {
                HoverRing ring = _rings[i];
                Color outline, fill;
                float width = kOutlineWidth;
                switch (ring.style)
                {
                    case HoverRingStyle.Pressed: outline = kPressed; fill = kPressedFill; width = kPressedOutlineWidth; break;
                    case HoverRingStyle.Locked: outline = kLocked; fill = kLockedFill; break;
                    case HoverRingStyle.Selected: outline = kSelected; fill = kSelectedFill; break;
                    default: outline = kNormal; fill = kNormalFill; break;
                }

                buffer.DrawCircle(
                    outlineColor: outline,
                    fillColor: fill,
                    outlineWidth: width,
                    styleFlags: height.StyleAt(ring.position),
                    direction: new float2(0f, 1f),
                    position: ring.position,
                    diameter: ring.diameter);
            }

            _overlayRenderSystem.AddBufferWriter(Dependency);
        }
    }
}
