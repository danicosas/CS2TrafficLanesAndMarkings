using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>What a click of the Edit Network tool does. The numbers are part of the UI
    /// contract (hooks/useEditNetwork.ts); add at the end.</summary>
    public enum EditNetworkMode
    {
        AddNode = 0,
        RemoveNode = 1,
        Connect = 2,
        Parallel = 3,
        Intersect = 4,
        EvenSlope = 5,
        Line = 6,
        Circle = 7,
        JoinNodes = 8,
        SplitNode = 9,
        Flip = 10,
        Unlock = 11,
    }

    /// <summary>
    /// Edit Network: changes the roads themselves. It opens in Add node: hover a road to see
    /// where the node would go and the game's preview of the split, click to add it. The other
    /// modes have a file each: EditNetworkToolSystem.RemoveNode.cs, .Connect.cs, .Parallel.cs and
    /// .Intersect.cs; those that arrange nodes, Even slope, Line and Circle, share .Arrange.cs,
    /// and .Circle.cs picks the ring. .JoinNodes.cs and .SplitNode.cs share .MoveRoads.cs, and
    /// .Flip.cs turns a road round, and .Unlock.cs makes a building's road an ordinary one. What
    /// the modes need for roads that stay a building's is in .BuildingRoads.cs.
    ///
    /// The split is a course of no length on the hovered road, the definition the game's own
    /// road tool writes for a single point (NetToolSystem.CreateSinglePoint, GetCoursePos).
    /// The new node takes its height kind from the road, so raised roads and bridges split
    /// like roads on the ground. In the underground view tunnels can be pointed at, but the game
    /// does not split them: a click says so (<see cref="CanSplit"/>). The modes that work on a
    /// stretch or ring say so once it is picked.
    ///
    /// Works with either lane system. Right-click or Esc closes the tool; in the modes that
    /// pick nodes they first take those back.
    /// </summary>
    public partial class EditNetworkToolSystem : NetworkToolSystemBase
    {
        public const string kToolKey = "editNetwork";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "editNetwork";
        public const string kMessageTooClose = "editNetwork.tooClose";
        public const string kMessageNotRoad = "editNetwork.notRoad";
        public const string kMessageOwned = "editNetwork.owned";
        public const string kMessageUnsupported = "editNetwork.unsupported";
        public const string kMessageRefused = "editNetwork.refused";

        // Slack the game allows when it measures a course against a road type's lengths
        // (CourseSplitSystem.TryAddCoursePhase2).
        private const float kLengthMargin = 0.16f;
        private const float kConnectedEndFactor = 2f;
        private const float kRingMinDiameter = 8f;

        public override string toolID => nameof(TrafficLanesMarkings) + ".EditNetworkTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleEditNetworkTool;
        public override string HintKey => Mode switch
        {
            EditNetworkMode.RemoveNode => kHintRemove,
            EditNetworkMode.Connect => ConnectHintKey,
            EditNetworkMode.Parallel => ParallelHintKey,
            EditNetworkMode.Intersect => kHintIntersect,
            EditNetworkMode.EvenSlope => StretchArrangeHintKey(kHintSlope, kHintSlopeApply),
            EditNetworkMode.Line => StretchArrangeHintKey(kHintLine, kHintLineApply),
            EditNetworkMode.Circle => CircleHintKey,
            EditNetworkMode.JoinNodes => JoinHintKey,
            EditNetworkMode.SplitNode => SplitHintKey,
            EditNetworkMode.Flip => kHintFlip,
            EditNetworkMode.Unlock => UnlockHintKey,
            _ => kHint,
        };

        /// <summary>What a click does. Add node whenever the tool opens.</summary>
        public EditNetworkMode Mode { get; private set; }

        private EntityQuery _previewNodeQuery;

        // The road a click would split and where; Entity.Null when there is none.
        private Entity _edge;
        private float _curvePosition;
        // Why the thing under the cursor cannot be split: a message key, or null.
        private string _refusal;
        private float3 _ringPosition;
        private float _ringDiameter;

        // What the current preview was written for.
        private Entity _previewEdge;
        private float _previewCurvePosition;

        protected override void OnCreate()
        {
            base.OnCreate();
            _previewNodeQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Node>(), ComponentType.Exclude<Deleted>());
            _netSearchSystem = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            _previewEdgeQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(), ComponentType.Exclude<Deleted>());
            _warningQuery = GetEntityQuery(ComponentType.ReadOnly<Warning>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            _placeCheck = new RoadPlaceCheck(World);
            _segmentRules = World.GetOrCreateSystemManaged<SegmentRuleSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
        }

        protected override void OnToolActivated()
        {
            Mode = EditNetworkMode.AddNode;
            ClearHover();
            ClearConnection();
            ClearStretch();
            ClearArrangement();
            ClearNodeEdits();
            _arrangeUndoRequested = false;
            _previewEdge = Entity.Null;
            _previewNode = Entity.Null;
            _previewConnection = default;
            _previewCopy = default;
            _previewCrossing = default;
            _previewArranged = 0;
            _previewNodeJoin = default;
            _previewSplit = default;
            _previewFlip = Entity.Null;
            _previewUnlock = 0;
            _refusedNode = Entity.Null;
        }

        protected override void OnToolDeactivated()
        {
            ClearHover();
            ClearConnection();
            ClearStretch();
            ClearArrangement();
            ClearNodeEdits();
            requireNetArrows = false;
            _previewEdge = Entity.Null;
            _previewNode = Entity.Null;
            _previewConnection = default;
            _previewCopy = default;
            _previewCrossing = default;
            _previewArranged = 0;
            _previewNodeJoin = default;
            _previewSplit = default;
            _previewFlip = Entity.Null;
            _previewUnlock = 0;
        }

        /// <summary>Picks the mode, from the tool's window.</summary>
        public void SetMode(EditNetworkMode mode)
        {
            if (Mode == mode) return;
            Mode = mode;
            _refusedNode = Entity.Null;
            ClearConnection();
            ClearStretch();
            ClearArrangement();
            ClearNodeEdits();
            ShowMessage(null);
        }

        /// <summary>Lets go of what Join nodes and Split node have picked, of the road Flip
        /// turned last and of what Unlock has worked out.</summary>
        private void ClearNodeEdits()
        {
            _joinFirst = Entity.Null;
            _nodeJoin = default;
            ClearSplit();
            _flip = Entity.Null;
            _flipped = Entity.Null;
            ClearUnlock();
        }

        private void ClearHover()
        {
            _edge = Entity.Null;
            _node = Entity.Null;
            _hoveredEnd = Entity.Null;
            _connection = default;
            _copy = default;
            _crossing = default;
            _arranged = 0;
            _joinHovered = Entity.Null;
            _nodeJoin = default;
            _splitHovered = Entity.Null;
            _splitHoveredRoad = Entity.Null;
            _split = default;
            _flip = Entity.Null;
            _unlock = 0;
            _markBuilding = Entity.Null;
            _curvePosition = 0f;
            _refusal = null;
            _ringDiameter = 0f;
        }

        protected override void OnToolUpdate()
        {
            ClearHover();
            requireNetArrows = Mode == EditNetworkMode.Flip;
            if (_arrangeUndoRequested) UndoArrangement();
            if (RightClicked)
            {
                if (!StepBack()) CloseTool();
            }
            else if (Mode == EditNetworkMode.RemoveNode) UpdateNodeHover();
            else if (Mode == EditNetworkMode.Connect) UpdateConnect();
            else if (Mode == EditNetworkMode.Parallel) UpdateParallel();
            else if (Mode == EditNetworkMode.Intersect) UpdateCrossingHover();
            else if (IsArranging) UpdateArrange();
            else if (Mode == EditNetworkMode.JoinNodes) UpdateJoinNodes();
            else if (Mode == EditNetworkMode.SplitNode) UpdateSplitNode();
            else if (Mode == EditNetworkMode.Flip) UpdateFlip();
            else if (Mode == EditNetworkMode.Unlock) UpdateUnlock();
            else if (HitSomething) UpdateHover();
        }

        private void UpdateHover()
        {
            if (HoveredNode != Entity.Null)
            {
                _refusal = EntityManager.HasComponent<Road>(HoveredNode) ? kMessageTooClose : kMessageNotRoad;
                _ringPosition = EntityManager.GetComponentData<Node>(HoveredNode).m_Position;
                _ringDiameter = JunctionUtils.RingDiameter(EntityManager, HoveredNode);
                return;
            }
            if (!EntityManager.TryGetComponent(HitEntity, out Edge ends)
                || !EntityManager.TryGetComponent(HitEntity, out Curve curve)
                || !EntityManager.TryGetComponent(HitEntity, out PrefabRef prefabRef)
                || !EntityManager.TryGetComponent(prefabRef.m_Prefab, out NetGeometryData geometry))
            {
                _refusal = kMessageNotRoad;
                return;
            }

            MathUtils.Distance(curve.m_Bezier.xz, CursorWorldPos.xz, out _curvePosition);
            _ringPosition = MathUtils.Position(curve.m_Bezier, _curvePosition);
            _ringDiameter = math.max(geometry.m_DefaultWidth, kRingMinDiameter);

            if (!EntityManager.HasComponent<Road>(HitEntity)) _refusal = kMessageNotRoad;
            else if (CheckOwner(HitEntity, kMessageOwned) is string owned) _refusal = owned;
            else if (!CanSplit(HitEntity, prefabRef.m_Prefab)) _refusal = kMessageUnsupported;
            else if (!IsClearOfEnds(ends, curve.m_Length, geometry, _curvePosition)) _refusal = kMessageTooClose;
            else _edge = HitEntity;
        }

        /// <summary>False for tunnels, for the pieces of a bridge made of fixed pieces, and for
        /// a road whose type is no longer there (a removed asset): the game would not split the
        /// last two but leave a loose node (CourseSplitSystem.CheckHeightRange, CanConnect).</summary>
        private bool CanSplit(Entity edge, Entity prefab) => RoadDefinitions.CanSplit(EntityManager, edge, prefab);

        /// <summary>Whether both halves would be long enough: half the road's width or the
        /// type's shortest length, whichever is more, and twice that towards an end where other
        /// roads join.</summary>
        private bool IsClearOfEnds(Edge ends, float length, NetGeometryData geometry, float curvePosition)
        {
            float distance = math.max(geometry.m_DefaultWidth * 0.5f, geometry.m_EdgeLengthRange.min) + kLengthMargin;
            float fromStart = distance * (HasOtherRoads(ends.m_Start) ? kConnectedEndFactor : 1f);
            float fromEnd = distance * (HasOtherRoads(ends.m_End) ? kConnectedEndFactor : 1f);
            return curvePosition * length >= fromStart && (1f - curvePosition) * length >= fromEnd;
        }

        private bool HasOtherRoads(Entity node)
            => EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges) && edges.Length > 1;

        protected override void OnClick()
        {
            if (Mode == EditNetworkMode.RemoveNode)
            {
                RemoveNodeClicked();
                return;
            }
            if (Mode == EditNetworkMode.Connect)
            {
                ConnectClicked();
                return;
            }
            if (Mode == EditNetworkMode.Parallel)
            {
                ParallelClicked();
                return;
            }
            if (Mode == EditNetworkMode.Intersect)
            {
                IntersectClicked();
                return;
            }
            if (IsArranging)
            {
                ArrangeClicked();
                return;
            }
            if (Mode == EditNetworkMode.JoinNodes)
            {
                JoinNodesClicked();
                return;
            }
            if (Mode == EditNetworkMode.SplitNode)
            {
                SplitNodeClicked();
                return;
            }
            if (Mode == EditNetworkMode.Flip)
            {
                FlipClicked();
                return;
            }
            if (Mode == EditNetworkMode.Unlock)
            {
                UnlockClicked();
                return;
            }
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            // Only what is on screen can be built; without a preview of this road there is
            // nothing yet.
            if (_edge == Entity.Null || _edge != _previewEdge) return;
            if (!PreviewSplitsRoad() || !IsAllowed())
            {
                ShowMessage(kMessageRefused);
                return;
            }
            log.Debug($"EditNetworkToolSystem: node added on edge {_previewEdge.Index} at {_previewCurvePosition:0.000}");
            RequestApply();
            _previewEdge = Entity.Null;
        }

        /// <summary>Whether the game made the preview a split of the road. It can also turn the
        /// point into a loose node or tie it to a junction close by, and neither is wanted.</summary>
        private bool PreviewSplitsRoad()
        {
            using (var temps = _previewNodeQuery.ToComponentDataArray<Temp>(Allocator.Temp))
            {
                for (int i = 0; i < temps.Length; i++)
                {
                    if (temps[i].m_Original == _previewEdge && (temps[i].m_Flags & TempFlags.Replace) != 0) return true;
                }
            }
            return false;
        }

        // The other modes have no steps.
        protected override bool StepBack() => Mode switch
        {
            EditNetworkMode.Connect => StepBackConnection(),
            EditNetworkMode.Parallel => StepBackStretch(),
            EditNetworkMode.EvenSlope => StepBackStretch(),
            EditNetworkMode.Line => StepBackStretch(),
            EditNetworkMode.Circle => StepBackRing(),
            EditNetworkMode.JoinNodes => StepBackJoin(),
            EditNetworkMode.SplitNode => StepBackSplit(),
            _ => false,
        };

        // Right-click is handled in OnToolUpdate through RightClicked, which tells a click
        // from a camera drag.
        protected override bool OnSecondaryClick() => false;

        protected override bool PreviewChanged()
            => _edge != _previewEdge || (_edge != Entity.Null && _curvePosition != _previewCurvePosition) || _node != _previewNode
               || !_connection.Equals(_previewConnection) || !_copy.Equals(_previewCopy) || !_crossing.Equals(_previewCrossing)
               || _arranged != _previewArranged || !_nodeJoin.Equals(_previewNodeJoin) || !_split.Equals(_previewSplit) || _flip != _previewFlip
               || _unlock != _previewUnlock;

        protected override void WriteDefinitions(EntityCommandBuffer commandBuffer)
        {
            _previewEdge = _edge;
            _previewCurvePosition = _curvePosition;
            _previewNode = _node;
            _previewConnection = _connection;
            _previewCopy = _copy;
            _previewCrossing = _crossing;
            _previewArranged = _arranged;
            _previewNodeJoin = _nodeJoin;
            _previewSplit = _split;
            _previewFlip = _flip;
            _previewUnlock = _unlock;
            if (_node != Entity.Null) WriteJoin(commandBuffer);
            if (_connection.start != Entity.Null) WriteConnection(commandBuffer);
            if (_copy.stretch != 0) WriteCopy(commandBuffer);
            if (_crossing.split != Entity.Null) WriteCrossing(commandBuffer);
            if (_arranged != 0) WriteArrangement(commandBuffer);
            if (_nodeJoin.from != Entity.Null) WriteNodeJoin(commandBuffer);
            if (_split.node != Entity.Null) WriteNodeSplit(commandBuffer);
            if (_flip != Entity.Null) WriteFlip(commandBuffer);
            if (_unlock != 0) WriteUnlock(commandBuffer);
            if (_edge == Entity.Null) return;

            Bezier4x3 road = EntityManager.GetComponentData<Curve>(_edge).m_Bezier;
            float3 position = MathUtils.Position(road, _curvePosition);
            EntityManager.TryGetComponent(_edge, out PseudoRandomSeed seed);

            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                // A single point with a type and an owner is a marker of the building's asset to the
                // game (GenerateNodesSystem, Standalone). Without a type the node takes that of the
                // road it names, and CourseSplitSystem has nothing to do.
                m_Prefab = HasOwner(_edge) ? Entity.Null : PrefabOf(_edge),
                m_Owner = OwnerOf(_edge),
                m_RandomSeed = seed.m_Seed,
                m_Flags = CreationFlags.SubElevation,
            });
            commandBuffer.AddComponent(definition, default(Updated));

            var point = new CoursePos
            {
                m_Entity = _edge,
                m_SplitPosition = _curvePosition,
                m_Position = position,
                m_Rotation = NetUtils.GetNodeRotation(MathUtils.Tangent(road, _curvePosition)),
                m_Flags = CoursePosFlags.IsFirst | CoursePosFlags.IsLast | CoursePosFlags.IsRight | CoursePosFlags.IsLeft,
                m_ParentMesh = -1,
            };
            var course = new NetCourse
            {
                m_Curve = new Bezier4x3(position, position, position, position),
                m_StartPosition = point,
                m_EndPosition = point,
                m_FixedIndex = -1,
            };
            course.m_EndPosition.m_CourseDelta = 1f;
            commandBuffer.AddComponent(definition, course);
        }

        public override void CollectRings(List<HoverRing> rings)
        {
            CollectConnectionRings(rings);
            CollectStretchRings(rings);
            CollectRingNodes(rings);
            AddEndRing(rings, _joinFirst);
            CollectSplitRings(rings);
            CollectUnlockRings(rings);
            if (_ringDiameter <= 0f) return;
            rings.Add(new HoverRing
            {
                position = _ringPosition,
                diameter = _ringDiameter,
                style = _refusal != null ? HoverRingStyle.Locked : (applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal),
            });
        }
    }
}
