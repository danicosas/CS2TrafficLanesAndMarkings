using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Input;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Topology;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Dragging a dot along its row with the mouse, as in Intersection Marking Tool. The press
    // starts a line as any click on a dot does; once the mouse has moved further than a click it
    // becomes a drag and that line is dropped. While dragging only the tool's own list of dots
    // changes, and the overlay draws the lines and fills on the dot from it. The road is painted
    // again on release, when the offset is stored (SetPointOffset).
    public partial class MarkingNodeToolSystem
    {
        // Steps of the offset, without and with Shift; those of Intersection Marking Tool.
        private const float kDragStepM = 0.01f;
        private const float kDragStepShiftM = 0.1f;
        // Nearer to its own place than this, the dot goes back to it.
        private const float kDragHomeM = 0.1f;

        // Dot pressed as the start of a line while the button is still down, and where.
        private int _pressedIdx = -1;
        private Vector3 _pressedAt;

        // Dot being dragged: its place in _endpoints, how it was, and the dot without an offset.
        private int _dragIdx = -1;
        private MarkingEndpoint _dragBefore;
        private MarkingEndpoint _dragHome;
        private float _dragOffsetM;

        // The dot dragged last stays in the panel's offset field until the next click.
        private Entity _shownEdge;
        private int _shownGap;

        public bool IsDraggingDot => _dragIdx >= 0;

        /// <summary>The dot being dragged and the two ends of the way it can go.</summary>
        public bool TryGetDraggedDot(out MarkingEndpoint dot, out float3 from, out float3 to)
        {
            dot = default;
            from = to = default;
            if (!IsDraggingDot) return false;
            dot = _endpoints[_dragIdx];
            from = AtOffset(_dragHome, -MarkingPointOffset.kMaxOffsetM).position;
            to = AtOffset(_dragHome, MarkingPointOffset.kMaxOffsetM).position;
            return true;
        }

        /// <summary>Offset of a dot as the panel shows it: during a drag, the one it would get
        /// now.</summary>
        public float GetShownOffset(in MarkingEndpoint dot)
            => IsDraggingDot ? _dragOffsetM : MarkingEndpointExtractor.GetOffset(EntityManager, _selectedNode, dot.edge, dot.gapIndex);

        /// <summary>Outline a visible fill would get with the dragged dot where it is now. Null
        /// for a fill the dot does not change.</summary>
        public List<float3> GetDraggedFillOutline(int areaIndex)
        {
            if (!IsDraggingDot || !EntityManager.HasBuffer<MarkingAreaVertex>(_selectedNode)) return null;
            var area = EntityManager.GetBuffer<MarkingArea>(_selectedNode, isReadOnly: true)[areaIndex];
            if (!area.visible) return null;
            var vertices = EntityManager.GetBuffer<MarkingAreaVertex>(_selectedNode, isReadOnly: true);
            var lines = EntityManager.HasBuffer<MarkingLine>(_selectedNode)
                ? EntityManager.GetBuffer<MarkingLine>(_selectedNode, isReadOnly: true).AsNativeArray().ToArray()
                : new MarkingLine[0];
            area.GetVertexRange(vertices.Length, out int first, out int end);
            for (int v = first; v < end; v++)
                if (IsOnDraggedDot(vertices[v], lines))
                    return MarkingAreaTopologySystem.ResolveOutline(area, vertices, _endpoints, _cornerAnchors, lines);
            return null;
        }

        public bool IsOnDraggedDot(MarkingLine line)
            => IsDraggingDot && (LineStartsAt(line, _dragHome) || LineEndsAt(line, _dragHome));

        private bool IsOnDraggedDot(in MarkingAreaVertex vertex, MarkingLine[] lines)
        {
            if (vertex.kind == AreaAnchorKind.LaneEndpoint)
                return vertex.refEdgeA == _dragHome.edge && vertex.refGap == _dragHome.gapIndex;
            return vertex.kind == AreaAnchorKind.LineIntersection
                && MarkingIntersectionExtractor.TryUnpack(vertex.refIndex, lines.Length, out int lineA, out int lineB, out _)
                && (IsOnDraggedDot(lines[lineA]) || IsOnDraggedDot(lines[lineB]));
        }

        /// <summary>Call when a click picked a dot as the start of a line.</summary>
        private void PressDot(int index)
        {
            _pressedIdx = index;
            _pressedAt = InputManager.instance.mousePosition;
        }

        /// <summary>Runs first in every update. True while a dot is being dragged: the rest of the
        /// tool's input then waits.</summary>
        private bool UpdateDotDrag()
        {
            // The button itself, not the tool's apply action: the game blocks that one while the
            // cursor is over a panel, which would end the drag there.
            bool held = Mouse.current != null && Mouse.current.leftButton.isPressed;
            if (_pressedIdx >= 0)
            {
                Vector3 moved = InputManager.instance.mousePosition - _pressedAt;
                if (!held || _state != MarkingToolState.SourceSelected || _pressedIdx >= _endpoints.Count)
                    _pressedIdx = -1;
                else if (moved.sqrMagnitude > kClickMaxPixels * kClickMaxPixels)
                    BeginDotDrag(_pressedIdx);
            }
            if (!IsDraggingDot) return false;
            if (!held)
            {
                FinishDotDrag();
                return false;
            }

            if (TryGetCursorOffset(out float offset))
            {
                float step = ShiftHeld ? kDragStepShiftM : kDragStepM;
                offset = math.round(offset / step) * step;
                if (math.abs(offset) < kDragHomeM) offset = 0f;
                _dragOffsetM = math.clamp(offset, -MarkingPointOffset.kMaxOffsetM, MarkingPointOffset.kMaxOffsetM);
                _endpoints[_dragIdx] = AtOffset(_dragHome, _dragOffsetM);
            }
            _hoverIdx = _dragIdx;
            _areaHover = AreaCandidate.None;
            _hoveredLineInGame = -1;
            _hoveredAreaInGame = -1;
            _hoveredEdge = Entity.Null;
            SetZoomBlocked(false);
            return true;
        }

        private void BeginDotDrag(int index)
        {
            DropSource();
            _pressedIdx = -1;
            _dragIdx = index;
            _dragBefore = _endpoints[index];
            _dragOffsetM = MarkingEndpointExtractor.GetOffset(EntityManager, _selectedNode, _dragBefore.edge, _dragBefore.gapIndex);
            _dragHome = AtOffset(_dragBefore, -_dragOffsetM);
            _shownEdge = _dragBefore.edge;
            _shownGap = _dragBefore.gapIndex;
            log.Debug($"tool: dragging dot edge=#{_shownEdge.Index} gap={_shownGap} from {_dragOffsetM:0.00} m");
        }

        /// <summary>The button came up: the dot stays where it is.</summary>
        private void FinishDotDrag()
        {
            _dragIdx = -1;
            if (EntityManager.Exists(_selectedNode)) SetPointOffset(_dragHome.edge, _dragHome.gapIndex, _dragOffsetM);
        }

        /// <summary>Puts the dragged dot back. False when none is being dragged.</summary>
        private bool CancelDotDrag()
        {
            _pressedIdx = -1;
            if (!IsDraggingDot) return false;
            _endpoints[_dragIdx] = _dragBefore;
            _dragIdx = -1;
            log.Debug("tool: dot put back");
            return true;
        }

        private void ForgetDotDrag()
        {
            _pressedIdx = -1;
            _dragIdx = -1;
            _shownEdge = Entity.Null;
        }

        /// <summary>Where the cursor is along the dragged dot's row, in metres from the dot's own
        /// place. Taken at the height of the dot, so what the cursor happens to be over (a car, the
        /// ground beside a bridge) does not count.</summary>
        private bool TryGetCursorOffset(out float offset)
        {
            offset = 0f;
            var camera = Camera.main;
            if (camera == null) return false;
            Line3.Segment ray = ToolRaycastSystem.CalculateRaycastLine(camera);
            float fall = ray.b.y - ray.a.y;
            if (math.abs(fall) < 1e-3f) return false;
            float t = (_dragHome.position.y - ray.a.y) / fall;
            if (t <= 0f) return false;
            offset = math.dot(math.lerp(ray.a.xz, ray.b.xz, t) - _dragHome.position.xz, _dragHome.lateral);
            return true;
        }

        private static MarkingEndpoint AtOffset(MarkingEndpoint dot, float offsetM)
        {
            dot.position = MarkingEndpointExtractor.AtOffset(dot, offsetM);
            return dot;
        }
    }
}
