using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Game.UI;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;

namespace TrafficLanesMarkings.Systems.Signs
{
    /// <summary>A street or highway a road leads to.</summary>
    internal struct SignPlace
    {
        public string name;
        public bool isHighway;
    }

    /// <summary>
    /// What the signs need to know of the roads: which are highways, what they are called, where a
    /// highway has an exit (<see cref="IsExit"/>), and where that leads. An exit is followed to the first street it meets or the first other highway it
    /// joins; where it divides, both ways are followed.
    ///
    /// Remembers what it has read until <see cref="Forget"/>, and which roads, junctions and streets
    /// that were (<see cref="HasRead"/>): a change of one of them can change a sign far away. Main
    /// thread only.
    /// </summary>
    internal sealed class SignRoads
    {
        // Roads followed from an exit, or along the highway, before the search is given up.
        private const int kMaxSteps = 48;
        // The names one exit gets at most.
        public const int kMaxNames = 2;
        private const int kMaxForks = 3;
        // Metres of highway after which an exit is no ramp but a highway of its own.
        private const float kMaxRamp = 600f;
        // A road goes on from the way traffic arrives when the cosine of the angle between them is more
        // than this, as in Smart Road Signs (TryGetHighwayDestination).
        private const float kGoesOn = 0.15f;
        // Metres of width that make no road the smaller one.
        private const float kSameWidth = 0.5f;

        private readonly EntityManager _em;
        private readonly NameSystem _names;
        private readonly PrefabSystem _prefabs;
        private readonly HashSet<Entity> _read = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> _directions = new Dictionary<Entity, int>();
        private readonly Dictionary<Entity, Dictionary<Entity, int>> _exitNumbers = new Dictionary<Entity, Dictionary<Entity, int>>();
        // Scratch of IsExit.
        private readonly List<Entity> _meeting = new List<Entity>();
        private readonly List<Entity> _leaving = new List<Entity>();

        /// <summary>Set before each round of signs.</summary>
        public bool LeftHandTraffic;

        public SignRoads(EntityManager em, NameSystem names, PrefabSystem prefabs)
        {
            _em = em;
            _names = names;
            _prefabs = prefabs;
        }

        public void Forget()
        {
            _read.Clear();
            _directions.Clear();
            _exitNumbers.Clear();
        }

        public bool HasRead(Entity entity) => _read.Contains(entity);

        public bool IsRoad(Entity edge) => RouteUtils.IsRoad(_em, edge);

        /// <summary>A road with the game's highway rules.</summary>
        public bool IsHighway(Entity edge) => IsHighway(_em, edge);

        public static bool IsHighway(EntityManager em, Entity edge)
        {
            Entity prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab;
            return em.HasComponent<RoadData>(prefab) && (em.GetComponentData<RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;
        }

        /// <summary>1 when all traffic runs from the road's start to its end, -1 when it runs the other
        /// way, 0 for a road with both.</summary>
        public int Direction(Entity edge)
        {
            if (_directions.TryGetValue(edge, out int direction)) return direction;
            direction = RouteUtils.OneWayDirection(_em, edge);
            _directions.Add(edge, direction);
            return direction;
        }

        /// <summary>Whether traffic can drive from the junction into the road.</summary>
        public bool Leaves(Entity node, Entity edge)
        {
            int direction = Direction(edge);
            return direction == 0 || direction > 0 == (_em.GetComponentData<Edge>(edge).m_Start == node);
        }

        /// <summary>Whether traffic can drive from the road into the junction.</summary>
        public bool Arrives(Entity node, Entity edge)
        {
            int direction = Direction(edge);
            return direction == 0 || direction > 0 == (_em.GetComponentData<Edge>(edge).m_End == node);
        }

        /// <summary>The street or highway the road is part of, which has the name; Entity.Null for
        /// none.</summary>
        public Entity StreetOf(Entity edge)
        {
            if (!_em.HasComponent<Aggregated>(edge)) return Entity.Null;
            Entity street = _em.GetComponentData<Aggregated>(edge).m_Aggregate;
            return _em.Exists(street) ? street : Entity.Null;
        }

        /// <summary>The name as the game writes it on the map; null for a road that has none.</summary>
        public string NameOf(Entity edge)
        {
            _read.Add(edge);
            Entity street = StreetOf(edge);
            if (street == Entity.Null) return null;
            _read.Add(street);
            string name = _names.GetRenderedLabelName(street);
            // A name the game has no text for comes back as the key of that text.
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("Assets.", System.StringComparison.Ordinal) || name.Contains("[")) return null;
            return name.Trim();
        }

