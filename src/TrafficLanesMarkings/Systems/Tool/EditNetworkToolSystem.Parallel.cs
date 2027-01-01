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
    // Parallel: the fourth mode of Edit Network, after Network Tools' Parallel tool. Click the
    // node where a stretch of road starts, click the one where it ends; the preview shows a
    // second road beside it, the next click builds that.
    //
    // The copy is an ordinary new road of the game: one definition for each road of the stretch,
    // marked as something to pay for (CreationFlags.SubElevation). It runs from the first node
    // to the last, whichever way the roads of the stretch were drawn. As in Network Tools it is
    // tied to nothing it touches (DisableMerge at both ends, CourseSplitSystem.FindOverlapsJob),
    // so the game refuses a copy that crosses a road at the same height.
    //
    // Heights, as in Network Tools: the nodes of the copy are as high as those of the stretch,
    // and between them it stays on or above the line from node to node and follows the ground
    // where that is higher. Beside a road that lies below the ground it stays on that line. See
    // the note on heights in EditNetworkToolSystem.Connect.cs.
    //
    // Beside roads that all belong to one building, whose roads are open to the tools, the copy is
    // the building's as well; beside any others it is a road of the city.
    //
    // The search for the stretch runs on the click that ends it, over a limited number of nodes
    // (RoadPath), and the copy is worked out and its definitions written only when something in
    // the ParallelCopy record changed.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintParallel = "editNetwork.parallel";
        public const string kHintParallelLast = "editNetwork.parallel.last";
        public const string kHintParallelBuild = "editNetwork.parallel.build";
        public const string kMessageParallelPoint = "editNetwork.parallel.point";
        public const string kMessageParallelNotRoad = "editNetwork.parallel.notRoad";
        public const string kMessageParallelSame = "editNetwork.parallel.same";
        public const string kMessageParallelNoPath = "editNetwork.parallel.noPath";
        public const string kMessageParallelUnsupported = "editNetwork.parallel.unsupported";
        public const string kMessageParallelTight = "editNetwork.parallel.tight";
        public const string kMessageParallelGround = "editNetwork.parallel.ground";
        public const string kMessageParallelRefused = "editNetwork.parallel.refused";

        /// <summary>Distance between the middle of the stretch and the middle of the copy, in
        /// metres. The largest and the one it starts with are Network Tools'.</summary>
        public const int kParallelDistanceMin = 1;
        public const int kParallelDistanceMax = 240;
        private const int kParallelDistanceDefault = 20;

        /// <summary>A copy to build: beside what, and how. The default is none.</summary>
        private struct ParallelCopy : IEquatable<ParallelCopy>
        {
            /// <summary>Counts the stretches that were picked; 0 for no copy.</summary>
            public int stretch;
            public Entity road;
            public int distance;
            public bool left;

            public bool Equals(ParallelCopy other)
                => stretch == other.stretch && road == other.road && distance == other.distance && left == other.left;
        }

        public int ParallelDistance { get; private set; } = kParallelDistanceDefault;
        /// <summary>The copy runs left of the stretch, as seen from its first node.</summary>
        public bool ParallelLeft { get; private set; }
        /// <summary>The road type the player picked, or Entity.Null for that of the
        /// stretch.</summary>
        public Entity ParallelRoad { get; private set; }

        private Entity _stretchStart;
        // From the first node to the last; empty until both are picked.
        private readonly Route _stretch = new Route();
        private int _stretchCount;
        // The copy worked out last with what came of it, a message key or null.
        private ParallelCopy _plannedCopy;
        private string _plannedRefusal;
        // The copy a click would build, and the one the current preview was written for.
        private ParallelCopy _copy;
        private ParallelCopy _previewCopy;
        // What the copy belongs to, or Entity.Null.
        private Entity _copyOwner;
        // The course of the copy, one piece for each road of the stretch.
        private readonly List<Bezier4x3> _copyPieces = new List<Bezier4x3>();
        private readonly List<float3> _stretchNodes = new List<float3>();
        private readonly List<Bezier4x3> _stretchCurves = new List<Bezier4x3>();
        // The stretch is picked and the message on screen says why there is no copy.
        private bool _copyRefused;

        private string ParallelHintKey => _stretchStart == Entity.Null ? kHintParallel
            : _stretch.IsEmpty ? kHintParallelLast : kHintParallelBuild;

        // From the tool's window.
        public void SetParallelDistance(int metres) => ParallelDistance = math.clamp(metres, kParallelDistanceMin, kParallelDistanceMax);
        public void SetParallelLeft(bool left) => ParallelLeft = left;
        public void SetParallelRoad(Entity prefab) => ParallelRoad = prefab;

        private void ClearStretch()
        {
            _stretchStart = Entity.Null;
            _stretch.Clear();
            _plannedCopy = default;
            _plannedRefusal = null;
            _copy = default;
            _copyRefused = false;
        }

        /// <summary>Takes back the node picked last; false when there is none.</summary>
        private bool StepBackStretch()
        {
            if (_stretchStart == Entity.Null) return false;
            Entity start = _stretch.IsEmpty ? Entity.Null : _stretchStart;
            ClearStretch();
            _stretchStart = start;
            ShowMessage(null);
            return true;
        }

        private void UpdateParallel()
        {
            if (!StretchIsPicked()) return;
            var copy = new ParallelCopy
            {
                stretch = _stretchCount,
                road = RoadTypeList.CanBuild(EntityManager, ParallelRoad) ? ParallelRoad : Entity.Null,
                distance = ParallelDistance,
                left = ParallelLeft,
            };
            if (!copy.Equals(_plannedCopy))
            {
                _plannedCopy = copy;
                _plannedRefusal = PlanCopy(copy);
            }
            _refusal = _plannedRefusal;
            if (_refusal == null) _copy = copy;
            // As in Connect: says why there is no copy for as long as that is so.
            if (_refusal != null) ShowMessage(_refusal);
            else if (_copyRefused) ShowMessage(null);
            _copyRefused = _refusal != null;
        }

        /// <summary>Whether both ends of the stretch are picked; until then this looks for the next
        /// one under the cursor. Shared with Even slope and Line
        /// (EditNetworkToolSystem.Arrange.cs).</summary>
        private bool StretchIsPicked()
        {
            if (IsGone(_stretchStart) || !RouteUtils.IsIntact(EntityManager, _stretch)) ClearStretch();
            if (!_stretch.IsEmpty) return true;
            Entity node = HoverRoadNode();
            if (node == Entity.Null) return false;
            if (node == _stretchStart) _refusal = kMessageParallelSame;
            else _hoveredEnd = node;
            return false;
        }

        /// <summary>The node of a road under the cursor, with the ring around it; Entity.Null, and
        /// the reason in <see cref="_refusal"/>, for anything else.</summary>
        private Entity HoverRoadNode()
        {
            Entity node = ResolveHoveredJunction();
            if (node == Entity.Null)
            {
                if (HitSomething) _refusal = kMessageParallelPoint;
                return Entity.Null;
            }
            _ringPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _ringDiameter = JunctionUtils.RingDiameter(EntityManager, node);
            if (EntityManager.HasComponent<Road>(node)) return node;
            _refusal = kMessageParallelNotRoad;
            return Entity.Null;
        }

        /// <summary>A click while the stretch is being picked: its first node, then its
        /// last.</summary>
        private void PickStretchEnd()
        {
            if (_hoveredEnd == Entity.Null) return;
            if (_stretchStart == Entity.Null) _stretchStart = _hoveredEnd;
            else if (RoadPath.TryFind(EntityManager, _stretchStart, _hoveredEnd, _stretch)) _stretchCount++;
            else
            {
                ShowMessage(kMessageParallelNoPath);
                return;
            }
            ShowMessage(null);
        }

        /// <summary>The curve of a road of the route without the values of Junction Shape, running
        /// along the route.</summary>
        private Bezier4x3 RoadAlong(Route route, int index)
        {
            Entity edge = route.edges[index];
            var road = JunctionShapeUtils.Read(EntityManager, edge).road;
            return EntityManager.GetComponentData<Edge>(edge).m_Start != route.nodes[index] ? MathUtils.Invert(road) : road;
        }

        /// <summary>Lays the course of the copy into <see cref="_copyPieces"/>. Returns why there
        /// is none (a message key), or null.</summary>
        private string PlanCopy(ParallelCopy copy)
        {
            _stretchNodes.Clear();
            _stretchCurves.Clear();
            for (int i = 0; i < _stretch.nodes.Count; i++)
                _stretchNodes.Add(EntityManager.GetComponentData<Node>(_stretch.nodes[i]).m_Position);
            for (int i = 0; i < _stretch.edges.Count; i++)
            {
                Entity edge = _stretch.edges[i];
                // Only what would be built counts: beside any road another type can stand.
                if (copy.road == Entity.Null && !RoadTypeList.CanBuild(EntityManager, PrefabOf(edge))) return kMessageParallelUnsupported;
                // Without the values of Junction Shape: the copy has no such junction.
                _stretchCurves.Add(RoadAlong(_stretch, i));
            }
            _copyOwner = FindCopyOwner();
            if (_copyOwner != Entity.Null)
            {
                for (int i = 0; i < _stretch.nodes.Count; i++)
                {
                    Entity type = copy.road != Entity.Null ? copy.road : PrefabOf(_stretch.edges[math.min(i, _stretch.edges.Count - 1)]);
                    if (IsOffBuildingLevel(_copyOwner, type, _stretch.nodes[i])) return kMessageBuildingHeight;
                }
            }
            float distance = copy.left ? -copy.distance : copy.distance;
            return ParallelCurves.TryOffset(_stretchNodes, _stretchCurves, distance, _copyPieces) ? null : kMessageParallelTight;
        }

        /// <summary>The owner all roads of the stretch have, if they are open to the tools;
        /// otherwise Entity.Null.</summary>
        private Entity FindCopyOwner()
        {
            Entity owner = OwnerOf(_stretch.edges[0]);
            return owner == Entity.Null || BuildingRoads.IsLocked(EntityManager, _stretch.edges[0]) || _stretch.edges.Exists(edge => OwnerOf(edge) != owner)
                ? Entity.Null
                : owner;
        }

        private void WriteCopy(EntityCommandBuffer commandBuffer)
        {
            const CoursePosFlags kFlags = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.IsParallel | CoursePosFlags.DisableMerge;
            for (int i = 0; i < _copyPieces.Count; i++)
            {
                var curve = _copyPieces[i];
                Entity edge = _stretch.edges[i];
                Entity prefab = _copy.road != Entity.Null ? _copy.road : PrefabOf(edge);
                Entity definition = commandBuffer.CreateEntity();
                commandBuffer.AddComponent(definition, new CreationDefinition
                {
                    m_Prefab = prefab,
                    m_Owner = _copyOwner,
                    m_RandomSeed = (int)math.hash(curve.a),
                    m_Flags = CreationFlags.SubElevation,
                });
                commandBuffer.AddComponent(definition, default(Updated));

                float raised = EntityManager.GetComponentData<NetGeometryData>(prefab).m_ElevationLimit;
                var course = MakeCourse(curve, Entity.Null, Entity.Null);
                course.m_StartPosition.m_Elevation = raised;
                course.m_EndPosition.m_Elevation = IsLowered(edge, raised) ? -raised : raised;
                course.m_StartPosition.m_Flags = kFlags;
                course.m_EndPosition.m_Flags = kFlags;
                commandBuffer.AddComponent(definition, course);
            }
        }

        /// <summary>Whether the road lies below the ground on a side. A road whose asset is
        /// missing may have no limit of its own left and is measured with that of the
        /// copy.</summary>
        private bool IsLowered(Entity edge, float copyLimit)
        {
            float limit = EntityManager.TryGetComponent(PrefabOf(edge), out NetGeometryData geometry) ? geometry.m_ElevationLimit : copyLimit;
            return math.any(ElevationOf(edge).m_Elevation <= -limit);
        }

        private void ParallelClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_stretch.IsEmpty)
            {
                PickStretchEnd();
                return;
            }
            // Only what is on screen can be built; the preview of a change comes a frame later.
            if (!_copy.Equals(_previewCopy)) return;
            string refusal = CheckCopyPreview();
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: no road beside {_stretch.edges.Count} road(s): {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: road built {_copy.distance} m {(_copy.left ? "left" : "right")} of {_stretch.edges.Count} road(s)");
            RequestApply();
            ClearStretch();
            _previewCopy = default;
        }

        /// <summary>Why the preview cannot be built (a message key), or null. The game can leave
        /// a road out, and its validation can object. It may cut a long one in several.</summary>
        private string CheckCopyPreview()
        {
            int made = 0;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    if (!IsNewRoad(edges[i])) continue;
                    // So deep in the ground that the game makes a tunnel of it.
                    if (!CanSplit(edges[i], EntityManager.GetComponentData<PrefabRef>(edges[i]).m_Prefab)) return kMessageParallelGround;
                    made++;
                }
            }
            return made >= _copyPieces.Count && IsAllowed() ? null : kMessageParallelRefused;
        }

        /// <summary>A road of the preview made from a definition, not a network built into
        /// one.</summary>
        private bool IsNewRoad(Entity previewEdge)
        {
            var temp = EntityManager.GetComponentData<Temp>(previewEdge);
            return temp.m_Original == Entity.Null && (temp.m_Flags & TempFlags.Create) != 0
                   && EntityManager.HasComponent<Road>(previewEdge) && !IsBuiltIn(previewEdge);
        }

        private void CollectStretchRings(List<HoverRing> rings)
        {
            if (_stretch.IsEmpty) AddEndRing(rings, _stretchStart);
            for (int i = 0; i < _stretch.nodes.Count; i++) AddEndRing(rings, _stretch.nodes[i]);
        }
    }
}
