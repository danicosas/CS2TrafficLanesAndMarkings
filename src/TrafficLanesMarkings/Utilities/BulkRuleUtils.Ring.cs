using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;

namespace TrafficLanesMarkings.Utilities
{
    // The rules of a ring of one-way roads, as Traffic Manager: President Edition sets them
    // (RoundaboutMassEdit.cs), by the city's policies for roundabouts: for a whole ring or a part
    // of one (the roundabout bundle), and for single junctions that are half of a ring, which the
    // high-priority road meets.
    public static partial class BulkRuleUtils
    {
        // A road into the ring shorter than this, in metres, has its lanes fixed at its far end
        // too (TM:PE, FixSegmentMinor: four units of eight metres).
        private const float kShortEntryM = 32f;

        // The roundabout bundle. In a part of a ring the road its traffic leaves at the end counts
        // like the others that meet it; what lies before its start is left alone, except for the
        // crossing over the first road (TM:PE, FixRoundabout: both ends of every road of the ring,
        // and the other roads where each one ends). Where a part of a ring ends and one road just
        // goes on there is no junction, so no signs: its lanes stay in lane like elsewhere.
        private static void Roundabout(Pass p, bool along)
        {
            var policies = p.ctx.policies;
            var route = p.route;
            var nodes = new List<MainRoads>();
            // Where other roads meet the ring: its junctions, and the end where one just goes on.
            var meets = new List<MainRoads>();
            var entries = new List<Entity>();
            Entity goesOnAt = Entity.Null;
            int start = along ? 0 : route.nodes.Count - 1, end = route.nodes.Count - 1 - start;
            for (int i = 0; i < route.nodes.Count; i++)
            {
                var roads = new MainRoads { node = route.nodes[i] };
                if (route.closed) RouteUtils.EdgesAt(route, roads.node, out roads.before, out roads.after);
                else
                {
                    if (i > 0) roads.before = route.edges[i - 1];
                    if (i < route.edges.Count) roads.after = route.edges[i];
                }
                nodes.Add(roads);
                if (!route.closed && i == start) continue;
                RouteUtils.CollectSideRoads(p.em, roads.node, roads.before, roads.after, p.sideRoads);
                if (p.sideRoads.Count == 0) continue;
                meets.Add(roads);
                if (!route.closed && i == end && p.sideRoads.Count == 1) goesOnAt = roads.node;
                else p.ring.Add(roads);
                for (int k = 0; k < p.sideRoads.Count; k++)
                    if (!route.edgeSet.Contains(p.sideRoads[k]) && !entries.Contains(p.sideRoads[k])) entries.Add(p.sideRoads[k]);
            }
            Gate(p, p.ring);
            RingRules(p, nodes, meets, gated: false);
            RingLanes(p, nodes, goesOnAt);
            if (policies.entryStayInLane) EntryLanes(p, meets);
            if (policies.ringNoParking) Parking(p, route.edges);
            if (policies.entryNoParking) Parking(p, entries);
            if (policies.ringSpeedLimit) RingSpeed(p);
        }

        // Who goes first at the junctions in Pass.ring, and the crossings.
        // nodes: where there is no crossing over the ring. meets: where there is none over the roads
        // that meet it. gated: crossings stay where Priority Signs would put no sign.
        private static void RingRules(Pass p, List<MainRoads> nodes, List<MainRoads> meets, bool gated)
        {
            var policies = p.ctx.policies;
            if (policies.ringSigns) Signs(p, p.ring, PrioritySignType.Yield);
            for (int i = 0; policies.ringNoCrossings && i < nodes.Count; i++)
                if (!gated || nodes[i].usable) MainCrossings(p, nodes[i]);
            for (int i = 0; policies.entryNoCrossings && i < meets.Count; i++)
            {
                if (gated && !meets[i].usable) continue;
                RouteUtils.CollectSideRoads(p.em, meets[i].node, meets[i].before, meets[i].after, p.sideRoads);
                for (int k = 0; k < p.sideRoads.Count; k++) NoCrossing(p, meets[i].node, p.sideRoads[k]);
            }
            EnterBlocked(p, p.ring, sides: policies.ringKeepClear ? false : (bool?)null);
        }