        /// <summary>The digits of a highway's name, which go on its shield; null without any.</summary>
        public static string NumberIn(string name)
        {
            if (name == null) return null;
            int first = 0;
            while (first < name.Length && !char.IsDigit(name[first])) first++;
            int end = first;
            while (end < name.Length && end - first < 3 && char.IsDigit(name[end])) end++;
            return end > first ? name.Substring(first, end - first) : null;
        }

        /// <summary>Lists the roads that meet at the junction with one of their ends.</summary>
        public void RoadsAt(Entity node, List<Entity> result)
        {
            result.Clear();
            _read.Add(node);
            if (!_em.HasBuffer<ConnectedEdge>(node)) return;
            var connected = _em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
                if (IsRoad(connected[i].m_Edge) && RouteUtils.Touches(_em, connected[i].m_Edge, node)) result.Add(connected[i].m_Edge);
        }

        /// <summary>Where the road that leaves the junction leads: the names of up to
        /// <see cref="kMaxNames"/> streets or highways. Without any, the road's own.</summary>
        public void Destinations(Entity node, Entity edge, List<SignPlace> result)
        {
            result.Clear();
            Follow(node, edge, StreetOf(edge), 0, 0f, result);
            if (result.Count == 0) Add(edge, result);
        }

        private void Add(Entity road, List<SignPlace> result)
        {
            string name = NameOf(road);
            if (name == null || result.Count >= kMaxNames || result.Exists(place => place.name == name)) return;
            result.Add(new SignPlace { name = name, isHighway = IsHighway(road) });
        }

        private void Follow(Entity node, Entity edge, Entity exitStreet, int forks, float metres, List<SignPlace> result)
        {
            var roads = new List<Entity>();
            for (int step = 0; step < kMaxSteps && result.Count < kMaxNames; step++)
            {
                _read.Add(edge);
                metres += _em.GetComponentData<Curve>(edge).m_Length;
                if (!IsHighway(edge) || metres > kMaxRamp)
                {
                    Add(edge, result);
                    return;
                }
                Entity next = RoadPath.OtherEnd(_em, edge, node);
                if (next == Entity.Null) return;
                RoadsAt(next, roads);
                roads.Remove(edge);
                bool joins = false;
                for (int i = roads.Count - 1; i >= 0; i--)
                {
                    if (Leaves(next, roads[i])) continue;
                    joins |= IsHighway(roads[i]);
                    roads.RemoveAt(i);
                }
                if (roads.Count == 0) return;
                // The widest street it meets, before any highway beside it.
                Entity street = WidestStreet(roads);
                if (street != Entity.Null)
                {
                    Add(street, result);
                    return;
                }
                if (roads.Count == 1 && joins && StreetOf(roads[0]) != exitStreet)
                {
                    Add(roads[0], result);
                    return;
                }
                if (roads.Count > 1)
                {
                    if (forks >= kMaxForks) return;
                    for (int i = 0; i < roads.Count; i++) Follow(next, roads[i], exitStreet, forks + 1, metres, result);
                    return;
                }
                node = next;
                edge = roads[0];
            }
        }

        private Entity WidestStreet(List<Entity> roads)
        {
            Entity widest = Entity.Null;
            float width = -1f;
            for (int i = 0; i < roads.Count; i++)
            {
                if (IsHighway(roads[i]) || NameOf(roads[i]) == null) continue;
                float itsWidth = SpeedLimitUtils.Width(_em, roads[i]);
                if (itsWidth <= width) continue;
                width = itsWidth;
                widest = roads[i];
            }
            return widest;
        }

