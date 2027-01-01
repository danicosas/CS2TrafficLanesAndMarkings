using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Split node: after Network Multitool's mode of the same name. Click a junction, click the
    // roads that move, at least one and at most all but one, then click where the new node goes.
    // The preview follows the cursor while it is not on a road of the junction. As in the first
    // game the new node lies on the ground, or with Shift at the height of the old one.
    //
    // Other than in the first game the two nodes stay connected: a short new road goes from one to
    // the other, of the type picked in the window or that of the widest road that moves. It is an
    // ordinary new road and paid for as one; the roads that move cost nothing. It runs the way the
    // widest road does as seen from the junction, so traffic of a one-way road goes on through it.
    // It belongs to the building the roads that move belong to, if any.
    //
    // A click builds the preview on screen, which can be a frame behind the cursor.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintSplit = "editNetwork.split";
        public const string kHintSplitRoads = "editNetwork.split.roads";
        public const string kHintSplitPlace = "editNetwork.split.place";
        public const string kMessageSplitPoint = "editNetwork.split.point";
        public const string kMessageSplitCount = "editNetwork.split.count";
        public const string kMessageSplitFull = "editNetwork.split.full";
        public const string kMessageSplitPick = "editNetwork.split.pick";
        public const string kMessageSplitTooClose = "editNetwork.split.tooClose";
        public const string kMessageSplitType = "editNetwork.split.type";

        /// <summary>A node to split. The default is none.</summary>
        private struct NodeSplit : IEquatable<NodeSplit>
        {
            public Entity node;
            /// <summary>Counts the changes of the picked roads.</summary>
            public int picks;
            public float3 place;
            /// <summary>The type of the road between the two nodes, and whether it runs from the
            /// old node to the new one.</summary>
            public Entity road;
            public bool outwards;
            /// <summary>What that road will belong to, or Entity.Null.</summary>
            public Entity owner;

            public bool Equals(NodeSplit other)
                => node == other.node && picks == other.picks && place.Equals(other.place) && road == other.road && outwards == other.outwards
                   && owner == other.owner;
        }

        /// <summary>The road type the player picked for the road between the two nodes, or
        /// Entity.Null for that of the widest road that moves.</summary>
        public Entity SplitRoad { get; private set; }

        // The junction picked, or Entity.Null, and its roads that move.
        private Entity _splitNode;
        private readonly List<Entity> _splitRoads = new List<Entity>();
        private int _splitPicks;
        // What is under the cursor: a junction a click would pick, or a road it would add to the
        // others or take out again.
        private Entity _splitHovered;
        private Entity _splitHoveredRoad;
        // The split a click would make, and the one the current preview was written for.
        private NodeSplit _split;
        private NodeSplit _previewSplit;
        private TerrainSystem _terrainSystem;

        private string SplitHintKey => _splitNode == Entity.Null ? kHintSplit : _splitRoads.Count == 0 ? kHintSplitRoads : kHintSplitPlace;

        // From the tool's window.
        public void SetSplitRoad(Entity prefab) => SplitRoad = prefab;

        private void ClearSplit()
        {
            _splitNode = Entity.Null;
            _splitRoads.Clear();
            _split = default;
        }

        /// <summary>Lets go of the picked roads, then of the junction, as in the first game; false
        /// when nothing is picked.</summary>
        private bool StepBackSplit()
        {
            if (_splitNode == Entity.Null) return false;
            if (_splitRoads.Count == 0) _splitNode = Entity.Null;
            _splitRoads.Clear();
            _split = default;
            ShowMessage(null);
            return true;
        }

        private void UpdateSplitNode()
        {
            if (IsGone(_splitNode) || _splitRoads.Exists(road => !RoadArrangement.EndsAt(EntityManager, road, _splitNode))) ClearSplit();
            if (_splitNode == Entity.Null)
            {
                UpdateSplitNodeHover();
                return;
            }
            if (!HitSomething) return;
            if (HitEntity != Entity.Null && EntityManager.HasComponent<Road>(HitEntity) && EntityManager.HasComponent<Edge>(HitEntity) && EndsAt(HitEntity, _splitNode))
            {
                UpdateSplitRoadHover();
                return;
            }
            if (_splitRoads.Count == 0)
            {
                _refusal = kMessageSplitPick;
                return;
            }

            float3 place = CursorWorldPos;
            place.y = Keyboard.current != null && Keyboard.current.shiftKey.isPressed
                ? EntityManager.GetComponentData<Node>(_splitNode).m_Position.y
                : GroundHeight(place);
            _ringPosition = place;
            _refusal = PlanNodeSplit(place, out _split);
        }

        private float GroundHeight(float3 place)
        {
            var heights = _terrainSystem.GetHeightData();
            return TerrainUtils.SampleHeight(ref heights, place);
        }

        private void UpdateSplitNodeHover()
        {
            Entity node = ResolveHoveredJunction();
            if (node == Entity.Null || !EntityManager.HasComponent<Road>(node))
            {
                if (HitSomething) _refusal = kMessageSplitPoint;
                return;
            }
            _ringPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _ringDiameter = JunctionUtils.RingDiameter(EntityManager, node);
            _refusal = CheckMovableNode(node) ?? (CountOwnRoads(node) < 2 ? kMessageSplitCount : CheckMovableUnderground(node, all: false));
            if (_refusal == null) _splitHovered = node;
        }

        private void UpdateSplitRoadHover()
        {
            var curve = EntityManager.GetComponentData<Curve>(HitEntity).m_Bezier;
            MathUtils.Distance(curve.xz, CursorWorldPos.xz, out float t);
            _ringPosition = MathUtils.Position(curve, t);
            _ringDiameter = RoadWidth(HitEntity);
            if (!_splitRoads.Contains(HitEntity))
            {
                _refusal = _splitRoads.Count >= CountOwnRoads(_splitNode) - 1 ? kMessageSplitFull : CheckMovableRoad(HitEntity);
            }
            if (_refusal == null) _splitHoveredRoad = HitEntity;
        }

        /// <summary>The roads that end at the node; tracks and paths do not count.</summary>
        private int CountOwnRoads(Entity node) => EndingAt(node).FindAll(edge => EntityManager.HasComponent<Road>(edge)).Count;

        private float RoadWidth(Entity edge)
            => EntityManager.HasComponent<NetGeometryData>(PrefabOf(edge))
                ? math.max(EntityManager.GetComponentData<NetGeometryData>(PrefabOf(edge)).m_DefaultWidth, kRingMinDiameter)
                : kRingMinDiameter;

        /// <summary>Why the new node cannot be at <paramref name="place"/> (a message key), or
        /// null; then <see cref="_movedRoads"/> has the roads that move.</summary>
        private string PlanNodeSplit(float3 place, out NodeSplit split)
        {
            split = default;
            _movedRoads.Clear();
            // The widest road that moves; of several, one whose type can be built.
            Entity widest = Entity.Null;
            for (int i = 0; i < _splitRoads.Count; i++)
            {
                string refusal = CheckMovableRoad(_splitRoads[i]);
                if (refusal != null) return refusal;
                if (widest == Entity.Null) widest = _splitRoads[i];
                bool canBuild = RoadTypeList.CanBuild(EntityManager, PrefabOf(_splitRoads[i]));
                bool canBuildWidest = RoadTypeList.CanBuild(EntityManager, PrefabOf(widest));
                if (canBuild != canBuildWidest ? canBuild : RoadWidth(_splitRoads[i]) > RoadWidth(widest)) widest = _splitRoads[i];
            }
            _ringDiameter = RoadWidth(widest);
            Entity owner = OwnerOf(widest);
            // The new node belongs to one building or to none.
            if (_splitRoads.Exists(road => OwnerOf(road) != owner)) return kMessageBuildingMixed;
            Entity type = RoadTypeList.CanBuild(EntityManager, SplitRoad) ? SplitRoad : PrefabOf(widest);
            if (!RoadTypeList.CanBuild(EntityManager, type)) return kMessageSplitType;

            float3 from = EntityManager.GetComponentData<Node>(_splitNode).m_Position;
            float distance = math.distance(from.xz, place.xz);
            if (math.distance(from, place) > kMoveMaxDistance) return kMessageMoveTooFar;
            // The new road between the two nodes.
            var geometry = EntityManager.GetComponentData<NetGeometryData>(type);
            if (owner != Entity.Null)
            {
                bool raised = math.any(math.abs(ElevationAt(place)) >= geometry.m_ElevationLimit);
                if (IsOffBuildingLevel(owner, type, _splitNode) || IsOffBuildingLevel(owner, type, place.y) != raised) return kMessageBuildingHeight;
            }
            if (distance < math.max(geometry.m_DefaultWidth * 0.5f, geometry.m_EdgeLengthRange.min)) return kMessageSplitTooClose;
            bool elevated = math.any(math.max(ElevationOf(_splitNode).m_Elevation, ElevationAt(place)) >= geometry.m_ElevationLimit * 2f);
            float longest = elevated ? geometry.m_ElevatedLength : geometry.m_EdgeLengthRange.max;
            if (longest > 0f && distance > longest + kLengthMargin) return kMessageMoveTooFar;
            if (geometry.m_MaxSlopeSteepness != 0f && math.abs(place.y - from.y) / distance >= geometry.m_MaxSlopeSteepness + kSlopeMargin) return kMessageMoveSteep;

            for (int i = 0; i < _splitRoads.Count; i++)
            {
                string refusal = PlanMovedRoad(_splitRoads[i], _splitNode, place);
                if (refusal != null) return refusal;
            }
            split = new NodeSplit
            {
                node = _splitNode,
                picks = _splitPicks,
                place = place,
                road = type,
                outwards = EntityManager.GetComponentData<Edge>(widest).m_Start == _splitNode,
                owner = owner,
            };
            return null;
        }

        /// <summary>How high above the ground the new node is. With Shift it can be a little off
        /// the ground on a slope; that counts as on it.</summary>
        private float2 ElevationAt(float3 place) => place.y - GroundHeight(place);

        private void WriteNodeSplit(EntityCommandBuffer commandBuffer)
        {
            float2 elevation = ElevationAt(_split.place);
            WriteMovedRoads(commandBuffer, Entity.Null, _split.place, elevation);

            float3 from = EntityManager.GetComponentData<Node>(_split.node).m_Position;
            var curve = _split.outwards ? NetUtils.StraightCurve(from, _split.place) : NetUtils.StraightCurve(_split.place, from);
            var course = MakeCourse(curve, _split.outwards ? _split.node : Entity.Null, _split.outwards ? Entity.Null : _split.node);
            float2 fromElevation = ElevationOf(_split.node).m_Elevation;
            course.m_StartPosition.m_Position = _split.outwards ? from : _split.place;
            course.m_EndPosition.m_Position = _split.outwards ? _split.place : from;
            course.m_StartPosition.m_Elevation = _split.outwards ? fromElevation : elevation;
            course.m_EndPosition.m_Elevation = _split.outwards ? elevation : fromElevation;
            const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.DisableMerge;
            course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
            course.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;

            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = _split.road,
                m_Owner = _split.owner,
                m_RandomSeed = (int)math.hash(from),
                m_Flags = CreationFlags.SubElevation,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            commandBuffer.AddComponent(definition, course);
        }

        private void SplitNodeClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_splitNode == Entity.Null)
            {
                if (_splitHovered == Entity.Null) return;
                _splitNode = _splitHovered;
                ShowMessage(null);
                return;
            }
            if (_splitHoveredRoad != Entity.Null)
            {
                if (!_splitRoads.Remove(_splitHoveredRoad)) _splitRoads.Add(_splitHoveredRoad);
                _splitPicks++;
                ShowMessage(null);
                return;
            }
            // Only what is on screen can be built; without a preview there is nothing yet.
            if (_split.node == Entity.Null || _split.node != _previewSplit.node || _split.picks != _previewSplit.picks || _split.road != _previewSplit.road) return;
            string refusal = CheckSplitPreview(out Entity made);
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: node {_split.node.Index} not split: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: node {_split.node.Index} split, {_movedRoads.Count} road(s) moved to a new node");
            ExpectMovedRoads(_split.node, made, Entity.Null);
            RequestApply();
            ClearSplit();
            _previewSplit = default;
        }

        /// <summary>Why the preview is not the split that was asked for (a message key), or null:
        /// a new road between the old node and a new one, <paramref name="made"/>, where all the
        /// roads that move end.</summary>
        private string CheckSplitPreview(out Entity made)
        {
            made = Entity.Null;
            Entity old = FindPreviewNode(_split.node);
            using (var nodes = _previewNodeQuery.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(nodes[i]);
                    if (temp.m_Original != Entity.Null || (temp.m_Flags & TempFlags.Create) == 0
                        || math.distance(EntityManager.GetComponentData<Node>(nodes[i]).m_Position.xz, _previewSplit.place.xz) > kLengthMargin) continue;
                    made = nodes[i];
                    break;
                }
            }
            if (old == Entity.Null || made == Entity.Null) return kMessageMoveRefused;
            string refusal = CheckMovedPreview(made, out Entity between);
            if (refusal != null) return refusal;
            var ends = EntityManager.GetComponentData<Edge>(between);
            if (ends.m_Start != (_split.outwards ? old : made) || ends.m_End != (_split.outwards ? made : old)) return kMessageMoveRefused;
            return IsAllowed() ? null : kMessageMoveRefused;
        }

        private void CollectSplitRings(List<HoverRing> rings)
        {
            if (_splitNode == Entity.Null) return;
            AddEndRing(rings, _splitNode);
            for (int i = 0; i < _splitRoads.Count; i++)
            {
                if (_splitRoads[i] == _splitHoveredRoad || IsGone(_splitNode) || !RoadArrangement.EndsAt(EntityManager, _splitRoads[i], _splitNode)) continue;
                rings.Add(new HoverRing
                {
                    position = MathUtils.Position(EntityManager.GetComponentData<Curve>(_splitRoads[i]).m_Bezier, 0.5f),
                    diameter = RoadWidth(_splitRoads[i]),
                    style = HoverRingStyle.Selected,
                });
            }
        }
    }
}
