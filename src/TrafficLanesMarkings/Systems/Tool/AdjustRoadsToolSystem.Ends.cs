using System.Collections.Generic;
using Game.Input;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Dragging an end of the route, as with the two handles of the first game's road adjusting,
    // which the mass edit of Traffic Manager: President Edition works on. Each end of an open route
    // has a handle (AdjustRoadsOverlaySystem). A press on one becomes a drag once the mouse has
    // moved further than a click; a plain click there picks as anywhere else. While dragging, the
    // route itself follows, to each junction the cursor comes to (RouteUtils.TryMoveEnd), so the
    // overlay and the panel do too; the release only ends the drag.
    public partial class AdjustRoadsToolSystem
    {
        public const string kHintDrag = "adjustRoads.drag";
        public const string kMsgNoWay = "adjustRoads.noWay";
        public const string kMsgOneRoad = "adjustRoads.oneRoad";

        private const float kMinHandle = 8f;

        public enum RouteEnd
        {
            None,
            First,
            Last,
        }

        // The handle under the cursor, or the one that is pressed or dragged.
        private RouteEnd _hoverEnd;
        private RouteEnd _pressedEnd;
        private Vector3 _pressedAt;
        private bool _dragging;
        // The junction the route was last made to follow to.
        private Entity _dragTarget;
        // The route when the drag began.
        private readonly Route _routeBefore = new Route();
        private readonly List<List<Entity>> _stretchesBefore = new List<List<Entity>>();
        private readonly Route _dragRoute = new Route();

        public RouteEnd HoverEnd => _hoverEnd;
        public bool IsDraggingEnd => _dragging;

        /// <summary>Where the handle at an end of the route is and how wide: as wide as the road
        /// there. False for a ring, which has no ends.</summary>
        public bool TryGetHandle(RouteEnd end, out float3 position, out float diameter)
        {
            position = default;
            diameter = 0f;
            if (end == RouteEnd.None || _route.IsEmpty || _route.closed) return false;
            Entity node = end == RouteEnd.First ? _route.First : _route.Last;
            if (!EntityManager.HasComponent<Node>(node)) return false;
            position = EntityManager.GetComponentData<Node>(node).m_Position;
            diameter = math.max(kMinHandle, SpeedLimitUtils.Width(EntityManager, end == RouteEnd.First ? _route.edges[0] : _route.edges[_route.edges.Count - 1]));
            return true;
        }

        /// <summary>Runs before the hover test in every update. True while an end is being dragged:
        /// the hover test then waits.</summary>
        private bool UpdateEndDrag()
        {
            // The button itself, as for a dragged dot (MarkingNodeToolSystem.Drag.cs).
            bool held = Mouse.current != null && Mouse.current.leftButton.isPressed;
            if (_pressedEnd == RouteEnd.None)
            {
                _hoverEnd = IsOnHandle(RouteEnd.First) ? RouteEnd.First : IsOnHandle(RouteEnd.Last) ? RouteEnd.Last : RouteEnd.None;
                return false;
            }
            if (!_dragging)
            {
                if (!held)
                {
                    // No drag: the click it was.
                    _pressedEnd = RouteEnd.None;
                    UpdateHover();
                    Pick();
                    return false;
                }
                Vector3 moved = InputManager.instance.mousePosition - _pressedAt;
                if (moved.sqrMagnitude <= kClickMaxPixels * kClickMaxPixels) return false;
                BeginEndDrag();
            }
            if (!held)
            {
                log.Debug($"AdjustRoadsToolSystem: end dragged, the route has {_route.edges.Count} roads");
                ForgetEndDrag();
                return false;
            }
            Entity target = InputManager.instance.mouseOverUI ? Entity.Null : ResolveHoveredJunction();
            if (target != Entity.Null && target != _dragTarget && RouteUtils.IsStretchEnd(EntityManager, target))
            {
                _dragTarget = target;
                FollowTo(target);
            }
            return true;
        }

        private bool IsOnHandle(RouteEnd end)
            => HitSomething && !InputManager.instance.mouseOverUI && TryGetHandle(end, out float3 position, out float diameter)
               && math.distance(position, CursorWorldPos) <= diameter * 0.5f;

        private void BeginEndDrag()
        {
            _dragging = true;
            _dragTarget = _pressedEnd == RouteEnd.First ? _route.First : _route.Last;
            _routeBefore.CopyFrom(_route);
            _stretchesBefore.Clear();
            _stretchesBefore.AddRange(_stretches);
            ForgetHover();
        }

        /// <summary>Moves the dragged end to the junction: on from where it is now, or else on from
        /// where it was when the drag began.</summary>
        private void FollowTo(Entity target)
        {
            bool first = _pressedEnd == RouteEnd.First;
            if (!RouteUtils.TryMoveEnd(EntityManager, _route, first, target, _dragRoute)
                && !(RouteUtils.IsIntact(EntityManager, _routeBefore) && RouteUtils.TryMoveEnd(EntityManager, _routeBefore, first, target, _dragRoute)))
            {
                // Back along the route onto its other end, where no way closes a ring.
                ShowMessage(target == (first ? _routeBefore.Last : _routeBefore.First) ? kMsgOneRoad : kMsgNoWay);
                return;
            }
            GroupStretches(_dragRoute, _stretchesBefore);
            Commit(_dragRoute);
        }

        /// <summary>Puts the route back as it was before the drag. False when no end is being
        /// dragged.</summary>
        private bool CancelEndDrag()
        {
            bool dragging = _dragging;
            ForgetEndDrag();
            if (!dragging) return false;
            _stretches.Clear();
            _stretches.AddRange(_stretchesBefore);
            Commit(_routeBefore);
            return true;
        }

        private void ForgetEndDrag()
        {
            _hoverEnd = RouteEnd.None;
            _pressedEnd = RouteEnd.None;
            _dragging = false;
            _dragTarget = Entity.Null;
        }

        /// <summary>Fills <see cref="_stretches"/> for a route: the stretches of
        /// <paramref name="before"/> as far as they are on it, and its other roads from junction to
        /// junction, as a click picks them. In route order.</summary>
        private void GroupStretches(Route route, List<List<Entity>> before)
        {
            _stretches.Clear();
            var grouped = new HashSet<Entity>();
            var picked = new List<Entity>();
            for (int i = 0; i < route.edges.Count; i++)
            {
                Entity edge = route.edges[i];
                if (grouped.Contains(edge)) continue;
                List<Entity> stretch = before.Find(other => other.Contains(edge));
                if (stretch == null)
                {
                    RouteUtils.CollectStretch(EntityManager, edge, picked, _walkScratch);
                    stretch = picked;
                }
                _stretches.Add(stretch.FindAll(road => route.edgeSet.Contains(road) && grouped.Add(road)));
            }
        }
    }
}
