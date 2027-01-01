using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;

namespace TrafficLanesMarkings.Systems.Emission
{
    // The crosswalk patterns a road is set to (MarkingApproach.crosswalk), painted exactly where
    // the game paints its own: along the crosswalk lane, over the same length and as wide. Worked
    // out again with every rebuild of the junction, so a pattern goes with its crossing.
    // CrosswalkPaintSystem hides the game's paint under it.
    public partial class AutoMarkingSystem
    {
        // Like the white lines, whose paint they share: a single copy is too dim.
        private static readonly int kCrosswalkPasses = MarkingStyle.G87Solid.DrawPasses();
        // The game draws no shorter piece of a lane (BatchInstanceSystem, cut ranges).
        private const float kMinCrosswalkPieceM = 0.1f;

        private CrosswalkCloneSystem _crosswalkClones;
        private EntityQuery _crosswalkNodes;
        private readonly List<CrosswalkPaint.Crossing> _crosswalks = new List<CrosswalkPaint.Crossing>(8);

        private bool AnyCrosswalkSettings => !_crosswalkNodes.IsEmptyIgnoreFilter;

        private void CreateCrosswalks()
        {
            _crosswalkClones = World.GetOrCreateSystemManaged<CrosswalkCloneSystem>();
            _crosswalkNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadOnly<MarkingApproach>() },
                None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>(), ComponentType.ReadOnly<Game.Common.Deleted>() },
            });
        }

        /// <summary>For the next frame, like QueueAll: what is painted there now is gone by
        /// then.</summary>
        private void QueueCrosswalks()
        {
            using var nodes = _crosswalkNodes.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++) _dirty[nodes[i]] = _frame;
        }

        /// <summary>The pieces of every painted crosswalk across a road set to a pattern.</summary>
        private void AddCrosswalks(Entity node, List<Item> items)
        {
            CrosswalkPaint.CollectCrossings(EntityManager, node, _crosswalks);
            var approaches = EntityManager.GetBuffer<MarkingApproach>(node, isReadOnly: true);
            for (int i = 0; i < _crosswalks.Count; i++)
            {
                var pattern = CrosswalkPaint.PatternOf(CrosswalkPaint.SettingOf(approaches, _crosswalks[i].road), _crosswalkClones);
                if (pattern == CrosswalkStyle.GamePaint) continue;
                Entity lane = _crosswalks[i].lane;
                var curve = EntityManager.GetComponentData<Curve>(lane);
                float2 width = EntityManager.GetComponentData<NetLaneData>(EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab).m_Width;
                if (EntityManager.HasComponent<NodeLane>(lane)) width += EntityManager.GetComponentData<NodeLane>(lane).m_WidthOffset;

                // Where a crossing is skewed the game leaves its paint out at the kerbs.
                float from = 0f;
                if (EntityManager.HasBuffer<CutRange>(lane))
                {
                    var cuts = EntityManager.GetBuffer<CutRange>(lane, isReadOnly: true);
                    for (int c = 0; c < cuts.Length; c++)
                    {
                        AddCrosswalkPiece(items, pattern, curve, width, from, cuts[c].m_CurveDelta.min);
                        from = cuts[c].m_CurveDelta.max;
                    }
                }
                AddCrosswalkPiece(items, pattern, curve, width, from, 1f);
            }
        }

        private static void AddCrosswalkPiece(List<Item> items, CrosswalkStyle pattern, Curve lane, float2 width, float from, float to)
        {
            if (lane.m_Length * (to - from) <= kMinCrosswalkPieceM) return;
            var item = new Item
            {
                crosswalk = pattern,
                widthM = math.lerp(width.x, width.y, new float2(from, to)),
                curve = MathUtils.Cut(lane.m_Bezier, new float2(from, to)),
            };
            for (int p = 0; p < kCrosswalkPasses; p++) items.Add(item);
        }

        private static void SetCrosswalkWidth(EntityCommandBuffer ecb, Entity painted, float2 widthM)
        {
            if (math.any(math.abs(widthM - LineMeshSystem.kCrosswalkWidthM) > 0.01f))
                ecb.AddComponent(painted, CrosswalkCloneSystem.ScaledTo(widthM));
        }
    }
}