        /// <summary>What comes next along a highway that leaves the junction: where its next exit
        /// leads, or the street it ends in. Null when there is nothing up to the edge of the
        /// map.</summary>
        public string NextAlong(Entity node, Entity edge)
        {
            var roads = new List<Entity>();
            for (int step = 0; step < kMaxSteps; step++)
            {
                _read.Add(edge);
                if (!IsHighway(edge)) return NameOf(edge);
                Entity next = RoadPath.OtherEnd(_em, edge, node);
                if (next == Entity.Null) return null;
                RoadsAt(next, roads);
                roads.Remove(edge);
                roads.RemoveAll(road => !Leaves(next, road));
                if (roads.Count == 0) return null;
                Entity on = Continuation(next, edge, roads);
                if (on == Entity.Null) return NameOf(roads[0]);
                for (int i = 0; i < roads.Count; i++)
                {
                    if (roads[i] == on) continue;
                    var places = new List<SignPlace>();
                    Destinations(next, roads[i], places);
                    if (places.Count > 0) return places[0].name;
                }
                node = next;
                edge = on;
            }
            return null;
        }

        /// <summary>Of these roads on the other side of the junction, the one that is the highway
        /// <paramref name="edge"/> there: none that is smaller than another of them
        /// (<see cref="IsSmaller"/>), then of the same name if there is one, and the straightest. The
        /// name alone does not tell: the game has a street go on into the straightest road, which can be
        /// a ramp (Net.AggregateSystem.GetBestConnectionEdge).</summary>
        public Entity Continuation(Entity node, Entity edge, List<Entity> beyond)
        {
            Entity street = StreetOf(edge), best = Entity.Null;
            float2 arriving = -Away(node, edge, 0f);
            float bestScore = float.MinValue;
            for (int i = 0; i < beyond.Count; i++)
            {
                Entity road = beyond[i];
                if (!IsHighway(road) || beyond.Exists(other => IsHighway(other) && IsSmaller(road, other))) continue;
                float score = math.dot(arriving, Away(node, road, kLookAhead));
                if (street != Entity.Null && StreetOf(road) == street) score += 2f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = road;
            }
            return best;
        }

        /// <summary>
        /// Whether traffic that arrives on the road comes to an exit: it is on a highway, the highway
        /// goes on, and every other road there is a ramp, one of which leaves it. A ramp is what it is
        /// for Smart Road Signs, a one-way highway with "ramp" in its name; the game's own roads have no
        /// such names, so one of a narrower type than the highway is a ramp too. As for that mod, a ramp
        /// that joins the highway at the same place changes nothing. Where any other road brings traffic
        /// in, the highway splits into equal roads, or a street meets it, it is an ordinary junction. At
        /// a highway with traffic both ways a ramp is on the side that is driven on, or it is a turn
        /// across the other direction.
        /// </summary>
        /// <param name="on">The road that goes on as the highway.</param>
        public bool IsExit(Entity node, Entity edge, out Entity on)
        {
            on = Entity.Null;
            if (!IsHighway(edge) || !Arrives(node, edge)) return false;
            RoadsAt(node, _meeting);
            _meeting.Remove(edge);
            if (_meeting.Count < 2) return false;
            _leaving.Clear();
            for (int i = 0; i < _meeting.Count; i++)
                if (Leaves(node, _meeting[i])) _leaving.Add(_meeting[i]);
            on = Continuation(node, edge, _leaving);
            float2 arriving = -Away(node, edge, 0f);
            if (on == Entity.Null || math.dot(arriving, Away(node, on, 0f)) <= kGoesOn) return false;
            bool isTwoWay = Direction(edge) == 0, hasExit = false;
            for (int i = 0; i < _meeting.Count; i++)
            {
                Entity ramp = _meeting[i];
                if (ramp == on) continue;
                if (!IsHighway(ramp) || Direction(ramp) == 0 || !IsSmaller(ramp, on)) return false;
                bool leaves = Leaves(node, ramp);
                // Both the way out and the way in run on with the highway.
                float2 along = leaves ? Away(node, ramp, 0f) : -Away(node, ramp, 0f);
                if (math.dot(arriving, along) <= kGoesOn) return false;
                if (isTwoWay && IsRightOf(node, ramp, on) == LeftHandTraffic) return false;
                hasExit |= leaves;
            }
            return hasExit;
        }

        /// <summary>Whether a road is the ramp of two highways: the one that is called so, or else the
        /// one of a narrower type.</summary>
        private bool IsSmaller(Entity edge, Entity other)
        {
            bool isCalledRamp = IsCalledRamp(edge);
            return isCalledRamp != IsCalledRamp(other) ? isCalledRamp : TypeWidth(edge) < TypeWidth(other) - kSameWidth;
        }

