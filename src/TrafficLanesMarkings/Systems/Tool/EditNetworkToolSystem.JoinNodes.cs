using System;
using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Join nodes: after Network Multitool's Union nodes. Click a node, point at a second one; the
    // preview shows one junction where the two were, a click makes it. As in the first game the
    // second node stays where it is, and the roads of the first go there. A road between the two
    // goes; the first game refused that case.
    //
    // The definitions delete the roads of the first node and make them again up to the second; the
    // game deletes a node that loses all its roads (GenerateNodesSystem.WillBeOrphan). The roads of
    // the second node are not touched.
    //
    // Limits: 200 m between the two and 8 roads at the result, as in the first game, and whatever
    // the types of the moved roads allow in length and slope.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintJoin = "editNetwork.join";
        public const string kHintJoinSecond = "editNetwork.join.second";
        public const string kMessageJoinPoint = "editNetwork.join.point";
        public const string kMessageJoinSame = "editNetwork.join.same";
        public const string kMessageJoinAlone = "editNetwork.join.alone";
        public const string kMessageJoinCount = "editNetwork.join.count";
        public const string kMessageJoinLoop = "editNetwork.join.loop";

        // Roads that meet at one node at most, as in the first game (UnionNodeMode.IsCorrectCount).
        private const int kJoinMaxRoads = 8;

        /// <summary>Two nodes to make one of. The default is none.</summary>
        private struct NodeJoin : IEquatable<NodeJoin>
        {
            /// <summary>The node that goes, and the one that gets its roads.</summary>
            public Entity from;
            public Entity to;
            /// <summary>The road between them, or Entity.Null.</summary>
            public Entity between;

            public bool Equals(NodeJoin other) => from == other.from && to == other.to && between == other.between;
        }

        // The node picked first, or Entity.Null.
        private Entity _joinFirst;
        // The node under the cursor a click would pick first.
        private Entity _joinHovered;
        // The join a click would make, and the one the current preview was written for.
        private NodeJoin _nodeJoin;
        private NodeJoin _previewNodeJoin;

        private string JoinHintKey => _joinFirst == Entity.Null ? kHintJoin : kHintJoinSecond;

        /// <summary>Lets go of the node picked first; false when there is none.</summary>
        private bool StepBackJoin()
        {
            if (_joinFirst == Entity.Null) return false;
            _joinFirst = Entity.Null;
            _nodeJoin = default;
            ShowMessage(null);
            return true;
        }

        private void UpdateJoinNodes()
        {
            if (IsGone(_joinFirst)) _joinFirst = Entity.Null;
            Entity node = ResolveHoveredJunction();
            if (node == Entity.Null || !EntityManager.HasComponent<Road>(node))
            {
                if (HitSomething) _refusal = kMessageJoinPoint;
                return;
            }
            _ringPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _ringDiameter = JunctionUtils.RingDiameter(EntityManager, node);
            if (_joinFirst == Entity.Null)
            {
                _refusal = CheckMovableNode(node) ?? CheckMovableUnderground(node, all: true);
                if (_refusal == null) _joinHovered = node;
            }
            else
            {
                _refusal = PlanNodeJoin(node, out _nodeJoin);
            }
        }

        /// <summary>Why the two nodes cannot become one (a message key), or null; then
        /// <see cref="_movedRoads"/> has the roads of the first.</summary>
        private string PlanNodeJoin(Entity to, out NodeJoin join)
        {
            join = default;
            _movedRoads.Clear();
            if (to == _joinFirst) return kMessageJoinSame;
            string refusal = CheckMovableNode(to);
            if (refusal != null) return refusal;
            if (HaveTwoOwners(_joinFirst, to)) return kMessageBuildingMixed;
            float3 place = EntityManager.GetComponentData<Node>(to).m_Position;
            if (math.distance(EntityManager.GetComponentData<Node>(_joinFirst).m_Position, place) > kMoveMaxDistance) return kMessageMoveTooFar;

            List<Entity> roads = EndingAt(_joinFirst);
            Entity between = Entity.Null;
            for (int i = 0; i < roads.Count; i++)
            {
                refusal = CheckMovableRoad(roads[i]);
                if (refusal != null) return refusal;
                if (EndsAt(roads[i], to)) between = roads[i];
            }
            if (!GoesWith(_joinFirst, roads)) return kMessageBuildingMixed;
            // The roads that move stay the building's; the one between the two is gone for good.
            if (between != Entity.Null && HasOwner(between)
                && !BuildingRoads.KeepsConnection(EntityManager, _netSearchSystem, between, new List<Entity> { between })) return kMessageUnlockConnection;
            int kept = between == Entity.Null ? 0 : 1;
            if (roads.Count == kept) return kMessageJoinAlone;
            if (roads.Count + EndingAt(to).Count - 2 * kept > kJoinMaxRoads) return kMessageJoinCount;
            for (int i = 0; i < roads.Count; i++)
            {
                if (roads[i] == between) continue;
                if (HaveTwoOwners(roads[i], to)) return kMessageBuildingMixed;
                if (!CanTieBought(roads[i], to)) return kMessageBuildingUpgrade;
                // The game makes no second road between two nodes; it would put this one in the
                // place of the other (CourseSplitSystem.FindOriginalEdge).
                if (AreConnected(RoadPath.OtherEnd(EntityManager, roads[i], _joinFirst), to)) return kMessageJoinLoop;
                refusal = PlanMovedRoad(roads[i], _joinFirst, place);
                if (refusal != null) return refusal;
            }
            join = new NodeJoin { from = _joinFirst, to = to, between = between };
            return null;
        }

        private void WriteNodeJoin(EntityCommandBuffer commandBuffer)
        {
            if (_nodeJoin.between != Entity.Null) WriteDelete(commandBuffer, _nodeJoin.between);
            WriteMovedRoads(commandBuffer, _nodeJoin.to, EntityManager.GetComponentData<Node>(_nodeJoin.to).m_Position, ElevationOf(_nodeJoin.to).m_Elevation);
        }

        private void JoinNodesClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_joinFirst == Entity.Null)
            {
                if (_joinHovered == Entity.Null) return;
                _joinFirst = _joinHovered;
                ShowMessage(null);
                return;
            }
            // Only what is on screen can be built; without a preview there is nothing yet.
            if (_nodeJoin.from == Entity.Null || !_nodeJoin.Equals(_previewNodeJoin)) return;
            string refusal = CheckMovedPreview(FindPreviewNode(_nodeJoin.to), out _);
            if (refusal == null && !IsAllowed()) refusal = kMessageMoveRefused;
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: nodes {_nodeJoin.from.Index} and {_nodeJoin.to.Index} not joined: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: {_movedRoads.Count} road(s) of node {_nodeJoin.from.Index} moved to node {_nodeJoin.to.Index}");
            var move = ExpectMovedRoads(_nodeJoin.from, _nodeJoin.to, _nodeJoin.between);
            // Before the game builds the junction, which then gets or keeps its lights
            // (TrafficLightChoiceSystem). A program that is there already stays.
            if (TrafficLightProgramUtils.HasProgram(EntityManager, move.from) && !TrafficLightProgramUtils.HasProgram(EntityManager, move.to))
                TrafficLightProgramUtils.Move(EntityManager, move.from, move.to, move.roads);
            RequestApply();
            _joinFirst = Entity.Null;
            _nodeJoin = default;
            _previewNodeJoin = default;
        }
    }
}
