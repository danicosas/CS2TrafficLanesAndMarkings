using System;
using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>The shape of the road Connect builds. The numbers are part of the UI contract
    /// (hooks/useEditNetwork.ts); add at the end.</summary>
    public enum ConnectShape
    {
        /// <summary>One smooth road that leaves and arrives in the direction of the two
        /// ends.</summary>
        Curve = 0,
        /// <summary>Round a circle, as many times as the height difference asks for, and
        /// straight on to the second end.</summary>
        Loop = 1,
    }

    // Connect: the third mode of Edit Network, after Network Tools' Connect tool. Click a road
    // end or junction, click a second one; the preview shows the new road, the next click builds
    // it. Which way the road leaves an end depends on what is there, see DirectionOf.
    //
    // The road is an ordinary new road of the game: definitions that name the two nodes, marked
    // as something to pay for (CreationFlags.SubElevation). The curve, and the first and last
    // piece of a loop, make a junction where they cross another road at the same height, as with
    // the game's road tool. The pieces of a loop in between do not (DisableMerge at both ends,
    // see CourseSplitSystem), as in Network Tools; the game refuses such a crossing.
    //
    // Heights: a course says at its ends how high above the ground it is, and the game lays the
    // road between them accordingly, then measures the real elevations itself
    // (CourseSplitSystem.CourseHeightData, CalculateElevation). Both ends raised: the road stays
    // on or above the line between them and follows the ground where that is higher; so the
    // curve. One end raised and the other sunk: it lies on the line whatever the ground does; so
    // the loop, whose turns have to keep their distance.
    //
    // From or to a node of a building whose roads are open to the tools the new road is the
    // building's as well; only such a road may lie on its lot.
    //
    // Settings at the two junctions name the roads they are for, and those stay as they are, so
    // nothing is dropped there and no notice comes up.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintConnect = "editNetwork.connect";
        public const string kHintConnectSecond = "editNetwork.connect.second";
        public const string kHintConnectBuild = "editNetwork.connect.build";
        public const string kMessageConnectPoint = "editNetwork.connect.point";
        public const string kMessageConnectNotRoad = "editNetwork.connect.notRoad";
        public const string kMessageConnectOwned = "editNetwork.connect.owned";
        public const string kMessageConnectUnsupported = "editNetwork.connect.unsupported";
        public const string kMessageConnectSame = "editNetwork.connect.same";
        public const string kMessageConnectJoined = "editNetwork.connect.joined";
        public const string kMessageConnectTooClose = "editNetwork.connect.tooClose";
        public const string kMessageConnectSteep = "editNetwork.connect.steep";
        public const string kMessageConnectLoopInside = "editNetwork.connect.loopInside";
        public const string kMessageConnectLoopSteep = "editNetwork.connect.loopSteep";
        public const string kMessageConnectLoopTight = "editNetwork.connect.loopTight";
        public const string kMessageConnectGround = "editNetwork.connect.ground";
        public const string kMessageConnectRefused = "editNetwork.connect.refused";

        /// <summary>Radius of the loop, in metres.</summary>
        public const int kLoopRadiusMin = 15;
        public const int kLoopRadiusMax = 300;
        private const int kLoopRadiusDefault = 60;

        // Two ends closer than this have no road between them, in metres.
        private const float kConnectMinDistance = 1f;

        /// <summary>A road to build: between what, and how. The default is no road.</summary>
        private struct Connection : IEquatable<Connection>
        {
            public Entity start;
            public Entity end;
            public Entity road;
            /// <summary>What the road will belong to, or Entity.Null.</summary>
            public Entity owner;
            public ConnectShape shape;
            public int radius;
            public bool otherSide;

            public bool Equals(Connection other)
                => start == other.start && end == other.end && road == other.road && owner == other.owner
                   && shape == other.shape && radius == other.radius && otherSide == other.otherSide;
        }

        public ConnectShape ConnectShape { get; private set; }
        public int LoopRadius { get; private set; } = kLoopRadiusDefault;
        /// <summary>The loop turns away from the second end instead of towards it.</summary>
        public bool LoopOtherSide { get; private set; }
        /// <summary>The road type the player picked, or Entity.Null for that of the first
        /// end.</summary>
        public Entity ConnectRoad { get; private set; }

        private Entity _connectStart;
        private Entity _connectEnd;
        // The junction under the cursor a click would pick, or Entity.Null.
        private Entity _hoveredEnd;
        // The road a click would build, and the one the current preview was written for.
        private Connection _connection;
        private Connection _previewConnection;
        // The course of _connection, piece by piece.
        private readonly List<Bezier4x3> _connectPieces = new List<Bezier4x3>();
        // Both ends are picked and the message on screen says why there is no road.
        private bool _connectRefused;

        private string ConnectHintKey => _connectStart == Entity.Null ? kHintConnect
            : _connectEnd == Entity.Null ? kHintConnectSecond : kHintConnectBuild;

        // From the tool's window.
        public void SetConnectShape(ConnectShape shape) => ConnectShape = shape;
        public void SetLoopRadius(int metres) => LoopRadius = math.clamp(metres, kLoopRadiusMin, kLoopRadiusMax);
        public void SetLoopOtherSide(bool otherSide) => LoopOtherSide = otherSide;
        public void SetConnectRoad(Entity prefab) => ConnectRoad = prefab;

        private void ClearConnection()
        {
            _connectStart = Entity.Null;
            _connectEnd = Entity.Null;
            _connection = default;
            _connectRefused = false;
        }

        /// <summary>Takes back the end picked last; false when there is none.</summary>
        private bool StepBackConnection()
        {
            if (_connectStart == Entity.Null) return false;
            if (_connectEnd != Entity.Null) _connectEnd = Entity.Null;
            else _connectStart = Entity.Null;
            _connection = default;
            _connectRefused = false;
            ShowMessage(null);
            return true;
        }

        private void UpdateConnect()
        {
            if (IsGone(_connectStart) || IsGone(_connectEnd)) ClearConnection();
            if (_connectEnd == Entity.Null)
            {
                UpdateEndHover();
                return;
            }
            _refusal = PlanConnection(out _connection);
            // Says why there is no road for as long as that is so; what a click was refused for
            // goes away by itself.
            if (_refusal != null) ShowMessage(_refusal);
            else if (_connectRefused) ShowMessage(null);
            _connectRefused = _refusal != null;
        }

        private bool IsGone(Entity node)
            => node != Entity.Null && (!EntityManager.HasComponent<Node>(node) || EntityManager.HasComponent<Deleted>(node));

        private void UpdateEndHover()
        {
            Entity node = ResolveHoveredJunction();
            if (node == Entity.Null)
            {
                if (HitSomething) _refusal = kMessageConnectPoint;
                return;
            }
            _ringPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _ringDiameter = JunctionUtils.RingDiameter(EntityManager, node);
            _refusal = CheckEnd(node);
            if (_refusal == null && _connectStart != Entity.Null) _refusal = CheckPair(_connectStart, node);
            if (_refusal == null) _hoveredEnd = node;
        }

        /// <summary>Why no road can start at the junction (a message key), or null.</summary>
        private string CheckEnd(Entity node)
        {
            if (!EntityManager.HasComponent<Road>(node)) return kMessageConnectNotRoad;
            if (BuildingRoads.IsLocked(EntityManager, node)) return kMessageConnectOwned;
            return FindOpenRoad(node, out bool owned) != Entity.Null ? null : owned ? kMessageConnectOwned : kMessageConnectUnsupported;
        }

        private string CheckPair(Entity start, Entity end)
        {
            if (start == end) return kMessageConnectSame;
            if (HaveTwoOwners(start, end)) return kMessageBuildingMixed;
            return AreConnected(start, end) ? kMessageConnectJoined : null;
        }

        /// <summary>A road at the junction that is open to the tools and that Add node could
        /// split, or Entity.Null: at a junction of nothing but tunnels or bridges made of fixed
        /// pieces there is nothing to build on. <paramref name="owned"/>: a road was passed over
        /// because it belongs to a building.</summary>
        private Entity FindOpenRoad(Entity node, out bool owned)
        {
            owned = false;
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected)) return Entity.Null;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!EndsAt(edge, node) || !EntityManager.HasComponent<Road>(edge)) continue;
                if (BuildingRoads.IsLocked(EntityManager, edge)) owned = true;
                else if (CanSplit(edge, EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab)) return edge;
            }
            return Entity.Null;
        }

        private bool EndsAt(Entity edge, Entity node)
        {
            if (EntityManager.HasComponent<Deleted>(edge)) return false;
            var ends = EntityManager.GetComponentData<Edge>(edge);
            return ends.m_Start == node || ends.m_End == node;
        }

        /// <summary>Works out the road between the two picked ends and lays its course into
        /// <see cref="_connectPieces"/>. Returns why there is none (a message key), or
        /// null.</summary>
        private string PlanConnection(out Connection connection)
        {
            connection = default;
            string refusal = CheckEnd(_connectStart) ?? CheckEnd(_connectEnd) ?? CheckPair(_connectStart, _connectEnd);
            if (refusal != null) return refusal;
            Entity road = RoadTypeOf(_connectStart);
            if (road == Entity.Null) return kMessageConnectUnsupported;
            Entity owner = HasOwner(_connectStart) ? OwnerOf(_connectStart) : OwnerOf(_connectEnd);
            if (owner != Entity.Null && (IsOffBuildingLevel(owner, road, _connectStart) || IsOffBuildingLevel(owner, road, _connectEnd))) return kMessageBuildingHeight;

            float3 start = EntityManager.GetComponentData<Node>(_connectStart).m_Position;
            float3 end = EntityManager.GetComponentData<Node>(_connectEnd).m_Position;
            if (math.distance(start.xz, end.xz) < kConnectMinDistance) return kMessageConnectTooClose;
            float maxSlope = EntityManager.GetComponentData<NetGeometryData>(road).m_MaxSlopeSteepness;
            float3 startDirection = DirectionOf(_connectStart, start, end);

            bool loop = ConnectShape == ConnectShape.Loop;
            if (loop)
            {
                switch (ConnectionCurves.TryLoop(start, startDirection, end, maxSlope, LoopRadius, LoopOtherSide, _connectPieces))
                {
                    case LoopResult.EndInside: return kMessageConnectLoopInside;
                    case LoopResult.TooSteep: return kMessageConnectLoopSteep;
                    case LoopResult.TurnsTooClose: return kMessageConnectLoopTight;
                }
            }
            else
            {
                var curve = ConnectionCurves.Smooth(start, startDirection, end, DirectionOf(_connectEnd, end, start));
                if (maxSlope > 0f && math.abs(end.y - start.y) > maxSlope * MathUtils.Length(curve.xz)) return kMessageConnectSteep;
                _connectPieces.Clear();
                _connectPieces.Add(curve);
            }

            connection = new Connection
            {
                start = _connectStart,
                end = _connectEnd,
                road = road,
                owner = owner,
                shape = ConnectShape,
                radius = loop ? LoopRadius : 0,
                otherSide = loop && LoopOtherSide,
            };
            return null;
        }

        /// <summary>The road type to build: the one picked, or that of the first end. A junction
        /// has the type of one of its roads; where a tool cannot build that, the type of a road
        /// it can.</summary>
        private Entity RoadTypeOf(Entity start)
        {
            if (RoadTypeList.CanBuild(EntityManager, ConnectRoad)) return ConnectRoad;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(start).m_Prefab;
            if (RoadTypeList.CanBuild(EntityManager, prefab)) return prefab;
            prefab = EntityManager.GetComponentData<PrefabRef>(FindOpenRoad(start, out _)).m_Prefab;
            return RoadTypeList.CanBuild(EntityManager, prefab) ? prefab : Entity.Null;
        }

        /// <summary>Which way a road leaves the junction, as in Network Tools
        /// (ComputeNodeDirection). A road end: straight on. Between two roads: square to them,
        /// on the side of <paramref name="other"/>. Where more roads meet: towards it.</summary>
        private float3 DirectionOf(Entity node, float3 position, float3 other)
        {
            float3 toOther = math.normalizesafe(other - position, new float3(1f, 0f, 0f));
            int count = 0;
            Entity road = Entity.Null;
            var connected = EntityManager.GetBuffer<ConnectedEdge>(node, true);
            for (int i = 0; i < connected.Length; i++)
            {
                if (!EndsAt(connected[i].m_Edge, node)) continue;
                if (count++ == 0) road = connected[i].m_Edge;
            }
            if (count != 1 && count != 2) return toOther;

            // Away from the road, as if it went on past the node.
            var curve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
            float3 onward = EntityManager.GetComponentData<Edge>(road).m_End == node ? MathUtils.EndTangent(curve) : -MathUtils.StartTangent(curve);
            onward = math.normalizesafe(onward, toOther);
            if (count == 1) return onward;

            float3 square = other - position;
            square -= onward * math.dot(square, onward);
            // The other end lies along the road: either side will do.
            if (math.lengthsq(square) < 0.0001f) square = math.cross(onward, math.up());
            return math.normalizesafe(square, toOther);
        }

        private void WriteConnection(EntityCommandBuffer commandBuffer)
        {
            float raised = EntityManager.GetComponentData<NetGeometryData>(_connection.road).m_ElevationLimit;
            // See the note on heights at the top.
            float endElevation = _connection.shape == ConnectShape.Loop ? -raised : raised;
            const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight;
            int last = _connectPieces.Count - 1;
            for (int i = 0; i <= last; i++)
            {
                var curve = _connectPieces[i];
                Entity definition = commandBuffer.CreateEntity();
                commandBuffer.AddComponent(definition, new CreationDefinition
                {
                    m_Prefab = _connection.road,
                    m_Owner = _connection.owner,
                    m_RandomSeed = (int)math.hash(curve.a),
                    m_Flags = CreationFlags.SubElevation,
                });
                commandBuffer.AddComponent(definition, default(Updated));

                var course = MakeCourse(curve, i == 0 ? _connection.start : Entity.Null, i == last ? _connection.end : Entity.Null);
                course.m_StartPosition.m_Elevation = raised;
                course.m_EndPosition.m_Elevation = endElevation;
                // DisableMerge: the nodes between the pieces belong to this road alone.
                course.m_StartPosition.m_Flags = kSides | (i == 0 ? CoursePosFlags.IsFirst : CoursePosFlags.DisableMerge);
                course.m_EndPosition.m_Flags = kSides | (i == last ? CoursePosFlags.IsLast : CoursePosFlags.DisableMerge);
                commandBuffer.AddComponent(definition, course);
            }
        }

        private void ConnectClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_connectEnd == Entity.Null)
            {
                if (_hoveredEnd == Entity.Null) return;
                if (_connectStart == Entity.Null) _connectStart = _hoveredEnd;
                else _connectEnd = _hoveredEnd;
                ShowMessage(null);
                return;
            }
            // Only what is on screen can be built; the preview of a change comes a frame later.
            if (!_connection.Equals(_previewConnection)) return;
            string refusal = CheckConnectionPreview();
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: nodes {_connectStart.Index} and {_connectEnd.Index} not connected: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: nodes {_connectStart.Index} and {_connectEnd.Index} connected, {_connection.shape} in {_connectPieces.Count} piece(s)");
            RequestApply();
            ClearConnection();
            _previewConnection = default;
        }

        /// <summary>Why the preview cannot be built (a message key), or null. The game can leave
        /// a road out or tie it to something else, and its validation can object.</summary>
        private string CheckConnectionPreview()
        {
            bool atStart = false, atEnd = false;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                    if (temp.m_Original != Entity.Null || (temp.m_Flags & TempFlags.Delete) != 0) continue;
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(edges[i]).m_Prefab;
                    if (prefab != _connection.road) continue;
                    // So deep in the ground that the game makes a tunnel of it.
                    if (!CanSplit(edges[i], prefab)) return kMessageConnectGround;
                    var ends = EntityManager.GetComponentData<Edge>(edges[i]);
                    atStart |= StandsFor(ends.m_Start, _connection.start);
                    atEnd |= StandsFor(ends.m_End, _connection.end);
                }
            }
            return atStart && atEnd && IsAllowed() ? null : kMessageConnectRefused;
        }

        private void CollectConnectionRings(List<HoverRing> rings)
        {
            AddEndRing(rings, _connectStart);
            AddEndRing(rings, _connectEnd);
        }

        private void AddEndRing(List<HoverRing> rings, Entity node)
        {
            if (node == Entity.Null || IsGone(node)) return;
            rings.Add(new HoverRing
            {
                position = EntityManager.GetComponentData<Node>(node).m_Position,
                diameter = JunctionUtils.RingDiameter(EntityManager, node),
                style = HoverRingStyle.Selected,
            });
        }
    }
}
