using System.Collections.Generic;
using Game.Net;
using Game.Pathfind;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Utilities
{
    // What the islands of a junction do after the junction or its roads changed, worked out from the
    // lanes the lane system has built by then. A road can have been split, replaced or joined, so a
    // way is known again by its place on the map, or by its lanes while those are the same ones.
    public static partial class IslandLanes
    {
        /// <summary>The layout of a place at a driveway, which is on no road of the junction.</summary>
        private const uint kAtDriveway = 1;

        /// <summary>A way through a junction that is closed, in a form that outlives a rebuild of the
        /// junction.</summary>
        public struct ClosedWay
        {
            public PathNode start;
            public PathNode end;
            public float3 from;
            public float3 to;
            /// <summary>What would drive there. Trams that come to a road take the way its cars
            /// have.</summary>
            public int traffic;
            public bool twoway;
            /// <summary>The lanes of the two roads; 0 for a place inside the junction.</summary>
            public uint startLayout;
            public uint endLayout;

            public readonly bool IsSame(in ClosedWay other)
            {
                if (IslandOpenWay.IsSamePlace(from, other.from) && IslandOpenWay.IsSamePlace(to, other.to)) return true;
                if (twoway && other.twoway && IslandOpenWay.IsSamePlace(from, other.to) && IslandOpenWay.IsSamePlace(to, other.from)) return true;
                if (!start.EqualsIgnoreCurvePos(other.start) || !end.EqualsIgnoreCurvePos(other.end) || startLayout != other.startLayout || endLayout != other.endLayout) return false;
                // The places inside a junction are numbered anew with it: the same only when the lane
                // moved as a whole.
                return (startLayout != 0 && endLayout != 0) || IslandOpenWay.IsSamePlace(to - from, other.to - other.from);
            }
        }

        /// <summary>Which ways were closed before: those listed, or for a city that was just loaded
        /// all but those listed.</summary>
        public sealed class ClosedWays
        {
            public List<ClosedWay> ways = new List<ClosedWay>();
            public bool allButThese;

            /// <summary>The traffic of this way that it was closed to.</summary>
            public int ClosedTo(ClosedWay way)
            {
                int listed = 0;
                for (int i = 0; i < ways.Count; i++)
                    if (ways[i].IsSame(way)) listed |= ways[i].traffic;
                return way.traffic & (allButThese ? ~listed : listed);
            }
        }

        /// <summary>What the islands of a junction do that was just built and that they did not do
        /// before: the ways in <paramref name="known"/> were closed then. Lanes that lose their last
        /// way on have it in <see cref="Effect.keepOpen"/>, those that have it already included, and it
        /// does not count as closed.</summary>
        public static Effect JudgeBuilt(EntityManager em, Entity node, ClosedWays known)
        {
            var effect = new Effect();
            var now = Outlines(em, node);
            var none = new List<NativeArray<float3>>();
            var kept = OpenWays(em, node);
            var driveways = new List<Driveway>();
            var ways = CollectWays(em, node, driveways);
            var wasOpen = new List<Way>();
            // As it would be without the ways that are kept open: whether those are still needed.
            var isOpen = new List<Way>();
            var open = new bool[ways.Count];
            // By way: the traffic it was open to.
            var was = new int[ways.Count];
            for (int i = 0; i < ways.Count; i++)
            {
                Way way = ways[i];
                way.isKept = !way.isClosed && StaysOpen(kept, way) && CrossesAny(way.curve, way.width, now);
                open[i] = !way.isClosed && !way.isKept;
                was[i] = way.isClosed ? way.traffic & ~known.ClosedTo(Describe(em, node, way)) : way.traffic;
                way.closes = was[i] != 0 && !open[i];
                ways[i] = way;
                if (open[i]) isOpen.Add(way);
                if (was[i] == 0) continue;
                way.traffic = was[i];
                wasOpen.Add(way);
            }

            var lanes = new List<Way>(isOpen);
            var had = new List<Way>();
            for (int d = 0; d < driveways.Count; d++)
            {
                if (!IsFirst(driveways, d)) continue;
                Driveway driveway = driveways[d];
                bool isKept = StaysOpen(kept, Through(driveway));
                bool isBlocked = false;
                // The lanes the game could join it to before.
                had.Clear();
                for (int i = 0; i < ways.Count; i++)
                {
                    if (!Suits(driveway, ways[i])) continue;
                    bool blocks = !open[i] || Blocks(driveway, ways[i], now);
                    isBlocked |= blocks;
                    Way lane = ways[i];
                    lane.traffic = was[i];
                    if (blocks && !isKept) lane.traffic &= ~known.ClosedTo(Describe(em, node, driveway, ways[i]));
                    if (Suits(driveway, lane)) had.Add(lane);
                }
                int firstWas = wasOpen.Count, first = isOpen.Count;
                JoinAgain(em, node, driveway, had, none, wasOpen);
                JoinAgain(em, node, driveway, lanes, now, isOpen);
                for (int w = firstWas; w < wasOpen.Count; w++)
                {
                    Way through = wasOpen[w];
                    through.isKept = isKept;
                    through.closes = isBlocked && Left(driveway, through, isOpen, first) != 0;
                    wasOpen[w] = through;
                }
            }

            if (wasOpen.Exists(way => way.closes)) CheckWaysOn(node, wasOpen, isOpen, ways, effect);
            for (int i = 0; i < wasOpen.Count; i++)
                if (wasOpen[i].closes && !StaysOpen(effect.keepOpen, wasOpen[i])) AddClosed(effect.closed, wasOpen[i]);
            for (int i = 0; i < ways.Count; i++) open[i] |= StaysOpen(effect.keepOpen, ways[i]);
            AddKnown(em, node, ways, open, driveways, now, effect.keepOpen, effect.known);
            return effect;
        }

        /// <summary>For a city that was just loaded: everything its islands will close was closed when
        /// it was saved, but for the ways that are there now. They are when the city was last played
        /// with lanes built by the game or another mod.</summary>
        public static ClosedWays ClosedInSave(EntityManager em, Entity node)
        {
            var closed = new ClosedWays { allButThese = true };
            var outlines = Outlines(em, node);
            var kept = OpenWays(em, node);
            var driveways = new List<Driveway>();
            var ways = CollectWays(em, node, driveways);
            var crosses = new bool[ways.Count];
            for (int i = 0; i < ways.Count; i++)
            {
                crosses[i] = CrossesAny(ways[i].curve, ways[i].width, outlines);
                if (crosses[i] && !StaysOpen(kept, ways[i])) closed.ways.Add(Describe(em, node, ways[i]));
            }
            for (int d = 0; d < driveways.Count; d++)
            {
                int joined = driveways[d].way;
                if (joined >= 0 && (crosses[joined] || CrossesAny(driveways[d].curve, driveways[d].width, outlines)))
                    closed.ways.Add(Describe(em, node, driveways[d], ways[joined]));
            }
            return closed;
        }

        /// <summary>Lists everything the islands keep closed now: lanes, and each way between a driveway
        /// and a lane, also one the game would not choose.</summary>
        private static void AddKnown(EntityManager em, Entity node, List<Way> ways, bool[] open, List<Driveway> driveways, List<NativeArray<float3>> now, List<IslandOpenWay> kept, List<ClosedWay> into)
        {
            for (int i = 0; i < ways.Count; i++)
                if (!open[i]) into.Add(Describe(em, node, ways[i]));
            for (int d = 0; d < driveways.Count; d++)
            {
                if (!IsFirst(driveways, d) || StaysOpen(kept, Through(driveways[d]))) continue;
                for (int i = 0; i < ways.Count; i++)
                    if (Suits(driveways[d], ways[i]) && (!open[i] || Blocks(driveways[d], ways[i], now))) into.Add(Describe(em, node, driveways[d], ways[i]));
            }
        }

        /// <summary>A driveway is listed once for each lane that is joined to it.</summary>
        private static bool IsFirst(List<Driveway> driveways, int index)
            => driveways.FindIndex(other => other.isSource == driveways[index].isSource && other.place.EqualsIgnoreCurvePos(driveways[index].place)) == index;

        /// <summary>Whether an island lies between the driveway and the lane.</summary>
        private static bool Blocks(Driveway driveway, Way lane, List<NativeArray<float3>> outlines)
        {
            float3 place = PlaceOf(driveway), ahead = AheadOf(driveway);
            DrivewayCurve.Distance(lane.curve, place, ahead, out float at);
            return CrossesAny(DrivewayCurve.Join(lane.curve, at, place, ahead, driveway.isSource), driveway.width, outlines);
        }

        private static ClosedWay Describe(EntityManager em, Entity node, Way lane) => new ClosedWay
        {
            start = lane.start,
            end = lane.end,
            from = lane.curve.a,
            to = lane.curve.d,
            traffic = lane.traffic,
            twoway = lane.twoway,
            startLayout = LayoutAt(em, node, lane.start),
            endLayout = LayoutAt(em, node, lane.end),
        };

        private static ClosedWay Describe(EntityManager em, Entity node, Driveway driveway, Way lane)
        {
            Way through = Through(driveway, lane);
            return new ClosedWay
            {
                start = through.start,
                end = through.end,
                from = driveway.isSource ? PlaceOf(driveway) : lane.curve.a,
                to = driveway.isSource ? lane.curve.d : PlaceOf(driveway),
                traffic = through.traffic,
                startLayout = LayoutAt(em, node, through.start),
                endLayout = LayoutAt(em, node, through.end),
            };
        }

        private static uint LayoutAt(EntityManager em, Entity node, PathNode place)
        {
            if (place.GetOwnerIndex() == node.Index) return 0;
            if (em.HasBuffer<ConnectedEdge>(node))
            {
                var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity edge = edges[i].m_Edge;
                    if (edge.Index != place.GetOwnerIndex()) continue;
                    var layout = new LaneLayout(em, edge);
                    return math.max(layout.road ^ (layout.track << 1), 1u);
                }
            }
            return kAtDriveway;
        }

        // ----- islands that go to another junction -------------------------------------------

        /// <summary>The ways in <paramref name="known"/> as they are at the junction where
        /// <paramref name="roads"/> end now, each old road with the one that took its place: those
        /// between two of these roads, or one of them and a driveway.</summary>
        public static List<ClosedWay> AtOtherJunction(List<ClosedWay> known, Dictionary<Entity, Entity> roads)
        {
            var moved = new List<ClosedWay>();
            for (int i = 0; i < known.Count; i++)
            {
                ClosedWay way = known[i];
                if (TryMove(ref way.start, way.startLayout == kAtDriveway, roads) && TryMove(ref way.end, way.endLayout == kAtDriveway, roads)) moved.Add(way);
            }
            return moved;
        }

        /// <summary>The same for the ways that are kept open.</summary>
        public static void MoveOpenWays(EntityManager em, Entity from, Entity to, Dictionary<Entity, Entity> roads)
        {
            var kept = OpenWays(em, from);
            var ways = OpenWays(em, to);
            int before = ways.Count;
            for (int i = 0; i < kept.Count; i++)
            {
                IslandOpenWay way = kept[i];
                if (TryMove(ref way.start, way.isDriveway, roads) && (way.isDriveway || TryMove(ref way.end, false, roads))) ways.Add(way);
            }
            if (ways.Count > before) SetOpenWays(em, to, ways);
        }

        /// <summary>The lanes of a moved road have the numbers they had; a driveway stays what it
        /// is.</summary>
        private static bool TryMove(ref PathNode place, bool isAtDriveway, Dictionary<Entity, Entity> roads)
        {
            foreach (var road in roads)
            {
                if (road.Key.Index != place.GetOwnerIndex()) continue;
                place.SetOwner(road.Value);
                return true;
            }
            return isAtDriveway;
        }

        // ----- ways that are kept open ------------------------------------------------------

        private static List<IslandOpenWay> OpenWays(EntityManager em, Entity node)
        {
            var ways = new List<IslandOpenWay>();
            if (!em.HasBuffer<IslandOpenWay>(node)) return ways;
            var buffer = em.GetBuffer<IslandOpenWay>(node, isReadOnly: true);
            for (int i = 0; i < buffer.Length; i++) ways.Add(buffer[i]);
            return ways;
        }

        private static bool StaysOpen(List<IslandOpenWay> kept, Way way)
            => way.isDriveway
                ? !way.toDriveway && kept.Exists(known => known.IsDriveway(way.start, way.curve.a))
                : kept.Exists(known => known.IsWay(way.start, way.end, way.curve.a, way.curve.d));

        private static void AddOpen(List<IslandOpenWay> into, Way way)
        {
            if (StaysOpen(into, way)) return;
            into.Add(new IslandOpenWay
            {
                start = way.start,
                end = way.isDriveway ? default : way.end,
                from = way.curve.a,
                to = way.isDriveway ? way.curve.a : way.curve.d,
                isDriveway = way.isDriveway,
            });
        }

        private static bool Covers(IslandOpenWay kept, PathNode from, PathNode to)
            => kept.start.EqualsIgnoreCurvePos(from) && (kept.isDriveway || kept.end.EqualsIgnoreCurvePos(to));

        /// <summary>Makes <paramref name="ways"/> the ways of the junction that are kept open. False when
        /// they were already.</summary>
        public static bool SetOpenWays(EntityManager em, Entity node, List<IslandOpenWay> ways)
        {
            var before = OpenWays(em, node);
            bool same = before.Count == ways.Count && ways.TrueForAll(way => before.Exists(other =>
                way.isDriveway ? other.IsDriveway(way.start, way.from) : other.IsWay(way.start, way.end, way.from, way.to)));
            if (ways.Count == 0)
            {
                if (em.HasBuffer<IslandOpenWay>(node)) em.RemoveComponent<IslandOpenWay>(node);
                return !same;
            }
            // Also when they are the same: their places can have moved.
            var buffer = em.HasBuffer<IslandOpenWay>(node) ? em.GetBuffer<IslandOpenWay>(node) : em.AddBuffer<IslandOpenWay>(node);
            buffer.Clear();
            for (int i = 0; i < ways.Count; i++) buffer.Add(ways[i]);
            return !same;
        }

        /// <summary>For a drawing that nobody can be asked about: lanes that would lose their last way
        /// on keep it, and it does not count as closed any more.</summary>
        public static void KeepDeadEndsOpen(EntityManager em, Entity node, Effect effect)
        {
            if (effect.keepOpen.Count == 0) return;
            var ways = OpenWays(em, node);
            ways.AddRange(effect.keepOpen);
            SetOpenWays(em, node, ways);
            effect.closed.RemoveAll(way => effect.keepOpen.Exists(kept => Covers(kept, way.from, way.to)));
            effect.known.RemoveAll(way => effect.keepOpen.Exists(kept => Covers(kept, way.start, way.end)));
        }

        /// <summary>The player drew the island, and was asked where that is needed: the ways it closes
        /// are not kept open any more.</summary>
        public static void CloseOpenWays(EntityManager em, Entity node, Effect effect)
        {
            var ways = OpenWays(em, node);
            if (ways.RemoveAll(kept => effect.closed.Exists(way => Covers(kept, way.from, way.to))) > 0) SetOpenWays(em, node, ways);
        }
    }
}
