using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Existing nodes moved to other places, with the roads that hang on them (Edit Network, Even
    /// slope, Line and Circle). The game's road tools cannot move a node that is built: they keep
    /// its place (GenerateNodesSystem.CreateNodesJob). So <see cref="Apply"/> writes the nodes and
    /// the roads' curves itself and has the game build them again, as the slope tools of Road+
    /// (SlopeEditor) and Network Tools (RoadShapeToolSystem) do. The roads and nodes stay the same
    /// ones, and with them all their settings. Main thread only.
    ///
    ///   - A side road at a moved node goes along with that end and keeps its direction there, as
    ///     in Network Tools.
    ///   - A road on the ground stays on the ground. The height above the ground that raised and
    ///     lowered roads and nodes store is changed by as much as they go up or down, as in Road+.
    ///     Whether a road may become another kind of road by that is up to the caller.
    /// </summary>
    public sealed class RoadArrangement
    {
        /// <summary>A road whose curve changes.</summary>
        public struct MovedRoad
        {
            public Entity edge;
            /// <summary>Part of the stretch or ring that is arranged, not a side road.</summary>
            public bool arranged;
            /// <summary>The new curve without the values of Junction Shape, and with them.</summary>
            public Bezier4x3 road;
            public Bezier4x3 curve;
        }

        /// <summary>The roads that change: those of the stretch, then the side roads.</summary>
        public readonly List<MovedRoad> roads = new List<MovedRoad>();
        /// <summary>The nodes that move.</summary>
        public readonly List<Entity> nodes = new List<Entity>();

        private readonly Dictionary<Entity, float3> _moves = new Dictionary<Entity, float3>();
        private readonly Dictionary<Entity, float2> _elevations = new Dictionary<Entity, float2>();

        /// <summary>Works out what moves when the roads of <paramref name="route"/> get other
        /// curves. Both lists have one curve without the values of Junction Shape for each road,
        /// running along the route. The two ends of an open route stay where they are.</summary>
        public static RoadArrangement Plan(EntityManager em, Route route, List<Bezier4x3> before, List<Bezier4x3> after)
        {
            var plan = new RoadArrangement();
            int count = route.edges.Count;
            for (int i = route.closed ? 0 : 1; i < count; i++)
            {
                int previous = i == 0 ? count - 1 : i - 1;
                // The roads can end a little beside the node, so it moves by as much as they do.
                float3 move = (after[i].a - before[i].a + after[previous].d - before[previous].d) * 0.5f;
                plan.nodes.Add(route.nodes[i]);
                plan._moves[route.nodes[i]] = move;
                plan.ShiftElevation(em, route.nodes[i], move.y);
            }

            var known = new HashSet<Entity>(route.edges);
            for (int i = 0; i < count; i++)
            {
                bool turned = em.GetComponentData<Edge>(route.edges[i]).m_Start != route.nodes[i];
                float rise = (after[i].a.y - before[i].a.y + after[i].d.y - before[i].d.y) * 0.5f;
                plan.AddRoad(em, route.edges[i], turned ? MathUtils.Invert(after[i]) : after[i], rise, arranged: true);
            }
            for (int i = 0; i < plan.nodes.Count; i++)
            {
                if (!em.TryGetBuffer(plan.nodes[i], true, out DynamicBuffer<ConnectedEdge> connected)) continue;
                for (int j = 0; j < connected.Length; j++)
                {
                    Entity edge = connected[j].m_Edge;
                    if (EndsAt(em, edge, plan.nodes[i]) && known.Add(edge)) plan.AddSideRoad(em, edge);
                }
            }
            return plan;
        }

        /// <summary>Whether the roads that change are all still there.</summary>
        public bool HasAllRoads(EntityManager em)
        {
            for (int i = 0; i < roads.Count; i++)
                if (!em.Exists(roads[i].edge) || em.HasComponent<Deleted>(roads[i].edge)) return false;
            return true;
        }

        /// <summary>Whether a road, track or path that is not being removed ends at the node; one
        /// that only touches it with its side does not.</summary>
        internal static bool EndsAt(EntityManager em, Entity edge, Entity node)
        {
            if (em.HasComponent<Deleted>(edge) || !em.HasComponent<Curve>(edge) || !em.TryGetComponent(edge, out Edge ends)) return false;
            return ends.m_Start == node || ends.m_End == node;
        }

        private void AddSideRoad(EntityManager em, Entity edge)
        {
            var ends = em.GetComponentData<Edge>(edge);
            _moves.TryGetValue(ends.m_Start, out float3 start);
            _moves.TryGetValue(ends.m_End, out float3 end);
            var road = JunctionShapeUtils.Read(em, edge).road;
            road.a += start;
            road.b += start;
            road.c += end;
            road.d += end;
            AddRoad(em, edge, road, (start.y + end.y) * 0.5f, arranged: false);
        }

        private void AddRoad(EntityManager em, Entity edge, Bezier4x3 road, float rise, bool arranged)
        {
            roads.Add(new MovedRoad { edge = edge, arranged = arranged, road = road, curve = JunctionShapeUtils.WithValues(em, edge, road) });
            ShiftElevation(em, edge, rise);
        }

        /// <summary>Nothing for a road or node that stores none. A side below the limit of the
        /// type is stored as zero, as the game does it (CourseSplitSystem).</summary>
        private void ShiftElevation(EntityManager em, Entity entity, float rise)
        {
            float2 old = ElevationOf(em, entity).m_Elevation;
            if (rise == 0f || math.all(old == 0f)) return;
            em.TryGetComponent(em.GetComponentData<PrefabRef>(entity).m_Prefab, out NetGeometryData geometry);
            float2 elevation = old + rise;
            _elevations[entity] = math.select(default(float2), elevation, math.abs(elevation) >= geometry.m_ElevationLimit);
        }

        /// <summary>Whether the node moves, and where to.</summary>
        public bool TryGetPlace(EntityManager em, Entity node, out float3 place)
        {
            place = em.GetComponentData<Node>(node).m_Position;
            if (!_moves.TryGetValue(node, out float3 move)) return false;
            place += move;
            return true;
        }

        /// <summary>The height above the ground a road or node stores once it has moved.</summary>
        public Elevation ElevationOf(EntityManager em, Entity entity)
        {
            if (_elevations.TryGetValue(entity, out float2 changed)) return new Elevation(changed);
            em.TryGetComponent(entity, out Elevation elevation);
            return elevation;
        }

        /// <summary>Moves the nodes and roads. Returns what takes it back.</summary>
        public ArrangementUndo Apply(EntityManager em)
        {
            var undo = new ArrangementUndo(em, this);
            for (int i = 0; i < roads.Count; i++)
            {
                JunctionShapeUtils.SetRoad(em, roads[i].edge, roads[i].road);
                BuildingRoads.HoldHeight(em, roads[i].edge, arranged: true);
            }
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = em.GetComponentData<Node>(nodes[i]);
                node.m_Position += _moves[nodes[i]];
                em.SetComponentData(nodes[i], node);
            }
            foreach (var elevation in _elevations) WriteElevation(em, elevation.Key, elevation.Value);
            for (int i = 0; i < roads.Count; i++) JunctionShapeUtils.RebuildRoad(em, roads[i].edge);
            return undo;
        }

        /// <summary>The game keeps an elevation of zero only on networks of a building
        /// (GenerateEdgesSystem.GenerateEdge); there it holds the road at its height, see
        /// <see cref="BuildingRoads.HoldHeight"/>, and stays.</summary>
        internal static void WriteElevation(EntityManager em, Entity entity, float2 elevation)
        {
            bool has = em.HasComponent<Elevation>(entity);
            if (math.all(elevation == 0f) && (!has || BuildingRoads.OwnerOf(em, entity) == Entity.Null))
            {
                if (has) em.RemoveComponent<Elevation>(entity);
            }
            else if (has) em.SetComponentData(entity, new Elevation(elevation));
            else em.AddComponentData(entity, new Elevation(elevation));
        }
    }

    /// <summary>
    /// Takes back a <see cref="RoadArrangement"/>: one step, as in Road+ (SlopeEditor.Undo). The
    /// roads get the curves they had, and keep values of Junction Shape set since then. Not
    /// possible once a road or node of it is gone, turned round or joined by another road.
    /// </summary>
    public sealed class ArrangementUndo
    {
        private struct RoadBefore
        {
            public Entity edge;
            public Edge ends;
            public Bezier4x3 road;
            public float2 elevation;
            /// <summary>An earlier arrangement holds its height already (HeldHeight).</summary>
            public bool arranged;
            /// <summary>The paths, driveways and the like that ended at its side.</summary>
            public ConnectedNode[] sides;
        }

        private struct NodeBefore
        {
            public Entity node;
            public float3 position;
            public float2 elevation;
        }

        private readonly List<RoadBefore> _roads = new List<RoadBefore>();
        private readonly List<NodeBefore> _nodes = new List<NodeBefore>();
        private readonly HashSet<Entity> _edges = new HashSet<Entity>();

        internal ArrangementUndo(EntityManager em, RoadArrangement plan)
        {
            for (int i = 0; i < plan.roads.Count; i++)
            {
                Entity edge = plan.roads[i].edge;
                _edges.Add(edge);
                _roads.Add(new RoadBefore
                {
                    edge = edge,
                    ends = em.GetComponentData<Edge>(edge),
                    road = JunctionShapeUtils.Read(em, edge).road,
                    elevation = StoredElevation(em, edge),
                    arranged = em.TryGetComponent(edge, out HeldHeight held) && held.arranged,
                    sides = em.TryGetBuffer(edge, true, out DynamicBuffer<ConnectedNode> connected) ? connected.AsNativeArray().ToArray() : null,
                });
            }
            for (int i = 0; i < plan.nodes.Count; i++)
            {
                Entity node = plan.nodes[i];
                _nodes.Add(new NodeBefore { node = node, position = em.GetComponentData<Node>(node).m_Position, elevation = StoredElevation(em, node) });
            }
        }

        private static float2 StoredElevation(EntityManager em, Entity entity)
        {
            em.TryGetComponent(entity, out Elevation elevation);
            return elevation.m_Elevation;
        }

        /// <summary>Takes it back; false, and nothing changed, when the roads are not the same any
        /// more.</summary>
        public bool TryRestore(EntityManager em)
        {
            if (!CanRestore(em)) return false;
            for (int i = 0; i < _roads.Count; i++)
            {
                JunctionShapeUtils.SetRoad(em, _roads[i].edge, _roads[i].road);
                RoadArrangement.WriteElevation(em, _roads[i].edge, _roads[i].elevation);
                RestoreSides(em, _roads[i]);
            }
            for (int i = 0; i < _nodes.Count; i++)
            {
                var node = em.GetComponentData<Node>(_nodes[i].node);
                node.m_Position = _nodes[i].position;
                em.SetComponentData(_nodes[i].node, node);
                RoadArrangement.WriteElevation(em, _nodes[i].node, _nodes[i].elevation);
            }
            for (int i = 0; i < _roads.Count; i++)
                if (!_roads[i].arranged) BuildingRoads.EndArrangement(em, _roads[i].edge);
            for (int i = 0; i < _roads.Count; i++) JunctionShapeUtils.RebuildRoad(em, _roads[i].edge);
            return true;
        }

        /// <summary>The game takes what ended at the side of a road off it when the road moves too
        /// far away, and only its road tools look for such ends (ReferencesSystem,
        /// GenerateEdgesSystem.FindNodeConnections). Puts them back; when the road is built again
        /// the game takes off those that do not fit any more.</summary>
        private static void RestoreSides(EntityManager em, RoadBefore road)
        {
            if (road.sides == null || !em.HasBuffer<ConnectedNode>(road.edge)) return;
            var sides = em.GetBuffer<ConnectedNode>(road.edge);
            for (int i = 0; i < road.sides.Length; i++)
            {
                Entity node = road.sides[i].m_Node;
                if (!em.Exists(node) || em.HasComponent<Deleted>(node) || !em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node)) continue;
                bool known = false;
                for (int k = 0; k < sides.Length && !known; k++) known = sides[k].m_Node == node;
                if (!known) sides.Add(road.sides[i]);
            }
        }

        private bool CanRestore(EntityManager em)
        {
            for (int i = 0; i < _roads.Count; i++)
            {
                Entity edge = _roads[i].edge;
                if (!em.Exists(edge) || em.HasComponent<Deleted>(edge) || !em.TryGetComponent(edge, out Edge ends)
                    || ends.m_Start != _roads[i].ends.m_Start || ends.m_End != _roads[i].ends.m_End) return false;
            }
            for (int i = 0; i < _nodes.Count; i++)
            {
                Entity node = _nodes[i].node;
                if (!em.Exists(node) || em.HasComponent<Deleted>(node) || !em.HasComponent<Node>(node)
                    || !em.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected)) return false;
                for (int j = 0; j < connected.Length; j++)
                {
                    if (RoadArrangement.EndsAt(em, connected[j].m_Edge, node) && !_edges.Contains(connected[j].m_Edge)) return false;
                }
            }
            return true;
        }
    }
}
