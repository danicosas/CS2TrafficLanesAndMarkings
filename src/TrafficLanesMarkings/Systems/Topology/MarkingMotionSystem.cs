using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Topology
{
    /// <summary>
    /// Has lines and fills follow a junction or road that moved without anything drawn on it
    /// having changed. The outline of a fill is kept as places on the map and the parts of a line
    /// as places along it, and the topology systems work them out again only when the drawings
    /// change, so on their own they stay as they were. This is what happened with Move It: it
    /// writes the new places of nodes and roads into the city itself, tags the node, the roads
    /// that meet there and the nodes at their other ends Updated and changes nothing of TLM's. It
    /// never takes hold of a fill, because it leaves out everything that has an Owner.
    ///
    /// The trigger is where the roads are, not who moved them: the kerbs of every junction and
    /// road with drawings that the game rebuilds this frame are compared with where they were
    /// (<see cref="MarkingRoadPoint"/>). When they moved
    ///   - the outlines and the remembered corners of fills are carried along
    ///     (<see cref="GroundMotion"/>). A fill of which a corner cannot be found on the road (on a
    ///     crossing with a line that was removed since, on a row of dots the road became too short
    ///     for) keeps its outline, so that has to move with the road, and so does the place that
    ///     tells the two kerbs of a road apart;
    ///   - both topology systems are told to work the junction or road out again, which they do in
    ///     the next frame from the dots as they are now. That rebuild tags it Updated once more;
    ///     nothing has moved then, so it ends there.
    ///
    /// The same junctions, moved or not, are reported to <see cref="IslandCheckSystem"/>: a road there
    /// can have got a lane under a raised island.
    ///
    /// Modification4, registered after <see cref="MarkingValidationSystem"/> and so after the game
    /// has built the geometry of this frame and TLM has corrected it. Main thread.
    /// </summary>
    public partial class MarkingMotionSystem : GameSystemBase
    {
        // A kerb that moved less has not moved.
        private const float kMovedM = 0.01f;

        private EntityQuery _drawnJunctions;
        private EntityQuery _changedJunctions;
        private EntityQuery _changedDrawnRoads;
        private EntityQuery _changedRoads;
        private IslandCheckSystem _islandCheck;

        // Scratch, reused.
        private readonly HashSet<Entity> _owners = new HashSet<Entity>();
        private readonly List<MarkingRoadPoint> _before = new List<MarkingRoadPoint>(32);
        private readonly List<MarkingRoadPoint> _now = new List<MarkingRoadPoint>(32);
        private readonly GroundMotion _motion = new GroundMotion();

        protected override void OnCreate()
        {
            base.OnCreate();
            _islandCheck = World.GetOrCreateSystemManaged<IslandCheckSystem>();
            var drawings = new[] { ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingArea>() };
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _drawnJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>() },
                Any = drawings,
                None = notTempDeleted,
            });
            _changedJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Updated>() },
                Any = drawings,
                None = notTempDeleted,
            });
            _changedDrawnRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Updated>() },
                Any = drawings,
                None = notTempDeleted,
            });
            _changedRoads = GetEntityQuery(ChangedJunctions.Roads);
        }

        protected override void OnUpdate()
        {
            ChangedJunctions.Collect(EntityManager, _changedJunctions, _changedRoads, _drawnJunctions, _owners);
            foreach (Entity junction in _owners) _islandCheck.Rebuilt(junction);
            if (!_changedDrawnRoads.IsEmptyIgnoreFilter)
            {
                using var roads = _changedDrawnRoads.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < roads.Length; i++) _owners.Add(roads[i]);
            }
            foreach (Entity owner in _owners) Follow(owner);
        }

        private void Follow(Entity owner)
        {
            if (!CollectPoints(owner, _now)) return;
            bool known = EntityManager.HasBuffer<MarkingRoadPoint>(owner);
            _before.Clear();
            if (known)
            {
                var stored = EntityManager.GetBuffer<MarkingRoadPoint>(owner, isReadOnly: true);
                for (int i = 0; i < stored.Length; i++) _before.Add(stored[i]);
                if (!HasMoved(owner)) return;
                if (_motion.HasPoints) CarryFills(owner);
                MarkingTopologySystem.Invalidate(EntityManager, owner);
            }
            var points = known ? EntityManager.GetBuffer<MarkingRoadPoint>(owner) : EntityManager.AddBuffer<MarkingRoadPoint>(owner);
            points.Clear();
            for (int i = 0; i < _now.Count; i++) points.Add(_now[i]);
        }

        /// <summary>Compares <see cref="_now"/> with <see cref="_before"/>; a road that came or
        /// went counts as well. Leaves in <see cref="_motion"/> how the ground moved.</summary>
        private bool HasMoved(Entity owner)
        {
            bool isRoad = MarkingEndpointExtractor.IsEdgeOwner(EntityManager, owner);
            bool moved = _now.Count != _before.Count;
            _motion.Clear();
            for (int i = 0; i < _now.Count; i++)
            {
                int found = _before.FindIndex(p => p.edge == _now[i].edge && p.slot == _now[i].slot);
                if (found < 0)
                {
                    moved = true;
                    continue;
                }
                moved |= math.distance(_before[found].position, _now[i].position) > kMovedM;
                // The middle of a road is not at the junction: it says that the road bends another
                // way there, not where the junction went.
                if (isRoad || _now[i].slot < 2) _motion.Add(_before[found].position, _now[i].position);
            }
            _motion.Solve();
            return moved;
        }

        private void CarryFills(Entity owner)
        {
            var em = EntityManager;
            if (em.HasBuffer<MarkingAreaPiece>(owner))
            {
                var pieces = em.GetBuffer<MarkingAreaPiece>(owner);
                for (int i = 0; i < pieces.Length; i++)
                {
                    var piece = pieces[i];
                    piece.centroid = _motion.Apply(piece.centroid);
                    pieces[i] = piece;
                }
            }
            if (em.HasBuffer<MarkingAreaPieceVertex>(owner))
            {
                var outline = em.GetBuffer<MarkingAreaPieceVertex>(owner);
                for (int i = 0; i < outline.Length; i++)
                    outline[i] = new MarkingAreaPieceVertex { position = _motion.Apply(outline[i].position) };
            }
            if (!em.HasBuffer<MarkingAreaVertex>(owner)) return;
            var corners = MarkingEndpointExtractor.ExtractCornerAnchors(em, owner);
            var vertices = em.GetBuffer<MarkingAreaVertex>(owner);
            for (int i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                // A corner of the first save format has no place of its own.
                if (vertex.IsLegacyIndexRef) continue;
                vertex.refPos = _motion.Apply(vertex.refPos);
                if (vertex.kind == AreaAnchorKind.NodeCorner)
                {
                    int corner = MarkingEndpointExtractor.ResolveCornerIndex(corners, vertex);
                    if (corner >= 0) vertex.refPos = corners[corner].position;
                }
                vertices[i] = vertex;
            }
        }

        /// <summary>Where the kerbs of the owner's roads are now. False when none of them has
        /// geometry.</summary>
        private bool CollectPoints(Entity owner, List<MarkingRoadPoint> into)
        {
            var em = EntityManager;
            into.Clear();
            if (MarkingEndpointExtractor.IsEdgeOwner(em, owner))
            {
                if (!em.HasComponent<EdgeGeometry>(owner)) return false;
                var geometry = em.GetComponentData<EdgeGeometry>(owner);
                if (!IsBuilt(geometry.m_Start) || !IsBuilt(geometry.m_End)) return false;
                AddPair(into, owner, 0, geometry.m_Start.m_Left.a, geometry.m_Start.m_Right.a);
                AddPair(into, owner, 2, geometry.m_Start.m_Left.d, geometry.m_Start.m_Right.d);
                AddPair(into, owner, 4, geometry.m_End.m_Left.d, geometry.m_End.m_Right.d);
                return true;
            }
            if (!em.HasBuffer<ConnectedEdge>(owner)) return false;
            var connected = em.GetBuffer<ConnectedEdge>(owner, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (em.HasComponent<Deleted>(edge) || !MarkingEndpointExtractor.TryGetRoadEnd(em, owner, edge, out var half, out bool atStart) || !IsBuilt(half)) continue;
                AddPair(into, edge, 0, atStart ? half.m_Left.a : half.m_Left.d, atStart ? half.m_Right.a : half.m_Right.d);
                AddPair(into, edge, 2, atStart ? half.m_Left.d : half.m_Left.a, atStart ? half.m_Right.d : half.m_Right.a);
            }
            return into.Count > 0;
        }

        /// <summary>Geometry is not saved, so it is all zero until the game has built it.</summary>
        private static bool IsBuilt(in Segment half)
            => math.distancesq(half.m_Left.a, half.m_Right.a) > 1e-6f || math.distancesq(half.m_Left.d, half.m_Right.d) > 1e-6f;

        private static void AddPair(List<MarkingRoadPoint> into, Entity edge, int slot, float3 left, float3 right)
        {
            into.Add(new MarkingRoadPoint { edge = edge, slot = slot, position = left });
            into.Add(new MarkingRoadPoint { edge = edge, slot = slot + 1, position = right });
        }
    }
}
