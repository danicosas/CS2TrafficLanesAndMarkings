using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Localization;
using TrafficLanesMarkings.Systems.Topology;
using CarLane = Game.Net.CarLane;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using ParkingLane = Game.Net.ParkingLane;
using SecondaryLane = Game.Net.SecondaryLane;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// What the raised islands on a junction or road do to its lanes, worked out from the drawings as
    /// they are in the buffers now, before anything is built: which ways through a junction they close
    /// (the lane system then does, CustomLaneSystem.Islands.cs, with the same test), which lanes that
    /// leaves without a way on, and whether one lies on a lane of a road, which nothing can close.
    /// The same for a junction that was built again, in IslandLanes.Built.cs. Main thread.
    /// </summary>
    public static partial class IslandLanes
    {
        /// <summary>Everything that can drive on a lane: RoadTypes, and above them a track.</summary>
        private const int kTrack = 1 << 8;

        /// <summary>A lane inside a junction, or one an island keeps out of it; or the way from a
        /// driveway over such a lane to where that leads, or to a driveway from where it
        /// begins.</summary>
        private struct Way
        {
            public PathNode start;
            public PathNode end;
            public Bezier4x3 curve;
            public float width;
            public int traffic;
            public bool twoway;
            /// <summary>The game joins no driveway to it.</summary>
            public bool isUnsafe;
            /// <summary>It ends at a driveway, which is no way on for a lane.</summary>
            public bool toDriveway;
            /// <summary>The way out of a driveway or to one; its curve is the driveway's.</summary>
            public bool isDriveway;
            /// <summary>The lane inside the junction it is, or takes, among those of
            /// <see cref="CollectWays"/>; -1 for none.</summary>
            public int index;
            /// <summary>An island keeps the lane out of the junction.</summary>
            public bool isClosed;
            /// <summary>It was open and is closed by what is being judged.</summary>
            public bool closes;
            /// <summary>It is open only because it is kept open (<see cref="IslandOpenWay"/>).</summary>
            public bool isKept;
        }

        /// <summary>A short lane between a driveway at the junction and a lane inside it.</summary>
        private struct Driveway
        {
            /// <summary>Its end at the driveway, and the other one, a place on the lane it
            /// joins.</summary>
            public PathNode place;
            public PathNode joint;
            /// <summary>The lane it joins among the ways, or -1 when the game made none of it: two roads
            /// touch there.</summary>
            public int way;
            /// <summary>Vehicles come out of the driveway on it; otherwise they go in.</summary>
            public bool isSource;
            public Bezier4x3 curve;
            public float width;
            public int traffic;
            /// <summary>No lane is joined to it: islands lie before all of them.</summary>
            public bool isCut;
        }

        /// <summary>What a change to the drawings of a junction or road does.</summary>
        public sealed class Effect
        {
            /// <summary>A lane of a road an island would lie on, or Entity.Null.</summary>
            public Entity roadLane;
            /// <summary>The ways that were open and are closed, each from and to a path node.</summary>
            public readonly List<(PathNode from, PathNode to)> closed = new List<(PathNode, PathNode)>();
            /// <summary>The lanes that lead into the junction and had a way on.</summary>
            public readonly List<PathNode> deadEnds = new List<PathNode>();
            /// <summary>Those of them that had one that is not kept open already.</summary>
            public readonly List<PathNode> newDeadEnds = new List<PathNode>();
            /// <summary>The ways that have to stay open for every lane to have a way on.</summary>
            public readonly List<IslandOpenWay> keepOpen = new List<IslandOpenWay>();
            /// <summary>Everything the islands close now, for the next comparison
            /// (<see cref="JudgeBuilt"/>).</summary>
            public readonly List<ClosedWay> known = new List<ClosedWay>();
        }

        public static bool HasIslands(EntityManager em, Entity owner)
        {
            if (!em.HasBuffer<MarkingArea>(owner)) return false;
            var areas = em.GetBuffer<MarkingArea>(owner, isReadOnly: true);
            for (int i = 0; i < areas.Length; i++)
                if (areas[i].IsIsland) return true;
            return false;
        }

        /// <summary>The outlines of the islands as they are drawn now. One that cannot be worked out,
        /// because a corner is gone, has the outline it had last, as on the road.</summary>
        public static List<NativeArray<float3>> Outlines(EntityManager em, Entity owner)
        {
            var outlines = new List<NativeArray<float3>>();
            if (!HasIslands(em, owner)) return outlines;
            int count = em.GetBuffer<MarkingArea>(owner, isReadOnly: true).Length;
            for (int a = 0; a < count; a++)
            {
                if (em.GetBuffer<MarkingArea>(owner, isReadOnly: true)[a].IsIsland && TryGetOutline(em, owner, a, out var outline)) outlines.Add(outline);
            }
            return outlines;
        }

        private static bool TryGetOutline(EntityManager em, Entity owner, int areaIndex, out NativeArray<float3> outline)
        {
            outline = default;
            var area = em.GetBuffer<MarkingArea>(owner, isReadOnly: true)[areaIndex];
            if (em.HasBuffer<MarkingAreaVertex>(owner))
            {
                var lines = em.HasBuffer<MarkingLine>(owner) ? em.GetBuffer<MarkingLine>(owner, isReadOnly: true).AsNativeArray().ToArray() : new MarkingLine[0];
                List<float3> ring = MarkingAreaTopologySystem.ResolveOutline(area, em.GetBuffer<MarkingAreaVertex>(owner, isReadOnly: true),
                    MarkingEndpointExtractor.Extract(em, owner), MarkingEndpointExtractor.ExtractCornerAnchors(em, owner), lines);
                if (ring != null && ring.Count >= 3)
                {
                    outline = new NativeArray<float3>(ring.ToArray(), Allocator.Temp);
                    return true;
                }
            }
            if (!em.HasBuffer<MarkingAreaPiece>(owner) || !em.HasBuffer<MarkingAreaPieceVertex>(owner)) return false;
            var pieces = em.GetBuffer<MarkingAreaPiece>(owner, isReadOnly: true);
            var vertices = em.GetBuffer<MarkingAreaPieceVertex>(owner, isReadOnly: true);
            for (int p = 0; p < pieces.Length; p++)
            {
                if (pieces[p].areaIndex != areaIndex || pieces[p].vertexCount < 3 || pieces[p].firstVertex < 0 || pieces[p].firstVertex + pieces[p].vertexCount > vertices.Length) continue;
                outline = new NativeArray<float3>(pieces[p].vertexCount, Allocator.Temp);
                for (int v = 0; v < outline.Length; v++) outline[v] = vertices[pieces[p].firstVertex + v].position;
                return true;
            }
            return false;
        }

        private static bool CrossesAny(Bezier4x3 curve, float width, List<NativeArray<float3>> outlines)
        {
            for (int i = 0; i < outlines.Count; i++)
                if (IslandGeometry.CrossesLane(curve, width, outlines[i])) return true;
            return false;
        }

        private static bool CoversAny(Bezier4x3 curve, float reach, List<NativeArray<float3>> outlines)
        {
            for (int i = 0; i < outlines.Count; i++)
                if (IslandGeometry.Crosses(curve, outlines[i], reach)) return true;
            return false;
        }

        /// <summary>What the islands do that they did not do with the outlines
        /// <paramref name="before"/>.</summary>
        public static Effect Judge(EntityManager em, Entity owner, List<NativeArray<float3>> before)
        {
            var effect = new Effect();
            var now = Outlines(em, owner);
            if (now.Count == 0) return effect;
            effect.roadLane = FindRoadLane(em, owner, before, now);
            if (!em.HasComponent<Node>(owner)) return effect;

            var driveways = new List<Driveway>();
            var ways = CollectWays(em, owner, driveways);
            var kept = OpenWays(em, owner);
            var wasOpen = new List<Way>();
            var isOpen = new List<Way>();
            var was = new bool[ways.Count];
            var still = new bool[ways.Count];
            for (int i = 0; i < ways.Count; i++)
            {
                Way way = ways[i];
                was[i] = !CrossesAny(way.curve, way.width, before);
                still[i] = !CrossesAny(way.curve, way.width, now);
                // A way that is kept open over an island stays so.
                if (!was[i] && StaysOpen(kept, way)) was[i] = still[i] = way.isKept = true;
                way.closes = was[i] && !still[i];
                ways[i] = way;
                if (was[i]) wasOpen.Add(way);
                if (still[i]) isOpen.Add(way);
                if (way.closes) AddClosed(effect.closed, way);
            }
            var lanes = new List<Way>(isOpen);
            for (int i = 0; i < driveways.Count; i++)
            {
                Driveway driveway = driveways[i];
                if (driveway.isCut) continue;
                int joined = driveway.way;
                Way through = joined >= 0 ? Through(driveway, ways[joined]) : Through(driveway);
                through.isKept = StaysOpen(kept, through);
                if ((!through.isKept && CrossesAny(driveway.curve, driveway.width, before)) || (joined >= 0 && !was[joined])) continue;
                if ((through.isKept || !CrossesAny(driveway.curve, driveway.width, now)) && (joined < 0 || still[joined]))
                {
                    wasOpen.Add(through);
                    isOpen.Add(through);
                    continue;
                }
                // The game joins the driveway to other lanes then, if there are any.
                int first = isOpen.Count;
                JoinAgain(em, owner, driveway, lanes, now, isOpen);
                through.closes = Left(driveway, through, isOpen, first) != 0;
                wasOpen.Add(through);
                if (through.closes) AddClosed(effect.closed, through);
            }
            AddKnown(em, owner, ways, still, driveways, now, kept, effect.known);
            if (effect.closed.Count > 0) CheckWaysOn(owner, wasOpen, isOpen, ways, effect);
            return effect;
        }

        /// <summary>Finds the lanes that lost their last way on, and what would have to stay open for
        /// them.</summary>
        private static void CheckWaysOn(Entity node, List<Way> wasOpen, List<Way> isOpen, List<Way> ways, Effect effect)
        {
            for (int i = 0; i < wasOpen.Count; i++)
            {
                CheckWayOn(node, wasOpen[i].start, wasOpen, isOpen, ways, effect);
                if (wasOpen[i].twoway) CheckWayOn(node, wasOpen[i].end, wasOpen, isOpen, ways, effect);
            }
        }

        /// <summary>The traffic between a driveway and the road this way leads to, or comes from, that
        /// the ways from <paramref name="first"/> on do not carry.</summary>
        private static int Left(Driveway driveway, Way through, List<Way> isOpen, int first)
        {
            int left = through.traffic;
            for (int i = first; i < isOpen.Count; i++)
                if (FarEnd(driveway, isOpen[i]).OwnerEquals(FarEnd(driveway, through))) left &= ~isOpen[i].traffic;
            return left;
        }

        private static void AddClosed(List<(PathNode from, PathNode to)> closed, Way way)
        {
            if (!closed.Exists(known => known.from.EqualsIgnoreCurvePos(way.start) && known.to.EqualsIgnoreCurvePos(way.end))) closed.Add((way.start, way.end));
        }

        // ----- driveways at a junction ---------------------------------------------------

        private static PathNode FarEnd(Driveway driveway, Way way) => driveway.isSource ? way.end : way.start;

        /// <summary>The way a driveway has over this lane.</summary>
        private static Way Through(Driveway driveway, Way lane)
            => Through(driveway, FarEnd(driveway, lane), driveway.traffic & lane.traffic, lane.index);

        private static Way Through(Driveway driveway) => Through(driveway, driveway.joint, driveway.traffic, -1);

        private static Way Through(Driveway driveway, PathNode farEnd, int traffic, int index) => new Way
        {
            start = driveway.isSource ? driveway.place : farEnd,
            end = driveway.isSource ? farEnd : driveway.place,
            traffic = traffic,
            toDriveway = !driveway.isSource,
            curve = driveway.curve,
            isDriveway = true,
            index = index,
        };

        /// <summary>Whether the game can join the driveway to the lane.</summary>
        private static bool Suits(Driveway driveway, Way lane) => !lane.isUnsafe && (lane.traffic & driveway.traffic) != 0;

        private static float3 PlaceOf(Driveway driveway) => driveway.isSource ? driveway.curve.a : driveway.curve.d;

        /// <summary>The way the driveway points, into the junction.</summary>
        private static float3 AheadOf(Driveway driveway)
        {
            float3 ahead = driveway.isSource ? MathUtils.StartTangent(driveway.curve) : -MathUtils.EndTangent(driveway.curve);
            return ahead / math.max(math.length(ahead.xz), 1e-4f);
        }

        /// <summary>Adds the ways a driveway gets when the junction has these lanes: it is joined to
        /// the nearest ones that no island lies before (TlmSideOnIsland in CustomLaneSystem.Islands.cs),
        /// at a junction for each road, elsewhere along one carriageway, and on a roundabout where the
        /// nearest lane comes from, or leads to (LaneSystem.CreateNodeConnectionLanes).</summary>
        private static void JoinAgain(EntityManager em, Entity node, Driveway driveway, List<Way> lanes, List<NativeArray<float3>> outlines, List<Way> into)
        {
            float3 place = PlaceOf(driveway);
            float3 ahead = AheadOf(driveway);

            var near = new List<int>();
            int nearest = -1;
            float distance = float.MaxValue;
            for (int i = 0; i < lanes.Count; i++)
            {
                if (!Suits(driveway, lanes[i])) continue;
                float away = DrivewayCurve.Distance(lanes[i].curve, place, ahead, out float at);
                if (CrossesAny(DrivewayCurve.Join(lanes[i].curve, at, place, ahead, driveway.isSource), driveway.width, outlines)) continue;
                near.Add(i);
                if (away >= distance) continue;
                distance = away;
                nearest = i;
            }
            if (nearest < 0) return;

            bool roundabout = em.HasComponent<Roundabout>(node);
            bool intersection = (JunctionRuleUtils.NodeFlags(em, node) & CompositionFlags.General.Intersection) != 0;
            Way first = lanes[nearest];
            for (int i = 0; i < near.Count; i++)
            {
                Way lane = lanes[near[i]];
                bool joined;
                if (roundabout)
                {
                    PathNode from = driveway.isSource ? first.start : first.end;
                    joined = near[i] == nearest || (from.GetOwnerIndex() != node.Index && from.OwnerEquals(driveway.isSource ? lane.start : lane.end));
                }
                else joined = intersection || (lane.start.OwnerEquals(first.start) && lane.end.OwnerEquals(first.end));
                if (joined) into.Add(Through(driveway, lane));
            }
        }

        // ----- lanes without a way on ------------------------------------------------------

        /// <summary>Adds a lane that leads into the junction if something that drives there had a way
        /// out of the junction and has none any more.</summary>
        private static void CheckWayOn(Entity node, PathNode from, List<Way> before, List<Way> now, List<Way> ways, Effect effect)
        {
            if (from.GetOwnerIndex() == node.Index || effect.deadEnds.Exists(known => known.EqualsIgnoreCurvePos(from))) return;
            int traffic = 0;
            for (int i = 0; i < before.Count; i++)
                if (before[i].start.EqualsIgnoreCurvePos(from) || (before[i].twoway && before[i].end.EqualsIgnoreCurvePos(from))) traffic |= before[i].traffic;
            bool isDeadEnd = false, isNew = false;
            for (int kind = 1; kind <= kTrack; kind <<= 1)
            {
                if ((traffic & kind) == 0 || !LeadsOut(node, from, kind, before) || LeadsOut(node, from, kind, now)) continue;
                isDeadEnd = true;
                isNew |= KeepWaysOn(node, from, kind, before, ways, effect.keepOpen);
            }
            if (isDeadEnd) effect.deadEnds.Add(from);
            if (isNew) effect.newDeadEnds.Add(from);
        }

        /// <summary>Whether the lanes lead this kind of traffic from a place to a road, over as many of
        /// them as it takes: a roundabout's ring is made of short ones.</summary>
        private static bool LeadsOut(Entity node, PathNode from, int kind, List<Way> ways)
        {
            var reached = new List<PathNode> { from };
            for (int r = 0; r < reached.Count; r++)
            {
                for (int i = 0; i < ways.Count; i++)
                {
                    if (!TryGo(ways[i], reached[r], kind, out PathNode next)) continue;
                    if (next.GetOwnerIndex() != node.Index) return true;
                    if (!reached.Exists(known => known.EqualsIgnoreCurvePos(next))) reached.Add(next);
                }
            }
            return false;
        }

        /// <summary>Where a way leads this kind of traffic from a place; false when it does not begin
        /// there or ends at a driveway.</summary>
        private static bool TryGo(Way way, PathNode at, int kind, out PathNode next)
        {
            next = default;
            if ((way.traffic & kind) == 0 || way.toDriveway) return false;
            if (way.start.EqualsIgnoreCurvePos(at)) next = way.end;
            else if (way.twoway && way.end.EqualsIgnoreCurvePos(at)) next = way.start;
            else return false;
            return true;
        }

        /// <summary>Lists the closed ones among the ways that led this kind of traffic on from a place.
        /// False when all of them are kept open already.</summary>
        private static bool KeepWaysOn(Entity node, PathNode from, int kind, List<Way> before, List<Way> ways, List<IslandOpenWay> into)
        {
            bool isNew = false;
            var reached = new List<PathNode> { from };
            for (int r = 0; r < reached.Count; r++)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    Way way = before[i];
                    if (!TryGo(way, reached[r], kind, out PathNode next)) continue;
                    if (way.closes)
                    {
                        isNew |= !way.isKept;
                        AddOpen(into, way);
                        // The lane a driveway is joined to, when that is closed too.
                        if (way.isDriveway && way.index >= 0 && ways[way.index].closes) AddOpen(into, ways[way.index]);
                    }
                    if (next.GetOwnerIndex() == node.Index && !reached.Exists(known => known.EqualsIgnoreCurvePos(next))) reached.Add(next);
                }
            }
            return isNew;
        }

        /// <summary>The junction's lanes, and those its islands keep out of it now. Those to and from
        /// driveways go into a list of their own.</summary>
        private static List<Way> CollectWays(EntityManager em, Entity node, List<Driveway> driveways)
        {
            var ways = new List<Way>();
            // By way: what the driveways join to.
            var middles = new List<PathNode>();
            if (em.HasBuffer<SubLane>(node))
            {
                var lanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity lane = lanes[i].m_SubLane;
                    int traffic = TrafficOf(em, lane);
                    if (traffic == 0 || !em.HasComponent<Curve>(lane) || em.HasComponent<EmergencyLane>(lane)) continue;
                    var data = em.GetComponentData<Lane>(lane);
                    CarLaneFlags flags = em.HasComponent<CarLane>(lane) ? em.GetComponentData<CarLane>(lane).m_Flags : 0;
                    if ((flags & CarLaneFlags.SideConnection) != 0)
                    {
                        bool isSource = data.m_StartNode.GetOwnerIndex() != node.Index;
                        driveways.Add(new Driveway
                        {
                            place = isSource ? data.m_StartNode : data.m_EndNode,
                            joint = isSource ? data.m_EndNode : data.m_StartNode,
                            isSource = isSource,
                            curve = em.GetComponentData<Curve>(lane).m_Bezier,
                            width = WidthOf(em, lane),
                            traffic = traffic,
                        });
                        continue;
                    }
                    middles.Add(data.m_MiddleNode);
                    ways.Add(new Way
                    {
                        index = ways.Count,
                        start = data.m_StartNode,
                        end = data.m_EndNode,
                        curve = em.GetComponentData<Curve>(lane).m_Bezier,
                        width = WidthOf(em, lane),
                        traffic = traffic,
                        twoway = !em.HasComponent<CarLane>(lane) && (em.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Twoway) != 0,
                        isUnsafe = (flags & CarLaneFlags.Unsafe) != 0,
                    });
                }
            }
            for (int i = 0; i < driveways.Count; i++)
            {
                Driveway driveway = driveways[i];
                driveway.way = middles.FindIndex(middle => middle.EqualsIgnoreCurvePos(driveway.joint));
                driveways[i] = driveway;
            }
            if (em.HasBuffer<IslandClosure>(node))
            {
                var closures = em.GetBuffer<IslandClosure>(node, isReadOnly: true);
                for (int i = 0; i < closures.Length; i++)
                {
                    IslandClosure closure = closures[i];
                    int traffic = (int)closure.roadTypes | (closure.track ? kTrack : 0);
                    if (closure.isDriveway)
                    {
                        if (!driveways.Exists(other => other.isSource == closure.isSource && other.place.EqualsIgnoreCurvePos(closure.start)))
                            driveways.Add(new Driveway { place = closure.start, isSource = closure.isSource, curve = closure.curve, width = closure.width, traffic = traffic, way = -1, isCut = true });
                        continue;
                    }
                    ways.Add(new Way
                    {
                        index = ways.Count,
                        start = closure.start,
                        end = closure.end,
                        curve = closure.curve,
                        width = closure.width,
                        traffic = traffic,
                        twoway = closure.twoway,
                        isUnsafe = closure.isUnsafe,
                        isClosed = true,
                    });
                }
            }
            return ways;
        }

        /// <summary>What drives on the lane; 0 for one that is not for vehicles, for the lane routes are
        /// planned on and for one the game is replacing.</summary>
        private static int TrafficOf(EntityManager em, Entity lane)
        {
            if (!em.HasComponent<Lane>(lane) || em.HasComponent<MasterLane>(lane) || em.HasComponent<SecondaryLane>(lane) || em.HasComponent<Deleted>(lane)) return 0;
            int traffic = em.HasComponent<TrackLane>(lane) ? kTrack : 0;
            if (!em.HasComponent<CarLane>(lane) || !em.HasComponent<PrefabRef>(lane)) return traffic;
            Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
            return traffic | (em.HasComponent<CarLaneData>(prefab) ? (int)em.GetComponentData<CarLaneData>(prefab).m_RoadTypes : 0);
        }

        private static float WidthOf(EntityManager em, Entity lane)
        {
            Entity prefab = em.HasComponent<PrefabRef>(lane) ? em.GetComponentData<PrefabRef>(lane).m_Prefab : Entity.Null;
            return em.HasComponent<NetLaneData>(prefab) ? em.GetComponentData<NetLaneData>(prefab).m_Width : 0f;
        }

        // ----- lanes of roads ----------------------------------------------------------

        /// <summary>A lane of the road, or of a road at the junction, that an island lies on now and did
        /// not with the outlines <paramref name="before"/>: a lane that is driven on, a track, a place to
        /// park or the way to a driveway.</summary>
        private static Entity FindRoadLane(EntityManager em, Entity owner, List<NativeArray<float3>> before, List<NativeArray<float3>> now)
        {
            if (!em.HasComponent<Node>(owner)) return FindRoadLane(em, owner, Entity.Null, before, now);
            if (!em.HasBuffer<ConnectedEdge>(owner)) return Entity.Null;
            var edges = em.GetBuffer<ConnectedEdge>(owner, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (!LaneConnectorUtils.EdgeMeetsNode(em, owner, edges[i].m_Edge)) continue;
                Entity lane = FindRoadLane(em, edges[i].m_Edge, owner, before, now);
                if (lane != Entity.Null) return lane;
            }
            return Entity.Null;
        }

        private static Entity FindRoadLane(EntityManager em, Entity edge, Entity node, List<NativeArray<float3>> before, List<NativeArray<float3>> now)
        {
            if (!em.HasBuffer<SubLane>(edge)) return Entity.Null;
            float end = node != Entity.Null && em.GetComponentData<Edge>(edge).m_Start == node ? 0f : 1f;
            var lanes = em.GetBuffer<SubLane>(edge, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!em.HasComponent<Curve>(lane) || (TrafficOf(em, lane) == 0 && !IsParking(em, lane))) continue;
                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                float width = WidthOf(em, lane);
                if (!em.HasComponent<EdgeLane>(lane))
                {
                    // A short lane across the road, between one along it and a driveway.
                    if (CrossesAny(curve, width, now) && !CrossesAny(curve, width, before)) return lane;
                    continue;
                }
                float reach = IslandGeometry.LaneReach(width);
                bool2 touches = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta == end;
                if (node != Entity.Null && math.any(touches))
                {
                    // The lane ends where the junction begins, and so can an island of the junction.
                    float cut = (reach + IslandGeometry.kLaneEdgeM) / math.max(MathUtils.Length(curve), 0.01f);
                    if (cut >= 0.5f) continue;
                    curve = MathUtils.Cut(curve, new float2(touches.x ? cut : 0f, touches.y ? 1f - cut : 1f));
                }
                if (CoversAny(curve, reach, now) && !CoversAny(curve, reach, before)) return lane;
            }
            return Entity.Null;
        }

        private static bool IsParking(EntityManager em, Entity lane)
            => em.HasComponent<ParkingLane>(lane) && !em.HasComponent<Deleted>(lane)
               && (em.GetComponentData<ParkingLane>(lane).m_Flags & (ParkingLaneFlags.VirtualLane | ParkingLaneFlags.ParkingDisabled)) == 0;

        /// <summary>Removes the islands of a junction or road that lie on a lane of a road. Returns how
        /// many went. For drawings that come from elsewhere (a copy, a preset, a city's file), and after
        /// the roads changed (IslandCheckSystem).</summary>
        public static int RemoveOnRoadLanes(EntityManager em, Entity owner)
        {
            if (!HasIslands(em, owner)) return 0;
            int removed = 0;
            var none = new List<NativeArray<float3>>();
            for (int a = em.GetBuffer<MarkingArea>(owner, isReadOnly: true).Length - 1; a >= 0; a--)
            {
                if (!em.GetBuffer<MarkingArea>(owner, isReadOnly: true)[a].IsIsland || !TryGetOutline(em, owner, a, out var outline)) continue;
                if (FindRoadLane(em, owner, none, new List<NativeArray<float3>> { outline }) == Entity.Null) continue;
                MarkingTopologySystem.RemoveArea(em, owner, a);
                removed++;
            }
            return removed;
        }

        // ----- words -------------------------------------------------------------------

        public static string Text(string name)
            => GameManager.instance.localizationManager.activeDictionary.TryGetValue(LocaleEN.IslandsId(name), out string text) ? text : name;

        private static string RoadName(EntityManager em, NameSystem names, Entity edge)
        {
            Entity street = em.HasComponent<Aggregated>(edge) ? em.GetComponentData<Aggregated>(edge).m_Aggregate : Entity.Null;
            string name = em.Exists(street) ? names.GetRenderedLabelName(street) : null;
            return string.IsNullOrWhiteSpace(name) ? Text("NoName") : name.Trim();
        }

        /// <summary>A lane of a road in words: its road, what it is and its place among those of its
        /// kind that go the same way, from the left as they are driven.</summary>
        public static string LaneName(EntityManager em, NameSystem names, Entity lane)
        {
            Entity edge = em.HasComponent<Owner>(lane) ? em.GetComponentData<Owner>(lane).m_Owner : Entity.Null;
            string road = RoadName(em, names, edge);
            string kind = KindOf(em, lane);
            if (kind == "Parking" || kind == "Driveway" || !em.HasBuffer<SubLane>(edge)) return Text(kind).Replace("{ROAD}", road);
            Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
            float2 ahead = math.normalizesafe(curve.d.xz - curve.a.xz);
            float2 right = new float2(ahead.y, -ahead.x);
            float2 delta = em.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
            int place = 1;
            var lanes = em.GetBuffer<SubLane>(edge, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity other = lanes[i].m_SubLane;
                if (other == lane || TrafficOf(em, other) == 0 || !em.HasComponent<EdgeLane>(other) || KindOf(em, other) != kind) continue;
                if (math.any(em.GetComponentData<EdgeLane>(other).m_EdgeDelta != delta)) continue;
                if (math.dot(em.GetComponentData<Curve>(other).m_Bezier.a.xz - curve.a.xz, right) < 0f) place++;
            }
            return Text(kind).Replace("{ROAD}", road).Replace("{N}", place.ToString());
        }

        private static string KindOf(EntityManager em, Entity lane)
        {
            int traffic = TrafficOf(em, lane);
            if (!em.HasComponent<EdgeLane>(lane)) return "Driveway";
            return traffic == 0 ? "Parking" : traffic == kTrack ? "Track" : traffic == (int)RoadTypes.Bicycle ? "Bicycle" : "Lane";
        }

        /// <summary>The lane of a road at the junction that begins or ends at this place, or
        /// Entity.Null.</summary>
        private static Entity FindLaneAt(EntityManager em, Entity node, PathNode place)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return Entity.Null;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int e = 0; e < edges.Length; e++)
            {
                if (edges[e].m_Edge.Index != place.GetOwnerIndex() || !em.HasBuffer<SubLane>(edges[e].m_Edge)) continue;
                var lanes = em.GetBuffer<SubLane>(edges[e].m_Edge, isReadOnly: true);
                for (int i = 0; i < lanes.Length; i++)
                {
                    if (TrafficOf(em, lanes[i].m_SubLane) == 0 || !em.HasComponent<EdgeLane>(lanes[i].m_SubLane)) continue;
                    var lane = em.GetComponentData<Lane>(lanes[i].m_SubLane);
                    if (lane.m_StartNode.EqualsIgnoreCurvePos(place) || lane.m_EndNode.EqualsIgnoreCurvePos(place)) return lanes[i].m_SubLane;
                }
            }
            return Entity.Null;
        }

        /// <summary>Lanes that lead into a junction, in words.</summary>
        public static string LaneNames(EntityManager em, NameSystem names, Entity node, List<PathNode> places)
        {
            var words = new List<string>();
            for (int i = 0; i < places.Count; i++) AddOnce(words, NameAt(em, names, node, places[i]));
            return Join(words);
        }

        /// <summary>Ways through a junction in words, each as the lane it comes from and the road it
        /// leads to.</summary>
        public static string WayNames(EntityManager em, NameSystem names, Entity node, List<(PathNode from, PathNode to)> ways)
        {
            var words = new List<string>();
            for (int i = 0; i < ways.Count; i++)
            {
                Entity target = FindLaneAt(em, node, ways[i].to);
                string road = target != Entity.Null ? RoadName(em, names, em.GetComponentData<Owner>(target).m_Owner) : PlaceName(em, node, ways[i].to);
                AddOnce(words, Text("Way").Replace("{FROM}", NameAt(em, names, node, ways[i].from)).Replace("{TO}", road));
            }
            return Join(words);
        }

        private static string NameAt(EntityManager em, NameSystem names, Entity node, PathNode place)
        {
            Entity lane = FindLaneAt(em, node, place);
            return lane != Entity.Null ? LaneName(em, names, lane) : PlaceName(em, node, place);
        }

        /// <summary>A place that is on none of the junction's roads: inside the junction, or at a
        /// driveway.</summary>
        private static string PlaceName(EntityManager em, Entity node, PathNode place)
            => Text(place.GetOwnerIndex() != node.Index ? "Side" : em.HasComponent<Roundabout>(node) ? "Roundabout" : "Junction");

        private static void AddOnce(List<string> words, string word)
        {
            if (!words.Contains(word)) words.Add(word);
        }

        private static string Join(List<string> words)
        {
            // As many as one reads in passing.
            const int kMost = 6;
            string text = string.Join("; ", words.GetRange(0, math.min(kMost, words.Count)));
            return words.Count <= kMost ? text : Text("More").Replace("{LIST}", text).Replace("{N}", (words.Count - kMost).ToString());
        }
    }
}