        // The high-priority road meets a ring at the junctions in Pass.ring. The two roads of the
        // ring there have priority at their other ends too, with no crossing over them, and may
        // drive into a blocked junction (TM:PE, FixRulesRoundabout: both ends of a road); the other
        // roads at those ends are left alone. A road that is a side road of the route there
        // keeps the rules of one.
        private static void RingFarEnds(Pass p, List<MainRoads> plain)
        {
            var policies = p.ctx.policies;
            var nodes = new List<MainRoads>();
            var junctions = new List<MainRoads>();
            for (int i = 0; i < p.ring.Count; i++)
            {
                if (!p.ring[i].usable) continue;
                for (int k = 0; k < 2; k++)
                {
                    Entity road = k == 0 ? p.ring[i].before : p.ring[i].after;
                    Entity node = RouteUtils.OtherNode(p.em, road, p.ring[i].node);
                    if (p.ring.Exists(other => other.node == node) || plain.Exists(other => other.node == node && !other.IsMain(road))) continue;
                    if (PrioritySignUtils.GetState(p.em, node) != SignNodeState.Usable) continue;
                    var end = new MainRoads { node = node, before = road, usable = true };
                    nodes.Add(end);
                    RouteUtils.CollectSideRoads(p.em, node, road, Entity.Null, p.sideRoads);
                    if (p.sideRoads.Count > 1) junctions.Add(end);
                }
            }
            if (policies.ringSigns) Signs(p, junctions, side: null);
            for (int i = 0; policies.ringNoCrossings && i < nodes.Count; i++) MainCrossings(p, nodes[i]);
            EnterBlocked(p, junctions, sides: null);
        }

        private static bool IsHalfRing(Pass p, MainRoads junction)
            => LaneConnectorUtils.CollectLaneEnds(p.em, junction.node, p.ends)
               && RouteUtils.IsHalfRing(p.em, junction.node, junction.before, junction.after, p.ends);

        // Divides the junctions of a high-priority road: those that are half of a ring go to
        // Pass.ring, the others to plain. Where the route ends at a ring, that junction goes to
        // Pass.ring too.
        private static void SortHalfRings(Pass p, List<MainRoads> plain)
        {
            for (int i = 0; i < p.junctions.Count; i++)
            {
                var junction = p.junctions[i];
                (junction.usable && IsHalfRing(p, junction) ? p.ring : plain).Add(junction);
            }
            var met = MetRings(p);
            Gate(p, met);
            p.ring.AddRange(met);
        }

        // The rings an open route ends at, with the ring's roads as the ones that have priority
        // (TM:PE, PriorityRoad.cs, FixHighPriorityJunction for the two ends of a road). A one-way
        // road ends at a ring only when it is smaller than both roads of the ring: otherwise
        // nothing tells which of the three go round.
        private static List<MainRoads> MetRings(Pass p)
        {
            var met = new List<MainRoads>();
            for (int k = 0; k < 2 && !p.route.closed; k++)
            {
                Entity node = k == 0 ? p.route.First : p.route.Last;
                Entity road = k == 0 ? p.route.edges[0] : p.route.edges[p.route.edges.Count - 1];
                RouteUtils.CollectSideRoads(p.em, node, road, Entity.Null, p.sideRoads);
                if (p.sideRoads.Count != 2 || !LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) continue;
                Entity one = p.sideRoads[0], other = p.sideRoads[1];
                if (!RouteUtils.IsHalfRing(p.em, node, one, other, p.ends)) continue;
                if (RouteUtils.OneWayDirection(p.em, road) != 0
                    && (!RouteUtils.IsSmaller(p.em, road, one, p.ends) || !RouteUtils.IsSmaller(p.em, road, other, p.ends))) continue;
                met.Add(new MainRoads { node = node, before = one, after = other });
            }
            return met;
        }

