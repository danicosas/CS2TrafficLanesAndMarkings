using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Works out the roundabout as the first game's Roundabout Builder does:
    //
    //   - GraphTraveller2: from the junction along all roads to the first node outside the circle.
    //     What lies between nodes inside goes, further junctions included, so the two carriageways
    //     of a divided road become one roundabout. A road that ends inside is refused here; the
    //     first game removed it.
    //   - EdgeIntersections2: a road that leaves the circle is cut where it crosses it, and the part
    //     outside is joined to the ring there. When less than 16 m of it are left and nothing else
    //     meets at its outer node, it is made into one road with the next. The first game did that
    //     whatever the next road was; here it has to be of the same kind, as in Remove node.
    //   - FinalConnector: the cuts are joined in their order round the circle by arcs, with nodes in
    //     between where two are further apart than a road can be long or than a quarter turn.
    //
    // Any node of a road will do, as in the first game: also a bend, or the end of a road.
    //
    // Heights: all of the ring is as high as the junction, or lies on the ground, as with the first
    // game's "follow terrain", which is off there too unless it is ticked.
    //
    // A footpath that ends at the junction is cut at the outer edge of the ring and keeps an end of
    // its own there: the game ties the end of a path to a road it touches by itself
    // (LocalConnectData), and a new node takes its kind from one of the definitions that name it, so
    // it could become a node of the path, which carries no traffic and no power
    // (GenerateNodesSystem.CreateNodesJob).
    public partial class RoundaboutToolSystem
    {
        // EdgeIntersections2.MIN_BEZIER_LENGTH, in metres.
        private const float kShortLeg = 16f;
        // GraphTraveller2.RECURSION_TRESHOLD.
        private const int kMaxNodes = 300;
        // What is left in the middle of the ring at least, as a radius in metres. The game builds no
        // road whose inner edge runs backwards (ValidationHelpers.CheckSegmentShape).
        private const float kLeastIsland = 2f;
        // Slack the game allows when it measures a course against a road type's lengths
        // (CourseSplitSystem.TryAddCoursePhase2), and its slope (ValidationHelpers.ValidateEdge).
        private const float kLengthMargin = 0.16f;
        private const float kSlopeMargin = 0.0005f;

        /// <summary>A road that begins or ends at the ring.</summary>
        private struct Leg
        {
            public Entity edge;
            /// <summary>The road runs towards the ring: its end is cut, not its start.</summary>
            public bool endsAtRing;
            /// <summary>The node it keeps.</summary>
            public Entity outer;
            /// <summary>The next road, when the two become one, and whether it was drawn the other
            /// way; otherwise Entity.Null.</summary>
            public Entity next;
            public bool nextTurned;
            /// <summary>The road beyond the ring, in the direction it was drawn, and its end at the
            /// ring.</summary>
            public Bezier4x3 curve;
            public float3 place;
        }

        private readonly List<Leg> _legs = new List<Leg>();
        // The roads of the ring, in the direction their type has to run.
        private readonly List<Bezier4x3> _arcs = new List<Bezier4x3>();
        // What goes as a whole.
        private readonly List<Entity> _goneRoads = new List<Entity>();
        private readonly List<Entity> _goneNodes = new List<Entity>();

        // Scratch.
        private readonly HashSet<Entity> _seen = new HashSet<Entity>();
        private readonly HashSet<Entity> _inside = new HashSet<Entity>();
        private readonly Stack<Entity> _open = new Stack<Entity>();
        private readonly List<RingCurves.Stop> _stops = new List<RingCurves.Stop>();
        private readonly List<float> _sweeps = new List<float>();

        /// <summary>Works out the ring that is asked for. Returns why there can be none (a message
        /// key), or null.</summary>
        private string PlanRing(Request request)
        {
            _legs.Clear();
            _arcs.Clear();
            _goneRoads.Clear();
            _goneNodes.Clear();
            _stops.Clear();
            if (!RoadTypeList.CanBuild(EntityManager, request.road)) return kMessageNoRoad;
            var ring = EntityManager.GetComponentData<NetGeometryData>(request.road);
            float half = ring.m_DefaultWidth * 0.5f;
            if (request.radius < half + kLeastIsland) return kMessageTooSmall;

            float3 centre = EntityManager.GetComponentData<Node>(request.centre).m_Position;
            string refusal = WalkInside(request, centre, half);
            for (int i = 0; i < _legs.Count && refusal == null; i++) refusal = CutLeg(i, request, centre, half);
            return refusal ?? LayRing(request, centre, ring);
        }

        /// <summary>Whether everything the plan names is still there.</summary>
        private bool IsPlanCurrent()
            => !_legs.Exists(leg => IsGone(leg.edge) || IsGone(leg.outer) || (leg.next != Entity.Null && IsGone(leg.next))) && !_goneRoads.Exists(IsGone);

        /// <summary>Why the node cannot go (a message key), or null.</summary>
        private string CheckNode(Entity node)
        {
            if (RoadDefinitions.HasOwner(EntityManager, node)) return kMessageOwned;
            // Where the network leaves the map, and nodes inside a bridge of fixed pieces.
            return EntityManager.HasComponent<Game.Net.OutsideConnection>(node) || EntityManager.HasComponent<Fixed>(node) ? kMessageFixed : null;
        }

        /// <summary>Why the road cannot be cut or removed (a message key), or null.</summary>
        private string CheckRoad(Entity edge)
        {
            if (RoadDefinitions.HasOwner(EntityManager, edge)) return kMessageOwned;
            if (!EntityManager.HasComponent<Road>(edge) && !IsPath(edge)) return kMessageTrack;
            Entity prefab = PrefabOf(edge);
            return EntityManager.HasComponent<NetGeometryData>(prefab) && RoadDefinitions.CanMakeAgain(EntityManager, edge, prefab) ? null : kMessageUnsupported;
        }

        private Entity PrefabOf(Entity edge) => EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab;

        private bool IsPath(Entity edge) => EntityManager.HasComponent<PathwayData>(PrefabOf(edge));

        /// <summary>Finds what lies inside the circle and the roads that leave it.</summary>
        private string WalkInside(Request request, float3 centre, float half)
        {
            _seen.Clear();
            _inside.Clear();
            _open.Clear();
            _inside.Add(request.centre);
            _open.Push(request.centre);
            while (_open.Count > 0)
            {
                Entity node = _open.Pop();
                _goneNodes.Add(node);
                if (_goneNodes.Count > kMaxNodes) return kMessageTooLarge;
                string refusal = CheckNode(node);
                if (refusal != null) return refusal;

                int count = 0;
                bool road = false;
                var connected = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
                for (int i = 0; i < connected.Length; i++)
                {
                    Entity edge = connected[i].m_Edge;
                    if (!RoadArrangement.EndsAt(EntityManager, edge, node)) continue;
                    count++;
                    road = EntityManager.HasComponent<Road>(edge);
                    if (!_seen.Add(edge)) continue;
                    refusal = CheckRoad(edge);
                    if (refusal != null) return refusal;

                    Entity other = RoadPath.OtherEnd(EntityManager, edge, node);
                    float distance = other == Entity.Null ? 0f : math.distance(EntityManager.GetComponentData<Node>(other).m_Position.xz, centre.xz);
                    if (distance > (IsPath(edge) ? request.radius + half : request.radius))
                    {
                        _legs.Add(new Leg { edge = edge, outer = other });
                        continue;
                    }
                    _goneRoads.Add(edge);
                    // A path can end under the ring itself, at a node that may have more to it.
                    if (other != Entity.Null && distance <= request.radius && _inside.Add(other)) _open.Push(other);
                }
                if (node != request.centre && count == 1 && road) return kMessageRoadEnds;
            }
            return null;
        }

        /// <summary>Works out what stays of a road that leaves the circle.</summary>
        private string CutLeg(int index, Request request, float3 centre, float half)
        {
            Leg leg = _legs[index];
            var geometry = EntityManager.GetComponentData<NetGeometryData>(PrefabOf(leg.edge));
            var whole = EntityManager.GetComponentData<Curve>(leg.edge).m_Bezier;
            bool isPath = IsPath(leg.edge);
            leg.endsAtRing = EntityManager.GetComponentData<Edge>(leg.edge).m_Start == leg.outer;
            if (!RingCurves.TryCut(whole, centre.xz, isPath ? request.radius + half : request.radius, outsideIsEnd: !leg.endsAtRing, out float cut)) return kMessageTooLarge;
            leg.place = MathUtils.Position(whole, cut);
            leg.place.y = HeightAt(request, leg.place, centre.y);

            var piece = MathUtils.Cut(whole, leg.endsAtRing ? new float2(0f, cut) : new float2(cut, 1f));
            // Half of the ring's road lies over the piece.
            float shortest = math.max(geometry.m_DefaultWidth * 0.5f, geometry.m_EdgeLengthRange.min) + (isPath ? 0f : half);
            if (MathUtils.Length(piece.xz) < math.max(shortest, kShortLeg)) JoinNext(ref leg, geometry, ref piece);
            if (MathUtils.Length(piece.xz) < shortest) return kMessageTooLarge;
            if (leg.endsAtRing) piece.d = leg.place;
            else piece.a = leg.place;

            bool elevated = (new JoinedPart(leg.edge, turned: false).HeightKind(EntityManager, geometry).m_General & CompositionFlags.General.Elevated) != 0;
            switch (EditNetworkToolSystem.CheckCurve(geometry, elevated, whole, piece))
            {
                case EditNetworkToolSystem.CurveLimit.TooShort: return kMessageTooLarge;
                case EditNetworkToolSystem.CurveLimit.TooLong: return kMessageTooLong;
                case EditNetworkToolSystem.CurveLimit.TooSteep: return kMessageSteep;
            }
            leg.curve = piece;
            _legs[index] = leg;
            if (!isPath) _stops.Add(new RingCurves.Stop { place = leg.place, half = geometry.m_DefaultWidth * 0.5f });
            return null;
        }

        /// <summary>Makes a short piece into one road with the next, where the two are alike and
        /// nothing else meets between them; otherwise it stays as it is.</summary>
        private void JoinNext(ref Leg leg, NetGeometryData geometry, ref Bezier4x3 piece)
        {
            if (CheckNode(leg.outer) != null) return;
            Entity next = Entity.Null;
            // Every connection counts, also a path that only touches the side of a road there.
            var connected = EntityManager.GetBuffer<ConnectedEdge>(leg.outer, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (edge == leg.edge || EntityManager.HasComponent<Deleted>(edge)) continue;
                if (next != Entity.Null) return;
                next = edge;
            }
            // One that leaves the circle as well has its own cut.
            if (next == Entity.Null || _seen.Contains(next) || !RoadArrangement.EndsAt(EntityManager, next, leg.outer)
                || CheckRoad(next) != null || PrefabOf(next) != PrefabOf(leg.edge)) return;
            Entity far = RoadPath.OtherEnd(EntityManager, next, leg.outer);
            if (far == Entity.Null) return;

            var ends = EntityManager.GetComponentData<Edge>(next);
            bool turned = (leg.endsAtRing ? ends.m_End : ends.m_Start) != leg.outer;
            if (turned && (geometry.m_Flags & Game.Net.GeometryFlags.Asymmetric) != 0) return;
            var own = new JoinedPart(leg.edge, turned: false);
            var other = new JoinedPart(next, turned);
            var kind = own.HeightKind(EntityManager, geometry);
            if (!own.HasSameUpgrades(EntityManager, other) || kind != other.HeightKind(EntityManager, geometry)) return;

            var curve = other.Curve(EntityManager);
            var joined = leg.endsAtRing ? EditNetworkToolSystem.JoinCurves(curve, piece) : EditNetworkToolSystem.JoinCurves(piece, curve);
            float longest = (kind.m_General & CompositionFlags.General.Elevated) != 0 ? geometry.m_ElevatedLength : geometry.m_EdgeLengthRange.max;
            if (longest > 0f && MathUtils.Length(joined.xz) > longest + kLengthMargin) return;

            _seen.Add(next);
            _goneNodes.Add(leg.outer);
            leg.next = next;
            leg.nextTurned = turned;
            leg.outer = far;
            piece = joined;
        }

        /// <summary>Lays the arcs from cut to cut.</summary>
        private string LayRing(Request request, float3 centre, NetGeometryData ring)
        {
            bool leftHandTraffic = _cityConfigurationSystem.leftHandTraffic;
            // On the left of the road traffic goes round clockwise, seen from above.
            float side = leftHandTraffic ? -1f : 1f;
            float longest = math.min(ring.m_EdgeLengthRange.max, ring.m_ElevatedLength);
            RingCurves.Divide(_stops, centre, request.radius, side, longest > 0f ? longest : float.MaxValue, _sweeps);
            for (int i = 0; i < _stops.Count; i++)
            {
                var stop = _stops[i];
                stop.place.y = HeightAt(request, stop.place, centre.y);
                _stops[i] = stop;
            }

            bool forward = RingRoadTypes.RunsForward(EntityManager, request.road, leftHandTraffic);
            for (int i = 0; i < _stops.Count; i++)
            {
                var from = _stops[i];
                var to = _stops[(i + 1) % _stops.Count];
                float length = math.abs(_sweeps[i]) * request.radius;
                if (length < from.half + to.half + ring.m_EdgeLengthRange.min + kLengthMargin) return kMessageTooClose;
                if (ring.m_MaxSlopeSteepness != 0f && math.abs(to.place.y - from.place.y) / length >= ring.m_MaxSlopeSteepness + kSlopeMargin) return kMessageSteep;
                var arc = ConnectionCurves.Arc(from.place, RingCurves.AngleOf(from.place, centre), to.place, _sweeps[i], request.radius);
                _arcs.Add(forward ? arc : MathUtils.Invert(arc));
            }
            return null;
        }

        private float HeightAt(Request request, float3 place, float level) => request.followGround ? GroundHeight(place) : level;

        private float GroundHeight(float3 place)
        {
            var heights = _terrainSystem.GetHeightData();
            return TerrainUtils.SampleHeight(ref heights, place);
        }
    }
}
