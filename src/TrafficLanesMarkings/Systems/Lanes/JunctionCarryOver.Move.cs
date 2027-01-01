using System;
using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    // Roads that go to another junction (Edit Network, Join nodes and Split node), and a road that
    // is turned round in place (Flip).
    //
    // What is stored for one road goes to the junction where that road ends now. What is stored
    // between two roads goes along when both of them do. A connection from a lane that goes to one
    // that stays, or the other way, cannot be kept: between the two there is another junction now,
    // or a road that was not there. All connectors of that lane are dropped then and it goes back
    // to the game's connections, because with only some of them it could not reach what lies beyond
    // that junction or road any more.
    //
    // What is set for the junction as a whole holds for the other one too, unless that has a setting
    // of its own.
    //
    // At a junction that stays, what still names a road that left is dropped and counted by the
    // validation systems, as after any other change of its roads. A junction that goes is counted
    // here.
    public static partial class JunctionCarryOver
    {
        /// <summary>Hands what is stored for the roads of <paramref name="move"/> at the junction
        /// they left over to the one where they end now.</summary>
        public static void Move(EntityManager em, RoadMove move)
        {
            Entity from = move.from, to = move.to;
            var roads = move.roads;
            bool goes = em.HasComponent<Deleted>(from);

            FreeLanes(em, from, connector => roads.ContainsKey(connector.sourceEdge) != roads.ContainsKey(connector.targetEdge));
            if (move.removed != Entity.Null) FreeLanes(em, to, connector => connector.targetEdge == move.removed);
            MoveEntries<LaneConnector>(em, move, DroppedKind.LaneConnector, (ref LaneConnector connector)
                => MoveEdge(ref connector.sourceEdge, roads) && MoveEdge(ref connector.targetEdge, roads));
            MoveEntries<LaneArrow>(em, move, DroppedKind.LaneArrow, (ref LaneArrow arrow) => MoveEdge(ref arrow.edge, roads));
            MoveEntries<PrioritySign>(em, move, DroppedKind.PrioritySign, (ref PrioritySign sign) => MoveEdge(ref sign.edge, roads));
            MoveEntries<TrainSignalHold>(em, move, DroppedKind.TrainSignal, (ref TrainSignalHold hold) => MoveEdge(ref hold.edge, roads));
            // What was changed on a sign is known by the way traffic drives there, not by the road.
            MoveEntries<RoadSignEdit>(em, move, DroppedKind.RoadSign, (ref RoadSignEdit _) => goes);
            if (goes) RemoveTypeRules(em, from, roads);
            MoveEntries<JunctionRule>(em, move, DroppedKind.JunctionRule, (ref JunctionRule rule) => MoveEdge(ref rule.edge, roads));
            // A node type stays with its junction, and so does what it set for the roads.
            em.World.GetOrCreateSystemManaged<JunctionTypeSystem>().LeaveBehind(from, to, roads.Values);
            MoveEntries<MarkingApproach>(em, move, DroppedKind.CrosswalkStyle, (ref MarkingApproach approach) => MoveEdge(ref approach.edge, roads));

            // Dots are numbered by the lane layout.
            var sameLayout = new Dictionary<Entity, Entity>();
            foreach (var road in roads)
            {
                uint layout = LaneConnectorUtils.Signature(em, road.Key);
                if (layout != 0 && layout == LaneConnectorUtils.Signature(em, road.Value)) sameLayout.Add(road.Key, road.Value);
            }
            MoveEntries<MarkingPointOffset>(em, move, DroppedKind.MovedDot, (ref MarkingPointOffset offset) => MoveEdge(ref offset.edge, sameLayout));
            // Counted with the lines and fills below.
            MoveEntries<MarkingSymbol>(em, move, null, (ref MarkingSymbol symbol) => MoveEdge(ref symbol.edge, roads));
            MoveDrawings(em, move, sameLayout);

            // Settings of a junction as a whole.
            CopyIfMissing<MarkingNodeSettings>(em, from, to);
            if (goes && IsManual(em, from) && !IsManual(em, to)) DroppedSettings.Add(DroppedKind.MarkingMode);
            CopyIfMissing<MarkingOverride>(em, from, to);
            if (TrafficLightUtils.CopyChoice(em, from, to, isJunction: CountRoads(em, to) > 2)) JunctionShapeUtils.RebuildLater(to);
            else if (goes && TrafficLightUtils.HasPlayerChoice(em, from)) DroppedSettings.Add(DroppedKind.TrafficLightChoice);
            // Moved before the roads were (EditNetworkToolSystem) where it could be.
            if (goes && em.HasComponent<TrafficLightProgram>(from)) DroppedSettings.Add(DroppedKind.TrafficLightProgram);
        }

        /// <summary>Counts what is stored at a junction that goes and hands nothing on (Roundabout
        /// builder, and a node between two roads that were joined). Node types are counted by JunctionShapeValidationSystem.</summary>
        public static void CountRemoved(EntityManager em, Entity node)
        {
            CountEntries<LaneConnector>(em, node, DroppedKind.LaneConnector);
            CountEntries<LaneArrow>(em, node, DroppedKind.LaneArrow);
            CountEntries<PrioritySign>(em, node, DroppedKind.PrioritySign);
            CountEntries<TrainSignalHold>(em, node, DroppedKind.TrainSignal);
            CountEntries<RoadSignEdit>(em, node, DroppedKind.RoadSign);
            RemoveTypeRules(em, node, s_NoRoads);
            CountEntries<JunctionRule>(em, node, DroppedKind.JunctionRule);
            CountEntries<MarkingApproach>(em, node, DroppedKind.CrosswalkStyle);
            CountEntries<MarkingPointOffset>(em, node, DroppedKind.MovedDot);
            DroppedSettings.Add(DroppedKind.RoadDrawing, MarkingRoadDrawing.CountDrawn(em, node));
            if (IsManual(em, node)) DroppedSettings.Add(DroppedKind.MarkingMode);
            if (TrafficLightUtils.HasPlayerChoice(em, node)) DroppedSettings.Add(DroppedKind.TrafficLightChoice);
            if (em.HasComponent<TrafficLightProgram>(node)) DroppedSettings.Add(DroppedKind.TrafficLightProgram);
        }

        private static readonly Dictionary<Entity, Entity> s_NoRoads = new Dictionary<Entity, Entity>();

        private static void CountEntries<T>(EntityManager em, Entity node, DroppedKind kind) where T : unmanaged, IBufferElementData
        {
            if (em.HasBuffer<T>(node)) DroppedSettings.Add(kind, em.GetBuffer<T>(node, isReadOnly: true).Length);
        }

        private static bool IsManual(EntityManager em, Entity node)
            => em.HasComponent<MarkingNodeSettings>(node) && em.GetComponentData<MarkingNodeSettings>(node).autoMode == MarkingAutoMode.Manual;

        private static int CountRoads(EntityManager em, Entity node)
        {
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            int count = 0;
            for (int i = 0; i < edges.Length; i++)
                if (em.HasComponent<Road>(edges[i].m_Edge) && LaneConnectorUtils.EdgeMeetsNode(em, node, edges[i].m_Edge)) count++;
            return count;
        }

        /// <summary>At a junction that goes: the U-turns its node type decided for a road that goes
        /// with it are no setting of the player's, so they are not counted.</summary>
        private static void RemoveTypeRules(EntityManager em, Entity node, Dictionary<Entity, Entity> roads)
        {
            if (!em.HasBuffer<JunctionRule>(node)) return;
            var rules = em.GetBuffer<JunctionRule>(node);
            for (int i = rules.Length - 1; i >= 0; i--)
                if (!roads.ContainsKey(rules[i].edge) && JunctionRuleUtils.OwnOf(em, node, rules[i].flags) == JunctionRuleFlags.None) rules.RemoveAt(i);
        }

        private delegate bool Mover<T>(ref T entry);

        private static bool MoveEdge(ref Entity edge, Dictionary<Entity, Entity> roads)
        {
            if (!roads.TryGetValue(edge, out Entity made)) return false;
            edge = made;
            return true;
        }

        /// <summary>Moves the entries <paramref name="mover"/> gives a place at the other junction.
        /// The rest stays where it is and is counted as dropped, under <paramref name="kind"/>, when
        /// that junction goes.</summary>
        private static void MoveEntries<T>(EntityManager em, RoadMove move, DroppedKind? kind, Mover<T> mover) where T : unmanaged, IBufferElementData
        {
            if (!em.HasBuffer<T>(move.from)) return;
            var moved = new List<T>();
            var source = em.GetBuffer<T>(move.from);
            for (int i = 0; i < source.Length; i++)
            {
                T entry = source[i];
                if (!mover(ref entry)) continue;
                moved.Add(entry);
                source.RemoveAt(i--);
            }
            int left = source.Length;
            if (left == 0) em.RemoveComponent<T>(move.from);
            else if (kind != null && em.HasComponent<Deleted>(move.from)) DroppedSettings.Add(kind.Value, left);
            if (moved.Count == 0) return;
            var target = em.HasBuffer<T>(move.to) ? em.GetBuffer<T>(move.to) : em.AddBuffer<T>(move.to);
            for (int i = 0; i < moved.Count; i++) target.Add(moved[i]);
        }

        /// <summary>Gives every lane that has a connector for which <paramref name="leads"/> holds
        /// back to the game: all its connectors of that kind go and are counted.</summary>
        private static void FreeLanes(EntityManager em, Entity node, Func<LaneConnector, bool> leads)
        {
            if (!em.HasBuffer<LaneConnector>(node)) return;
            var connectors = em.GetBuffer<LaneConnector>(node);
            var lanes = new HashSet<(Entity edge, byte lane, ConnectorKinds kind)>();
            for (int i = 0; i < connectors.Length; i++)
                if (leads(connectors[i])) lanes.Add((connectors[i].sourceEdge, connectors[i].sourceLane, connectors[i].kind));
            if (lanes.Count == 0) return;
            for (int i = connectors.Length - 1; i >= 0; i--)
            {
                if (!lanes.Contains((connectors[i].sourceEdge, connectors[i].sourceLane, connectors[i].kind))) continue;
                connectors.RemoveAt(i);
                DroppedSettings.Add(DroppedKind.LaneConnector);
            }
            if (connectors.Length == 0) em.RemoveComponent<LaneConnector>(node);
        }

        private static void CopyIfMissing<T>(EntityManager em, Entity from, Entity to) where T : unmanaged, IComponentData
        {
            if (em.HasComponent<T>(from) && !em.HasComponent<T>(to)) em.AddComponentData(to, em.GetComponentData<T>(from));
        }

        /// <summary>Moves the lines and fills with all their dots and corners on roads that go to
        /// the other junction.</summary>
        private static void MoveDrawings(EntityManager em, RoadMove move, Dictionary<Entity, Entity> roads)
        {
            Entity from = move.from, to = move.to;
            if (MarkingRoadDrawing.CountDrawn(em, from) == 0) return;
            var dots = MarkingEndpointExtractor.Extract(em, to);
            // Index at the old junction to index at the new one.
            var lines = new Dictionary<int, int>();
            if (em.HasBuffer<MarkingLine>(from))
            {
                int count = em.GetBuffer<MarkingLine>(from, isReadOnly: true).Length;
                for (int i = 0; i < count; i++)
                {
                    var line = em.GetBuffer<MarkingLine>(from, isReadOnly: true)[i];
                    if (!MoveDot(ref line.sourceEdge, line.sourceGapIndex, dots, roads) || !MoveDot(ref line.targetEdge, line.targetGapIndex, dots, roads)) continue;
                    var target = em.HasBuffer<MarkingLine>(to) ? em.GetBuffer<MarkingLine>(to) : em.AddBuffer<MarkingLine>(to);
                    lines[i] = target.Length;
                    target.Add(line);
                    MarkingRoadDrawing.CopySegments(em, from, i, to, lines[i]);
                }
            }
            var areas = new HashSet<int>();
            if (em.HasBuffer<MarkingArea>(from) && em.HasBuffer<MarkingAreaVertex>(from))
            {
                var corners = MarkingEndpointExtractor.ExtractCornerAnchors(em, to);
                int count = em.GetBuffer<MarkingArea>(from, isReadOnly: true).Length;
                for (int a = 0; a < count; a++)
                    if (MoveArea(em, move, a, dots, corners, roads, lines)) areas.Add(a);
            }

            int moved = lines.Count + areas.Count;
            if (moved > 0)
            {
                // With a line go the fills that have a corner on a crossing with it.
                int removed = MarkingTopologySystem.RemoveDrawings(em, from, new HashSet<int>(lines.Keys), areas);
                DroppedSettings.Add(DroppedKind.RoadDrawing, removed - moved);
                MarkingTopologySystem.Invalidate(em, to);
                if (areas.Count > 0) em.World.GetOrCreateSystemManaged<IslandCheckSystem>().IslandsMoved(from, to, roads);
            }
            if (em.HasComponent<Deleted>(from)) DroppedSettings.Add(DroppedKind.RoadDrawing, MarkingRoadDrawing.CountDrawn(em, from));
        }

        private static bool MoveDot(ref Entity edge, int gapIndex, List<MarkingEndpoint> dots, Dictionary<Entity, Entity> roads)
            => MoveEdge(ref edge, roads) && MarkingEndpointExtractor.HasDot(dots, edge, gapIndex);

        /// <summary>Copies one fill; false when one of its corners has no counterpart at the other
        /// junction.</summary>
        private static bool MoveArea(EntityManager em, RoadMove move, int areaIndex, List<MarkingEndpoint> dots, List<MarkingCornerAnchor> corners,
            Dictionary<Entity, Entity> roads, Dictionary<int, int> lines)
        {
            var area = em.GetBuffer<MarkingArea>(move.from, isReadOnly: true)[areaIndex];
            var source = em.GetBuffer<MarkingAreaVertex>(move.from, isReadOnly: true);
            area.GetVertexRange(source.Length, out int first, out int end);
            var vertices = new List<MarkingAreaVertex>(math.max(0, end - first));
            for (int v = first; v < end; v++)
            {
                var vertex = source[v];
                if (vertex.IsLegacyIndexRef) return false;
                switch (vertex.kind)
                {
                    case AreaAnchorKind.LaneEndpoint:
                        if (!MoveDot(ref vertex.refEdgeA, vertex.refGap, dots, roads)) return false;
                        int dot = MarkingEndpointExtractor.ResolveEndpointIndex(dots, vertex);
                        if (dot >= 0) vertex.refPos = dots[dot].position;
                        break;
                    case AreaAnchorKind.NodeCorner:
                        if (!MoveCorner(em, move, corners, roads, ref vertex)) return false;
                        break;
                    default:
                        MarkingIntersectionExtractor.Unpack(vertex.refIndex, out int lineA, out int lineB, out int hit);
                        if (!lines.TryGetValue(lineA, out int toA) || !lines.TryGetValue(lineB, out int toB)) return false;
                        // The lines keep their order, so the lower index is still first.
                        vertex.refIndex = MarkingIntersectionExtractor.Pack(toA, toB, hit);
                        break;
                }
                vertices.Add(vertex);
            }

            Entity to = move.to;
            if (!em.HasBuffer<MarkingArea>(to)) em.AddBuffer<MarkingArea>(to);
            if (!em.HasBuffer<MarkingAreaVertex>(to)) em.AddBuffer<MarkingAreaVertex>(to);
            var target = em.GetBuffer<MarkingAreaVertex>(to);
            area.firstVertex = target.Length;
            area.vertexCount = vertices.Count;
            for (int v = 0; v < vertices.Count; v++) target.Add(vertices[v]);
            em.GetBuffer<MarkingArea>(to).Add(area);
            return true;
        }

        /// <summary>A kerb corner between two roads, or of one road alone: it is kept when the same
        /// roads have one at the other junction, on the same side.</summary>
        private static bool MoveCorner(EntityManager em, RoadMove move, List<MarkingCornerAnchor> corners, Dictionary<Entity, Entity> roads, ref MarkingAreaVertex vertex)
        {
            Entity old = vertex.refEdgeA;
            if (!MoveEdge(ref vertex.refEdgeA, roads)) return false;
            if (vertex.refEdgeB != Entity.Null && !MoveEdge(ref vertex.refEdgeB, roads)) return false;
            if (!JunctionShapeUtils.TryGetCorners(em, old, em.GetComponentData<Edge>(old).m_Start == move.from, out float3 left, out float3 right)
                || !JunctionShapeUtils.TryGetCorners(em, vertex.refEdgeA, em.GetComponentData<Edge>(vertex.refEdgeA).m_Start == move.to, out float3 newLeft, out float3 newRight)) return false;
            float3 place = math.distancesq(vertex.refPos.xz, left.xz) < math.distancesq(vertex.refPos.xz, right.xz) ? newLeft : newRight;
            // A corner's two roads are kept in the order the extractor names them.
            if (vertex.refEdgeB != Entity.Null && vertex.refEdgeA.Index > vertex.refEdgeB.Index)
                (vertex.refEdgeA, vertex.refEdgeB) = (vertex.refEdgeB, vertex.refEdgeA);

            int best = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < corners.Count; i++)
            {
                if (corners[i].edgeA != vertex.refEdgeA || corners[i].edgeB != vertex.refEdgeB) continue;
                float distance = math.distancesq(corners[i].position.xz, place.xz);
                if (distance >= nearest) continue;
                nearest = distance;
                best = i;
            }
            if (best < 0) return false;
            vertex.refPos = corners[best].position;
            return true;
        }

        /// <summary>For a road that was turned round in place, at one of its end junctions: lanes
        /// and dots by number, before to after, and the lane layouts.</summary>
        public static void TurnEnd(EntityManager em, Entity node, Entity edge, Dictionary<int, int> lanes, Dictionary<int, int> dots, LaneLayout before, LaneLayout after)
        {
            if (!HasSettings(em, node)) return;
            CopyMap(lanes, s_Lanes);
            CopyMap(dots, s_Dots);
            // None of the road's lanes has a counterpart, and it still takes traffic here: a lane
            // that led to it and to others goes back to the game's connections, or it could not
            // reach the road any more.
            if (lanes.Count == 0 && !RouteUtils.IsOneWay(em, edge) && !RouteUtils.IsOneWayTrack(em, edge)) FreeLanes(em, node, connector => connector.targetEdge == edge);
            TurnLanes(em, node, edge, before, after);
            TurnMarkings(em, node, edge);
            MarkingTopologySystem.Invalidate(em, node);
            // Which side of the road is which changed, and no kerb moved.
            if (em.HasBuffer<MarkingRoadPoint>(node)) em.RemoveComponent<MarkingRoadPoint>(node);
        }

        /// <summary>For a road that was turned round, or made again as another type, at one of its end
        /// junctions: what is stored there for the traffic it brings in goes, and is counted, where it
        /// brings none any more; a traffic light program there is told of the change.
        /// <paramref name="before"/>: the kinds of vehicles that drove in from it
        /// (RouteUtils.TryGetVehiclesTo).</summary>
        public static void FitEntry(EntityManager em, Entity node, Entity road, SignalVehicles before)
        {
            if (!HasSettings(em, node) || !RouteUtils.TryGetVehiclesTo(em, road, node, out var after)) return;
            if ((after & (SignalVehicles.Cars | SignalVehicles.Buses)) == 0) LaneConnectorUtils.RemoveEntryRules(em, node, edge => edge == road);
            if (after != before && em.HasComponent<TrafficLightProgram>(node))
                em.World.GetOrCreateSystemManaged<TrafficLightProgramValidationSystem>().Redirect(node, road, before, after);
        }

        /// <summary>The same for what is drawn on the road itself.</summary>
        public static void TurnRoad(EntityManager em, Entity edge, Dictionary<int, int> dots, uint layout)
        {
            if (em.HasBuffer<MarkingRoadPoint>(edge)) em.RemoveComponent<MarkingRoadPoint>(edge);
            if (em.HasComponent<MarkingRoadSettings>(edge)) em.SetComponentData(edge, new MarkingRoadSettings { signature = layout });
            if (MarkingRoadDrawing.CountDrawn(em, edge) == 0 && !em.HasBuffer<MarkingPointOffset>(edge)) return;
            CopyMap(dots, s_Dots);
            TurnMarkings(em, edge, edge);
            if (em.HasBuffer<MarkingLine>(edge))
            {
                // A line across the road bows to the same side as before.
                var lines = em.GetBuffer<MarkingLine>(edge);
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    line.curvature = -line.curvature;
                    lines[i] = line;
                }
            }
            MarkingRoadDrawing.Touch(em, edge);
        }

        private static void CopyMap(Dictionary<int, int> from, Dictionary<int, int> to)
        {
            to.Clear();
            foreach (var entry in from) to.Add(entry.Key, entry.Value);
        }
    }
}
