using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using Composition = Game.Net.Composition;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>
    /// Works out the signs of a highway exit: where ramps leave a highway that goes on
    /// (<see cref="SignRoads.IsExit"/>).
    ///
    ///   - The sign before the exit: a board for each way with an arrow for each lane, read from the
    ///     connections inside the junction (LaneConnectorUtils.CollectLinks), so from the player's lane
    ///     connectors and lane arrows too. A gantry over a wide one-way highway, one post with an arm
    ///     on a ramp, with up to three lanes or where the road is narrow, and a board beside a highway
    ///     with both directions: the choice, the distance to the exit and the widths are those of the
    ///     mod Smart Road Signs.
    ///   - Signs further ahead with the distance, as far as the highway runs on without another exit.
    ///   - The sign at the exit, on the open ground between the two roads, or beside the highway before
    ///     they part where there is none. On a bridge it hangs from an arm.
    ///
    /// No post stands on a road, whichever it is: every place is tested (<see cref="SignGround"/>), and
    /// where the first one will not do the sign moves along the road. Without any there is no sign.
    ///
    /// An exit leads to the first street or highway behind it (<see cref="SignRoads"/>), the highway
    /// to what comes next along it. Main thread only.
    /// </summary>
    internal sealed class GuideSignPlanner
    {
        // Metres from the sign to the exit, or that part of a shorter road, but not less than the
        // smallest.
        private const float kBefore = 85f;
        private const float kBeforePart = 0.42f;
        private const float kBeforeLeast = 18f;
        private const float kFarthestPart = 0.82f;
        // Up to this many lanes, and on a road up to this wide, one post is enough.
        private const int kArmLanes = 3;
        private const float kArmWidth = 17.8f;
        // From the edge of the road to the middle of a post, and how far around that no road may be.
        private const float kPostBeside = 0.6f;
        private const float kPostRoom = 0.35f;
        // On a bridge a post stands at its side, on a foot so far below the road.
        private const float kPostBesideBridge = 0.5f;
        private const float kBracket = 0.5f;
        private const float kBoardBeside = 1f;
        // From the ends of such a board to another road.
        private const float kBoardRoom = 0.3f;
        // The highest point of a sign beside the road and of one over it, above the road.
        private const float kTopBeside = 6f;
        private const float kTopOver = 10f;
        // How far the ground a sign stands on may lie below and above the road.
        private const float kDeepest = 8f;
        private const float kHighest = 4f;
        // How far below the foot of a post on the ground no road may be, such as the low end of a bridge.
        private const float kBelowFoot = 2f;
        // How far boards and the post may go out beside the road for a long name.
        private const float kMostBeside = 2.5f;
        // Between the signs of one exit.
        private const float kLeastBetween = 70f;
        private const int kMaxRoadsBack = 64;
        // Radians; what lies further round is no way on.
        private const float kBehind = 2.4f;
        // Where along the exit the ground between the two roads is looked for.
        private const float kGoreFrom = 6f;
        private const float kGoreTo = 90f;
        // From one place that is tried to the next, and how far a sign before the exit moves.
        private const float kStep = 4f;
        private const float kMostMoved = 32f;
        // Between two signs beside the highway before the exit.
        private const float kApart = 8f;
        private const int kRowsPerWay = 4;
        // The parts of a sign the player can change: the names from 0, then the shields beside them,
        // then the numbers of the exits.
        private const int kShieldParts = 64;
        private const int kNumberParts = 128;
        // For the signs of one kind on a road, before those of the next road that arrives the same way.
        private const int kNumbersPerRoad = 16;

        private struct Spot
        {
            public float3 position;
            /// <summary>The way traffic drives.</summary>
            public float2 forward;
            /// <summary>To the edges of the road.</summary>
            public float left;
            public float right;
            public bool isRaised;

            public readonly float2 Right => new float2(forward.y, -forward.x);

            public readonly float3 Beside(float metres) => position + new float3(Right.x, 0f, Right.y) * metres;

            /// <param name="side">1 for the right, -1 for the left.</param>
            public readonly float Half(float side) => side > 0f ? right : left;
        }

        /// <summary>A piece of road a sign can stand along. Metres from the junction.</summary>
        private struct Stretch
        {
            public Entity node;
            public Entity edge;
            /// <summary>Its traffic comes from the junction.</summary>
            public bool leaves;
            /// <summary>The best place, which is tried first.</summary>
            public float at;
            public float least;
            public float most;
        }

        private readonly EntityManager _em;
        private readonly SignRoads _roads;
        private readonly SignLayout _layout;
        private readonly SignGround _ground;

        // Scratch, reused.
        private readonly List<LaneEnd> _ends = new List<LaneEnd>();
        private readonly List<LaneLink> _links = new List<LaneLink>();
        private readonly List<Entity> _approaches = new List<Entity>();
        private readonly List<(float2 heading, int place)> _headings = new List<(float2, int)>();
        private readonly List<(float at, int end)> _lanes = new List<(float, int)>();
        private readonly List<float> _laneAt = new List<float>();
        private readonly List<SignWay> _ways = new List<SignWay>();
        private readonly List<SignPlace> _places = new List<SignPlace>();
        private readonly List<Entity> _connected = new List<Entity>();
        private readonly List<Entity> _arriving = new List<Entity>();
        private readonly List<RoadSignEdit> _edits = new List<RoadSignEdit>();

        public GuideSignPlanner(EntityManager em, SignRoads roads, SignLayout layout, SignGround ground)
        {
            _em = em;
            _roads = roads;
            _layout = layout;
            _ground = ground;
        }

        /// <summary>Around every place looked at for the last junction, also those that would not do:
        /// what changes there can change its signs.</summary>
        public Bounds2 Seen => _ground.Seen;

        /// <summary>The signs for every road that leads to an exit at this junction.</summary>
        public void Plan(Entity node, in SignOptions options, List<RoadSign> result)
        {
            _ground.Forget();
            _roads.RoadsAt(node, _connected);
            if (!LaneConnectorUtils.CollectLaneEnds(_em, node, _ends)) return;
            LaneConnectorUtils.CollectLinks(_em, node, _ends, _links);
            _approaches.Clear();
            for (int i = 0; i < _ends.Count; i++)
                if (_ends[i].isSource && !_approaches.Contains(_ends[i].edge) && _roads.IsHighway(_ends[i].edge)) _approaches.Add(_ends[i].edge);
            // By where they lie, so that each keeps its place when a road is built anew.
            if (_approaches.Count > 1) _approaches.Sort((a, b) => Bearing(node, a).CompareTo(Bearing(node, b)));
            _headings.Clear();
            for (int i = 0; i < _approaches.Count; i++)
            {
                float2 arriving = -_roads.Away(node, _approaches[i], 0f);
                int place = 0;
                while (_headings.Exists(other => other.place == place && RoadSignId.SameWay(other.heading, arriving))) place++;
                _headings.Add((arriving, place));
                PlanApproach(node, _approaches[i], arriving, (byte)(place * kNumbersPerRoad), options, result);
            }
        }

        /// <summary>Radians round the junction to a point on the road.</summary>
        private float Bearing(Entity node, Entity edge)
        {
            float metres = math.min(SignRoads.kLookAhead, _em.GetComponentData<Curve>(edge).m_Length);
            if (!TryGetPoint(node, edge, metres, out float3 point)) return 0f;
            float2 away = point.xz - _em.GetComponentData<Node>(node).m_Position.xz;
            return math.atan2(away.y, away.x);
        }

        /// <param name="number">Of the road's first sign of a kind.</param>
        private void PlanApproach(Entity node, Entity edge, float2 arriving, byte number, in SignOptions options, List<RoadSign> result)
        {
            if (!_roads.IsExit(node, edge, out Entity highway)) return;
            CollectLanes(node, edge, arriving);
            CollectWays(node, edge, arriving);
            SignWay on = FindContinuation(node, edge, highway);
            if (on == null || _ways.Count < 2) return;
            bool isOneWay = _roads.Direction(edge) != 0;
            if (options.guide) PlanGuide(node, edge, on, arriving, number, isOneWay, options, result);
            if (options.guide && options.density != TLMSetting.SignDensityEnum.Few) PlanAdvance(node, edge, on, arriving, number, options, result);
            if (options.exit) PlanExits(node, edge, on, arriving, number, options, result);
        }

        // ----- lanes and ways ---------------------------------------------------------

        /// <summary>The lanes that arrive on the road, from left to right.</summary>
        private void CollectLanes(Entity node, Entity edge, float2 arriving)
        {
            var curve = _em.GetComponentData<Curve>(edge).m_Bezier;
            float3 middle = _em.GetComponentData<Edge>(edge).m_Start == node ? curve.a : curve.d;
            var right = new float2(arriving.y, -arriving.x);
            _lanes.Clear();
            for (int i = 0; i < _ends.Count; i++)
                if (_ends[i].isSource && _ends[i].edge == edge) _lanes.Add((math.dot(_ends[i].position.xz - middle.xz, right), i));
            _lanes.Sort((a, b) => a.at.CompareTo(b.at));
            _laneAt.Clear();
            for (int i = 0; i < _lanes.Count; i++) _laneAt.Add(_lanes[i].at);
        }

        /// <summary>The roads these lanes lead to, from left to right.</summary>
        private void CollectWays(Entity node, Entity edge, float2 arriving)
        {
            _ways.Clear();
            var right = new float2(arriving.y, -arriving.x);
            for (int lane = 0; lane < _lanes.Count; lane++)
            {
                for (int i = 0; i < _links.Count; i++)
                {
                    if (_links[i].source != _lanes[lane].end || _links[i].forbidden) continue;
                    Entity target = _ends[_links[i].target].edge;
                    if (target == edge) continue;
                    SignWay way = _ways.Find(other => other.edge == target);
                    if (way == null)
                    {
                        float2 away = _roads.Away(node, target, SignRoads.kLookAhead);
                        way = new SignWay { edge = target, angle = math.atan2(math.dot(away, right), math.dot(away, arriving)), isHighway = _roads.IsHighway(target) };
                        // A way back is none that a sign shows.
                        if (math.abs(way.angle) > kBehind) continue;
                        _ways.Add(way);
                    }
                    way.lanes |= 1 << lane;
                    way.first = math.min(way.first, lane);
                    way.last = math.max(way.last, lane);
                }
            }
            _ways.Sort((a, b) => a.angle.CompareTo(b.angle));
            for (int i = 0; i < _ways.Count; i++)
                for (int k = 0; k < _ways.Count; k++)
                    if (k != i && (_ways[i].lanes & _ways[k].lanes) != 0) _ways[i].isOnlyWay = false;
        }

        /// <summary>The way that goes on as the highway; the others turn off it, and are measured from
        /// it. Null where no lane leads there.</summary>
        private SignWay FindContinuation(Entity node, Entity edge, Entity highway)
        {
            SignWay on = _ways.Find(way => way.edge == highway);
            if (on == null) return null;
            int number = _roads.ExitNumber(node, edge);
            for (int i = 0; i < _ways.Count; i++)
            {
                if (_ways[i] == on) continue;
                _ways[i].isExit = true;
                _ways[i].number = number;
                _ways[i].angle -= on.angle;
            }
            on.angle = 0f;
            return on;
        }

        // ----- before the exit --------------------------------------------------------

        private void PlanGuide(Entity node, Entity edge, SignWay on, float2 arriving, byte number, bool isOneWay, in SignOptions options, List<RoadSign> result)
        {
            if (!TryGetRoad(edge, out NetCompositionData road)) return;
            float length = _em.GetComponentData<Curve>(edge).m_Length, before = Before(length);
            var stretch = new Stretch { node = node, edge = edge, at = before, least = math.min(kBeforeLeast, before), most = math.max(before, length * kFarthestPart) };
            RoadSign sign = Begin(node, RoadSignKind.Guide, number, arriving);
            FillRows(sign, node, on, single: !isOneWay);
            // Only the tab on a board over the road has room for it.
            for (int i = 0; i < _ways.Count; i++)
                _ways[i].shownNumber = isOneWay && _layout.Style.isAmerican ? ShownNumber(sign, _ways[i], kNumberParts + i) : null;
            if (isOneWay)
            {
                // One post where there is no room for the other.
                bool isGantry = _lanes.Count > kArmLanes && road.m_Width > kArmWidth;
                if (!TryHang(sign, stretch, Side(options), isGantry) && (!isGantry || !TryHang(sign, stretch, Side(options), isGantry: false))) return;
            }
            else if (!TryStand(sign, stretch, Side(options), stand => _layout.Ways(sign, _ways, stand), out _)) return;
            End(sign, result);
        }

        private static float Before(float length) => math.min(math.min(kBefore, math.max(kBeforeLeast, length * kBeforePart)), length * kFarthestPart);

        /// <summary>What each way is called: an exit by where it leads, the highway by its number or
        /// name and what comes next along it.</summary>
        /// <param name="single">The sign has room for one row each.</param>
        private void FillRows(RoadSign sign, Entity node, SignWay on, bool single)
        {
            for (int i = 0; i < _ways.Count; i++)
            {
                SignWay way = _ways[i];
                way.rows.Clear();
                if (way == on)
                {
                    string name = _roads.NameOf(way.edge), next = _roads.NextAlong(node, way.edge);
                    string number = SignRoads.NumberIn(name);
                    if (next == name) next = null;
                    if (number != null) AddRow(sign, way, i, number, next ?? name);
                    else
                    {
                        if (name != null) AddRow(sign, way, i, null, name);
                        if (next != null && (name == null || !single)) AddRow(sign, way, i, null, next);
                    }
                }
                else AddExitRows(sign, node, way.edge, way, i, single ? 1 : SignRoads.kMaxNames);
                if (way.rows.Count == 0) AddRow(sign, way, i, null, way.isExit ? _layout.Style.exitWord : "");
            }
        }

        /// <summary>Adds up to <paramref name="most"/> places the road <paramref name="exit"/> leads
        /// to.</summary>
        private void AddExitRows(RoadSign sign, Entity node, Entity exit, SignWay into, int index, int most)
        {
            _roads.Destinations(node, exit, _places);
            for (int i = 0; i < _places.Count && i < most; i++)
                AddRow(sign, into, index, _places[i].isHighway ? SignRoads.NumberIn(_places[i].name) : null, _places[i].name);
        }

        /// <summary>Adds a shield and a name to a way, or what the player wrote in their
        /// place.</summary>
        private void AddRow(RoadSign sign, SignWay way, int index, string shield, string name)
        {
            int part = index * kRowsPerWay + way.rows.Count;
            way.rows.Add(new SignRow { shield = shield == null ? null : Shown(sign, kShieldParts + part, shield), text = Shown(sign, part, name) });
        }

        /// <summary>The number of an exit, or what the player wrote in its place; null without
        /// one.</summary>
        private string ShownNumber(RoadSign sign, SignWay way, int part) => way.isExit && way.number > 0 ? Shown(sign, part, way.number.ToString()) : null;

        // ----- further ahead ----------------------------------------------------------

        /// <summary>One sign with the distance, or two with many signs: as far ahead as the highway
        /// runs on without another exit.</summary>
        private void PlanAdvance(Entity node, Entity edge, SignWay on, float2 arriving, byte number, in SignOptions options, List<RoadSign> result)
        {
            bool many = options.density == TLMSetting.SignDensityEnum.Many;
            int most = many ? 2 : 1;
            SignDistance[] distances = _layout.Style.distances;
            float nearest = Before(_em.GetComponentData<Curve>(edge).m_Length) + kLeastBetween;
            int count = 0;
            // Without many signs the farthest distance is left out.
            for (int i = many ? 0 : 1; i < distances.Length && count < most; i++)
            {
                if (distances[i].metres < nearest || !TryGetStretchAhead(node, edge, distances[i].metres, out Stretch stretch)) continue;
                RoadSign sign = Begin(node, RoadSignKind.Advance, (byte)(number + i), arriving);
                var exit = new SignWay { isExit = true };
                // All exits of the junction on one sign, by the first place each leads to.
                int exits = _ways.Count - 1;
                for (int k = 0; k < _ways.Count; k++)
                {
                    if (_ways[k] == on) continue;
                    exit.number = _ways[k].number;
                    exit.angle = _ways[k].angle;
                    AddExitRows(sign, node, _ways[k].edge, exit, 0, exits > 1 ? 1 : SignRoads.kMaxNames);
                }
                if (exit.rows.Count == 0) AddRow(sign, exit, 0, null, _layout.Style.exitWord);
                exit.shownNumber = ShownNumber(sign, exit, kNumberParts);
                string distance = distances[i].text;
                if (!TryStand(sign, stretch, Side(options), stand => _layout.Advance(sign, exit, distance, stand), out _)) continue;
                End(sign, result);
                count++;
            }
        }

        /// <summary>The road so many metres before the junction along the highway. False when another
        /// exit, a side street or the start of the highway comes first.</summary>
        private bool TryGetStretchAhead(Entity node, Entity edge, float metres, out Stretch stretch)
        {
            stretch = default;
            for (int i = 0; i < kMaxRoadsBack; i++)
            {
                float length = _em.GetComponentData<Curve>(edge).m_Length;
                if (metres <= length)
                {
                    stretch = new Stretch { node = node, edge = edge, at = metres, most = length };
                    return true;
                }
                metres -= length;
                Entity before = RoadPath.OtherEnd(_em, edge, node);
                if (before == Entity.Null) return false;
                _roads.RoadsAt(before, _connected);
                _connected.Remove(edge);
                _arriving.Clear();
                for (int k = 0; k < _connected.Count; k++)
                    if (_roads.Arrives(before, _connected[k])) _arriving.Add(_connected[k]);
                Entity best = _roads.Continuation(before, edge, _arriving);
                if (best == Entity.Null) return false;
                for (int k = 0; k < _connected.Count; k++)
                    if (_connected[k] != best && _roads.Leaves(before, _connected[k])) return false;
                node = before;
                edge = best;
            }
            return false;
        }

        // ----- at the exit ------------------------------------------------------------

        private void PlanExits(Entity node, Entity edge, SignWay on, float2 arriving, byte number, in SignOptions options, List<RoadSign> result)
        {
            // Before the roads part, but not back to the sign before the exit.
            var before = new Stretch { node = node, edge = edge, at = kGoreFrom, most = Before(_em.GetComponentData<Curve>(edge).m_Length) - kApart };
            float3 middle = _em.GetComponentData<Node>(node).m_Position;
            for (int i = 0; i < _ways.Count; i++)
            {
                SignWay exit = _ways[i];
                if (exit == on) continue;
                RoadSign sign = Begin(node, RoadSignKind.Exit, number++, arriving);
                string word = Shown(sign, 0, _layout.Style.exitWord), shown = ShownNumber(sign, exit, 1);
                Action<SignStand> layout = stand => _layout.Exit(sign, exit, word, shown, stand);
                float outside = exit.angle < 0f ? -1f : 1f;
                // On the exit's inner side, as soon as the ground between it and the highway is open.
                var gore = new Stretch { node = node, edge = exit.edge, leaves = true, at = kGoreFrom, most = math.min(kGoreTo, _em.GetComponentData<Curve>(exit.edge).m_Length) };
                if (TryStand(sign, gore, -outside, layout, out Spot spot))
                {
                    // It is read from the highway, before the exit turns away.
                    if (!spot.isRaised) sign.rotation = Facing(arriving);
                }
                else
                {
                    before.least = before.at;
                    if (!TryStand(sign, before, outside, layout, out spot)) continue;
                    before.at = math.distance(spot.position.xz, middle.xz) + kApart;
                }
                End(sign, result);
            }
        }

        private bool TryGetPoint(Entity node, Entity edge, float metres, out float3 point)
        {
            var curve = _em.GetComponentData<Curve>(edge);
            point = default;
            if (metres > curve.m_Length) return false;
            float t = metres / math.max(curve.m_Length, 0.1f);
            point = MathUtils.Position(curve.m_Bezier, _em.GetComponentData<Edge>(edge).m_Start == node ? t : 1f - t);
            return true;
        }

        // ----- places -----------------------------------------------------------------

        /// <summary>The place on a road so many metres before the junction. False in a tunnel.</summary>
        private bool TryGetSpot(Entity edge, Entity node, float metres, out Spot spot)
        {
            spot = default;
            if (!TryGetRoad(edge, out NetCompositionData road) || IsTunnel(road)) return false;
            var curve = _em.GetComponentData<Curve>(edge);
            bool toStart = _em.GetComponentData<Edge>(edge).m_Start == node;
            float t = math.saturate(metres / math.max(curve.m_Length, 0.1f));
            if (!toStart) t = 1f - t;
            float2 along = math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, t).xz, new float2(0f, 1f));
            spot.position = MathUtils.Position(curve.m_Bezier, t);
            spot.forward = toStart ? -along : along;
            // The middle offset counts to the left of the way the road was drawn
            // (Net.GeometrySystem: width times 0.5 and -0.5, plus the offset).
            float toLeft = toStart ? -road.m_MiddleOffset : road.m_MiddleOffset;
            spot.left = road.m_Width * 0.5f + toLeft;
            spot.right = road.m_Width * 0.5f - toLeft;
            spot.isRaised = IsRaised(road);
            return true;
        }

        /// <summary>The next place to try along a stretch: the best one, then those farther and farther
        /// from it, to both sides in turn. False after the last.</summary>
        /// <param name="step">0 at first.</param>
        private bool TryGetNext(in Stretch stretch, ref int step, out Spot spot)
        {
            spot = default;
            float reach = stretch.leaves ? kGoreTo : kMostMoved;
            while (true)
            {
                float away = (step + 1) / 2 * kStep;
                if (away > reach) return false;
                float metres = stretch.at + ((step & 1) == 1 ? away : -away);
                step++;
                if (metres < stretch.least || metres > stretch.most || !TryGetSpot(stretch.edge, stretch.node, metres, out spot)) continue;
                if (!stretch.leaves) return true;
                // Turned round: its left is now its right.
                spot.forward = -spot.forward;
                (spot.left, spot.right) = (spot.right, spot.left);
                return true;
            }
        }

        private bool TryGetRoad(Entity edge, out NetCompositionData road)
        {
            road = default;
            if (!_em.HasComponent<Composition>(edge)) return false;
            Entity composition = _em.GetComponentData<Composition>(edge).m_Edge;
            if (!_em.HasComponent<NetCompositionData>(composition)) return false;
            road = _em.GetComponentData<NetCompositionData>(composition);
            return true;
        }

        private static bool IsTunnel(in NetCompositionData road) => (road.m_Flags.m_General & CompositionFlags.General.Tunnel) != 0;

        private static bool IsRaised(in NetCompositionData road) => (road.m_Flags.m_General & CompositionFlags.General.Elevated) != 0;

        private static float Side(in SignOptions options) => options.leftHandTraffic ? -1f : 1f;

        private static quaternion Facing(float2 forward) => quaternion.LookRotationSafe(new float3(-forward.x, 0f, -forward.y), new float3(0f, 1f, 0f));

        /// <summary>Hangs the boards of the ways over the road, where its posts have room beside
        /// it.</summary>
        private bool TryHang(RoadSign sign, in Stretch stretch, float side, bool isGantry)
        {
            int step = 0;
            while (TryGetNext(stretch, ref step, out Spot spot))
            {
                if (!TryGetOverRoad(spot, side, isGantry, out SignStand stand)) continue;
                _layout.Overhead(sign, _ways, _laneAt, stand);
                sign.position = spot.position;
                sign.rotation = Facing(spot.forward);
                return true;
            }
            return false;
        }

        /// <summary>Puts a sign on posts of its own beside the road, or on an arm over it on a bridge,
        /// at the first place with room for its board.</summary>
        /// <param name="side">1 for the right of the road, -1 for its left.</param>
        /// <param name="layout">Arranges the sign on what it stands on.</param>
        private bool TryStand(RoadSign sign, in Stretch stretch, float side, Action<SignStand> layout, out Spot spot)
        {
            // First for its width.
            Arrange(sign, layout, new SignStand { side = side });
            float half = sign.boards[0].size.x * 0.5f;
            int step = 0;
            while (TryGetNext(stretch, ref step, out spot))
            {
                if (spot.isRaised)
                {
                    if (!TryGetOverRoad(spot, side, isGantry: false, out SignStand arm)) continue;
                    Arrange(sign, layout, arm);
                    sign.position = spot.position;
                }
                else
                {
                    if (!TryGetFoot(spot, side * (spot.Half(side) + kBoardBeside + half), half + kBoardRoom, kTopBeside, out float3 foot)) continue;
                    sign.Lift(math.max(spot.position.y - foot.y, 0f));
                    sign.position = foot;
                }
                sign.rotation = Facing(spot.forward);
                return true;
            }
            return false;
        }

        private static void Arrange(RoadSign sign, Action<SignStand> layout, SignStand stand)
        {
            sign.boards.Clear();
            sign.bars.Clear();
            layout(stand);
        }

        /// <summary>The posts of a sign over the road. False when one of them has no room.</summary>
        /// <param name="side">Where the post of a sign with one stands: 1 on the right, -1 on the
        /// left.</param>
        private bool TryGetOverRoad(in Spot spot, float side, bool isGantry, out SignStand stand)
        {
            float beside = spot.isRaised ? kPostBesideBridge : kPostBeside;
            float most = spot.isRaised ? 0f : kMostBeside;
            stand = new SignStand
            {
                side = side,
                isGantry = isGantry,
                postLeft = -(spot.left + beside),
                postRight = spot.right + beside,
                left = -(spot.left + most),
                right = spot.right + most,
                isRaised = spot.isRaised,
            };
            return (!isGantry && side > 0f || TryGetPost(spot, stand.postLeft, out stand.footLeft))
                   && (!isGantry && side < 0f || TryGetPost(spot, stand.postRight, out stand.footRight));
        }

        /// <param name="foot">From the height of the road.</param>
        private bool TryGetPost(in Spot spot, float at, out float foot)
        {
            bool hasRoom = TryGetFoot(spot, at, kPostRoom, kTopOver, out float3 place);
            foot = place.y - spot.position.y - 0.3f;
            return hasRoom;
        }

        /// <summary>The ground beside a road, or a place at the side of a bridge. False on any road,
        /// and where the ground lies far below or above this one.</summary>
        /// <param name="at">Metres to the right of the middle of the road.</param>
        /// <param name="room">Metres around it that have to be free.</param>
        /// <param name="top">The highest point of the sign above the road.</param>
        private bool TryGetFoot(in Spot spot, float at, float room, float top, out float3 foot)
        {
            foot = spot.Beside(at);
            float road = spot.position.y;
            foot.y = spot.isRaised ? road - kBracket : _ground.Height(foot);
            // A road under a bridge does not matter to a post at the bridge's side.
            float lowest = spot.isRaised ? foot.y : math.min(foot.y, road) - kBelowFoot;
            bool isFree = _ground.IsOffRoad(foot, room, new Bounds1(lowest, math.max(foot.y, road) + top), onGround: !spot.isRaised);
            return isFree && foot.y >= road - kDeepest && foot.y <= road + kHighest;
        }

        // ----- what the player changed -----------------------------------------------

        /// <param name="heading">The way traffic arrives at the junction, by which the sign is known.</param>
        private RoadSign Begin(Entity node, RoadSignKind kind, byte number, float2 heading)
        {
            var sign = new RoadSign
            {
                id = new RoadSignId { node = node, kind = kind, number = number, heading = heading },
                castsShadow = true,
            };
            RoadSignUtils.Read(_em, sign.id, _edits);
            return sign;
        }

        private string Shown(RoadSign sign, int part, string automatic) => sign.Label(_edits, (byte)part, automatic);

        private void End(RoadSign sign, List<RoadSign> result)
        {
            sign.ReadChanges(_edits);
            sign.Finish();
            result.Add(sign);
        }
    }
}
