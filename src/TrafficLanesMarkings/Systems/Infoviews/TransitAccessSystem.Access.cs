using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using ConnectionLane = Game.Net.ConnectionLane;
using PedestrianLane = Game.Net.PedestrianLane;
using SpawnLocation = Game.Objects.SpawnLocation;
using SubLane = Game.Net.SubLane;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    // Where buildings and stops are reached on foot.
    public partial class TransitAccessSystem
    {
        /// <summary>A stop or an entrance, by the place where it is reached from a lane.</summary>
        private struct WalkPoint
        {
            /// <summary>The building of an entrance.</summary>
            public Entity building;
            /// <summary>None for a building without a way in.</summary>
            public Entity lane;
            public float curvePosition;
            /// <summary>From there to the door or the stop.</summary>
            public float offsetM;
        }

        /// <summary>Finds the places from which pedestrians reach a building or a stop, as the game does
        /// (PathfindTargetSeeker.FindTargets). Each method says whether there is one.</summary>
        private struct AccessFinder
        {
            [ReadOnly] public ComponentLookup<Attached> m_Attached;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public ComponentLookup<BuildingData> m_BuildingDatas;
            [ReadOnly] public ComponentLookup<ConnectionLane> m_ConnectionLanes;
            [ReadOnly] public ComponentLookup<Curve> m_Curves;
            [ReadOnly] public ComponentLookup<Owner> m_Owners;
            [ReadOnly] public ComponentLookup<PedestrianLane> m_PedestrianLanes;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
            [ReadOnly] public ComponentLookup<SpawnLocation> m_SpawnLocations;
            [ReadOnly] public ComponentLookup<SpawnLocationData> m_SpawnLocationDatas;
            [ReadOnly] public ComponentLookup<Transform> m_Transforms;
            [ReadOnly] public BufferLookup<SpawnLocationElement> m_Doors;
            [ReadOnly] public BufferLookup<SubLane> m_SubLanes;

            public void Update(SystemBase system)
            {
                m_Attached.Update(system);
                m_Buildings.Update(system);
                m_BuildingDatas.Update(system);
                m_ConnectionLanes.Update(system);
                m_Curves.Update(system);
                m_Owners.Update(system);
                m_PedestrianLanes.Update(system);
                m_PrefabRefs.Update(system);
                m_SpawnLocations.Update(system);
                m_SpawnLocationDatas.Update(system);
                m_Transforms.Update(system);
                m_Doors.Update(system);
                m_SubLanes.Update(system);
            }

            /// <summary>The doors of a building, or the sidewalk in front of it when no door is joined to
            /// a lane.</summary>
            /// <param name="target">What the points are for: <see cref="WalkPoint.building"/>.</param>
            public bool AddBuilding(Entity target, Entity building, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                bool found = false;
                if (m_Doors.TryGetBuffer(building, out DynamicBuffer<SpawnLocationElement> doors))
                    for (int i = 0; i < doors.Length; i++) found |= AddDoor(target, doors[i].m_SpawnLocation, points);
                return found || AddFront(target, building, points);
            }

            /// <summary>A stop the game has worked out no access lane for, because no line uses it: the
            /// stop itself when it is a door of its station, else the sidewalk of the road it stands on,
            /// else the ways into the station it belongs to.</summary>
            public bool AddStop(Entity stop, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (AddDoor(Entity.Null, stop, points)) return true;
                if (!m_Transforms.TryGetComponent(stop, out Transform transform)) return false;
                if (!m_Buildings.HasComponent(stop) && m_Attached.TryGetComponent(stop, out Attached attached)
                    && AddNearest(Entity.Null, attached.m_Parent, transform.m_Position, points)) return true;
                Entity place = stop;
                while (true)
                {
                    if (m_Doors.HasBuffer(place) && AddBuilding(Entity.Null, place, points)) return true;
                    if (AddNearest(Entity.Null, place, transform.m_Position, points)) return true;
                    if (!m_Owners.TryGetComponent(place, out Owner owner)) return false;
                    place = owner.m_Owner;
                }
            }

            public bool AddDoor(Entity target, Entity door, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (!m_PrefabRefs.TryGetComponent(door, out PrefabRef prefabRef)
                    || !m_SpawnLocationDatas.TryGetComponent(prefabRef.m_Prefab, out SpawnLocationData data)) return false;
                // Those with an activity are benches and the like.
                if (data.m_ConnectionType != RouteConnectionType.Pedestrian || data.m_ActivityMask.m_Mask != 0) return false;
                if (m_SpawnLocations.HasComponent(door)) return AddJoined(target, door, points);
                bool added = false;
                if (m_SubLanes.TryGetBuffer(door, out DynamicBuffer<SubLane> lanes))
                {
                    // An open ground people come from, with lanes across it.
                    for (int i = 0; i < lanes.Length; i++)
                    {
                        if (!IsWalkLane(lanes[i].m_SubLane)) continue;
                        points.Enqueue(new WalkPoint { building = target, lane = lanes[i].m_SubLane, curvePosition = 0.5f });
                        added = true;
                    }
                }
                return added;
            }

            /// <summary>The places a door is joined to the lanes at.</summary>
            public bool AddJoined(Entity target, Entity door, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (!m_SpawnLocations.TryGetComponent(door, out SpawnLocation joined)) return false;
                bool added = AddJoined(target, door, joined.m_ConnectedLane1, joined.m_CurvePosition1, points);
                added |= AddJoined(target, door, joined.m_ConnectedLane2, joined.m_CurvePosition2, points);
                return added;
            }

            private bool AddJoined(Entity target, Entity door, Entity lane, float curvePosition, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (!IsWalkLane(lane) || !m_Curves.TryGetComponent(lane, out Curve curve) || !m_Transforms.TryGetComponent(door, out Transform transform)) return false;
                points.Enqueue(new WalkPoint
                {
                    building = target,
                    lane = lane,
                    curvePosition = curvePosition,
                    offsetM = math.distance(transform.m_Position, MathUtils.Position(curve.m_Bezier, curvePosition)),
                });
                return true;
            }

            private bool AddFront(Entity target, Entity building, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (!m_Buildings.TryGetComponent(building, out Building data) || !m_Transforms.TryGetComponent(building, out Transform transform)) return false;
                float3 front = transform.m_Position;
                // Not for a building that is joined to a road of its own.
                if ((!m_Owners.TryGetComponent(data.m_RoadEdge, out Owner owner) || owner.m_Owner != building)
                    && m_PrefabRefs.TryGetComponent(building, out PrefabRef prefabRef)
                    && m_BuildingDatas.TryGetComponent(prefabRef.m_Prefab, out BuildingData buildingData))
                    front = BuildingUtils.CalculateFrontPosition(transform, buildingData.m_LotSize.y);
                return AddNearest(target, data.m_RoadEdge, front, points);
            }

            /// <summary>The nearest of the lanes that belong to <paramref name="owner"/>.</summary>
            private bool AddNearest(Entity target, Entity owner, float3 position, NativeQueue<WalkPoint>.ParallelWriter points)
            {
                if (!m_SubLanes.TryGetBuffer(owner, out DynamicBuffer<SubLane> lanes)) return false;
                var nearest = new WalkPoint { building = target, offsetM = float.MaxValue };
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity lane = lanes[i].m_SubLane;
                    if (!IsWalkLane(lane) || !m_Curves.TryGetComponent(lane, out Curve curve)) continue;
                    float distance = MathUtils.Distance(curve.m_Bezier, position, out float curvePosition);
                    if (distance >= nearest.offsetM) continue;
                    nearest.lane = lane;
                    nearest.curvePosition = curvePosition;
                    nearest.offsetM = distance;
                }
                if (nearest.lane == Entity.Null) return false;
                points.Enqueue(nearest);
                return true;
            }

            private bool IsWalkLane(Entity lane)
            {
                if (m_PedestrianLanes.TryGetComponent(lane, out PedestrianLane pedestrianLane)) return IsWalkable(pedestrianLane);
                return m_ConnectionLanes.TryGetComponent(lane, out ConnectionLane connectionLane) && IsWalkable(connectionLane);
            }
        }
    }
}
