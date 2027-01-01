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
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // What Join nodes and Split node share: roads that end at another node than before. The game
    // has no way to take a road off one node and put it on another, so each is deleted and made
    // again, as in Network Tools' Super Node. The new road has the type, upgrades and direction of
    // the old one, and its curve with that end moved as in the first game (MovedRoadCurve).
    //
    // Heights: as in Remove node, the elevations of the two nodes are handed on and the game lays
    // the road between them. It cuts a road in pieces where it goes from the ground to a bridge or
    // into the ground on its way; the extra nodes are not wanted, so that is refused.
    //
    // What tracks and paths end at a node goes along with it, like the roads.
    //
    // The settings: SegmentRuleSystem hands them over in the frame the roads are made. The tool
    // tells it which road of the preview stands for which old one (RoadMove).
    public partial class EditNetworkToolSystem
    {
        // Message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kMessageMoveOwned = "editNetwork.move.owned";
        public const string kMessageMoveUnsupported = "editNetwork.move.unsupported";
        public const string kMessageMoveFixed = "editNetwork.move.fixed";
        public const string kMessageMoveTooFar = "editNetwork.move.tooFar";
        public const string kMessageMoveTooShort = "editNetwork.move.tooShort";
        public const string kMessageMoveTooLong = "editNetwork.move.tooLong";
        public const string kMessageMoveSteep = "editNetwork.move.steep";
        public const string kMessageMoveGround = "editNetwork.move.ground";
        public const string kMessageMoveHeight = "editNetwork.move.height";
        public const string kMessageMoveRefused = "editNetwork.move.refused";

        // How far a road end goes at most, in metres, as in the first game (UnionNodeMode.IsFar,
        // SplitNodeMode.IsFar).
        private const float kMoveMaxDistance = 200f;

        /// <summary>A road that is made again with one end somewhere else.</summary>
        private struct MovedRoad
        {
            public Entity edge;
            /// <summary>The end that moves is its start.</summary>
            public bool atStart;
            /// <summary>The node at the end that stays.</summary>
            public Entity other;
            public Bezier4x3 curve;
        }

        private readonly List<MovedRoad> _movedRoads = new List<MovedRoad>();
        // The road of the preview for each of them, once the preview was checked.
        private readonly List<Entity> _madeRoads = new List<Entity>();
        private SegmentRuleSystem _segmentRules;

        /// <summary>Why the node cannot lose or get roads (a message key), or null.</summary>
        private string CheckMovableNode(Entity node)
        {
            if (BuildingRoads.IsLocked(EntityManager, node)) return kMessageMoveOwned;
            // Where the network leaves the map, and nodes inside a bridge of fixed pieces.
            return EntityManager.HasComponent<Game.Net.OutsideConnection>(node) || EntityManager.HasComponent<Fixed>(node) ? kMessageMoveFixed : null;
        }

        /// <summary>Why the road cannot be made again (a message key), or null.</summary>
        private string CheckMovableRoad(Entity edge)
        {
            string owned = CheckOwnerToRemake(edge, kMessageMoveOwned);
            if (owned != null) return owned;
            Entity prefab = PrefabOf(edge);
            return EntityManager.HasComponent<NetGeometryData>(prefab) && CanJoin(edge, prefab) ? null : kMessageMoveUnsupported;
        }

        /// <summary>In the underground view, why the roads at a node that could be picked cannot be
        /// moved (a message key), or null, so that a click on a junction of tunnels says so at
        /// once. On the surface that comes up with the next click.</summary>
        /// <param name="all">Every road, track and path there has to move; otherwise one road is
        /// enough.</param>
        private string CheckMovableUnderground(Entity node, bool all)
        {
            if (!Underground) return null;
            string refusal = null;
            List<Entity> roads = EndingAt(node);
            for (int i = 0; i < roads.Count; i++)
            {
                if (!all && !EntityManager.HasComponent<Road>(roads[i])) continue;
                string fixedRoad = CheckMovableRoad(roads[i]);
                if (fixedRoad == null && !all) return null;
                refusal ??= fixedRoad;
            }
            return refusal;
        }

        /// <summary>Works out the road with its end at <paramref name="node"/> moved to
        /// <paramref name="place"/>. Returns which limit of its type it would break (a message
        /// key), or null; then it is added to <see cref="_movedRoads"/>.</summary>
        private string PlanMovedRoad(Entity edge, Entity node, float3 place)
        {
            var ends = EntityManager.GetComponentData<Edge>(edge);
            bool atStart = ends.m_Start == node;
            var road = MovedRoadCurve.MoveEnd(JunctionShapeUtils.Read(EntityManager, edge).road, atStart, place);
            var curve = JunctionShapeUtils.WithValues(EntityManager, edge, road);
            var geometry = EntityManager.GetComponentData<NetGeometryData>(PrefabOf(edge));
            bool elevated = (HeightKind(new JoinedPart(edge, turned: false), geometry).m_General & CompositionFlags.General.Elevated) != 0;
            switch (CheckCurve(geometry, elevated, EntityManager.GetComponentData<Curve>(edge).m_Bezier, curve))
            {
                case CurveLimit.TooShort: return kMessageMoveTooShort;
                case CurveLimit.TooLong: return kMessageMoveTooLong;
                case CurveLimit.TooSteep: return kMessageMoveSteep;
            }
            _movedRoads.Add(new MovedRoad { edge = edge, atStart = atStart, other = atStart ? ends.m_End : ends.m_Start, curve = curve });
            return null;
        }

        /// <summary>Deletes the roads and makes them again, with the end that moves at
        /// <paramref name="target"/>, or at a new node at <paramref name="place"/> for
        /// Entity.Null.</summary>
        private void WriteMovedRoads(EntityCommandBuffer commandBuffer, Entity target, float3 place, float2 elevation)
        {
            // DisableMerge: a road must not be cut or tied to others on its way
            // (CourseSplitSystem.FindOverlapsJob).
            const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.DisableMerge;
            for (int i = 0; i < _movedRoads.Count; i++)
            {
                var road = _movedRoads[i];
                WriteDelete(commandBuffer, road.edge);

                var course = MakeCourse(road.curve, road.atStart ? target : road.other, road.atStart ? road.other : target);
                ref CoursePos moved = ref (road.atStart ? ref course.m_StartPosition : ref course.m_EndPosition);
                ref CoursePos other = ref (road.atStart ? ref course.m_EndPosition : ref course.m_StartPosition);
                // The place of the node, which the road itself can lie beside. New nodes are the
                // same one when they are at the same place (GenerateNodesSystem.NodeKey).
                moved.m_Position = place;
                moved.m_Elevation = elevation;
                other.m_Position = EntityManager.GetComponentData<Node>(road.other).m_Position;
                other.m_Elevation = ElevationOf(road.other).m_Elevation;
                course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
                course.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;

                RoadDefinitions.AlignGrid(EntityManager, new JoinedPart(road.edge, turned: false), road.atStart,
                    EntityManager.GetComponentData<NetGeometryData>(PrefabOf(road.edge)), ref course);
                KeepLevel(ref course, road.edge);
                commandBuffer.AddComponent(WriteSameRoad(commandBuffer, road.edge), course);
            }
        }

        /// <summary>Whether the preview has each moved road once and whole, ending at
        /// <paramref name="joint"/>, a node of the preview. Leaves them in
        /// <see cref="_madeRoads"/>. <paramref name="extra"/> gets the other road the mode asked
        /// for, or Entity.Null. Returns why not (a message key), or null.</summary>
        private string CheckMovedPreview(Entity joint, out Entity extra)
        {
            extra = Entity.Null;
            _madeRoads.Clear();
            for (int i = 0; i < _movedRoads.Count; i++) _madeRoads.Add(Entity.Null);
            int made = 0, found = 0;
            bool inGround = false;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                    if (temp.m_Original != Entity.Null || (temp.m_Flags & TempFlags.Create) == 0 || IsBuiltIn(edges[i])) continue;
                    made++;
                    // So deep in the ground that the game makes a tunnel of it.
                    inGround |= !CanSplit(edges[i], PrefabOf(edges[i]));
                    int road = FindMovedRoad(edges[i], joint);
                    if (road < 0) extra = edges[i];
                    else
                    {
                        _madeRoads[road] = edges[i];
                        found++;
                    }
                }
            }
            if (inGround) return kMessageMoveGround;
            int expected = _movedRoads.Count + (Mode == EditNetworkMode.SplitNode ? 1 : 0);
            if (made > expected) return kMessageMoveHeight;
            return made == expected && found == _movedRoads.Count ? null : kMessageMoveRefused;
        }

        private int FindMovedRoad(Entity previewEdge, Entity joint)
        {
            var ends = EntityManager.GetComponentData<Edge>(previewEdge);
            for (int i = 0; i < _movedRoads.Count; i++)
            {
                var road = _movedRoads[i];
                if (_madeRoads[i] == Entity.Null && PrefabOf(previewEdge) == PrefabOf(road.edge)
                    && (road.atStart ? ends.m_Start : ends.m_End) == joint
                    && StandsFor(road.atStart ? ends.m_End : ends.m_Start, road.other)) return i;
            }
            return -1;
        }

        /// <summary>The node of the preview that stands for a node of the city, or
        /// Entity.Null.</summary>
        private Entity FindPreviewNode(Entity node)
        {
            using (var nodes = _previewNodeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < nodes.Length; i++)
                    if (StandsFor(nodes[i], node)) return nodes[i];
            }
            return Entity.Null;
        }

        /// <summary>Tells SegmentRuleSystem which road of the preview takes the place of which old
        /// one, in the frame they are built.</summary>
        private RoadMove ExpectMovedRoads(Entity from, Entity to, Entity removed)
        {
            var move = new RoadMove(from, to, removed);
            for (int i = 0; i < _movedRoads.Count; i++) move.roads.Add(_movedRoads[i].edge, _madeRoads[i]);
            _segmentRules.Expect(move);
            return move;
        }

        /// <summary>The roads, tracks and paths that end at the node.</summary>
        private List<Entity> EndingAt(Entity node)
        {
            var ending = new List<Entity>();
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected)) return ending;
            for (int i = 0; i < connected.Length; i++)
                if (RoadArrangement.EndsAt(EntityManager, connected[i].m_Edge, node)) ending.Add(connected[i].m_Edge);
            return ending;
        }
    }
}