        /// <summary>The width of the road's type on the ground. As built, the same road has another one
        /// on a bridge.</summary>
        private float TypeWidth(Entity edge) => _em.GetComponentData<NetGeometryData>(_em.GetComponentData<PrefabRef>(edge).m_Prefab).m_DefaultWidth;

        private bool IsCalledRamp(Entity edge)
            => _prefabs.TryGetPrefab(_em.GetComponentData<PrefabRef>(edge).m_Prefab, out PrefabBase prefab) && prefab != null
               && prefab.name.IndexOf("ramp", System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Whether a road leaves the junction on the right of another one.</summary>
        private bool IsRightOf(Entity node, Entity edge, Entity other)
        {
            float2 away = Away(node, other, kLookAhead);
            return math.dot(Away(node, edge, kLookAhead), new float2(away.y, -away.x)) > 0f;
        }

        // Metres from a junction at which the roads that leave it lie apart.
        public const float kLookAhead = 40f;

        /// <summary>The direction from the junction along the road: at the junction itself, or to the
        /// point so many metres along.</summary>
        public float2 Away(Entity node, Entity edge, float metres)
        {
            var curve = _em.GetComponentData<Curve>(edge);
            bool fromStart = _em.GetComponentData<Edge>(edge).m_Start == node;
            if (metres <= 0f)
            {
                float3 tangent = fromStart ? Colossal.Mathematics.MathUtils.StartTangent(curve.m_Bezier) : -Colossal.Mathematics.MathUtils.EndTangent(curve.m_Bezier);
                return math.normalizesafe(tangent.xz);
            }
            float t = math.min(metres / math.max(curve.m_Length, 1f), 1f);
            float3 point = Colossal.Mathematics.MathUtils.Position(curve.m_Bezier, fromStart ? t : 1f - t);
            float3 start = fromStart ? curve.m_Bezier.a : curve.m_Bezier.d;
            return math.normalizesafe(point.xz - start.xz);
        }

        /// <summary>The number of the exit at the junction: exits (<see cref="IsExit"/>) are counted along
        /// the highway. 0 for a highway the game gave no street.</summary>
        public int ExitNumber(Entity node, Entity edge)
        {
            Entity street = StreetOf(edge);
            if (street == Entity.Null || !_em.HasBuffer<AggregateElement>(street)) return 0;
            if (!_exitNumbers.TryGetValue(street, out Dictionary<Entity, int> numbers))
            {
                numbers = CountExits(street);
                _exitNumbers.Add(street, numbers);
            }
            return numbers.TryGetValue(node, out int number) ? number : 0;
        }

        private Dictionary<Entity, int> CountExits(Entity street)
        {
            var numbers = new Dictionary<Entity, int>();
            var elements = _em.GetBuffer<AggregateElement>(street, isReadOnly: true);
            var edges = new List<Entity>(elements.Length);
            for (int i = 0; i < elements.Length; i++)
                if (IsRoad(elements[i].m_Edge)) edges.Add(elements[i].m_Edge);
            var roads = new List<Entity>();
            for (int i = 0; i < edges.Count; i++)
            {
                var ends = _em.GetComponentData<Edge>(edges[i]);
                // In the order of the road: the end it shares with the one before comes first.
                bool turned = i > 0 && RouteUtils.Touches(_em, edges[i - 1], ends.m_End)
                              || i == 0 && edges.Count > 1 && RouteUtils.Touches(_em, edges[1], ends.m_Start);
                Count(turned ? ends.m_End : ends.m_Start, street, numbers, roads);
                Count(turned ? ends.m_Start : ends.m_End, street, numbers, roads);
            }
            return numbers;
        }

        private void Count(Entity node, Entity street, Dictionary<Entity, int> numbers, List<Entity> roads)
        {
            if (numbers.ContainsKey(node)) return;
            RoadsAt(node, roads);
            for (int i = 0; i < roads.Count; i++)
            {
                if (StreetOf(roads[i]) != street || !IsExit(node, roads[i], out _)) continue;
                numbers.Add(node, numbers.Count + 1);
                return;
            }
        }
    }
}
