using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Lanes;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// A chain of road edges in driving order along the route. Open: nodes[0], edges[0],
    /// nodes[1], ..., edges[n-1], nodes[n]. Closed (a ring): edges[n-1] leads back to
    /// nodes[0], so there are as many nodes as edges.
    /// </summary>
    public class Route
    {
        public readonly List<Entity> edges = new List<Entity>();
        public readonly List<Entity> nodes = new List<Entity>();
        public readonly HashSet<Entity> edgeSet = new HashSet<Entity>();
        public bool closed;
        /// <summary>Metres along the road centre lines.</summary>
        public float length;

        public bool IsEmpty => edges.Count == 0;
        public Entity First => nodes.Count > 0 ? nodes[0] : Entity.Null;
        public Entity Last => nodes.Count > 0 ? nodes[nodes.Count - 1] : Entity.Null;

        public void Clear()
        {
            edges.Clear();
            nodes.Clear();
            edgeSet.Clear();
            closed = false;
            length = 0f;
        }

        public void CopyFrom(Route other)
        {
            Clear();
            edges.AddRange(other.edges);
            nodes.AddRange(other.nodes);
            edgeSet.UnionWith(other.edgeSet);
            closed = other.closed;
            length = other.length;
        }

        /// <summary>The nodes the route passes through: every node of a ring, every node but
        /// the two ends of an open route.</summary>
        public void InteriorNodes(List<Entity> result)
        {
            result.Clear();
            int from = closed ? 0 : 1;
            int to = closed ? nodes.Count : nodes.Count - 1;
            for (int i = from; i < to; i++) result.Add(nodes[i]);
        }
    }

    /// <summary>Finding and ordering routes for Adjust Roads. Main thread only.</summary>
    public static class RouteUtils
    {
        // The most roads a route is made longer by at once, as many as a street is followed
        // (SpeedLimitUtils).
        private const int kMaxWayRoads = 400;
        // At a junction a road goes straight on in the one within 45 degrees of its own heading.
        private const float kStraightOn = 0.7071f;

        /// <summary>A road the route can run over: a road edge (tracks are left out) that is
        /// neither a tool preview nor being removed.</summary>
        public static bool IsRoad(EntityManager em, Entity edge)
            => SpeedLimitUtils.IsEligible(em, edge) && em.HasComponent<Road>(edge);

        /// <summary>The stretch the road belongs to, between the two nearest junctions: the
        /// walk Speed Limits uses for Shift+click (SpeedLimitUtils.CollectRoute), which also
        /// ends where the road type changes. Roads only.</summary>
        public static void CollectStretch(EntityManager em, Entity edge, List<Entity> result, List<RouteEdge> scratch)
        {
            result.Clear();
            if (!IsRoad(em, edge)) return;
            SpeedLimitUtils.CollectRoute(em, edge, scratch);
            for (int i = 0; i < scratch.Count; i++)
            {
                if (IsRoad(em, scratch[i].edge)) result.Add(scratch[i].edge);
            }
        }

        /// <summary>The whole named street the road belongs to (SpeedLimitUtils.CollectNamedRoad,
        /// the game's own aggregate). Roads only.</summary>
        public static void CollectStreet(EntityManager em, Entity edge, List<Entity> result, List<RouteEdge> scratch)
        {
            result.Clear();
            if (!IsRoad(em, edge)) return;
            SpeedLimitUtils.CollectNamedRoad(em, edge, scratch);
            for (int i = 0; i < scratch.Count; i++)
            {
                if (IsRoad(em, scratch[i].edge)) result.Add(scratch[i].edge);
            }
        }

        /// <summary>
        /// Orders <paramref name="edges"/> into one chain: every node is met by at most two of
        /// them and they hang together, either as a line with two ends or as a closed ring.
        /// Returns false (and leaves <paramref name="route"/> empty) for anything else: a
        /// branch, a gap, or a road that is not a road.
        /// </summary>
        public static bool Build(EntityManager em, IEnumerable<Entity> edges, Route route)
        {
            route.Clear();
            var byNode = new Dictionary<Entity, List<Entity>>();
            var set = new HashSet<Entity>();
            foreach (Entity edge in edges)
            {
                if (!set.Add(edge)) continue;
                if (!IsRoad(em, edge)) return false;
                var ends = em.GetComponentData<Edge>(edge);
                Attach(byNode, ends.m_Start, edge);
                Attach(byNode, ends.m_End, edge);
            }
            if (set.Count == 0) return false;

            Entity start = Entity.Null;
            int lineEnds = 0;
            foreach (var pair in byNode)
            {
                if (pair.Value.Count > 2) return false;
                if (pair.Value.Count == 1)
                {
                    lineEnds++;
                    if (start == Entity.Null) start = pair.Key;
                }
            }
            if (lineEnds != 0 && lineEnds != 2) return false;
            bool closed = lineEnds == 0;
            if (closed)
            {
                foreach (Entity edge in set)
                {
                    start = em.GetComponentData<Edge>(edge).m_Start;
                    break;
                }
            }

            var used = new HashSet<Entity>();
            Entity node = start;
            Entity previous = Entity.Null;
            route.nodes.Add(node);
            while (true)
            {
                Entity next = Entity.Null;
                var candidates = byNode[node];
                for (int i = 0; i < candidates.Count && next == Entity.Null; i++)
                {
                    if (candidates[i] != previous && !used.Contains(candidates[i])) next = candidates[i];
                }
                // A road that starts and ends at one node is listed there twice.
                if (next == Entity.Null && candidates.Count == 2 && candidates[0] == candidates[1] && !used.Contains(candidates[0])) next = candidates[0];
                if (next == Entity.Null) break;
                used.Add(next);
                route.edges.Add(next);
                var ends = em.GetComponentData<Edge>(next);
                node = ends.m_Start == node ? ends.m_End : ends.m_Start;
                previous = next;
                if (closed && node == start) break;
                route.nodes.Add(node);
            }
            if (used.Count != set.Count)
            {
                route.Clear();
                return false;
            }
            route.closed = closed;
            route.edgeSet.UnionWith(set);
            for (int i = 0; i < route.edges.Count; i++)
                route.length += em.HasComponent<Curve>(route.edges[i]) ? em.GetComponentData<Curve>(route.edges[i]).m_Length : 0f;
            return true;
        }

        /// <summary>Puts <paramref name="edges"/> in line where they do not make one chain: the
        /// chains they hang together in, the longest first. A chain ends where more than two of the
        /// roads meet. What is no road is left out.</summary>
        public static List<Route> BuildChains(EntityManager em, IEnumerable<Entity> edges)
        {
            var byNode = new Dictionary<Entity, List<Entity>>();
            var left = new HashSet<Entity>();
            var order = new List<Entity>();
            foreach (Entity edge in edges)
            {
                if (!IsRoad(em, edge) || !left.Add(edge)) continue;
                order.Add(edge);
                var ends = em.GetComponentData<Edge>(edge);
                Attach(byNode, ends.m_Start, edge);
                Attach(byNode, ends.m_End, edge);
            }

            var chains = new List<Route>();
            for (int i = 0; i < order.Count; i++)
            {
                if (!left.Remove(order[i])) continue;
                var chain = new List<Entity> { order[i] };
                var ends = em.GetComponentData<Edge>(order[i]);
                for (int side = 0; side < 2; side++)
                {
                    Entity node = side == 0 ? ends.m_Start : ends.m_End;
                    while (byNode[node].Count == 2)
                    {
                        Entity next = byNode[node].Find(left.Contains);
                        if (next == Entity.Null) break;
                        left.Remove(next);
                        chain.Add(next);
                        node = OtherNode(em, next, node);
                    }
                }
                var route = new Route();
                if (Build(em, chain, route)) chains.Add(route);
            }
            chains.Sort((a, b) => b.length.CompareTo(a.length));
            return chains;
        }

        private static void Attach(Dictionary<Entity, List<Entity>> byNode, Entity node, Entity edge)
        {
            if (!byNode.TryGetValue(node, out var list))
            {
                list = new List<Entity>(2);
                byNode[node] = list;
            }
            list.Add(edge);
        }

        /// <summary>Turns the route round: the last node becomes the first.</summary>
        public static void Reverse(Route route)
        {
            route.edges.Reverse();
            // A ring keeps its first node; the old last edge now leaves it.
            if (!route.closed) route.nodes.Reverse();
            else if (route.nodes.Count > 1) route.nodes.Reverse(1, route.nodes.Count - 1);
        }

        /// <summary>Whether the edge meets the node at one of its ends.</summary>
        public static bool Touches(EntityManager em, Entity edge, Entity node)
        {
            if (!em.HasComponent<Edge>(edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            return ends.m_Start == node || ends.m_End == node;
        }

        /// <summary>The node at the other end of the edge.</summary>
        public static Entity OtherNode(EntityManager em, Entity edge, Entity node)
        {
            var ends = em.GetComponentData<Edge>(edge);
            return ends.m_Start == node ? ends.m_End : ends.m_Start;
        }

        /// <summary>Whether a picked stretch can end at the node: a junction, a dead end or a
        /// change of road type, as for <see cref="CollectStretch"/>.</summary>
        public static bool IsStretchEnd(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return false;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (IsRoad(em, edge) && Touches(em, edge, node)) return SpeedLimitUtils.Continuation(em, edge, node) == Entity.Null;
            }
            return false;
        }

        /// <summary>
        /// The route with one of its ends moved to <paramref name="target"/>, in
        /// <paramref name="result"/>, which runs the same way. A node on the route makes it shorter.
        /// Any other has to lie on a road that leaves the end: the one the route goes straight on in,
        /// or a side road there, each followed straight on through its junctions. The other end
        /// closes the ring when the way leads back to it. False when no such way leads there.
        /// </summary>
        public static bool TryMoveEnd(EntityManager em, Route route, bool first, Entity target, Route result)
        {
            result.Clear();
            if (route.IsEmpty || route.closed) return false;
            Entity stays = first ? route.Last : route.First;
            var edges = new List<Entity>(route.edges);
            int at = route.nodes.IndexOf(target);
            if (at >= 0 && target != stays)
            {
                if (first) edges.RemoveRange(0, at);
                else edges.RemoveRange(at, edges.Count - at);
            }
            else
            {
                var way = new List<Entity>();
                if (!TryFindWay(em, route, first, target, way)) return false;
                edges.AddRange(way);
            }
            if (!Build(em, edges, result)) return false;
            if (!result.closed && (first ? result.Last : result.First) != stays) Reverse(result);
            return true;
        }

        private static bool TryFindWay(EntityManager em, Route route, bool first, Entity target, List<Entity> way)
        {
            Entity end = first ? route.First : route.Last;
            Entity from = first ? route.edges[0] : route.edges[route.edges.Count - 1];
            var roads = new List<Entity>();
            Entity ahead = StraightOn(em, from, end, roads);
            if (ahead != Entity.Null && TryFollow(em, route, ahead, end, target, way)) return true;
            CollectSideRoads(em, end, from, ahead, roads);
            for (int i = 0; i < roads.Count; i++)
                if (IsRoad(em, roads[i]) && TryFollow(em, route, roads[i], end, target, way)) return true;
            return false;
        }

        /// <summary>Follows a road from a node straight on to <paramref name="target"/>, without
        /// crossing the route or itself.</summary>
        private static bool TryFollow(EntityManager em, Route route, Entity road, Entity node, Entity target, List<Entity> way)
        {
            way.Clear();
            var passed = new HashSet<Entity>(route.nodes);
            var scratch = new List<Entity>();
            while (road != Entity.Null && way.Count < kMaxWayRoads)
            {
                way.Add(road);
                node = OtherNode(em, road, node);
                if (node == target) return true;
                if (!passed.Add(node)) return false;
                road = StraightOn(em, road, node, scratch);
            }
            return false;
        }

        /// <summary>The road the edge goes on in beyond the node: the only other one there, or at a
        /// junction the one of the same street, as the game joins them, or else the one most nearly
        /// straight ahead. Entity.Null when there is none.</summary>
        private static Entity StraightOn(EntityManager em, Entity edge, Entity node, List<Entity> scratch)
        {
            CollectSideRoads(em, node, edge, Entity.Null, scratch);
            for (int i = scratch.Count - 1; i >= 0; i--)
                if (!IsRoad(em, scratch[i])) scratch.RemoveAt(i);
            if (scratch.Count < 2) return scratch.Count == 0 ? Entity.Null : scratch[0];

            Entity street = StreetOf(em, edge);
            float2 heading = -JunctionTypeUtils.DirectionOf(em, node, edge);
            Entity best = Entity.Null;
            bool bestInStreet = false;
            float bestDot = 0f;
            for (int i = 0; i < scratch.Count; i++)
            {
                bool inStreet = street != Entity.Null && StreetOf(em, scratch[i]) == street;
                float dot = math.dot(heading, JunctionTypeUtils.DirectionOf(em, node, scratch[i]));
                if (!inStreet && (bestInStreet || dot < kStraightOn)) continue;
                if (best != Entity.Null && inStreet == bestInStreet && dot <= bestDot) continue;
                best = scratch[i];
                bestInStreet = inStreet;
                bestDot = dot;
            }
            return best;
        }

        /// <summary>The roads that start or end at the node, without the two given.</summary>
        public static void CollectSideRoads(EntityManager em, Entity node, Entity before, Entity after, List<Entity> result)
        {
            result.Clear();
            if (!em.HasBuffer<ConnectedEdge>(node)) return;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (edge != before && edge != after && em.HasComponent<Road>(edge) && Touches(em, edge, node)) result.Add(edge);
            }
        }

        /// <summary>Whether a road that is not part of the route meets the node.</summary>
        public static bool HasSideRoad(EntityManager em, Entity node, HashSet<Entity> routeEdges)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return false;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (routeEdges.Contains(edge) || !em.HasComponent<Road>(edge)) continue;
                if (Touches(em, edge, node)) return true;
            }
            return false;
        }

        /// <summary>The junctions along the route: the nodes it passes through where a road
        /// outside the route meets it. Bends and points where the road only changes are left
        /// out, and so are the two ends of an open route (it does not pass through them).</summary>
        public static void CollectJunctions(EntityManager em, Route route, List<Entity> result)
        {
            route.InteriorNodes(result);
            for (int i = result.Count - 1; i >= 0; i--)
            {
                if (!HasSideRoad(em, result[i], route.edgeSet)) result.RemoveAt(i);
            }
        }

        /// <summary>The route's two edges at a node it passes through: the one before and the
        /// one after in route order. False for a node not passed through.</summary>
        public static bool EdgesAt(Route route, Entity node, out Entity before, out Entity after)
        {
            before = after = Entity.Null;
            int index = route.nodes.IndexOf(node);
            if (index < 0) return false;
            if (route.closed)
            {
                before = route.edges[(index - 1 + route.edges.Count) % route.edges.Count];
                after = route.edges[index];
                return true;
            }
            if (index == 0 || index == route.nodes.Count - 1) return false;
            before = route.edges[index - 1];
            after = route.edges[index];
            return true;
        }

        /// <summary>
        /// Which way the edge's car lanes carry traffic: +1 all from its start node to its
        /// end node, -1 all the other way, 0 both ways (or no car lanes). Read from the lanes
        /// themselves: a lane runs from EdgeLane.m_EdgeDelta.x to .y along the edge, the same
        /// reading LaneConnectorUtils.CollectLaneEnds makes of which end a lane flows into.
        /// </summary>
        public static int OneWayDirection(EntityManager em, Entity edge)
        {
            if (!em.HasBuffer<SubLane>(edge)) return 0;
            bool forward = false, backward = false;
            var subLanes = em.GetBuffer<SubLane>(edge, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<EdgeLane>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                if (em.HasComponent<Game.Common.Deleted>(lane)) continue;
                Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
                if (!em.HasComponent<CarLaneData>(prefab) || (em.GetComponentData<CarLaneData>(prefab).m_RoadTypes & RoadTypes.Car) == 0) continue;
                if ((em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Twoway) != 0) return 0;
                float2 delta = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                if (delta.y > delta.x) forward = true;
                else if (delta.y < delta.x) backward = true;
            }
            if (forward == backward) return 0;
            return forward ? 1 : -1;
        }

        /// <summary>
        /// The roundabout test: the route is closed, every road of it is one-way, and every one
        /// of them carries traffic the same way round the ring (each leads from the node before
        /// it in route order to the node after, or every one the other way). A ring the game
        /// built as a roundabout node is not a ring of roads and never passes.
        /// </summary>
        public static bool IsOneWayRing(EntityManager em, Route route)
            => route.closed && IsRingOrHalf(em, route, out _);

        /// <summary>The same test for a ring or a part of one, as in Traffic Manager: President
        /// Edition (RoundaboutMassEdit.IsRoundabout, "semi"): two or more one-way roads, each of
        /// which leads into the next; an open route does not have to come back to its start.
        /// <paramref name="along"/>: traffic drives in route order.</summary>
        public static bool IsRingOrHalf(EntityManager em, Route route, out bool along)
        {
            along = false;
            if (route.edges.Count < 2) return false;
            int sense = 0;
            for (int i = 0; i < route.edges.Count; i++)
            {
                Entity edge = route.edges[i];
                int direction = OneWayDirection(em, edge);
                if (direction == 0) return false;
                bool startsHere = em.GetComponentData<Edge>(edge).m_Start == route.nodes[i];
                int way = (direction > 0) == startsHere ? 1 : -1;
                if (sense == 0) sense = way;
                else if (sense != way) return false;
            }
            for (int i = 0; i < route.nodes.Count; i++)
            {
                if (em.HasComponent<Roundabout>(route.nodes[i])) return false;
            }
            along = sense > 0;
            return true;
        }

        /// <summary>
        /// The test of Traffic Manager: President Edition for a junction that is half of a ring
        /// (PriorityRoad.cs, isSemiRoundabout): three roads meet, and two of them are one-way, one
        /// leading straight on into the other. Those two are <paramref name="one"/> and
        /// <paramref name="other"/>; <paramref name="ends"/> are the lane ends of the junction
        /// (LaneConnectorUtils.CollectLaneEnds).
        /// </summary>
        public static bool IsHalfRing(EntityManager em, Entity node, Entity one, Entity other, List<LaneEnd> ends)
        {
            if (one == other) return false;
            bool? oneIn = LeadsInto(em, one, node), otherIn = LeadsInto(em, other, node);
            if (oneIn == null || otherIn == null || oneIn == otherIn) return false;
            var third = new List<Entity>();
            CollectSideRoads(em, node, one, other, third);
            if (third.Count != 1) return false;
            int source = ends.FindIndex(end => end.isSource && end.edge == (oneIn.Value ? one : other));
            int target = ends.FindIndex(end => !end.isSource && end.edge == (oneIn.Value ? other : one));
            return source >= 0 && target >= 0 && LaneArrowUtils.Direction(ends, source, target, out _) == ArrowDirection.Forward;
        }

        // Whether a one-way road brings its traffic to the node or takes it away; null for a road
        // with traffic both ways.
        private static bool? LeadsInto(EntityManager em, Entity edge, Entity node)
        {
            int direction = OneWayDirection(em, edge);
            if (direction == 0) return null;
            var ends = em.GetComponentData<Edge>(edge);
            return (direction > 0 ? ends.m_End : ends.m_Start) == node;
        }

        /// <summary>Whether a road is smaller than another: fewer car lanes at the junction with
        /// these lane ends, or as many and less wide, by a metre or more.</summary>
        public static bool IsSmaller(EntityManager em, Entity edge, Entity than, List<LaneEnd> ends)
        {
            int lanes = ends.FindAll(end => end.edge == edge).Count, thanLanes = ends.FindAll(end => end.edge == than).Count;
            if (lanes != thanLanes) return lanes < thanLanes;
            return TryGetComposition(em, edge, out var data) && TryGetComposition(em, than, out var thanData) && thanData.m_Width - data.m_Width >= 1f;
        }

        public static bool IsOneWay(EntityManager em, Entity edge)
        {
            if (!TryGetComposition(em, edge, out var data)) return false;
            const CompositionState kBothWays = CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes;
            var state = data.m_State & kBothWays;
            return state != 0 && state != kBothWays;
        }

        /// <summary>The same for a track that is no road: trams, trains or metros only one way. A
        /// road with tracks is a matter of its car lanes (<see cref="IsOneWay"/>).</summary>
        public static bool IsOneWayTrack(EntityManager em, Entity edge)
        {
            if (!TryGetComposition(em, edge, out var data)) return false;
            if ((data.m_State & (CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes)) != 0) return false;
            return (data.m_State & CompositionState.HasForwardTrackLanes) != 0 != ((data.m_State & CompositionState.HasBackwardTrackLanes) != 0);
        }

        /// <summary>The kinds of vehicles whose lanes on the road lead to the node. Read from the road
        /// type's lanes, so it also holds in the frame in which the game changed the road and has not
        /// built its lanes yet (unlike <see cref="OneWayDirection"/>): a lane runs from the road's start
        /// to its end, and with LaneFlags.Invert the other way (LaneSystem.CreateEdgeLane). Trains and
        /// metros, which go by no light and no sign, are left out. False when the lanes are not known.</summary>
        public static bool TryGetVehiclesTo(EntityManager em, Entity edge, Entity node, out SignalVehicles vehicles)
        {
            vehicles = SignalVehicles.None;
            if (!em.HasComponent<Composition>(edge)) return false;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasBuffer<NetCompositionLane>(composition)) return false;
            bool atEnd = em.GetComponentData<Edge>(edge).m_End == node;
            var lanes = em.GetBuffer<NetCompositionLane>(composition, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                LaneFlags flags = lanes[i].m_Flags;
                if ((flags & (LaneFlags.Road | LaneFlags.Track)) == 0 || (flags & (LaneFlags.Secondary | LaneFlags.Utility | LaneFlags.BicyclesOnly)) != 0) continue;
                if ((flags & LaneFlags.Twoway) == 0 && ((flags & LaneFlags.Invert) == 0) != atEnd) continue;
                if ((flags & LaneFlags.Road) != 0) vehicles |= (flags & LaneFlags.PublicOnly) != 0 ? SignalVehicles.Buses : SignalVehicles.Cars;
                else if (em.HasComponent<TrackLaneData>(lanes[i].m_Lane) && (em.GetComponentData<TrackLaneData>(lanes[i].m_Lane).m_TrackTypes & TrackTypes.Tram) != 0)
                    vehicles |= SignalVehicles.Trams;
            }
            return true;
        }

        private static bool TryGetComposition(EntityManager em, Entity edge, out NetCompositionData data)
        {
            data = default;
            if (!em.HasComponent<Composition>(edge)) return false;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasComponent<NetCompositionData>(composition)) return false;
            data = em.GetComponentData<NetCompositionData>(composition);
            return true;
        }

        /// <summary>The road type's own speed (RoadComposition.m_SpeedLimit, m/s), or the
        /// city's default for that type where one is set (RoadTypeSpeedSystem).</summary>
        public static bool TryGetOwnSpeed(EntityManager em, Entity edge, out float speed)
        {
            speed = 0f;
            if (em.HasComponent<PrefabRef>(edge)
                && RoadTypeSpeedSystem.TryGet(em.GetComponentData<PrefabRef>(edge).m_Prefab, out speed))
                return true;
            if (!em.HasComponent<Composition>(edge)) return false;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasComponent<RoadComposition>(composition)) return false;
            speed = em.GetComponentData<RoadComposition>(composition).m_SpeedLimit;
            return speed > 0f;
        }

        /// <summary>Radius of the ring, in metres: the mean distance of points along its roads'
        /// centre lines from the middle of those points. For a part of a ring, where that middle is
        /// not the ring's: the length of the roads over the angle they turn; 0 when they are
        /// straight.</summary>
        public static float RingRadius(EntityManager em, Route route)
        {
            if (!route.closed) return PartRadius(em, route);
            const int kSamples = 8;
            var points = new List<float2>();
            for (int i = 0; i < route.edges.Count; i++)
            {
                if (!em.HasComponent<Curve>(route.edges[i])) continue;
                var bezier = em.GetComponentData<Curve>(route.edges[i]).m_Bezier;
                for (int s = 0; s < kSamples; s++) points.Add(MathUtils.Position(bezier, (s + 0.5f) / kSamples).xz);
            }
            if (points.Count == 0) return 0f;
            float2 centre = float2.zero;
            for (int i = 0; i < points.Count; i++) centre += points[i];
            centre /= points.Count;
            float sum = 0f;
            for (int i = 0; i < points.Count; i++) sum += math.distance(points[i], centre);
            return sum / points.Count;
        }

        private static float PartRadius(EntityManager em, Route route)
        {
            // Less than this over the whole route is no bend, in radians.
            const float kStraight = 0.02f;
            float length = 0f, turned = 0f;
            for (int i = 0; i < route.edges.Count; i++)
            {
                if (!em.HasComponent<Curve>(route.edges[i])) continue;
                var curve = em.GetComponentData<Curve>(route.edges[i]);
                float2 from = math.normalizesafe(MathUtils.StartTangent(curve.m_Bezier).xz);
                float2 to = math.normalizesafe(MathUtils.EndTangent(curve.m_Bezier).xz);
                turned += math.acos(math.clamp(math.dot(from, to), -1f, 1f));
                length += curve.m_Length;
            }
            return turned < kStraight ? 0f : length / turned;
        }

        /// <summary>The streets (the game's aggregates) the route runs along, in route order,
        /// each once. The game shows a street's name per aggregate.</summary>
        public static void CollectStreets(EntityManager em, Route route, List<Entity> result)
        {
            result.Clear();
            for (int i = 0; i < route.edges.Count; i++)
            {
                Entity aggregate = StreetOf(em, route.edges[i]);
                if (aggregate != Entity.Null && !result.Contains(aggregate)) result.Add(aggregate);
            }
        }

        /// <summary>The street (the game's aggregate) the road belongs to, or Entity.Null.</summary>
        private static Entity StreetOf(EntityManager em, Entity edge)
            => em.HasComponent<Aggregated>(edge) ? em.GetComponentData<Aggregated>(edge).m_Aggregate : Entity.Null;

        /// <summary>Whether the street has roads that are not part of the route.</summary>
        public static bool ReachesPast(EntityManager em, Entity street, Route route)
        {
            if (!em.HasBuffer<AggregateElement>(street)) return false;
            var elements = em.GetBuffer<AggregateElement>(street, isReadOnly: true);
            for (int i = 0; i < elements.Length; i++)
                if (!route.edgeSet.Contains(elements[i].m_Edge)) return true;
            return false;
        }

        /// <summary>Whether every edge and node of the route still exists as it was; false
        /// after a road of it was bulldozed or split.</summary>
        public static bool IsIntact(EntityManager em, Route route)
        {
            for (int i = 0; i < route.edges.Count; i++)
            {
                if (!em.Exists(route.edges[i]) || !IsRoad(em, route.edges[i])) return false;
            }
            for (int i = 0; i < route.edges.Count; i++)
            {
                Entity from = route.nodes[i];
                Entity to = route.closed ? route.nodes[(i + 1) % route.nodes.Count] : route.nodes[i + 1];
                var ends = em.GetComponentData<Edge>(route.edges[i]);
                if (!(ends.m_Start == from && ends.m_End == to) && !(ends.m_Start == to && ends.m_End == from)) return false;
            }
            return true;
        }
    }
}
