using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Circle: picking the ring, as in the first game's Network Multitool (BaseNodeCircle). Each
    // click adds a node to either end of the row picked so far, together with the plain nodes on
    // the way there, and a click on the first or last node takes it out again. The ring is
    // complete when the row comes back to its own other end. A ring without junctions is picked
    // with a single click.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintCircle = "editNetwork.circle";
        public const string kHintCircleNext = "editNetwork.circle.next";
        public const string kHintCircleApply = "editNetwork.circle.apply";
        public const string kMessageCirclePicked = "editNetwork.circle.picked";
        public const string kMessageCircleNotConnected = "editNetwork.circle.notConnected";
        public const string kMessageCircleWide = "editNetwork.circle.wide";

        // How many nodes a click looks ahead along a road without junctions.
        private const int kRingWalkNodes = 20;
        // Between two nodes further apart than this, in radians, one road is not quite round.
        private const float kRingWideAngle = math.PI * 0.5f + 0.001f;

        /// <summary>What a click does to the row of nodes.</summary>
        private enum RingPick
        {
            None,
            First,
            /// <summary>The next two add the nodes of <see cref="_ringWalk"/>.</summary>
            AddAtStart,
            AddAtEnd,
            DropStart,
            DropEnd,
        }

        // The nodes picked so far and the roads between them; closed once it is a ring.
        private readonly Route _ring = new Route();
        private RingPick _ringPick;
        // The node under the cursor, for RingPick.First.
        private Entity _ringNode;
        // The nodes and roads a click would add, going away from the row.
        private Route _ringWalk;
        private readonly Route _walkFromStart = new Route();
        private readonly Route _walkFromEnd = new Route();

        private string CircleHintKey => _ring.closed ? kHintCircleApply : _ring.nodes.Count == 0 ? kHintCircle : kHintCircleNext;

        private void ClearRing()
        {
            _ring.Clear();
            _ringPick = RingPick.None;
            _ringNode = Entity.Null;
            _ringWalk = null;
        }

        /// <summary>Lets go of all nodes that were picked, as in the first game; false when there
        /// are none.</summary>
        private bool StepBackRing()
        {
            if (_ring.nodes.Count == 0) return false;
            ClearArrangement();
            ShowMessage(null);
            return true;
        }

        private bool RingIsPicked()
        {
            if (_ring.nodes.Count > 0 && (IsGone(_ring.First) || !RouteUtils.IsIntact(EntityManager, _ring))) ClearRing();
            if (_ring.closed) return true;
            UpdateRingHover();
            return false;
        }

        private void UpdateRingHover()
        {
            _ringPick = RingPick.None;
            _ringWalk = null;
            _ringNode = HoverRoadNode();
            if (_ringNode == Entity.Null) return;

            int count = _ring.nodes.Count;
            if (count == 0)
            {
                _ringPick = RingPick.First;
                if (CountRoadsAt(_ringNode) == 2 && TryWalk(_ringNode, Entity.Null, _ringNode, _walkFromEnd)) _ringWalk = _walkFromEnd;
                return;
            }
            bool isStart = _ringNode == _ring.First;
            bool isEnd = _ringNode == _ring.Last;
            if (!isStart && !isEnd && _ring.nodes.Contains(_ringNode))
            {
                _refusal = kMessageCirclePicked;
                return;
            }

            // Not back along the row itself.
            bool fromStart = TryWalk(_ring.First, count > 1 ? _ring.nodes[1] : Entity.Null, _ringNode, _walkFromStart);
            bool fromEnd = TryWalk(_ring.Last, count > 1 ? _ring.nodes[count - 2] : Entity.Null, _ringNode, _walkFromEnd);
            if (fromStart && (!fromEnd || _walkFromStart.nodes.Count <= _walkFromEnd.nodes.Count))
            {
                _ringPick = RingPick.AddAtStart;
                _ringWalk = _walkFromStart;
            }
            else if (fromEnd)
            {
                _ringPick = RingPick.AddAtEnd;
                _ringWalk = _walkFromEnd;
            }
            else if (isStart) _ringPick = RingPick.DropStart;
            else if (isEnd) _ringPick = RingPick.DropEnd;
            else _refusal = kMessageCircleNotConnected;
        }

        /// <summary>Looks for <paramref name="target"/> along each road that leaves
        /// <paramref name="from"/>, but the one to <paramref name="back"/>: past plain nodes, up to
        /// the next junction. <paramref name="walk"/> gets the nodes on the way, the target last,
        /// and the road to each of them.</summary>
        private bool TryWalk(Entity from, Entity back, Entity target, Route walk)
        {
            var roads = EntityManager.GetBuffer<ConnectedEdge>(from, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
            {
                walk.Clear();
                Entity road = roads[i].m_Edge;
                Entity node = RoadLeadsTo(road, from);
                if (node == back) continue;
                while (node != Entity.Null && walk.nodes.Count < kRingWalkNodes)
                {
                    walk.nodes.Add(node);
                    walk.edges.Add(road);
                    if (node == target) return true;
                    if (_ring.nodes.Contains(node) || CountRoadsAt(node) != 2) break;
                    road = OtherRoadAt(node, road);
                    node = RoadLeadsTo(road, node);
                }
            }
            walk.Clear();
            return false;
        }

        /// <summary>The node at the other end of the road, or Entity.Null when it is no road that
        /// ends at <paramref name="node"/>.</summary>
        private Entity RoadLeadsTo(Entity road, Entity node)
            => RouteUtils.IsRoad(EntityManager, road) ? RoadPath.OtherEnd(EntityManager, road, node) : Entity.Null;

        private Entity OtherRoadAt(Entity node, Entity road)
        {
            var roads = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
                if (roads[i].m_Edge != road && RoadLeadsTo(roads[i].m_Edge, node) != Entity.Null) return roads[i].m_Edge;
            return Entity.Null;
        }

        /// <summary>How many roads and tracks end at the node.</summary>
        private int CountRoadsAt(Entity node)
        {
            int count = 0;
            var roads = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < roads.Length; i++)
                if (JunctionShapeUtils.IsRoadEnd(EntityManager, roads[i].m_Edge, node, out _)) count++;
            return count;
        }

        /// <summary>A click while the ring is being picked.</summary>
        private void PickRingNode()
        {
            switch (_ringPick)
            {
                case RingPick.None:
                    return;
                case RingPick.First:
                    _ring.nodes.Add(_ringNode);
                    if (_ringWalk != null) AddAtEnd(_ringWalk);
                    break;
                case RingPick.AddAtStart:
                    AddAtStart(_ringWalk);
                    break;
                case RingPick.AddAtEnd:
                    AddAtEnd(_ringWalk);
                    break;
                case RingPick.DropStart:
                    DropNodes(fromStart: true);
                    break;
                case RingPick.DropEnd:
                    DropNodes(fromStart: false);
                    break;
            }
            // The lists of the walk are used again in the next update.
            _ringPick = RingPick.None;
            _ringWalk = null;
            ShowMessage(null);
        }

        private void AddAtEnd(Route walk)
        {
            for (int i = 0; i < walk.nodes.Count; i++)
            {
                _ring.edges.Add(walk.edges[i]);
                if (walk.nodes[i] == _ring.First) CloseRing();
                else _ring.nodes.Add(walk.nodes[i]);
            }
        }

        private void AddAtStart(Route walk)
        {
            for (int i = 0; i < walk.nodes.Count; i++)
            {
                if (walk.nodes[i] == _ring.Last)
                {
                    // In a closed route the last road leads back to the first node.
                    _ring.edges.Add(walk.edges[i]);
                    CloseRing();
                }
                else
                {
                    _ring.nodes.Insert(0, walk.nodes[i]);
                    _ring.edges.Insert(0, walk.edges[i]);
                }
            }
        }

        private void CloseRing()
        {
            _ring.closed = true;
            _ring.edgeSet.UnionWith(_ring.edges);
        }

        /// <summary>Takes the first or last node out, and the plain nodes next to it up to the next
        /// junction with it.</summary>
        private void DropNodes(bool fromStart)
        {
            int count = 1;
            int total = _ring.nodes.Count;
            while (count < total && CountRoadsAt(_ring.nodes[fromStart ? count : total - 1 - count]) < 3) count++;
            int roads = math.min(count, _ring.edges.Count);
            _ring.nodes.RemoveRange(fromStart ? 0 : total - count, count);
            _ring.edges.RemoveRange(fromStart ? 0 : _ring.edges.Count - roads, roads);
        }

        /// <summary>Lays the arcs of the ring into <see cref="_arrangeAfter"/>. Returns a message
        /// key when they are not quite round, or null.</summary>
        private string PlanCircle(Route ring)
        {
            var places = new List<float2>(ring.nodes.Count);
            var junctions = new List<bool>(ring.nodes.Count);
            for (int i = 0; i < ring.nodes.Count; i++)
            {
                places.Add(EntityManager.GetComponentData<Node>(ring.nodes[i]).m_Position.xz);
                junctions.Add(CountRoadsAt(ring.nodes[i]) >= 3);
            }
            ArrangeCurves.Circle(places, junctions, _arrangeBefore, _arrangeAfter, out float widest);
            return widest > kRingWideAngle ? kMessageCircleWide : null;
        }

        private void CollectRingNodes(List<HoverRing> rings)
        {
            for (int i = 0; i < _ring.nodes.Count; i++) AddEndRing(rings, _ring.nodes[i]);
            if (_ringWalk == null) return;
            // The last one is the node under the cursor, which has its ring already.
            for (int i = 0; i < _ringWalk.nodes.Count - 1; i++)
            {
                rings.Add(new HoverRing
                {
                    position = EntityManager.GetComponentData<Node>(_ringWalk.nodes[i]).m_Position,
                    diameter = JunctionUtils.RingDiameter(EntityManager, _ringWalk.nodes[i]),
                    style = HoverRingStyle.Normal,
                });
            }
        }
    }
}
