using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Rendering;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using static TrafficLanesMarkings.Systems.Tool.OverlayPalette;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Overlay while a dot is dragged: the way it can go, and the lines and fills on it as they
    // would be with the dot where it is now. The paint on the road follows on release.
    public partial class MarkingOverlaySystem
    {
        private void DrawDotDrag(OverlayRenderSystem.Buffer buf, Entity node, IReadOnlyList<MarkingEndpoint> endpoints)
        {
            if (!_tool.TryGetDraggedDot(out _, out float3 from, out float3 to)) return;
            buf.DrawLine(kColPreviewCurve, new Line3.Segment(from, to), kPreviewCurveWidth);

            if (EntityManager.HasBuffer<MarkingLine>(node) && EntityManager.HasBuffer<MarkingSegment>(node))
            {
                var lines = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true);
                var segments = EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true);
                for (int l = 0; l < lines.Length; l++)
                {
                    if (!_tool.IsOnDraggedDot(lines[l]) || !MarkingCurveBuilder.TryBuild(endpoints, lines[l], out var full)) continue;
                    // The hidden parts are drawn with the committed lines.
                    for (int s = 0; s < segments.Length; s++)
                        if (segments[s].lineIndex == l && segments[s].visible)
                            DrawSegmentCurve(buf, full, segments[s], kColHighlightedCurve, kHoveredSegmentCurveWidth);
                }
            }

            if (!EntityManager.HasBuffer<MarkingArea>(node)) return;
            int fills = EntityManager.GetBuffer<MarkingArea>(node, isReadOnly: true).Length;
            for (int a = 0; a < fills; a++)
            {
                var outline = _tool.GetDraggedFillOutline(a);
                if (outline == null) continue;
                for (int i = 0; i < outline.Count; i++)
                    buf.DrawLine(kColHighlightedCurve, new Line3.Segment(outline[i], outline[(i + 1) % outline.Count]), kHoveredSegmentCurveWidth);
            }
        }
    }
}