        // The lanes of the ring, through lane connectors, by two policies.
        //
        // Lanes of their own for the exits (TM:PE, FixSegmentRoundabout): where the ring goes
        // straight on and has two lanes or more, the outermost lane on the side of an exit leads
        // only into that exit, and the other lanes only go on round the ring. With two lanes and
        // exits on both sides there are not enough of them, and the exits are as without the policy.
        // Bus lanes do not count here and are never the lane for an exit: other traffic could not
        // leave the ring. They keep the game's connections, or are tied as said below.
        //
        // Stay in lane: every lane that goes on round the ring is tied to the lane at the same place
        // on the ring's next road. Where no lane is kept for the exits, a lane the game also lets
        // out into a side road keeps the game's connections, so every exit stays reachable. Only
        // where the ring has as many lanes after the junction as lanes that go on, or as many as
        // before it. Where the ring's roads only meet each other, every lane is tied, and so at
        // goesOnAt, where a part of a ring ends and one road goes on. A lane for all traffic is
        // never tied to a bus lane while the ring has another, but to the nearest one for all.
        private static void RingLanes(Pass p, List<MainRoads> nodes, Entity goesOnAt)
        {
            bool stay = p.ctx.policies.ringStayInLane, exitLanes = p.ctx.policies.ringExitLanes;
            if ((!stay && !exitLanes) || !p.Available(LaneConnectorToolSystem.kToolKey)) return;
            if (stay && goesOnAt != Entity.Null) StayInLaneAt(p, goesOnAt);
            var sources = new List<int>();
            var targets = new List<int>();
            var wanted = new List<LaneEnd>();
            for (int i = 0; i < nodes.Count; i++)
            {
                Entity node = nodes[i].node, before = nodes[i].before, after = nodes[i].after;
                if (before == Entity.Null || after == Entity.Null || before == after) continue;
                RouteUtils.CollectSideRoads(p.em, node, before, after, p.sideRoads);
                if (p.sideRoads.Count == 0)
                {
                    if (stay) StayInLaneAt(p, node);
                    continue;
                }
                if (!LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends))
                {
                    p.Skip(LaneConnectorUtils.GetState(p.em, node) == ConnectorNodeState.Roundabout ? SkipReason.Roundabout : SkipReason.NotEligible);
                    continue;
                }
                LaneConnectorUtils.CollectLinks(p.em, node, p.ends, p.links);

                sources.Clear();
                Entity incoming = Entity.Null;
                for (int e = 0; e < p.ends.Count; e++)
                {
                    if (!p.ends[e].isSource || (p.ends[e].edge != before && p.ends[e].edge != after)) continue;
                    if (incoming == Entity.Null) incoming = p.ends[e].edge;
                    if (p.ends[e].edge == incoming) sources.Add(e);
                }
                if (incoming == Entity.Null) continue;
                Entity onward = incoming == before ? after : before;
                targets.Clear();
                for (int e = 0; e < p.ends.Count; e++)
                {
                    if (!p.ends[e].isSource && p.ends[e].edge == onward) targets.Add(e);
                }
                if (targets.Count == 0) continue;
                int lanes = sources.Count;
                if (lanes < 2) { if (p.Writing) p.Skip(SkipReason.OneLane); continue; }

                // Left to right across the ring, both sides the same way.
                float3 heading = float3.zero;
                for (int s = 0; s < lanes; s++) heading += p.ends[sources[s]].direction;
                float2 right = math.normalizesafe(new float2(heading.z, -heading.x));
                float2 origin = p.ends[sources[0]].position.xz;
                var ends = p.ends;
                sources.Sort((a, b) => math.dot(ends[a].position.xz - origin, right).CompareTo(math.dot(ends[b].position.xz - origin, right)));
                targets.Sort((a, b) => math.dot(ends[a].position.xz - origin, right).CompareTo(math.dot(ends[b].position.xz - origin, right)));

                // The sides with an exit.
                var exits = ArrowDirection.None;
                for (int e = 0; exitLanes && e < ends.Count; e++)
                {
                    if (!ends[e].isSource && ends[e].edge != onward && ends[e].edge != incoming)
                        exits |= LaneArrowUtils.Direction(ends, sources[0], e, out _);
                }
                const ArrowDirection kBothSides = ArrowDirection.Left | ArrowDirection.Right;
                int open = 0, firstOpen = -1, lastOpen = -1;
                for (int s = 0; s < lanes; s++)
                {
                    if (IsBusLane(p, sources[s])) continue;
                    open++;
                    if (firstOpen < 0) firstOpen = s;
                    lastOpen = s;
                }
                bool dedicated = (exits & kBothSides) != 0 && open > ((exits & kBothSides) == kBothSides ? 2 : 1)
                    && LaneArrowUtils.Direction(ends, sources[0], targets[0], out _) == ArrowDirection.Forward;
                int leftExit = dedicated && (exits & ArrowDirection.Left) != 0 ? firstOpen : -1;
                int rightExit = dedicated && (exits & ArrowDirection.Right) != 0 ? lastOpen : -1;
                int goingOn = lanes - (leftExit >= 0 ? 1 : 0) - (rightExit >= 0 ? 1 : 0);
                // The place on the next road of the next lane that goes on round the ring.
                int place = 0;
                bool tie = stay && (targets.Count == lanes || targets.Count == goingOn);
                if (stay && !tie) p.Skip(SkipReason.LaneCounts);

                for (int s = 0; s < lanes; s++)
                {
                    int source = sources[s];
                    wanted.Clear();
                    if (s == leftExit || s == rightExit)
                    {
                        var side = s == leftExit ? ArrowDirection.Left : ArrowDirection.Right;
                        for (int e = 0; e < ends.Count; e++)
                        {
                            if (!ends[e].isSource && ends[e].edge != onward && ends[e].edge != incoming
                                && LaneArrowUtils.Direction(ends, source, e, out _) == side) wanted.Add(ends[e]);
                        }
                        SetTargets(p, node, ends[source], wanted);
                        continue;
                    }
                    int ahead = math.min(targets.Count == lanes ? s : place, targets.Count - 1);
                    place++;
                    bool isBusLane = IsBusLane(p, source);
                    if (!isBusLane) ahead = NearestOpen(p, targets, ahead);
                    bool decided = dedicated && !isBusLane;
                    if (!decided && (!tie || LeadsTo(p, source, onward, except: true))) continue;
                    if (!tie) AddTargets(p, source, edge => edge == onward, wanted);
                    if (wanted.Count == 0) wanted.Add(ends[targets[ahead]]);
                    // An exit that lies straight ahead is on no side: the lanes that lead there now
                    // still do.
                    if (decided && (exits & ArrowDirection.Forward) != 0)
                    {
                        AddTargets(p, source, edge => edge != onward && edge != incoming, wanted,
                            target => LaneArrowUtils.Direction(ends, source, target, out _) == ArrowDirection.Forward);
                    }
                    SetTargets(p, node, ends[source], wanted);
                }
            }
        }

