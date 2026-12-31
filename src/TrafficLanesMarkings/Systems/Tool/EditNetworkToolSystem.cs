using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Edit Network: changes the roads themselves. It opens in Add node: hover a road to see
    /// where the node would go and the game's preview of the split, click to add it. The other
    /// mode, Remove node, is in EditNetworkToolSystem.RemoveNode.cs.
    ///
    /// The split is a course of no length on the hovered road, the definition the game's own
    /// road tool writes for a single point (NetToolSystem.CreateSinglePoint, GetCoursePos).
    /// The new node takes its height kind from the road, so raised roads and bridges split
    /// like roads on the ground; tunnels are out of reach without an underground view.
    ///
    /// Works with either lane system. Right-click or Esc closes the tool.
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
        public override string HintKey => RemoveMode ? kHintRemove : kHint;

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
            _previewEdgeQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(), ComponentType.Exclude<Deleted>());
        }

        protected override void OnToolActivated()
        {
            RemoveMode = false;
            ClearHover();
            _previewEdge = Entity.Null;
            _previewNode = Entity.Null;
            _refusedNode = Entity.Null;
        }

        protected override void OnToolDeactivated()
        {
            ClearHover();
            _previewEdge = Entity.Null;
            _previewNode = Entity.Null;
        }

        private void ClearHover()
        {
            _edge = Entity.Null;
            _node = Entity.Null;
            _curvePosition = 0f;
            _refusal = null;
            _ringDiameter = 0f;
        }

        protected override void OnToolUpdate()
        {
            ClearHover();
            if (RightClicked) CloseTool();
            else if (RemoveMode) UpdateNodeHover();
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
            else if (EntityManager.TryGetComponent(HitEntity, out Owner owner) && owner.m_Owner != Entity.Null) _refusal = kMessageOwned;
            else if (!CanSplit(HitEntity, prefabRef.m_Prefab)) _refusal = kMessageUnsupported;
            else if (!IsClearOfEnds(ends, curve.m_Length, geometry, _curvePosition)) _refusal = kMessageTooClose;
            else _edge = HitEntity;
        }

        /// <summary>False for tunnels, for the pieces of a bridge made of fixed pieces, and for
        /// a road whose type is no longer there (a removed asset): the game would not split the
        /// last two but leave a loose node (CourseSplitSystem.CheckHeightRange, CanConnect).</summary>
        private bool CanSplit(Entity edge, Entity prefab)
        {
            if (EntityManager.HasComponent<Fixed>(edge)) return false;
            if (!EntityManager.IsComponentEnabled<PrefabData>(prefab)) return false;
            return !EntityManager.TryGetComponent(edge, out Composition composition)
                   || !EntityManager.TryGetComponent(composition.m_Edge, out NetCompositionData data)
                   || (data.m_Flags.m_General & CompositionFlags.General.Tunnel) == 0;
        }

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
            if (RemoveMode)
            {
                RemoveNodeClicked();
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
            if (!PreviewSplitsRoad() || !GetAllowApply())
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

        protected override bool StepBack() => false;

        // Right-click is handled in OnToolUpdate through RightClicked, which tells a click
        // from a camera drag.
        protected override bool OnSecondaryClick() => false;

        protected override bool PreviewChanged()
            => _edge != _previewEdge || (_edge != Entity.Null && _curvePosition != _previewCurvePosition) || _node != _previewNode;

        protected override void WriteDefinitions(EntityCommandBuffer commandBuffer)
        {
            _previewEdge = _edge;
            _previewCurvePosition = _curvePosition;
            _previewNode = _node;
            if (_node != Entity.Null) WriteJoin(commandBuffer);
            if (_edge == Entity.Null) return;

            Bezier4x3 road = EntityManager.GetComponentData<Curve>(_edge).m_Bezier;
            float3 position = MathUtils.Position(road, _curvePosition);
            EntityManager.TryGetComponent(_edge, out PseudoRandomSeed seed);

            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = EntityManager.GetComponentData<PrefabRef>(_edge).m_Prefab,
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
