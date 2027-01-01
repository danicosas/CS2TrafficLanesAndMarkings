using Colossal.Mathematics;
using Game.Rendering;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;
using static TrafficLanesMarkings.Systems.Tool.OverlayPalette;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Overlay of the symbols and texts: a frame around the one hovered in the panel or on the road,
    // and in symbol mode around the place a click would put the next one, with a stroke at the side
    // its traffic drives towards.
    public partial class MarkingOverlaySystem
    {
        private void DrawSymbols(OverlayRenderSystem.Buffer buf, Entity owner)
        {
            if (owner == Entity.Null || !EntityManager.Exists(owner)) return;
            int hovered = _uiSystem.UIHoveredSymbolIndex;
            if (hovered < 0) hovered = _tool.HoveredSymbol;
            if (hovered >= 0 && hovered < MarkingSymbolUtils.Count(EntityManager, owner))
                DrawSymbolFrame(buf, EntityManager.GetBuffer<MarkingSymbol>(owner, isReadOnly: true)[hovered], kColHighlightedCurve);
            if (_tool.TryGetSymbolPreview(out var preview)) DrawSymbolFrame(buf, preview, kColAreaPreview);
        }

        private void DrawSymbolFrame(OverlayRenderSystem.Buffer buf, in MarkingSymbol symbol, Color color)
        {
            if (!MarkingSymbolUtils.TryPlace(EntityManager, symbol, out var place)) return;
            float side = RoadSymbolLayout.WidthM(symbol.kind, place.lane.widthM) * 0.5f;
            float half = RoadSymbolLayout.LengthM(symbol.kind, place.lane.widthM) * 0.5f;
            float3 backLeft = place.At(-side, -half), backRight = place.At(side, -half);
            float3 frontLeft = place.At(-side, half), frontRight = place.At(side, half);
            buf.DrawLine(color, new Line3.Segment(backLeft, backRight), kHoveredSegmentCurveWidth);
            buf.DrawLine(color, new Line3.Segment(backLeft, frontLeft), kHoveredSegmentCurveWidth);
            buf.DrawLine(color, new Line3.Segment(backRight, frontRight), kHoveredSegmentCurveWidth);
            buf.DrawLine(color, new Line3.Segment(frontLeft, frontRight), kHoveredSegmentCurveWidth);
            float3 tip = place.At(0f, half + side);
            buf.DrawLine(color, new Line3.Segment(frontLeft, tip), kHoveredSegmentCurveWidth);
            buf.DrawLine(color, new Line3.Segment(frontRight, tip), kHoveredSegmentCurveWidth);
        }
    }
}