        private static bool IsBusLane(Pass p, int end)
            => (p.em.GetComponentData<CarLane>(p.ends[end].lane).m_Flags & CarLaneFlags.PublicOnly) != 0;

        // The place of the lane for all traffic that is nearest to this one; the same place when
        // there are only bus lanes.
        private static int NearestOpen(Pass p, List<int> lanes, int place)
        {
            for (int d = 0; d < lanes.Count; d++)
            {
                if (place - d >= 0 && !IsBusLane(p, lanes[place - d])) return place - d;
                if (place + d < lanes.Count && !IsBusLane(p, lanes[place + d])) return place + d;
            }
            return place;
        }

        // Whether the lane has a connection to the road, or with except to any other road.
        private static bool LeadsTo(Pass p, int source, Entity road, bool except)
        {
            for (int l = 0; l < p.links.Count; l++)
                if (p.links[l].source == source && !p.links[l].forbidden && (p.ends[p.links[l].target].edge == road) != except) return true;
            return false;
        }

        // The lanes of some roads that the lane leads into now.
        private static void AddTargets(Pass p, int source, System.Predicate<Entity> road, List<LaneEnd> wanted, System.Predicate<int> lane = null)
        {
            for (int l = 0; l < p.links.Count; l++)
            {
                var link = p.links[l];
                if (link.source != source || link.forbidden || !road(p.ends[link.target].edge) || (lane != null && !lane(link.target))) continue;
                var target = p.ends[link.target];
                if (!wanted.Exists(known => known.Is(target.edge, target.laneIndex))) wanted.Add(target);
            }
        }

