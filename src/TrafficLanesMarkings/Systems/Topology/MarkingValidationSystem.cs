using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Topology
{
    /// <summary>
    /// Removes what is drawn at a junction on a road that is gone: lines with their parts,
    /// fills, dot offsets, and the road's marking settings (<see cref="MarkingApproach"/>). They
    /// name the road, and the dot by its number, so the same goes for a dot the road no longer
    /// has because its lanes changed. A line on a dot whose number still exists stays. A fill
    /// goes whole when one of its corners goes, also a corner on a crossing with a removed line. A
    /// symbol goes with its lane. All of it is counted for the notice (<see cref="DroppedSettings"/>).
    ///
    /// Looks at junctions that change this frame (<see cref="ChangedJunctions"/>). And once after
    /// a load at every junction with drawings, for cities saved before this system existed; that
    /// pass counts nothing. A gone road is saved as no road at all, so there the reference reads
    /// Entity.Null.
    ///
    /// Modification4, after <see cref="SegmentRuleSystem"/>, which hands over to the new road
    /// what can be handed over after a split or a join, and after the game has worked out the
    /// composition and geometry the dots are read from. The marking systems (Modification1)
    /// redraw the junction in the next frame. What is drawn along a road goes with the road, or
    /// through MarkingEdgeLines.RemoveStaleDrawn. Main thread.
    /// </summary>
    public partial class MarkingValidationSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private EntityQuery _drawnJunctions;
        private EntityQuery _changedJunctions;
        private EntityQuery _changedRoads;
        private MarkingNodeToolSystem _markingTool;
        private bool _loadPending;

        // Scratch, reused.
        private readonly HashSet<Entity> _junctions = new HashSet<Entity>();
        private readonly HashSet<int> _lines = new HashSet<int>();
        private readonly HashSet<int> _areas = new HashSet<int>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _markingTool = World.GetOrCreateSystemManaged<MarkingNodeToolSystem>();
            var drawings = new[]
            {
                ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingArea>(),
                ComponentType.ReadOnly<MarkingPointOffset>(), ComponentType.ReadOnly<MarkingApproach>(),
                ComponentType.ReadOnly<MarkingSymbol>(),
            };
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _drawnJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>() },
                Any = drawings,
                None = notTempDeleted,
            });
            _changedJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Updated>() },
                Any = drawings,
                None = notTempDeleted,
            });
            _changedRoads = GetEntityQuery(ChangedJunctions.Roads);
            RequireForUpdate(_drawnJunctions);
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loadPending = true;
        }

        protected override void OnUpdate()
        {
            bool loaded = _loadPending;
            _loadPending = false;
            ChangedJunctions.Collect(EntityManager, loaded ? _drawnJunctions : _changedJunctions, _changedRoads, _drawnJunctions, _junctions);
            foreach (Entity node in _junctions) RemoveStale(node, loaded);
        }

        private void RemoveStale(Entity node, bool loaded)
        {
            var em = EntityManager;
            var dots = MarkingEndpointExtractor.Extract(em, node);
            _lines.Clear();
            _areas.Clear();
            if (em.HasBuffer<MarkingLine>(node))
            {
                var lines = em.GetBuffer<MarkingLine>(node, isReadOnly: true);
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (IsDotGone(node, dots, line.sourceEdge, line.sourceGapIndex) || IsDotGone(node, dots, line.targetEdge, line.targetGapIndex))
                        _lines.Add(i);
                }
            }
            if (em.HasBuffer<MarkingArea>(node) && em.HasBuffer<MarkingAreaVertex>(node))
            {
                var areas = em.GetBuffer<MarkingArea>(node, isReadOnly: true);
                var vertices = em.GetBuffer<MarkingAreaVertex>(node, isReadOnly: true);
                for (int a = 0; a < areas.Length; a++)
                {
                    areas[a].GetVertexRange(vertices.Length, out int first, out int end);
                    for (int v = first; v < end; v++)
                    {
                        if (!IsCornerGone(node, dots, vertices[v], loaded)) continue;
                        _areas.Add(a);
                        break;
                    }
                }
            }
            int removed = MarkingTopologySystem.RemoveDrawings(em, node, _lines, _areas) + RemoveSymbols(node);
            if (!loaded) DroppedSettings.Add(DroppedKind.RoadDrawing, removed);

            // Fetched for writing only to remove: that marks the buffer changed, and the marking
            // systems watch for it.
            int offsets = 0;
            if (em.HasBuffer<MarkingPointOffset>(node))
            {
                for (int i = em.GetBuffer<MarkingPointOffset>(node, isReadOnly: true).Length - 1; i >= 0; i--)
                {
                    var offset = em.GetBuffer<MarkingPointOffset>(node, isReadOnly: true)[i];
                    if (!IsDotGone(node, dots, offset.edge, offset.gapIndex)) continue;
                    em.GetBuffer<MarkingPointOffset>(node).RemoveAt(i);
                    offsets++;
                }
                if (offsets > 0 && em.GetBuffer<MarkingPointOffset>(node, isReadOnly: true).Length == 0) em.RemoveComponent<MarkingPointOffset>(node);
            }
            int approaches = 0;
            if (em.HasBuffer<MarkingApproach>(node))
            {
                for (int i = em.GetBuffer<MarkingApproach>(node, isReadOnly: true).Length - 1; i >= 0; i--)
                {
                    if (LaneConnectorUtils.EdgeMeetsNode(em, node, em.GetBuffer<MarkingApproach>(node, isReadOnly: true)[i].edge)) continue;
                    em.GetBuffer<MarkingApproach>(node).RemoveAt(i);
                    approaches++;
                }
                // As the panel's switch leaves it: no buffer when no road has a setting.
                if (approaches > 0 && em.GetBuffer<MarkingApproach>(node, isReadOnly: true).Length == 0) em.RemoveComponent<MarkingApproach>(node);
            }
            if (!loaded)
            {
                DroppedSettings.Add(DroppedKind.MovedDot, offsets);
                DroppedSettings.Add(DroppedKind.CrosswalkStyle, approaches);
            }
            if (removed + offsets + approaches == 0) return;
            // The tool may have this junction selected, with a line or fill half drawn.
            _markingTool.RefreshSelection(node);
            log.Info($"junction markings: node {node.Index}: {removed} line(s), fill(s) and symbol(s), {offsets} dot offset(s) and {approaches} road setting(s) dropped{(loaded ? " after loading" : "")}, their road was removed or its lanes changed");
        }

        /// <summary>Removes the symbols on roads that are gone or have no lane there any
        /// more.</summary>
        private int RemoveSymbols(Entity node)
        {
            var em = EntityManager;
            int removed = 0;
            for (int i = MarkingSymbolUtils.Count(em, node) - 1; i >= 0; i--)
            {
                var symbol = em.GetBuffer<MarkingSymbol>(node, isReadOnly: true)[i];
                if (LaneConnectorUtils.EdgeMeetsNode(em, node, symbol.edge)
                    && (!AreLanesKnown(symbol.edge) || MarkingSymbolUtils.HasLane(em, symbol))) continue;
                em.GetBuffer<MarkingSymbol>(node).RemoveAt(i);
                removed++;
            }
            return removed;
        }

        /// <summary>The road is gone, or its lanes no longer have the dot.</summary>
        private bool IsDotGone(Entity node, List<MarkingEndpoint> dots, Entity road, int gapIndex)
        {
            if (!LaneConnectorUtils.EdgeMeetsNode(EntityManager, node, road)) return true;
            return AreLanesKnown(road) && !MarkingEndpointExtractor.HasDot(dots, road, gapIndex);
        }

        /// <summary>False while the game has not built the road's lanes yet, and for a road whose
        /// asset is missing: the game gives it a stand-in without its lanes
        /// (InitializeObsoleteSystem) until the asset is back.</summary>
        private bool AreLanesKnown(Entity road)
            => MarkingEndpointExtractor.IsEdgeExtractionReady(EntityManager, road)
               && EntityManager.IsComponentEnabled<PrefabData>(EntityManager.GetComponentData<PrefabRef>(road).m_Prefab);

        private bool IsCornerGone(Entity node, List<MarkingEndpoint> dots, in MarkingAreaVertex vertex, bool loaded)
        {
            // Goes with one of its two lines (MarkingTopologySystem.RemoveDrawings).
            if (vertex.kind == AreaAnchorKind.LineIntersection) return false;
            // No road: a corner of the first save format, which stored no position either and is
            // still to be matched by MarkingAreaTopologySystem, or one whose road was gone when
            // the city was saved.
            if (vertex.IsLegacyIndexRef) return math.any(vertex.refPos != 0f);
            if (vertex.kind == AreaAnchorKind.LaneEndpoint) return IsDotGone(node, dots, vertex.refEdgeA, vertex.refGap);

            // A kerb corner, between two roads or of one road alone.
            if (!LaneConnectorUtils.EdgeMeetsNode(EntityManager, node, vertex.refEdgeA)) return true;
            if (vertex.refEdgeB != Entity.Null) return !LaneConnectorUtils.EdgeMeetsNode(EntityManager, node, vertex.refEdgeB);
            return loaded && AreLanesKnown(vertex.refEdgeA) && !HasSingleCorner(node, vertex);
        }

        /// <summary>For a loaded corner of one road alone, which can also have been one between
        /// two roads of which the second is gone: false when that road has no such corner and
        /// none is near the place where it was drawn.</summary>
        private bool HasSingleCorner(Entity node, in MarkingAreaVertex vertex)
        {
            var corners = MarkingEndpointExtractor.ExtractCornerAnchors(EntityManager, node);
            for (int i = 0; i < corners.Count; i++)
                if (corners[i].edgeA == vertex.refEdgeA && corners[i].edgeB == Entity.Null) return true;
            return MarkingEndpointExtractor.ResolveCornerIndex(corners, vertex) >= 0;
        }
    }
}
