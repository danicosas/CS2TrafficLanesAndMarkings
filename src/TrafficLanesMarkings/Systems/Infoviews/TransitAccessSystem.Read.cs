using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using ConnectionLane = Game.Net.ConnectionLane;
using PedestrianLane = Game.Net.PedestrianLane;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    // Copies what the distances are worked out from: lanes, stops, entrances.
    public partial class TransitAccessSystem
    {
        /// <summary>A lane people walk on.</summary>
        private struct WalkLane
        {
            public Entity lane;
            public PathNode start;
            public PathNode middle;
            public PathNode end;
            public float lengthM;
            /// <summary>Other lanes may join it between its ends.</summary>
            public bool joinable;
            /// <summary>Only for people who come from or go to the building it belongs to.</summary>
            public bool restricted;
        }

        // As the game's path finding: nobody walks on a ferry's lane, and lanes at the edge of the map
        // lead to other cities.
        private static bool IsWalkable(PedestrianLane lane) => (lane.m_Flags & PedestrianLaneFlags.OnWater) == 0;

        private static bool IsWalkable(ConnectionLane lane)
            => (lane.m_Flags & (ConnectionLaneFlags.Pedestrian | ConnectionLaneFlags.Outside)) == ConnectionLaneFlags.Pedestrian;

        [BurstCompile]
        private struct ReadLanesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Lane> m_LaneType;
            [ReadOnly] public ComponentTypeHandle<Curve> m_CurveType;
            [ReadOnly] public ComponentTypeHandle<PedestrianLane> m_PedestrianLaneType;
            [ReadOnly] public ComponentTypeHandle<ConnectionLane> m_ConnectionLaneType;
            public NativeList<WalkLane>.ParallelWriter m_Lanes;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Lane> lanes = chunk.GetNativeArray(ref m_LaneType);
                NativeArray<Curve> curves = chunk.GetNativeArray(ref m_CurveType);
                NativeArray<PedestrianLane> pedestrianLanes = chunk.GetNativeArray(ref m_PedestrianLaneType);
                NativeArray<ConnectionLane> connectionLanes = chunk.GetNativeArray(ref m_ConnectionLaneType);
                for (int i = 0; i < entities.Length; i++)
                {
                    bool joinable, restricted;
                    if (pedestrianLanes.Length != 0)
                    {
                        PedestrianLane lane = pedestrianLanes[i];
                        if (!IsWalkable(lane)) continue;
                        joinable = (lane.m_Flags & PedestrianLaneFlags.AllowMiddle) != 0;
                        restricted = lane.m_AccessRestriction != Entity.Null && (lane.m_Flags & PedestrianLaneFlags.AllowEnter) == 0;
                    }
                    else
                    {
                        ConnectionLane lane = connectionLanes[i];
                        if (!IsWalkable(lane)) continue;
                        joinable = (lane.m_Flags & ConnectionLaneFlags.AllowMiddle) != 0;
                        restricted = lane.m_AccessRestriction != Entity.Null && (lane.m_Flags & ConnectionLaneFlags.AllowEnter) == 0;
                    }
                    m_Lanes.AddNoResize(new WalkLane
                    {
                        lane = entities[i],
                        start = lanes[i].m_StartNode,
                        middle = lanes[i].m_MiddleNode,
                        end = lanes[i].m_EndNode,
                        lengthM = curves[i].m_Length,
                        joinable = joinable,
                        restricted = restricted,
                    });
                }
            }
        }

        /// <summary>The stops of passenger transport. Where a line calls, the game has worked out where
        /// people walk up to it, on the line's waypoint (AccessLane, by WaypointConnectionSystem).</summary>
        [BurstCompile]
        private struct ReadStopsJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public BufferTypeHandle<ConnectedRoute> m_ConnectedRouteType;
            [ReadOnly] public ComponentLookup<TransportStopData> m_TransportStopDatas;
            [ReadOnly] public ComponentLookup<TransportLineData> m_TransportLineDatas;
            [ReadOnly] public ComponentLookup<AccessLane> m_AccessLanes;
            public AccessFinder m_Access;
            public NativeQueue<WalkPoint>.ParallelWriter m_Stops;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                BufferAccessor<ConnectedRoute> routes = chunk.GetBufferAccessor(ref m_ConnectedRouteType);
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!m_TransportStopDatas.TryGetComponent(prefabRefs[i].m_Prefab, out TransportStopData data) || !data.m_PassengerTransport) continue;
                    if (!AddOnLines(routes[i])) m_Access.AddStop(entities[i], m_Stops);
                }
            }

            /// <summary>Whether a passenger line calls there. Then the game's answer counts, also when it
            /// found no way to walk to the stop.</summary>
            private bool AddOnLines(DynamicBuffer<ConnectedRoute> routes)
            {
                bool used = false;
                for (int i = 0; i < routes.Length; i++)
                {
                    Entity waypoint = routes[i].m_Waypoint;
                    if (!m_Access.m_Owners.TryGetComponent(waypoint, out Owner line) || !m_Access.m_PrefabRefs.TryGetComponent(line.m_Owner, out PrefabRef prefabRef)
                        || !m_TransportLineDatas.TryGetComponent(prefabRef.m_Prefab, out TransportLineData data) || !data.m_PassengerTransport) continue;
                    used = true;
                    if (!m_AccessLanes.TryGetComponent(waypoint, out AccessLane access) || access.m_Lane == Entity.Null) continue;
                    // Reached through a door of the station, or from the lane itself.
                    if (m_Access.m_SpawnLocations.HasComponent(access.m_Lane)) m_Access.AddJoined(Entity.Null, access.m_Lane, m_Stops);
                    else m_Stops.Enqueue(new WalkPoint { lane = access.m_Lane, curvePosition = access.m_CurvePos });
                }
                return used;
            }
        }

        [BurstCompile]
        private struct ReadEntrancesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            public AccessFinder m_Access;
            public NativeQueue<WalkPoint>.ParallelWriter m_Entrances;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> buildings = chunk.GetNativeArray(m_EntityType);
                for (int i = 0; i < buildings.Length; i++)
                    if (!m_Access.AddBuilding(buildings[i], buildings[i], m_Entrances)) m_Entrances.Enqueue(new WalkPoint { building = buildings[i] });
            }
        }
    }
}
