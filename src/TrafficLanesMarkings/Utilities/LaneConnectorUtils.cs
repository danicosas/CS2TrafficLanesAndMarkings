using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;
using SecondaryLane = Game.Net.SecondaryLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Why the Lane Connectors tool can or cannot work on a node.</summary>
    public enum ConnectorNodeState
    {
        /// <summary>Not a place where road lanes meet.</summary>
        NotEligible,
        Usable,
        /// <summary>The game builds a roundabout's lanes its own way; connectors do not apply.</summary>
        Roundabout,
    }

    /// <summary>Where one lane of a road or track meets a junction. A track that is driven both
    /// ways has two: one that leads in and one that leads out.</summary>
    public struct LaneEnd
    {
        public Entity edge;
        /// <summary>The lane's index in the edge's composition: the game's own name for it.</summary>
        public byte laneIndex;
        /// <summary>The lane entity on the edge.</summary>
        public Entity lane;
        /// <summary>True when traffic drives from this lane into the junction; false when it
        /// leaves the junction on this lane.</summary>
        public bool isSource;
        /// <summary>True when the junction is the edge's end node.</summary>
        public bool edgeEnd;
        /// <summary>The point where the lane meets the junction.</summary>
        public float3 position;
        /// <summary>Unit direction of travel at that point.</summary>
        public float3 direction;
        /// <summary>What drives there as on a road; None on a lane that is only a track.</summary>
        public RoadTypes roadTypes;
        /// <summary>The kind of track in the lane; None when there is none.</summary>
        public TrackTypes trackTypes;
        /// <summary>A track that is driven both ways.</summary>
        public bool twoway;
        /// <summary>True when the lane meets the junction with its own end, false with its start.
        /// Differs from <see cref="isSource"/> only on a <see cref="twoway"/> track.</summary>
        public bool laneEnd;
        /// <summary>The lane's carriageway group in the edge's composition
        /// (<c>NetCompositionLane.m_Group</c>). Lanes of one road end with the same group are
        /// what the game's LaneSystem builds together.</summary>
        public byte group;
        /// <summary>Place among the junction's sources (or among its targets), in a stable
        /// order. The overlay picks a source's colour from it.</summary>
        public int order;

        /// <summary>The kinds of connectors the lane can have.</summary>
        public ConnectorKinds kinds => (roadTypes != RoadTypes.None ? ConnectorKinds.Road : ConnectorKinds.None)
                                       | (trackTypes != TrackTypes.None ? ConnectorKinds.Track : ConnectorKinds.None);

        public bool Is(Entity otherEdge, byte otherLane) => edge == otherEdge && laneIndex == otherLane;
    }

    /// <summary>A connection that exists inside a junction right now, read from the lanes the
    /// game built: from one <see cref="LaneEnd"/> to another.</summary>
    public struct LaneLink
    {
        /// <summary>Index of the source and of the target in the list of lane ends.</summary>
        public int source;
        public int target;
        public Bezier4x3 curve;
        /// <summary>Who drives over it: cars, or trams and trains, or both.</summary>
        public ConnectorKinds kinds;
        /// <summary>The two lanes touch and the game joined them without a lane in between
        /// (roads of the same shape meeting end to end). <see cref="curve"/> is unset.</summary>
        public bool direct;
        /// <summary>The junction lane's flags; 0 for a direct link.</summary>
        public CarLaneFlags flags;
        /// <summary>The game built it only as a penalised way round a turn ban.</summary>
        public bool forbidden => (flags & CarLaneFlags.Forbidden) != 0;
    }

    /// <summary>The fingerprints of a road's or track's lanes, by kind of connector
    /// (<see cref="LaneConnectorUtils.Signature(EntityManager, Entity, ConnectorKinds)"/>).</summary>
    public readonly struct LaneLayout
    {
        public readonly uint road;
        public readonly uint track;

        public LaneLayout(EntityManager em, Entity edge)
        {
            road = LaneConnectorUtils.Signature(em, edge);
            track = LaneConnectorUtils.Signature(em, edge, ConnectorKinds.Track);
        }

        public uint Of(ConnectorKinds kind) => kind == ConnectorKinds.Track ? track : road;
    }

    /// <summary>
    /// Reading and writing lane connectors (<see cref="LaneConnector"/>) for the tool, its
    /// overlay and the validation system. Main thread only.
    /// </summary>
    public static class LaneConnectorUtils
    {
        // Lane properties that decide what a lane index means; see Signature.
        private const LaneFlags kSignatureFlags = LaneFlags.Invert | LaneFlags.Slave | LaneFlags.Master | LaneFlags.Road
            | LaneFlags.Track | LaneFlags.Twoway | LaneFlags.PublicOnly | LaneFlags.BicyclesOnly;

        /// <summary>Whether the tool can work on the node. <paramref name="tracks"/>: tracks of
        /// their own count as roads do (the Lane Connectors tool); the other lane tools are for
        /// cars.</summary>
        public static ConnectorNodeState GetState(EntityManager em, Entity node, bool tracks = false)
        {
            if (node == Entity.Null || !em.Exists(node)) return ConnectorNodeState.NotEligible;
            if (!em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node) || !em.HasBuffer<SubLane>(node))
                return ConnectorNodeState.NotEligible;
            if (em.HasComponent<Temp>(node) || em.HasComponent<Deleted>(node)) return ConnectorNodeState.NotEligible;

            int roads = 0;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || !Counts(em, edge, tracks)) continue;
                var ends = em.GetComponentData<Edge>(edge);
                if (ends.m_Start == node || ends.m_End == node) roads++;
            }
            if (roads < 2) return ConnectorNodeState.NotEligible;
            return em.HasComponent<Roundabout>(node) ? ConnectorNodeState.Roundabout : ConnectorNodeState.Usable;
        }

        // A road, or with tracks also a track that is no road (TrackPrefab.AddTrackType).
        private static bool Counts(EntityManager em, Entity edge, bool tracks)
            => em.HasComponent<Road>(edge)
               || (tracks && (em.HasComponent<TrainTrack>(edge) || em.HasComponent<TramTrack>(edge) || em.HasComponent<SubwayTrack>(edge)));

        /// <summary>Fingerprint of an edge's lane layout: of its car lanes. A lane index only
        /// means the same lane while this stays the same, so connectors store it and are dropped
        /// when it changes. Built from prefab data only, so it is the same after a save and load.
        /// Never 0; 0 means "no layout".</summary>
        public static uint Signature(EntityManager em, Entity edge) => Signature(em, edge, ConnectorKinds.Road);

        /// <summary>The same for the lanes that connectors of one <paramref name="kind"/> name:
        /// car lanes or tracks. Each is counted by itself, so a change to the one leaves the
        /// connectors of the other valid.</summary>
        public static uint Signature(EntityManager em, Entity edge, ConnectorKinds kind)
        {
            if (!em.HasComponent<Composition>(edge)) return 0;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasBuffer<NetCompositionLane>(composition)) return 0;

            var lanes = em.GetBuffer<NetCompositionLane>(composition, isReadOnly: true);
            var hash = Fnv1a.Create();
            for (int i = 0; i < lanes.Length; i++)
            {
                var lane = lanes[i];
                if ((lane.m_Flags & (kind == ConnectorKinds.Track ? LaneFlags.Track : LaneFlags.Road)) == 0) continue;
                if (kind == ConnectorKinds.Track && em.HasComponent<TrackLaneData>(lane.m_Lane))
                    hash.Add((int)em.GetComponentData<TrackLaneData>(lane.m_Lane).m_TrackTypes);
                hash.Add(lane.m_Index);
                hash.Add(lane.m_Group);
                hash.Add(lane.m_Carriageway);
                hash.Add((int)(lane.m_Flags & kSignatureFlags));
                hash.Add((int)math.round(lane.m_Position.x * 100f));
            }
            uint value = (uint)hash.Value32;
            return value == 0 ? 1u : value;
        }

        // Lanes whose places differ by less than this are in the same place, in metres. Lanes
        // are at least a metre wide.
        private const float kMirrorTolerance = 0.1f;

        /// <summary>
        /// Maps the lanes of <paramref name="from"/> to those of <paramref name="to"/>, a road
        /// that lies there now and runs the other way: the partner of a lane is as far from the
        /// middle on the other side, of the same kind, and driven the other way as seen along the
        /// road, so it is the same lane on the ground. Covers every lane a TLM setting can name:
        /// road and track lanes, and the lane a group is planned on (the game puts it last and at
        /// the group's average, so it is found through the lanes of its group).
        ///
        /// False, with an empty map, unless every lane has exactly one partner. The game calls a
        /// road type symmetric when it has as many lanes one way as the other
        /// (NetCompositionHelpers.AddCompositionLanes), which does not promise that its two
        /// halves mirror each other.
        ///
        /// <paramref name="reversed"/>: the road was turned round and its traffic with it, as on a
        /// one-way road (Edit Network, Flip). The partner is then the lane in the same place that is
        /// driven the same way as seen along the road, and so the other way on the ground.
        /// </summary>
        public static bool TryMirrorLanes(EntityManager em, Entity from, Entity to, Dictionary<int, int> map, bool reversed = false)
        {
            map.Clear();
            if (Signature(em, from) == 0 || Signature(em, to) == 0) return false;
            var fromLanes = em.GetBuffer<NetCompositionLane>(em.GetComponentData<Composition>(from).m_Edge, isReadOnly: true);
            var toLanes = em.GetBuffer<NetCompositionLane>(em.GetComponentData<Composition>(to).m_Edge, isReadOnly: true);

            int wanted = 0;
            for (int i = 0; i < toLanes.Length; i++)
                if (CanBeNamed(toLanes[i])) wanted++;

            var groups = new Dictionary<int, int>();
            for (int i = 0; i < fromLanes.Length; i++)
            {
                var lane = fromLanes[i];
                if (!CanBeNamed(lane) || (lane.m_Flags & LaneFlags.Master) != 0) continue;
                int partner = -1;
                float nearest = kMirrorTolerance;
                for (int j = 0; j < toLanes.Length; j++)
                {
                    if (!CanBeNamed(toLanes[j]) || !IsMirrored(lane.m_Flags, toLanes[j].m_Flags, reversed)) continue;
                    float distance = math.abs(toLanes[j].m_Position.x + lane.m_Position.x);
                    if (distance >= nearest) continue;
                    nearest = distance;
                    partner = j;
                }
                if (partner < 0 || map.ContainsValue(toLanes[partner].m_Index)) return NoMap(map);
                int group = toLanes[partner].m_Group;
                if (groups.TryGetValue(lane.m_Group, out int known) ? known != group : groups.ContainsValue(group)) return NoMap(map);
                groups[lane.m_Group] = group;
                map[lane.m_Index] = toLanes[partner].m_Index;
            }
            for (int i = 0; i < fromLanes.Length; i++)
            {
                var lane = fromLanes[i];
                if (!CanBeNamed(lane) || (lane.m_Flags & LaneFlags.Master) == 0) continue;
                if (!groups.TryGetValue(lane.m_Group, out int group)) return NoMap(map);
                for (int j = 0; j < toLanes.Length; j++)
                {
                    if ((toLanes[j].m_Flags & LaneFlags.Master) != 0 && toLanes[j].m_Group == group) map[lane.m_Index] = toLanes[j].m_Index;
                }
                if (!map.ContainsKey(lane.m_Index)) return NoMap(map);
            }
            return map.Count == wanted || NoMap(map);
        }

        private static bool NoMap(Dictionary<int, int> map)
        {
            map.Clear();
            return false;
        }

        private static bool CanBeNamed(NetCompositionLane lane)
            => (lane.m_Flags & (LaneFlags.Road | LaneFlags.Track)) != 0 && (lane.m_Flags & (LaneFlags.Secondary | LaneFlags.Utility)) == 0;

        // A lane driven both ways is the same seen from either end; whether it carries Invert
        // only says on which side of the road its section lies.
        private static bool IsMirrored(LaneFlags a, LaneFlags b, bool reversed)
        {
            LaneFlags different = (a ^ b) & kSignatureFlags;
            return (a & LaneFlags.Twoway) != 0 ? (different & ~LaneFlags.Invert) == 0 : different == (reversed ? 0 : LaneFlags.Invert);
        }

        /// <summary>Lists where every car lane of every road meets the junction, and with
        /// <paramref name="tracks"/> every tram, train and metro track too. Bicycle-only lanes
        /// are left out; they keep the game's connections. So do tracks without
        /// <paramref name="tracks"/>: arrows, signs and the other rules are for cars. Returns
        /// false when the node is not one the tool works on.</summary>
        public static bool CollectLaneEnds(EntityManager em, Entity node, List<LaneEnd> ends, bool tracks = false)
        {
            ends.Clear();
            if (GetState(em, node, tracks) != ConnectorNodeState.Usable) return false;

            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || !Counts(em, edge, tracks) || !em.HasBuffer<SubLane>(edge)) continue;
                var edgeEnds = em.GetComponentData<Edge>(edge);
                // Each end is looked at by itself. The game makes no road with both ends at one
                // node (GenerateEdgesSystem.GenerateEdge).
                if (edgeEnds.m_Start == node) AddEdgeLaneEnds(em, edge, false, tracks, ends);
                if (edgeEnds.m_End == node) AddEdgeLaneEnds(em, edge, true, tracks, ends);
            }

            // Stable order, so a lane keeps its colour from frame to frame.
            ends.Sort((a, b) =>
            {
                if (a.isSource != b.isSource) return a.isSource ? -1 : 1;
                if (a.edge.Index != b.edge.Index) return a.edge.Index.CompareTo(b.edge.Index);
                return a.laneIndex.CompareTo(b.laneIndex);
            });
            int sources = 0, targets = 0;
            for (int i = 0; i < ends.Count; i++)
            {
                var end = ends[i];
                end.order = end.isSource ? sources++ : targets++;
                ends[i] = end;
            }
            return sources > 0 && targets > 0;
        }

        // Mirrors how the game's LaneSystem finds a road's lanes at a node
        // (GetNodeConnectPositions): the edge's own lanes that touch that end.
        private static void AddEdgeLaneEnds(EntityManager em, Entity edge, bool edgeEnd, bool tracks, List<LaneEnd> ends)
        {
            float delta = edgeEnd ? 1f : 0f;
            var subLanes = em.GetBuffer<SubLane>(edge, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<EdgeLane>(lane)) continue;
                if (!em.HasComponent<CarLane>(lane) && !(tracks && em.HasComponent<TrackLane>(lane))) continue;
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                // A lane the game is replacing this frame.
                if (em.HasComponent<Deleted>(lane)) continue;

                Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
                bool2 touches = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta == delta;
                if (!math.any(touches)) continue;

                RoadTypes roadTypes = em.HasComponent<CarLane>(lane) && em.HasComponent<CarLaneData>(prefab)
                    ? em.GetComponentData<CarLaneData>(prefab).m_RoadTypes : RoadTypes.None;
                if ((roadTypes & RoadTypes.Car) == 0) roadTypes = RoadTypes.None;

                // A single lane driven in both directions would be a source and a target at
                // once. The center lane of a road with a turn lane (TurnLaneRoadSystem) is one:
                // where it leads is settled in CustomLaneSystem.TurnLane.cs, so the lane tools
                // do not offer it. No road the game ships has another for cars.
                if (roadTypes != RoadTypes.None && (em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.Twoway) != 0) continue;

                TrackTypes trackTypes = TrackConnectorUtils.TracksAt(em, lane, prefab, touches.y);
                if (roadTypes == RoadTypes.None && (!tracks || trackTypes == TrackTypes.None)) continue;

                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                byte laneIndex = (byte)(em.GetComponentData<Lane>(lane).m_MiddleNode.GetLaneIndex() & 0xFF);
                // A lane whose end touches the node carries traffic into the junction.
                bool flowsIn = touches.y;

                var end = new LaneEnd
                {
                    edge = edge,
                    laneIndex = laneIndex,
                    lane = lane,
                    isSource = flowsIn,
                    edgeEnd = edgeEnd,
                    position = flowsIn ? curve.d : curve.a,
                    direction = math.normalizesafe(flowsIn ? curve.d - curve.c : curve.b - curve.a, new float3(0f, 0f, 1f)),
                    roadTypes = roadTypes,
                    trackTypes = trackTypes,
                    twoway = roadTypes == RoadTypes.None && (em.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Twoway) != 0,
                    laneEnd = flowsIn,
                    group = GroupOf(em, edge, laneIndex),
                };
                ends.Add(end);
                if (!end.twoway) continue;
                end.isSource = !end.isSource;
                end.direction = -end.direction;
                ends.Add(end);
            }
        }

        private static byte GroupOf(EntityManager em, Entity edge, byte laneIndex)
        {
            if (!em.HasComponent<Composition>(edge)) return 0;
            Entity composition = em.GetComponentData<Composition>(edge).m_Edge;
            if (composition == Entity.Null || !em.HasBuffer<NetCompositionLane>(composition)) return 0;
            var lanes = em.GetBuffer<NetCompositionLane>(composition, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                if (lanes[i].m_Index == laneIndex && (lanes[i].m_Flags & (LaneFlags.Road | LaneFlags.Master)) == LaneFlags.Road)
                    return lanes[i].m_Group;
            }
            return 0;
        }

        /// <summary>Lists the connections that exist inside the junction now, whoever made
        /// them, without those kept for emergency vehicles on a call (<see cref="EmergencyLane"/>).
        /// <paramref name="ends"/> is the result of <see cref="CollectLaneEnds"/>.
        /// A junction lane is matched to its two road lanes through the path nodes they
        /// share, which is how the game itself ties them together. <paramref name="tracks"/> as
        /// for <see cref="CollectLaneEnds"/>; a connection between two tracks that are driven both
        /// ways is listed once for each direction.</summary>
        public static void CollectLinks(EntityManager em, Entity node, List<LaneEnd> ends, List<LaneLink> links, bool tracks = false)
        {
            links.Clear();
            if (!em.HasBuffer<SubLane>(node)) return;

            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                bool carLane = em.HasComponent<CarLane>(lane), trackLane = tracks && em.HasComponent<TrackLane>(lane);
                if ((!carLane && !trackLane) || !em.HasComponent<Lane>(lane) || !em.HasComponent<Curve>(lane)) continue;
                if (em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane)) continue;
                if (em.HasComponent<Deleted>(lane) || em.HasComponent<EmergencyLane>(lane)) continue;
                var laneData = em.GetComponentData<Lane>(lane);

                var link = new LaneLink
                {
                    curve = em.GetComponentData<Curve>(lane).m_Bezier,
                    kinds = (carLane ? ConnectorKinds.Road : ConnectorKinds.None) | (trackLane ? ConnectorKinds.Track : ConnectorKinds.None),
                    flags = carLane ? em.GetComponentData<CarLane>(lane).m_Flags : 0,
                };
                if (FindEnds(em, ends, laneData.m_StartNode, laneData.m_EndNode, out link.source, out link.target)) links.Add(link);
                if (carLane || (em.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Twoway) == 0) continue;
                link.curve = MathUtils.Invert(link.curve);
                if (FindEnds(em, ends, laneData.m_EndNode, laneData.m_StartNode, out link.source, out link.target)) links.Add(link);
            }

            // Lanes that touch and were joined without a junction lane share one path node.
            for (int s = 0; s < ends.Count; s++)
            {
                if (!ends[s].isSource) continue;
                var sourceNode = JunctionNode(em, ends[s]);
                for (int t = 0; t < ends.Count; t++)
                {
                    // The two ends of one track that is driven both ways are no connection.
                    if (ends[t].isSource || ends[t].lane == ends[s].lane || !JunctionNode(em, ends[t]).EqualsIgnoreCurvePos(sourceNode)) continue;
                    var kinds = (ends[s].roadTypes & ends[t].roadTypes) != 0 ? ConnectorKinds.Road : ConnectorKinds.None;
                    if (tracks && (ends[s].trackTypes & ends[t].trackTypes) != 0) kinds |= ConnectorKinds.Track;
                    if (kinds != ConnectorKinds.None) links.Add(new LaneLink { source = s, target = t, kinds = kinds, direct = true });
                }
            }
        }

        /// <summary>Lists the connections raised islands close at the junction
        /// (<see cref="IslandClosure"/>), the way <see cref="CollectLinks"/> lists those that exist,
        /// each pair of lanes once.</summary>
        public static void CollectClosedByIsland(EntityManager em, Entity node, List<LaneEnd> ends, List<LaneLink> links)
        {
            links.Clear();
            if (!em.HasBuffer<IslandClosure>(node)) return;
            var closures = em.GetBuffer<IslandClosure>(node, isReadOnly: true);
            for (int i = 0; i < closures.Length; i++)
            {
                if (closures[i].isDriveway) continue;
                var link = new LaneLink
                {
                    curve = closures[i].curve,
                    kinds = (closures[i].roadTypes != RoadTypes.None ? ConnectorKinds.Road : ConnectorKinds.None) | (closures[i].track ? ConnectorKinds.Track : ConnectorKinds.None),
                };
                if (FindEnds(em, ends, closures[i].start, closures[i].end, out link.source, out link.target)) AddOnce(links, link);
                if (!closures[i].twoway) continue;
                link.curve = MathUtils.Invert(link.curve);
                if (FindEnds(em, ends, closures[i].end, closures[i].start, out link.source, out link.target)) AddOnce(links, link);
            }
        }

        private static void AddOnce(List<LaneLink> links, LaneLink link)
        {
            int known = links.FindIndex(other => other.source == link.source && other.target == link.target);
            if (known < 0)
            {
                links.Add(link);
                return;
            }
            link.kinds |= links[known].kinds;
            links[known] = link;
        }

        // The incoming and the outgoing lane that meet the junction at these path nodes.
        private static bool FindEnds(EntityManager em, List<LaneEnd> ends, Game.Pathfind.PathNode from, Game.Pathfind.PathNode to, out int source, out int target)
        {
            source = -1;
            target = -1;
            for (int i = 0; i < ends.Count; i++)
            {
                var junctionNode = JunctionNode(em, ends[i]);
                if (ends[i].isSource)
                {
                    if (source < 0 && junctionNode.EqualsIgnoreCurvePos(from)) source = i;
                }
                else if (target < 0 && junctionNode.EqualsIgnoreCurvePos(to)) target = i;
            }
            return source >= 0 && target >= 0;
        }

        // The path node of a lane on the junction's side: its end node when traffic flows into
        // the junction, its start node when traffic flows out. A track that is driven both ways
        // meets the junction with the same one either way.
        private static Game.Pathfind.PathNode JunctionNode(EntityManager em, in LaneEnd end)
        {
            var lane = em.GetComponentData<Lane>(end.lane);
            return end.laneEnd ? lane.m_EndNode : lane.m_StartNode;
        }

        public static bool HasConnectors(EntityManager em, Entity node)
            => em.HasBuffer<LaneConnector>(node) && em.GetBuffer<LaneConnector>(node, isReadOnly: true).Length > 0;

        /// <summary>Whether the source lane has at least one connector of these kinds, which
        /// means the player decides all of its connections of that kind.</summary>
        public static bool IsOverridden(EntityManager em, Entity node, in LaneEnd source, ConnectorKinds kinds = ConnectorKinds.Road)
        {
            if (!em.HasBuffer<LaneConnector>(node)) return false;
            var connectors = em.GetBuffer<LaneConnector>(node, isReadOnly: true);
            for (int i = 0; i < connectors.Length; i++)
            {
                if ((connectors[i].kind & kinds) != 0 && source.Is(connectors[i].sourceEdge, connectors[i].sourceLane)) return true;
            }
            return false;
        }

        /// <summary>Whether the player connected the two lanes for any of these kinds. Two tracks
        /// that are driven both ways are connected whichever way the connector was drawn.</summary>
        public static bool IsConnected(EntityManager em, Entity node, in LaneEnd source, in LaneEnd target, ConnectorKinds kinds = ConnectorKinds.Road)
        {
            if (!em.HasBuffer<LaneConnector>(node)) return false;
            var connectors = em.GetBuffer<LaneConnector>(node, isReadOnly: true);
            for (int i = 0; i < connectors.Length; i++)
            {
                if ((connectors[i].kind & kinds) != 0 && Joins(connectors[i], source, target)) return true;
            }
            return false;
        }

        private static bool Joins(in LaneConnector connector, in LaneEnd source, in LaneEnd target)
            => (source.Is(connector.sourceEdge, connector.sourceLane) && target.Is(connector.targetEdge, connector.targetLane))
               || (source.twoway && target.twoway
                   && target.Is(connector.sourceEdge, connector.sourceLane) && source.Is(connector.targetEdge, connector.targetLane));

        /// <summary>Adds a connector of each of these kinds from <paramref name="source"/> to
        /// <paramref name="target"/>, or removes what there is of them, and asks the game to
        /// rebuild the junction. Returns true when the connector exists afterwards.</summary>
        public static bool Toggle(EntityManager em, Entity node, in LaneEnd source, in LaneEnd target, ConnectorKinds kinds = ConnectorKinds.Road)
        {
            bool added = true;
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node);
                for (int i = connectors.Length - 1; i >= 0; i--)
                {
                    if ((connectors[i].kind & kinds) == 0 || !Joins(connectors[i], source, target)) continue;
                    connectors.RemoveAt(i);
                    added = false;
                }
            }
            if (added)
            {
                if ((kinds & ConnectorKinds.Road) != 0) Add(em, node, source, target, ConnectorKinds.Road);
                if ((kinds & ConnectorKinds.Track) != 0) Add(em, node, source, target, ConnectorKinds.Track);
            }
            else if (em.GetBuffer<LaneConnector>(node, isReadOnly: true).Length == 0)
            {
                em.RemoveComponent<LaneConnector>(node);
            }
            TrafficLightUtils.MarkJunctionUpdated(em, node);
            return added;
        }

        /// <summary>Adds the connector if it is not there in this very direction, and asks the
        /// game to rebuild the junction.</summary>
        public static void Connect(EntityManager em, Entity node, in LaneEnd source, in LaneEnd target, ConnectorKinds kind)
        {
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node, isReadOnly: true);
                for (int i = 0; i < connectors.Length; i++)
                {
                    if (connectors[i].kind == kind && source.Is(connectors[i].sourceEdge, connectors[i].sourceLane)
                        && target.Is(connectors[i].targetEdge, connectors[i].targetLane)) return;
                }
            }
            Add(em, node, source, target, kind);
            TrafficLightUtils.MarkJunctionUpdated(em, node);
        }

        /// <summary>Whether the incoming car lane has connectors to exactly
        /// <paramref name="targets"/>, which is what <see cref="SetLaneTargets"/> makes.</summary>
        public static bool HasLaneTargets(EntityManager em, Entity node, in LaneEnd source, List<LaneEnd> targets)
        {
            for (int t = 0; t < targets.Count; t++)
                if (!IsConnected(em, node, source, targets[t])) return false;
            if (!em.HasBuffer<LaneConnector>(node)) return true;
            var connectors = em.GetBuffer<LaneConnector>(node, isReadOnly: true);
            int count = 0;
            for (int i = 0; i < connectors.Length; i++)
                if (connectors[i].kind == ConnectorKinds.Road && source.Is(connectors[i].sourceEdge, connectors[i].sourceLane)) count++;
            return count == targets.Count;
        }

        /// <summary>Gives one incoming car lane connectors to exactly <paramref name="targets"/>,
        /// keeping those it already has among them; an empty list removes its connectors, so
        /// the lane gets the game's connections back. Other lanes keep theirs. Asks the game to
        /// rebuild the junction when anything changed, and returns whether it did.</summary>
        public static bool SetLaneTargets(EntityManager em, Entity node, in LaneEnd source, List<LaneEnd> targets)
        {
            bool changed = false;
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node);
                for (int i = connectors.Length - 1; i >= 0; i--)
                {
                    if (connectors[i].kind != ConnectorKinds.Road || !source.Is(connectors[i].sourceEdge, connectors[i].sourceLane)) continue;
                    bool wanted = false;
                    for (int t = 0; t < targets.Count && !wanted; t++)
                        wanted = targets[t].Is(connectors[i].targetEdge, connectors[i].targetLane);
                    if (wanted) continue;
                    connectors.RemoveAt(i);
                    changed = true;
                }
            }
            for (int t = 0; t < targets.Count; t++)
            {
                if (IsConnected(em, node, source, targets[t])) continue;
                Add(em, node, source, targets[t], ConnectorKinds.Road);
                changed = true;
            }
            if (em.HasBuffer<LaneConnector>(node) && em.GetBuffer<LaneConnector>(node, isReadOnly: true).Length == 0)
                em.RemoveComponent<LaneConnector>(node);
            if (changed) TrafficLightUtils.MarkJunctionUpdated(em, node);
            return changed;
        }

        private static void Add(EntityManager em, Entity node, in LaneEnd source, in LaneEnd target, ConnectorKinds kind)
        {
            var connector = new LaneConnector
            {
                sourceEdge = source.edge,
                targetEdge = target.edge,
                sourceLane = source.laneIndex,
                targetLane = target.laneIndex,
                sourceSignature = Signature(em, source.edge, kind),
                targetSignature = Signature(em, target.edge, kind),
                kind = kind,
            };
            // AddBuffer moves the node to another chunk, so the buffer is fetched after it.
            if (!em.HasBuffer<LaneConnector>(node)) em.AddBuffer<LaneConnector>(node);
            em.GetBuffer<LaneConnector>(node).Add(connector);
        }

        /// <summary>Removes every connector of the junction, which puts all of its lanes back
        /// to the game's connections. Returns how many were removed.</summary>
        public static int Reset(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<LaneConnector>(node)) return 0;
            int count = em.GetBuffer<LaneConnector>(node, isReadOnly: true).Length;
            em.RemoveComponent<LaneConnector>(node);
            TrafficLightUtils.MarkJunctionUpdated(em, node);
            return count;
        }

        /// <summary>Which approaches <see cref="StayInLane"/> works on.</summary>
        public enum StayInLaneMode
        {
            /// <summary>Every approach that has a road straight ahead.</summary>
            Both = 0,
            /// <summary>Only traffic driving along its road's own direction.</summary>
            Forward = 1,
            /// <summary>Only traffic driving against its road's own direction.</summary>
            Backward = 2,
            /// <summary>No connectors: the junction goes back to the game's connections.</summary>
            None = 3,
        }

        /// <summary>
        /// Replaces the junction's connectors with "stay in lane": each lane of an approach is
        /// tied to the lane straight ahead of it on the road opposite, so nobody changes lanes
        /// inside the junction. Lanes are paired from the median outwards; when the two roads
        /// have different lane counts, the spare lanes on the kerb side merge into, or split
        /// from, the kerb-most paired lane, so no lane is left without a way on.
        ///
        /// Approaches with no road straight ahead (the stem of a T-junction) get no connectors.
        /// Tracks among <paramref name="ends"/> are paired in the same way, each kind of track by
        /// itself and only where the game can lay the connection; on a lane that cars and trams
        /// share both are. Returns how many connectors were written.
        /// </summary>
        public static int StayInLane(EntityManager em, Entity node, List<LaneEnd> ends, StayInLaneMode mode, bool leftHandTraffic)
        {
            if (em.HasBuffer<LaneConnector>(node)) em.RemoveComponent<LaneConnector>(node);

            int written = StayInLane(em, node, ends.FindAll(end => end.roadTypes != RoadTypes.None), ConnectorKinds.Road, mode, leftHandTraffic);
            foreach (TrackTypes type in TrackConnectorUtils.Types)
                written += StayInLane(em, node, ends.FindAll(end => (end.trackTypes & type) != 0), ConnectorKinds.Track, mode, leftHandTraffic);
            TrafficLightUtils.MarkJunctionUpdated(em, node);
            return written;
        }

        // For lanes of one kind.
        private static int StayInLane(EntityManager em, Entity node, List<LaneEnd> ends, ConnectorKinds kind, StayInLaneMode mode, bool leftHandTraffic)
        {
            var pairs = new List<(LaneEnd source, LaneEnd target)>();
            StayInLanePairs(em, ends, kind, mode, leftHandTraffic, pairs);
            for (int i = 0; i < pairs.Count; i++) Add(em, node, pairs[i].source, pairs[i].target, kind);
            return pairs.Count;
        }

        /// <summary>The connections "stay in lane" makes between these lane ends, for connectors of
        /// one kind (see the other StayInLane). Writes nothing on the junction.</summary>
        public static void StayInLanePairs(EntityManager em, List<LaneEnd> ends, ConnectorKinds kind, StayInLaneMode mode, bool leftHandTraffic,
            List<(LaneEnd source, LaneEnd target)> pairs)
        {
            pairs.Clear();
            if (mode != StayInLaneMode.None)
            {
                // Approaches: the source lanes of one road end.
                var done = new HashSet<(Entity, bool)>();
                var sources = new List<LaneEnd>();
                var targets = new List<LaneEnd>();
                for (int i = 0; i < ends.Count; i++)
                {
                    if (!ends[i].isSource || !done.Add((ends[i].edge, ends[i].edgeEnd))) continue;
                    if (mode == StayInLaneMode.Forward && !ends[i].edgeEnd) continue;
                    if (mode == StayInLaneMode.Backward && ends[i].edgeEnd) continue;

                    sources.Clear();
                    float3 heading = float3.zero;
                    for (int j = 0; j < ends.Count; j++)
                    {
                        if (ends[j].isSource && ends[j].edge == ends[i].edge && ends[j].edgeEnd == ends[i].edgeEnd)
                        {
                            sources.Add(ends[j]);
                            heading += ends[j].direction;
                        }
                    }
                    heading = math.normalizesafe(heading, ends[i].direction);

                    if (!FindRoadAhead(ends, ends[i], heading, targets)) continue;

                    // Left to right as the driver sees it.
                    float2 right = new float2(heading.z, -heading.x);
                    float2 origin = sources[0].position.xz;
                    sources.Sort((a, b) => math.dot(a.position.xz - origin, right).CompareTo(math.dot(b.position.xz - origin, right)));
                    targets.Sort((a, b) => math.dot(a.position.xz - origin, right).CompareTo(math.dot(b.position.xz - origin, right)));
                    // The median is on the driver's left in right-hand traffic.
                    if (leftHandTraffic)
                    {
                        sources.Reverse();
                        targets.Reverse();
                    }

                    int paired = math.min(sources.Count, targets.Count);
                    for (int k = 0; k < math.max(sources.Count, targets.Count); k++)
                    {
                        var source = sources[math.min(k, sources.Count - 1)];
                        var target = targets[math.min(k, targets.Count - 1)];
                        if (kind == ConnectorKinds.Track ? !TrackConnectorUtils.CanLead(em, ends, source, target)
                            : k >= paired && (source.roadTypes & target.roadTypes) == 0) continue;
                        pairs.Add((source, target));
                    }
                }
            }
        }

        // The road an approach continues on: the one whose outgoing lanes point most nearly
        // the way the approach is heading. With a single other road (a bend, or a point where
        // the road changes) that road is it whatever the angle; at a real junction it has to
        // be within 45 degrees of straight on.
        private static bool FindRoadAhead(List<LaneEnd> ends, in LaneEnd approach, float3 heading, List<LaneEnd> targets)
        {
            targets.Clear();
            Entity best = Entity.Null;
            bool bestEdgeEnd = false;
            float bestDot = float.MinValue;
            int otherRoads = 0;
            var seen = new HashSet<(Entity, bool)>();
            for (int i = 0; i < ends.Count; i++)
            {
                if (ends[i].isSource) continue;
                if (ends[i].edge == approach.edge && ends[i].edgeEnd == approach.edgeEnd) continue;
                if (!seen.Add((ends[i].edge, ends[i].edgeEnd))) continue;
                otherRoads++;

                float3 sum = float3.zero;
                for (int j = 0; j < ends.Count; j++)
                {
                    if (!ends[j].isSource && ends[j].edge == ends[i].edge && ends[j].edgeEnd == ends[i].edgeEnd)
                        sum += ends[j].direction;
                }
                float dot = math.dot(heading.xz, math.normalizesafe(sum).xz);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = ends[i].edge;
                    bestEdgeEnd = ends[i].edgeEnd;
                }
            }
            if (best == Entity.Null) return false;
            if (otherRoads > 1 && bestDot < 0.7071f) return false;

            for (int i = 0; i < ends.Count; i++)
            {
                if (!ends[i].isSource && ends[i].edge == best && ends[i].edgeEnd == bestEdgeEnd) targets.Add(ends[i]);
            }
            return targets.Count > 0;
        }

        /// <summary>Removes the junction's connectors, lane arrows, priority signs and junction
        /// rules that no longer point at the road or lane they were made for: the road is gone or no longer meets this node, its lane
        /// layout changed, or the node became a roundabout. Returns how many were removed.</summary>
        public static int RemoveStale(EntityManager em, Entity node)
        {
            int removed = 0;
            bool roundabout = em.HasComponent<Roundabout>(node);
            if (em.HasBuffer<LaneConnector>(node))
            {
                var connectors = em.GetBuffer<LaneConnector>(node);
                for (int i = connectors.Length - 1; i >= 0; i--)
                {
                    var connector = connectors[i];
                    if (roundabout
                        || !EdgeStillFits(em, node, connector.sourceEdge, connector.sourceSignature, connector.kind)
                        || !EdgeStillFits(em, node, connector.targetEdge, connector.targetSignature, connector.kind))
                    {
                        connectors.RemoveAt(i);
                        removed++;
                        DroppedSettings.Add(DroppedKind.LaneConnector);
                    }
                }
                if (connectors.Length == 0) em.RemoveComponent<LaneConnector>(node);
            }
            if (em.HasBuffer<LaneArrow>(node))
            {
                var arrows = em.GetBuffer<LaneArrow>(node);
                for (int i = arrows.Length - 1; i >= 0; i--)
                {
                    if (roundabout || !EdgeStillFits(em, node, arrows[i].edge, arrows[i].signature))
                    {
                        arrows.RemoveAt(i);
                        removed++;
                        DroppedSettings.Add(DroppedKind.LaneArrow);
                    }
                }
                if (arrows.Length == 0) em.RemoveComponent<LaneArrow>(node);
            }
            return removed + RemoveEntryRules(em, node, edge => roundabout || !EdgeMeetsNode(em, node, edge));
        }

        /// <summary>Removes the priority signs and junction rules of the roads for which
        /// <paramref name="isGone"/> holds, and counts them for the notice. Both are for the traffic a
        /// road brings into the junction. Returns how many were removed.</summary>
        public static int RemoveEntryRules(EntityManager em, Entity node, Func<Entity, bool> isGone)
        {
            int removed = 0;
            if (em.HasBuffer<PrioritySign>(node))
            {
                var signs = em.GetBuffer<PrioritySign>(node);
                for (int i = signs.Length - 1; i >= 0; i--)
                {
                    if (isGone(signs[i].edge))
                    {
                        signs.RemoveAt(i);
                        removed++;
                        DroppedSettings.Add(DroppedKind.PrioritySign);
                    }
                }
                if (signs.Length == 0) em.RemoveComponent<PrioritySign>(node);
            }
            if (em.HasBuffer<JunctionRule>(node))
            {
                var rules = em.GetBuffer<JunctionRule>(node);
                for (int i = rules.Length - 1; i >= 0; i--)
                {
                    if (isGone(rules[i].edge))
                    {
                        bool own = JunctionRuleUtils.OwnOf(em, node, rules[i].flags) != JunctionRuleFlags.None;
                        rules.RemoveAt(i);
                        removed++;
                        if (own) DroppedSettings.Add(DroppedKind.JunctionRule);
                    }
                }
                if (rules.Length == 0) em.RemoveComponent<JunctionRule>(node);
            }
            return removed;
        }

        /// <summary>Whether the road exists, is not being deleted and starts or ends at the
        /// junction.</summary>
        public static bool EdgeMeetsNode(EntityManager em, Entity node, Entity edge)
        {
            if (edge == Entity.Null || !em.Exists(edge) || em.HasComponent<Deleted>(edge) || !em.HasComponent<Edge>(edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            return ends.m_Start == node || ends.m_End == node;
        }

        private static bool EdgeStillFits(EntityManager em, Entity node, Entity edge, uint signature, ConnectorKinds kind = ConnectorKinds.Road)
            => EdgeMeetsNode(em, node, edge) && Signature(em, edge, kind) == signature;
    }
}
