using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// How a road or a junction leans at a place, for what the game itself keeps upright there:
    /// pillars (<see cref="PillarLeanSystem"/>) and vehicles (<see cref="VehicleLeanSystem"/>,
    /// <see cref="ParkedCarLeanSystem"/>). Read from the finished edges of the roads, as the mod
    /// Road Banking does, and only where a road end has Junction Shape values: at such a road, at
    /// the roads beside it, which can go along with it (JunctionHeightSystem), and at the
    /// junctions between them. Everywhere else nothing leans, as in the game.
    ///
    /// A lean is metres up per metre on the map, along x and z. The slope along a road is no part
    /// of it: the game follows that by itself.
    ///
    /// For jobs. The lookups are made in the system's OnCreate, which registers what its jobs
    /// read, and brought up to date before each job.
    /// </summary>
    public struct RoadLeanReader
    {
        // Less than this is level: about a twentieth of a degree, as in Road Banking.
        private const float kLevel = 0.001f;
        // Keeps the blending finite at a road end itself. Metres.
        private const float kNearest = 0.1f;

        [ReadOnly] public ComponentLookup<Owner> m_Owners;
        [ReadOnly] public ComponentLookup<Edge> m_Edges;
        [ReadOnly] public ComponentLookup<EdgeGeometry> m_EdgeGeometry;
        [ReadOnly] public ComponentLookup<RoadEndShape> m_Shapes;
        [ReadOnly] public ComponentLookup<Temp> m_Temps;
        [ReadOnly] public ComponentLookup<Hidden> m_Hidden;
        [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
        [ReadOnly] public ComponentLookup<NetGeometryData> m_NetGeometry;
        [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;

        public RoadLeanReader(ref SystemState state)
        {
            m_Owners = state.GetComponentLookup<Owner>(isReadOnly: true);
            m_Edges = state.GetComponentLookup<Edge>(isReadOnly: true);
            m_EdgeGeometry = state.GetComponentLookup<EdgeGeometry>(isReadOnly: true);
            m_Shapes = state.GetComponentLookup<RoadEndShape>(isReadOnly: true);
            m_Temps = state.GetComponentLookup<Temp>(isReadOnly: true);
            m_Hidden = state.GetComponentLookup<Hidden>(isReadOnly: true);
            m_PrefabRefs = state.GetComponentLookup<PrefabRef>(isReadOnly: true);
            m_NetGeometry = state.GetComponentLookup<NetGeometryData>(isReadOnly: true);
            m_ConnectedEdges = state.GetBufferLookup<ConnectedEdge>(isReadOnly: true);
        }

        public void Update(ref SystemState state)
        {
            m_Owners.Update(ref state);
            m_Edges.Update(ref state);
            m_EdgeGeometry.Update(ref state);
            m_Shapes.Update(ref state);
            m_Temps.Update(ref state);
            m_Hidden.Update(ref state);
            m_PrefabRefs.Update(ref state);
            m_NetGeometry.Update(ref state);
            m_ConnectedEdges.Update(ref state);
        }

        /// <summary>The lean of the road or junction a lane belongs to. False where it is
        /// level.</summary>
        public bool TryGetForLane(Entity lane, float3 place, out float2 lean)
        {
            if (m_Owners.TryGetComponent(lane, out Owner owner)) return TryGet(owner.m_Owner, place, out lean);
            lean = default;
            return false;
        }

        /// <summary>The lean of a road, or of a junction by its node. False where it is
        /// level.</summary>
        public bool TryGet(Entity net, float3 place, out float2 lean)
        {
            lean = default;
            if (m_Edges.TryGetComponent(net, out Edge ends))
            {
                if (!m_EdgeGeometry.TryGetComponent(net, out EdgeGeometry road)
                    || !(HasShape(net) || HasShapeAt(ends.m_Start) || HasShapeAt(ends.m_End))) return false;
                lean = LeanOf(RoadEndSection.At(road, place.xz));
            }
            else if (!TryGetJunction(net, place.xz, out lean))
            {
                return false;
            }
            return math.lengthsq(lean) > kLevel * kLevel;
        }

        /// <summary>Inside a junction: as each of its road ends leans, the nearer by far the most,
        /// so that a vehicle comes in and goes out leaning as the road does.</summary>
        private bool TryGetJunction(Entity node, float2 place, out float2 lean)
        {
            lean = default;
            if (!m_ConnectedEdges.HasBuffer(node)) return false;
            // A path runs up to the junction and is no part of it.
            Layer layers = LayersOf(node);
            bool shaped = false;
            float weights = 0f;
            var edges = new EdgeIterator(Entity.Null, node, m_ConnectedEdges, m_Edges, m_Temps, m_Hidden);
            while (edges.GetNext(out EdgeIteratorValue end))
            {
                if ((LayersOf(end.m_Edge) & layers) == 0 || !m_EdgeGeometry.TryGetComponent(end.m_Edge, out EdgeGeometry road)) continue;
                shaped |= HasShape(end.m_Edge);
                Segment half = end.m_End ? road.m_End : road.m_Start;
                float at = end.m_End ? 1f : 0f;
                var line = new Line2.Segment(MathUtils.Position(half.m_Left, at).xz, MathUtils.Position(half.m_Right, at).xz);
                float distance = math.max(kNearest, MathUtils.Distance(line, place, out float _));
                float weight = 1f / (distance * distance * distance * distance);
                lean += LeanOf(RoadEndSection.At(half, at)) * weight;
                weights += weight;
            }
            if (!shaped) return false;
            lean /= weights;
            return true;
        }

        private static float2 LeanOf(in RoadCrossSection section) => section.across * section.rise;

        /// <summary>A preview road has the values of the road it stands for.</summary>
        private bool HasShape(Entity edge)
            => m_Shapes.HasComponent(edge) || (m_Temps.TryGetComponent(edge, out Temp temp) && m_Shapes.HasComponent(temp.m_Original));

        private bool HasShapeAt(Entity node)
        {
            if (!m_ConnectedEdges.TryGetBuffer(node, out DynamicBuffer<ConnectedEdge> edges)) return false;
            for (int i = 0; i < edges.Length; i++)
            {
                if (HasShape(edges[i].m_Edge)) return true;
            }
            return m_Temps.TryGetComponent(node, out Temp temp) && temp.m_Original != Entity.Null && HasShapeAt(temp.m_Original);
        }

        private Layer LayersOf(Entity net)
            => m_PrefabRefs.TryGetComponent(net, out PrefabRef prefab) && m_NetGeometry.TryGetComponent(prefab.m_Prefab, out NetGeometryData geometry)
                ? geometry.m_MergeLayers
                : Layer.None;
    }
}
