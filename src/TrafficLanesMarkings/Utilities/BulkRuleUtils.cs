using System;
using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Systems.UI;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>The Adjust Roads buttons. The numbers are part of the UI contract
    /// (hooks/useAdjustRoads.ts); add at the end.</summary>
    public enum Bundle
    {
        PriorityYield = 0,
        PriorityStop = 1,
        HighPriority = 2,
        Roundabout = 3,
        RingSpeed = 4,
        Clear = 5,
        ClearLights = 6,
    }

    /// <summary>Why a junction, or one part of a bundle at a junction, was left alone. The
    /// UI names each by <c>adjustRoads.skip.&lt;name&gt;</c> (camelCase of the value).</summary>
    public enum SkipReason
    {
        Lights,
        LevelCrossing,
        Roundabout,
        NotEligible,
        OneWay,
        RouteTurns,
        Connectors,
        NoLaneLeft,
        LaneCounts,
        OneLane,
        ProgramKept,
    }

    /// <summary>What one press of a bundle button did.</summary>
    public class BundleReport
    {
        public Bundle bundle;
        public bool removed;
        public readonly HashSet<Entity> junctions = new HashSet<Entity>();
        public readonly HashSet<Entity> roads = new HashSet<Entity>();
        public readonly Dictionary<SkipReason, int> skipped = new Dictionary<SkipReason, int>();
        /// <summary>Tool keys of the parts left out because their feature is switched off for
        /// the city or their tool is not running this session, or
        /// <see cref="BulkRuleUtils.kLaneChangePart"/>. Which of them miss TLM's lane system:
        /// <see cref="BulkRuleUtils.MissesLanes"/>.</summary>
        public readonly List<string> partsOff = new List<string>();
    }

    /// <summary>What the bundles need to know about the city and the session.</summary>
    public struct BulkContext
    {
        public bool leftHandTraffic;
        /// <summary>The city's "lane changing while going straight on" policy is on.</summary>
        public bool laneChangePolicy;
        /// <summary>The city's policies for high priority roads and roundabouts.</summary>
        public RouteSetupPolicies policies;
        /// <summary>The ring speed limit in m/s (RingSpeed); 0 for none.</summary>
        public float ringSpeed;
        /// <summary>Whether the tool with this key can be used: its feature is on for the city
        /// and it runs this session. A part whose tool cannot is not written to.</summary>
        public Func<string, bool> available;
        /// <summary>TLM builds the lanes. Without it the rule about lane changing, which has no tool
        /// of its own, does nothing and is not written.</summary>
        public bool tlmLanes;

        /// <summary>For the loaded city as it is set up now.</summary>
        public static BulkContext ForCity(bool leftHandTraffic, float ringSpeed) => new BulkContext
        {
            leftHandTraffic = leftHandTraffic,
            laneChangePolicy = CitySettingsSystem.IsSet(PolicyId.LaneChange),
            policies = RouteSetupPolicies.OfCity(),
            ringSpeed = ringSpeed,
            available = AdjustRoadsToolSystem.IsAvailable,
            tlmLanes = TLMUISystem.TlmBuildsLanes(),
        };
    }

    /// <summary>
    /// The Adjust Roads bundles (todo.md 3.12): each writes a set of rules along a route
    /// through the tools' own utilities. What the high-priority road and the roundabout write is
    /// up to the city's policies for them (<see cref="RouteSetupPolicies"/>); the rules of a ring
    /// are in BulkRuleUtils.Ring.cs. They store nothing of their own. A bundle counts as
    /// on when every rule it would write is there; removing it gives each of those rules back
    /// to the game, whoever set it. Everything one press does happens in one call, so each
    /// junction is tagged for a rebuild in the same frame and rebuilt once. Main thread only.
    /// </summary>
    public static partial class BulkRuleUtils
    {
        private const float kSameSpeed = 0.3f;

        /// <summary>The part of a set-up that is about lane changing inside junctions, where it is left
        /// out without the rest of Junction Restrictions. The UI names it in PART_NAMES
        /// (adjust-roads-panel.tsx), like the tool keys.</summary>
        public const string kLaneChangePart = "laneChange";

        /// <summary>Whether a part of <see cref="BundleReport.partsOff"/> was left out because TLM does
        /// not build the lanes, and not because its feature is switched off.</summary>
        public static bool MissesLanes(string part)
            => part == kLaneChangePart || (Array.IndexOf(CityFeatures.LaneTools, part) >= 0 && !TLMUISystem.TlmBuildsLanes());

        private enum Mode { Check, Apply, Remove }

        /// <summary>A junction and the two roads that go on through it with priority: those of
        /// the route, or of a ring the route runs into. One of them is missing where a part of a
        /// ring ends.</summary>
        private struct MainRoads
        {
            public Entity node;
            public Entity before;
            public Entity after;
            /// <summary>Priority Signs would put a sign here (the high-priority road works only
            /// there).</summary>
            public bool usable;

            public bool IsMain(Entity edge) => edge == before || edge == after;
        }

        private sealed class Pass
        {
            public EntityManager em;
            public Route route;
            public BulkContext ctx;
            public Mode mode;
            public BundleReport report;
            public int items;
            public int satisfied;

            /// <summary>The junctions along the route.</summary>
            public readonly List<MainRoads> junctions = new List<MainRoads>();
            /// <summary>The junctions that follow the rules of a ring.</summary>
            public readonly List<MainRoads> ring = new List<MainRoads>();
            public readonly List<Entity> nodes = new List<Entity>();
            public readonly List<Entity> sideRoads = new List<Entity>();
            public readonly List<LaneEnd> ends = new List<LaneEnd>();
            public readonly List<LaneLink> links = new List<LaneLink>();
            public readonly List<SignApproach> approaches = new List<SignApproach>();
            public readonly List<ArrowLane> arrows = new List<ArrowLane>();
            public readonly List<ParkingSide> sides = new List<ParkingSide>();
            public readonly List<ParkingSide> sidesScratch = new List<ParkingSide>();

            public bool Writing => mode != Mode.Check;

            public void Item(bool ok)
            {
                items++;
                if (ok) satisfied++;
            }

            public void Skip(SkipReason reason)
            {
                report.skipped.TryGetValue(reason, out int n);
                report.skipped[reason] = n + 1;
            }

            public bool Available(string toolKey)
            {
                if (ctx.available != null && ctx.available(toolKey)) return true;
                LeaveOut(toolKey);
                return false;
            }

            public void LeaveOut(string part)
            {
                if (!report.partsOff.Contains(part)) report.partsOff.Add(part);
            }
        }

        /// <summary>Whether every rule the bundle writes on the route is there now. False for
        /// a bundle with nothing to write here, and for the two Clear buttons.</summary>
        public static bool IsOn(EntityManager em, Route route, Bundle bundle, in BulkContext ctx)
        {
            if (bundle == Bundle.Clear || bundle == Bundle.ClearLights) return false;
            var pass = Run(em, route, bundle, ctx, Mode.Check);
            return pass.items > 0 && pass.satisfied == pass.items;
        }

        /// <summary>How many rules the bundle would write or clear on the route; 0 means the
        /// button has nothing to do here.</summary>
        public static int CountItems(EntityManager em, Route route, Bundle bundle, in BulkContext ctx)
            => Run(em, route, bundle, ctx, Mode.Check).items;

        public static BundleReport Apply(EntityManager em, Route route, Bundle bundle, in BulkContext ctx)
            => Run(em, route, bundle, ctx, Mode.Apply).report;

        public static BundleReport Remove(EntityManager em, Route route, Bundle bundle, in BulkContext ctx)
            => Run(em, route, bundle, ctx, Mode.Remove).report;

        private static Pass Run(EntityManager em, Route route, Bundle bundle, in BulkContext ctx, Mode mode)
        {
            var pass = new Pass
            {
                em = em,
                route = route,
                ctx = ctx,
                mode = mode,
                report = new BundleReport { bundle = bundle, removed = mode == Mode.Remove },
            };
            if (mode == Mode.Remove) pass.ctx.policies = ctx.policies.WithEveryRule();
            if (route == null || route.IsEmpty) return pass;
            RouteUtils.CollectJunctions(em, route, pass.nodes);
            for (int i = 0; i < pass.nodes.Count; i++)
            {
                RouteUtils.EdgesAt(route, pass.nodes[i], out Entity before, out Entity after);
                pass.junctions.Add(new MainRoads { node = pass.nodes[i], before = before, after = after });
            }

            switch (bundle)
            {
                case Bundle.PriorityYield:
                    Gate(pass, pass.junctions);
                    Signs(pass, pass.junctions, PrioritySignType.Yield);
                    break;
                case Bundle.PriorityStop:
                    Gate(pass, pass.junctions);
                    Signs(pass, pass.junctions, PrioritySignType.Stop);
                    break;
                case Bundle.HighPriority:
                    HighPriority(pass);
                    break;
                case Bundle.Roundabout:
                    if (RouteUtils.IsRingOrHalf(em, route, out bool along)) Roundabout(pass, along);
                    break;
                case Bundle.RingSpeed:
                    if (RouteUtils.IsRingOrHalf(em, route, out _)) RingSpeed(pass);
                    break;
                case Bundle.Clear:
                    ClearRules(pass);
                    break;
                case Bundle.ClearLights:
                    ClearLights(pass);
                    break;
            }
            if (mode != Mode.Check)
            {
                Mod.log.Debug($"Adjust Roads: {bundle} {(mode == Mode.Remove ? "removed" : "applied")} on {route.edges.Count} roads: "
                    + $"{pass.report.junctions.Count} junctions and {pass.report.roads.Count} roads changed, "
                    + $"{pass.report.skipped.Count} skip reasons, parts off: {string.Join(",", pass.report.partsOff)}");
            }
            return pass;
        }

        // Priority Signs refuses junctions with traffic lights, level crossings and
        // roundabouts the game built; the signs and the rest of the high-priority road stand
        // aside there. Lights are refused even under the "signs count at lights" policy: a
        // signalled junction is where pedestrians cross a high-priority road.
        private static void Gate(Pass p, List<MainRoads> junctions)
        {
            for (int i = 0; i < junctions.Count; i++)
            {
                var junction = junctions[i];
                Entity node = junction.node;
                switch (PrioritySignUtils.GetState(p.em, node))
                {
                    case SignNodeState.Usable:
                        junction.usable = true;
                        junctions[i] = junction;
                        break;
                    case SignNodeState.Signals:
                        p.Skip(IsLevelCrossing(p.em, node) ? SkipReason.LevelCrossing : SkipReason.Lights);
                        break;
                    case SignNodeState.Roundabout:
                        p.Skip(SkipReason.Roundabout);
                        break;
                    default:
                        p.Skip(SkipReason.NotEligible);
                        break;
                }
            }
        }

        private static bool IsLevelCrossing(EntityManager em, Entity node)
            => em.HasComponent<TrafficLights>(node)
               && (em.GetComponentData<TrafficLights>(node).m_Flags & (TrafficLightFlags.LevelCrossing | TrafficLightFlags.MoveableBridge)) != 0;

        // A road that has priority at every junction along it, by the city's policies for high
        // priority roads; at a junction that is half of a ring, and where the road runs into a
        // ring, the ring has priority and its rules count (as in TM:PE, PriorityRoad.cs).
        private static void HighPriority(Pass p)
        {
            var policies = p.ctx.policies;
            Gate(p, p.junctions);
            var plain = new List<MainRoads>();
            SortHalfRings(p, plain);

            Signs(p, plain, policies.stopAtEntry ? PrioritySignType.Stop : PrioritySignType.Yield);
            if (!policies.mainCrossings)
            {
                for (int i = 0; i < plain.Count; i++)
                    if (plain[i].usable) MainCrossings(p, plain[i]);
            }
            EnterBlocked(p, plain, sides: policies.enterBlocked ? true : (bool?)null);
            LaneChanges(p);
            if (!policies.farTurns) FarTurns(p);
            RingRules(p, p.ring, p.ring, gated: true);
            RingFarEnds(p, plain);
        }

        // The two main roads' approaches get priority, every other road entering the junction
        // gets the side sign, or with null keeps what it has.
        private static void Signs(Pass p, List<MainRoads> junctions, PrioritySignType? side)
        {
            if (!p.Available(PrioritySignToolSystem.kToolKey)) return;
            for (int i = 0; i < junctions.Count; i++)
            {
                Entity node = junctions[i].node;
                if (!junctions[i].usable || !LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) continue;
                PrioritySignUtils.CollectApproaches(p.em, node, p.ends, null, p.approaches);
                for (int a = 0; a < p.approaches.Count; a++)
                {
                    var approach = p.approaches[a];
                    bool isMain = junctions[i].IsMain(approach.edge);
                    if (!isMain && side == null) continue;
                    var wanted = isMain ? PrioritySignType.Priority : side.Value;
                    switch (p.mode)
                    {
                        case Mode.Check:
                            p.Item(approach.sign == wanted);
                            break;
                        case Mode.Apply:
                            if (approach.sign == wanted) break;
                            PrioritySignUtils.Set(p.em, node, approach.edge, wanted);
                            p.report.junctions.Add(node);
                            break;
                        case Mode.Remove:
                            if (approach.sign == PrioritySignType.None) break;
                            PrioritySignUtils.Set(p.em, node, approach.edge, PrioritySignType.None);
                            p.report.junctions.Add(node);
                            break;
                    }
                }
            }
        }

        // No pedestrian crossing over the two main roads. Crossings over the other roads are not
        // touched.
        private static void MainCrossings(Pass p, in MainRoads junction)
        {
            if (junction.before != Entity.Null) NoCrossing(p, junction.node, junction.before);
            if (junction.after != Entity.Null && junction.after != junction.before) NoCrossing(p, junction.node, junction.after);
        }

        // No pedestrian crossing over one road at the junction.
        private static void NoCrossing(Pass p, Entity node, Entity edge)
        {
            if (!p.Available(JunctionRestrictionToolSystem.kToolKey)) return;
            var state = CrosswalkUtils.GetState(p.em, node, edge, p.ctx.leftHandTraffic);
            if (state == CrossingState.NotApplicable || JunctionTypeUtils.DecidesCrossing(p.em, node, out _)) return;
            bool none = state == CrossingState.DefaultOff || state == CrossingState.Banned;
            switch (p.mode)
            {
                case Mode.Check:
                    p.Item(none);
                    break;
                case Mode.Apply:
                    // Toggle takes an added crossing back, and removes a built one.
                    if (none) break;
                    CrosswalkUtils.Toggle(p.em, node, edge, p.ctx.leftHandTraffic);
                    p.report.junctions.Add(node);
                    break;
                case Mode.Remove:
                    if (state != CrossingState.Banned) break;
                    CrosswalkUtils.Toggle(p.em, node, edge, p.ctx.leftHandTraffic);
                    p.report.junctions.Add(node);
                    break;
            }
        }

        // Traffic on the two main roads may always drive on into the junction, also when there is
        // no room behind it. Side roads: true the same, false they keep it clear, null their rule
        // is left as it is.
        private static void EnterBlocked(Pass p, List<MainRoads> junctions, bool? sides)
        {
            if (!p.Available(JunctionRestrictionToolSystem.kToolKey)) return;
            for (int i = 0; i < junctions.Count; i++)
            {
                var junction = junctions[i];
                Entity node = junction.node;
                if (!junction.usable || !LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) continue;
                LaneConnectorUtils.CollectLinks(p.em, node, p.ends, p.links);
                RouteUtils.CollectSideRoads(p.em, node, Entity.Null, Entity.Null, p.sideRoads);
                for (int k = 0; k < p.sideRoads.Count; k++)
                {
                    Entity edge = p.sideRoads[k];
                    bool? allow = junction.IsMain(edge) ? true : sides;
                    if (allow == null) continue;
                    bool edgeEnd = p.em.GetComponentData<Edge>(edge).m_End == node;
                    var rules = JunctionRuleUtils.Describe(p.em, node, edge, edgeEnd, p.ends, p.links, p.ctx.leftHandTraffic);
                    if (!rules.enterBlockedApplies) continue;
                    bool allowed = (rules.flags & JunctionRuleFlags.EnterBlocked) != 0;
                    switch (p.mode)
                    {
                        case Mode.Check:
                            p.Item(allowed == allow.Value);
                            break;
                        case Mode.Apply:
                            if (allowed == allow.Value) break;
                            JunctionRuleUtils.Set(p.em, node, edge, rules.flags ^ JunctionRuleFlags.EnterBlocked);
                            p.report.junctions.Add(node);
                            break;
                        case Mode.Remove:
                            if (!allow.Value || !allowed) break;
                            JunctionRuleUtils.Set(p.em, node, edge, rules.flags & ~JunctionRuleFlags.EnterBlocked);
                            p.report.junctions.Add(node);
                            break;
                    }
                }
            }
        }

        // No lane changing inside the junction for traffic on the route. The game builds none
        // there by itself; the player's "allow" goes, and under the city's lane-change policy
        // the approach gets the "not here" rule. Only TLM's lane system applies the two.
        private static void LaneChanges(Pass p)
        {
            if (!p.Available(JunctionRestrictionToolSystem.kToolKey)) return;
            if (!p.ctx.tlmLanes)
            {
                p.LeaveOut(kLaneChangePart);
                return;
            }
            for (int i = 0; i < p.junctions.Count; i++)
            {
                Entity node = p.junctions[i].node, before = p.junctions[i].before, after = p.junctions[i].after;
                if (!p.junctions[i].usable || !JunctionRuleUtils.IsJunction(p.em, node)) continue;
                if (!LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) continue;
                LaneConnectorUtils.CollectLinks(p.em, node, p.ends, p.links);
                for (int k = 0; k < 2; k++)
                {
                    Entity edge = k == 0 ? before : after;
                    if (k == 1 && after == before) break;
                    bool edgeEnd = p.em.GetComponentData<Edge>(edge).m_End == node;
                    var rules = JunctionRuleUtils.Describe(p.em, node, edge, edgeEnd, p.ends, p.links, p.ctx.leftHandTraffic);
                    if (!rules.laneChangeApplies) continue;
                    var flags = rules.flags;
                    bool ok = (flags & JunctionRuleFlags.LaneChange) == 0
                              && (!p.ctx.laneChangePolicy || (flags & JunctionRuleFlags.NoLaneChange) != 0);
                    switch (p.mode)
                    {
                        case Mode.Check:
                            p.Item(ok);
                            break;
                        case Mode.Apply:
                            if (ok) break;
                            var wanted = flags & ~JunctionRuleFlags.LaneChange;
                            if (p.ctx.laneChangePolicy) wanted |= JunctionRuleFlags.NoLaneChange;
                            JunctionRuleUtils.Set(p.em, node, edge, wanted);
                            p.report.junctions.Add(node);
                            break;
                        case Mode.Remove:
                            var reset = flags & ~(JunctionRuleFlags.LaneChange | JunctionRuleFlags.NoLaneChange);
                            if (reset == flags) break;
                            JunctionRuleUtils.Set(p.em, node, edge, reset);
                            p.report.junctions.Add(node);
                            break;
                    }
                }
            }
        }

        // No turns across the other direction of the route, out of it or into it (left turns in
        // right-hand traffic), as in TM:PE (PriorityRoad.cs, FixMajorSegmentLanes and
        // FixMinorSegmentLanes): the far-side arrow goes from the route's lanes, and the lanes of a
        // side road lead only to the near side. Where neither half of the route lies to the near
        // side of a side road, its lanes go straight on, the one at the kerb also to the near side.
        // Only where both route roads are two-way, the route itself goes straight on, and no lane
        // this is about is decided by lane connectors; elsewhere the junction is skipped and
        // counted.
        private static void FarTurns(Pass p)
        {
            if (!p.Available(LaneArrowToolSystem.kToolKey)) return;
            ArrowDirection far = p.ctx.leftHandTraffic ? ArrowDirection.Right : ArrowDirection.Left;
            ArrowDirection near = p.ctx.leftHandTraffic ? ArrowDirection.Left : ArrowDirection.Right;
            var writes = new List<(int end, ArrowDirection directions)>();
            var resets = new List<int>();
            var approach = new List<ArrowLane>();
            for (int i = 0; i < p.junctions.Count; i++)
            {
                var junction = p.junctions[i];
                Entity node = junction.node, before = junction.before, after = junction.after;
                if (!junction.usable || before == after) continue;
                if (RouteUtils.IsOneWay(p.em, before) || RouteUtils.IsOneWay(p.em, after)) { p.Skip(SkipReason.OneWay); continue; }
                if (!LaneConnectorUtils.CollectLaneEnds(p.em, node, p.ends)) { p.Skip(SkipReason.NotEligible); continue; }
                LaneConnectorUtils.CollectLinks(p.em, node, p.ends, p.links);
                LaneArrowUtils.Collect(p.em, node, p.ends, p.links, p.arrows);
                var ends = p.ends;
                int intoBefore = ends.FindIndex(end => !end.isSource && end.edge == before);
                int intoAfter = ends.FindIndex(end => !end.isSource && end.edge == after);
                if (intoBefore < 0 || intoAfter < 0) { p.Skip(SkipReason.NotEligible); continue; }

                writes.Clear();
                resets.Clear();
                SkipReason? skip = null;
                int items = 0, satisfied = 0;
                for (int l = 0; l < p.arrows.Count && skip == null; l++)
                {
                    // Once per road that comes in.
                    if (p.arrows.FindIndex(lane => lane.approach == p.arrows[l].approach) != l) continue;
                    int first = p.arrows[l].end;
                    bool isMain = junction.IsMain(ends[first].edge);
                    var side = near;
                    if (isMain)
                    {
                        int onward = ends[first].edge == before ? intoAfter : intoBefore;
                        if (LaneArrowUtils.Direction(ends, first, onward, out _) != ArrowDirection.Forward) { skip = SkipReason.RouteTurns; break; }
                    }
                    else if (LaneArrowUtils.Direction(ends, first, intoBefore, out _) != near && LaneArrowUtils.Direction(ends, first, intoAfter, out _) != near)
                        side = ArrowDirection.Forward;

                    LaneArrowUtils.ApproachLanes(ends, p.arrows, p.arrows[l].approach, approach);
                    for (int a = 0; a < approach.Count; a++)
                    {
                        var lane = approach[a];
                        ArrowDirection directions;
                        if (isMain)
                        {
                            if ((lane.available & far) == 0) continue;
                            if ((lane.current & far) == 0)
                            {
                                items++;
                                satisfied++;
                                if (lane.isSet) resets.Add(lane.end);
                                continue;
                            }
                            directions = lane.current & ~far;
                            if (directions == ArrowDirection.None) directions = (lane.available & ArrowDirection.Forward) != 0 ? ArrowDirection.Forward : near;
                        }
                        else
                        {
                            bool atKerb = a == (p.ctx.leftHandTraffic ? 0 : approach.Count - 1);
                            directions = side | (atKerb ? near : ArrowDirection.None);
                        }
                        directions &= lane.available;
                        if (directions == ArrowDirection.None) { skip = SkipReason.NoLaneLeft; break; }
                        items++;
                        if (lane.current == directions)
                        {
                            satisfied++;
                            if (lane.isSet) resets.Add(lane.end);
                            continue;
                        }
                        if (lane.locked) { skip = SkipReason.Connectors; break; }
                        writes.Add((lane.end, directions));
                    }
                }
                if (skip != null)
                {
                    p.Skip(skip.Value);
                    continue;
                }
                switch (p.mode)
                {
                    case Mode.Check:
                        p.items += items;
                        p.satisfied += satisfied;
                        break;
                    case Mode.Apply:
                        for (int w = 0; w < writes.Count; w++) LaneArrowUtils.Set(p.em, node, p.ends[writes[w].end], writes[w].directions);
                        if (writes.Count > 0) p.report.junctions.Add(node);
                        break;
                    case Mode.Remove:
                        for (int r = 0; r < resets.Count; r++)
                        {
                            if (LaneArrowUtils.ResetLane(p.em, node, p.ends[resets[r]])) p.report.junctions.Add(node);
                        }
                        break;
                }
            }
        }

        // No parking on these roads, both sides.
        private static void Parking(Pass p, List<Entity> roads)
        {
            if (!p.Available(ParkingRestrictionToolSystem.kToolKey)) return;
            for (int i = 0; i < roads.Count; i++)
            {
                Entity edge = roads[i];
                if (!ParkingRestrictionUtils.CollectSides(p.em, edge, p.sides)) continue;
                // Set reads the sides again into its own list.
                for (int s = 0; s < p.sides.Count; s++)
                {
                    var side = p.sides[s];
                    switch (p.mode)
                    {
                        case Mode.Check:
                            p.Item(side.banned);
                            break;
                        case Mode.Apply:
                            if (!side.banned && ParkingRestrictionUtils.Set(p.em, edge, side.side, true, p.sidesScratch)) p.report.roads.Add(edge);
                            break;
                        case Mode.Remove:
                            if (side.banned && ParkingRestrictionUtils.Set(p.em, edge, side.side, false, p.sidesScratch)) p.report.roads.Add(edge);
                            break;
                    }
                }
            }
        }

        private static void RingSpeed(Pass p)
        {
            if (p.ctx.ringSpeed <= 0f || !p.Available(SpeedLimitToolSystem.kToolKey)) return;
            for (int i = 0; i < p.route.edges.Count; i++)
            {
                Entity edge = p.route.edges[i];
                bool has = HasWholeRoadLimit(p.em, edge, p.ctx.ringSpeed);
                switch (p.mode)
                {
                    case Mode.Check:
                        p.Item(has);
                        break;
                    case Mode.Apply:
                        if (!has && SpeedLimitUtils.SetEdge(p.em, edge, p.ctx.ringSpeed)) p.report.roads.Add(edge);
                        break;
                    case Mode.Remove:
                        if (p.em.HasBuffer<SpeedLimit>(edge) && SpeedLimitUtils.SetEdge(p.em, edge, null)) p.report.roads.Add(edge);
                        break;
                }
            }
        }

        private static bool HasWholeRoadLimit(EntityManager em, Entity edge, float speed)
        {
            if (!em.HasBuffer<SpeedLimit>(edge)) return false;
            var limits = em.GetBuffer<SpeedLimit>(edge, isReadOnly: true);
            return limits.Length == 1 && limits[0].lane == SpeedLimit.kWholeRoad && math.abs(limits[0].speed - speed) < kSameSpeed;
        }

        /// <summary>
        /// The ring's speed from its radius, by the speed-radius relation of NCHRP Report 672
        /// (Roundabouts: An Informational Guide, 2nd edition, 2010) for a circulating roadway
        /// that slopes outwards (superelevation -0.02): V = 8.6164 R^0.3673, V in km/h, R in
        /// metres. The result is taken as the number on the sign, as the Speed Limits tool
        /// labels speeds, and rounded down to a speed its window offers in the player's unit
        /// (the lowest it offers when the formula is below every one). Offered only when that
        /// is below the own speed of every road of the ring. <paramref name="display"/> is the
        /// value in the player's unit.
        /// </summary>
        public static bool TryGetRingSpeed(EntityManager em, Route route, bool mph, bool naSigns, out float metresPerSecond, out int display)
        {
            metresPerSecond = 0f;
            display = 0;
            if (!RouteUtils.IsRingOrHalf(em, route, out _)) return false;
            float radius = RouteUtils.RingRadius(em, route);
            if (radius <= 1f) return false;
            float signKmh = 8.6164f * math.pow(radius, 0.3673f);
            // A displayed km/h is metres per second times 1.8 (SpeedUnits).
            display = SpeedUnits.RoundDownOffered(signKmh / 1.8f, mph, naSigns);
            metresPerSecond = SpeedUnits.FromDisplay(display, mph, naSigns);
            for (int i = 0; i < route.edges.Count; i++)
            {
                if (RouteUtils.TryGetOwnSpeed(em, route.edges[i], out float own) && metresPerSecond >= own - kSameSpeed) return false;
            }
            return true;
        }

        // Every rule of the tools on the route's roads and at the nodes it passes through.
        // At the two ends of an open route only the crossing flags kept on the route's own
        // roads go; the rest of those junctions belongs to other roads. Where the set-ups write
        // rules at an end, those go too: at a ring the route runs into, at the last junction of a
        // part of a ring, and on the route's own road next to a junction that is half of a ring.
        // Traffic lights stay.
        private static void ClearRules(Pass p)
        {
            var em = p.em;
            bool connectors = p.Available(LaneConnectorToolSystem.kToolKey);
            bool arrows = p.Available(LaneArrowToolSystem.kToolKey);
            bool signs = p.Available(PrioritySignToolSystem.kToolKey);
            bool rules = p.Available(JunctionRestrictionToolSystem.kToolKey);
            bool speeds = p.Available(SpeedLimitToolSystem.kToolKey);
            bool parking = p.Available(ParkingRestrictionToolSystem.kToolKey);
            bool vehicles = p.Available(VehicleRestrictionToolSystem.kToolKey);
            bool write = p.mode == Mode.Apply;

            void ClearNode(Entity node, bool withConnectors, bool withArrows)
            {
                if (!em.HasBuffer<ConnectedEdge>(node)) return;
                int found = 0;
                if (withConnectors && connectors && LaneConnectorUtils.HasConnectors(em, node)) { found++; if (write) LaneConnectorUtils.Reset(em, node); }
                if (withArrows && arrows && em.HasBuffer<LaneArrow>(node)) { found++; if (write) LaneArrowUtils.Reset(em, node); }
                if (signs && em.HasBuffer<PrioritySign>(node)) { found++; if (write) PrioritySignUtils.Reset(em, node); }
                if (rules && JunctionRuleUtils.HasOwn(em, node)) { found++; if (write) JunctionRuleUtils.Reset(em, node); }
                if (rules && HasCrossingChange(p, node)) { found++; if (write) CrosswalkUtils.Reset(em, node, p.ctx.leftHandTraffic); }
                p.items += found;
                if (found > 0) p.report.junctions.Add(node);
            }

            p.route.InteriorNodes(p.nodes);
            for (int i = 0; i < p.nodes.Count; i++) ClearNode(p.nodes[i], withConnectors: true, withArrows: true);
            if (!p.route.closed)
            {
                Entity arcEnd = RouteUtils.IsRingOrHalf(em, p.route, out bool along) ? (along ? p.route.Last : p.route.First) : Entity.Null;
                var met = MetRings(p);
                for (int k = 0; k < 2; k++)
                {
                    Entity node = k == 0 ? p.route.First : p.route.Last;
                    Entity edge = k == 0 ? p.route.edges[0] : p.route.edges[p.route.edges.Count - 1];
                    if (node == arcEnd || met.Exists(ring => ring.node == node))
                    {
                        // The set-ups tie lanes at an end only where the ring just goes on.
                        RouteUtils.CollectSideRoads(em, node, edge, Entity.Null, p.sideRoads);
                        ClearNode(node, withConnectors: node == arcEnd && p.sideRoads.Count == 1, withArrows: false);
                        continue;
                    }
                    Entity inner = RouteUtils.OtherNode(em, edge, node);
                    if (p.junctions.Exists(junction => junction.node == inner && IsHalfRing(p, junction)))
                    {
                        int found = 0;
                        if (signs && PrioritySignUtils.GetSign(em, node, edge) != PrioritySignType.None)
                        {
                            found++;
                            if (write) PrioritySignUtils.Set(em, node, edge, PrioritySignType.None);
                        }
                        var flags = JunctionRuleUtils.Get(em, node, edge);
                        if (rules && (flags & JunctionRuleFlags.EnterBlocked) != 0)
                        {
                            found++;
                            if (write) JunctionRuleUtils.Set(em, node, edge, flags & ~JunctionRuleFlags.EnterBlocked);
                        }
                        p.items += found;
                        if (found > 0) p.report.junctions.Add(node);
                    }
                    if (!rules) continue;
                    var state = CrosswalkUtils.GetState(em, node, edge, p.ctx.leftHandTraffic);
                    if ((state != CrossingState.Banned && state != CrossingState.Added) || JunctionTypeUtils.DecidesCrossing(em, node, out _)) continue;
                    p.items++;
                    p.report.roads.Add(edge);
                    if (write) CrosswalkUtils.Toggle(em, node, edge, p.ctx.leftHandTraffic);
                }
            }
            for (int i = 0; i < p.route.edges.Count; i++)
            {
                Entity edge = p.route.edges[i];
                int found = 0;
                if (speeds && em.HasBuffer<SpeedLimit>(edge)) { found++; if (write) SpeedLimitUtils.SetEdge(em, edge, null); }
                if (parking && em.HasComponent<ParkingBan>(edge)) { found++; if (write) ParkingRestrictionUtils.Clear(em, edge); }
                if (vehicles && em.HasBuffer<VehicleRestriction>(edge)) { found++; if (write) VehicleRestrictionUtils.Clear(em, edge); }
                p.items += found;
                if (found > 0) p.report.roads.Add(edge);
            }
        }

        private static bool HasCrossingChange(Pass p, Entity node)
        {
            if (JunctionTypeUtils.DecidesCrossing(p.em, node, out _)) return false;
            var connected = p.em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                var state = CrosswalkUtils.GetState(p.em, node, connected[i].m_Edge, p.ctx.leftHandTraffic);
                if (state == CrossingState.Banned || state == CrossingState.Added) return true;
            }
            return false;
        }

        // The junctions' traffic lights back to the game: a manual setting or timed program
        // goes, and so does the choice made with Toggle Traffic Lights (or the game's own road
        // tools, which store it in the same flags). With Timed Traffic Lights switched off a
        // junction with a program is left as it is.
        private static void ClearLights(Pass p)
        {
            var em = p.em;
            bool programs = p.ctx.available != null && p.ctx.available(TimedTrafficLightToolSystem.kToolKey);
            bool write = p.mode == Mode.Apply;
            p.route.InteriorNodes(p.nodes);
            for (int i = 0; i < p.nodes.Count; i++)
            {
                Entity node = p.nodes[i];
                bool program = TrafficLightProgramUtils.HasProgram(em, node);
                if (program && !programs)
                {
                    if (!p.report.partsOff.Contains(TimedTrafficLightToolSystem.kToolKey)) p.report.partsOff.Add(TimedTrafficLightToolSystem.kToolKey);
                    if (p.Writing) p.Skip(SkipReason.ProgramKept);
                    continue;
                }
                bool choice = em.HasComponent<TrafficLightChoice>(node)
                    || (em.HasComponent<Upgraded>(node)
                        && (em.GetComponentData<Upgraded>(node).m_Flags.m_General
                            & (Game.Prefabs.CompositionFlags.General.TrafficLights | Game.Prefabs.CompositionFlags.General.RemoveTrafficLights)) != 0);
                if (!program && !choice) continue;
                p.items++;
                p.report.junctions.Add(node);
                if (!write) continue;
                if (program) TrafficLightProgramUtils.Remove(em, node);
                TrafficLightUtils.ResetToDefault(em, node);
            }
        }
    }
}