        // The lanes of a short road into the ring are fixed where it goes on at its far end, so
        // that nobody changes lanes right before the ring.
        private static void EntryLanes(Pass p, List<MainRoads> meets)
        {
            if (!p.Available(LaneConnectorToolSystem.kToolKey)) return;
            var done = new HashSet<Entity>();
            var entries = new List<Entity>();
            for (int i = 0; i < meets.Count; i++)
            {
                RouteUtils.CollectSideRoads(p.em, meets[i].node, meets[i].before, meets[i].after, entries);
                for (int k = 0; k < entries.Count; k++)
                {
                    Entity road = entries[k];
                    if (p.route.edgeSet.Contains(road) || !p.em.HasComponent<Curve>(road) || p.em.GetComponentData<Curve>(road).m_Length >= kShortEntryM) continue;
                    Entity far = RouteUtils.OtherNode(p.em, road, meets[i].node);
                    if (!done.Add(far)) continue;
                    RouteUtils.CollectSideRoads(p.em, far, road, Entity.Null, p.sideRoads);
                    if (p.sideRoads.Count == 1) StayInLaneAt(p, far);
                }
            }
        }

        // Each lane of the two roads that meet here leads into the lane before it.
        private static void StayInLaneAt(Pass p, Entity node)
        {
            if (!LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) return;
            LaneConnectorUtils.CollectLinks(p.em, node, p.ends, p.links);
            var pairs = new List<(LaneEnd source, LaneEnd target)>();
            LaneConnectorUtils.StayInLanePairs(p.em, p.ends, ConnectorKinds.Road, LaneConnectorUtils.StayInLaneMode.Both, p.ctx.leftHandTraffic, pairs);
            var wanted = new List<LaneEnd>();
            for (int e = 0; e < p.ends.Count; e++)
            {
                var source = p.ends[e];
                if (!source.isSource) continue;
                wanted.Clear();
                int ofRoad = 0;
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (pairs[i].source.edge != source.edge) continue;
                    ofRoad++;
                    if (pairs[i].source.laneIndex == source.laneIndex) wanted.Add(pairs[i].target);
                }
                // One lane into one lane leaves nothing to choose, nor do lanes the game joined
                // end to end.
                if (ofRoad < 2 || wanted.Count == 0 || IsJoined(p, e, wanted)) continue;
                SetTargets(p, node, source, wanted);
            }
        }

        // Whether the lane runs into exactly this lane without a lane in between.
        private static bool IsJoined(Pass p, int source, List<LaneEnd> wanted)
        {
            if (wanted.Count != 1) return false;
            int links = 0;
            bool joined = false;
            for (int l = 0; l < p.links.Count; l++)
            {
                if (p.links[l].source != source) continue;
                links++;
                joined = p.links[l].direct && p.ends[p.links[l].target].Is(wanted[0].edge, wanted[0].laneIndex);
            }
            return links == 1 && joined;
        }

        // The lane leads to these lanes and no others.
        private static void SetTargets(Pass p, Entity node, in LaneEnd source, List<LaneEnd> wanted)
        {
            switch (p.mode)
            {
                case Mode.Check:
                    p.Item(LaneConnectorUtils.HasLaneTargets(p.em, node, source, wanted));
                    break;
                case Mode.Apply:
                    if (LaneConnectorUtils.SetLaneTargets(p.em, node, source, wanted)) p.report.junctions.Add(node);
                    break;
                case Mode.Remove:
                    if (LaneConnectorUtils.SetLaneTargets(p.em, node, source, s_None)) p.report.junctions.Add(node);
                    break;
            }
        }

        private static readonly List<LaneEnd> s_None = new List<LaneEnd>();
    }
}
