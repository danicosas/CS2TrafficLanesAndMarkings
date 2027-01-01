using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.UI;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: on each lane near the camera whose arrows the player set, the arrows it
    // has, as the tool shows them.
    public partial class LaneArrowOverlaySystem
    {
        private TLMUISystem _uiSystem;

        private bool IsPersistent
        {
            get
            {
                if (_uiSystem == null) _uiSystem = World.GetOrCreateSystemManaged<TLMUISystem>();
                return _uiSystem.ToolboxOpen && PersistentOverlays.IsOn(LaneArrowToolSystem.kToolKey);
            }
        }

        /// <param name="selected">The junction the active tool draws in full, or null.</param>
        private void DrawSummary(Entity selected)
        {
            var camera = Camera.main;
            if (camera == null) return;
            var lanes = _tool.GetSummary(camera.transform.position);
            if (lanes.Count == 0) return;

            var height = new OverlayHeight(_terrainSystem);
            var buffer = _overlayRenderSystem.GetBuffer(out JobHandle deps);
            deps.Complete();
            for (int i = 0; i < lanes.Count; i++)
            {
                if (lanes[i].node == selected) continue;
                float3 forward = lanes[i].end.direction;
                float3 right = math.normalizesafe(new float3(forward.z, 0f, -forward.x));
                for (int d = 0; d < 3; d++)
                {
                    var direction = (ArrowDirection)(1 << d);
                    if ((lanes[i].directions & direction) == 0) continue;
                    float3 centre = LaneArrowToolSystem.ButtonPosition(lanes[i].end, direction);
                    buffer.DrawCircle(kRim, kSetFill, kRimWidth, height.StyleAt(centre), new float2(0f, 1f), centre, LaneArrowToolSystem.kButtonDiameterM);
                    DrawGlyph(buffer, kGlyphOn, direction, centre, right, forward, LaneArrowToolSystem.kButtonDiameterM * kGlyphScale);
                }
            }
            _overlayRenderSystem.AddBufferWriter(Dependency);
        }
    }
}
