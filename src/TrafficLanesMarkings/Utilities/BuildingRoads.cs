using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// What ties a road to the building it was placed with, which of these roads the building
    /// cannot do without, and which TLM's tools may change (Edit Network, Unlock). In the game a
    /// building's road is one with the building, or an upgrade of it, as its Owner; the building
    /// lists it in its SubNet buffer. Main thread.
    /// </summary>
    public static class BuildingRoads
    {
        // How far a building's front may be from a road that is not its own, in metres
        // (RoadConnectionSystem.FindRoadConnectionJob).
        private const float kRoadReach = 8.4f;

        private static readonly List<Entity> s_Nearby = new List<Entity>();

        /// <summary>The building the road belongs to, the main one when it came with an upgrade;
        /// Entity.Null when it belongs to nothing, to another road, or to an object without a
        /// building.</summary>
        public static Entity TopBuilding(EntityManager em, Entity road)
        {
            Entity top = Entity.Null;
            Entity current = road;
            while (em.TryGetComponent(current, out Owner owner) && owner.m_Owner != Entity.Null)
            {
                current = owner.m_Owner;
                if (em.HasComponent<Edge>(current) || em.HasComponent<Game.Net.Node>(current)) return Entity.Null;
                if (em.HasComponent<Building>(current)) top = current;
            }
            return top;
        }

        /// <summary>What the road or node belongs to, or Entity.Null.</summary>
        public static Entity OwnerOf(EntityManager em, Entity road)
            => em.TryGetComponent(road, out Owner owner) ? owner.m_Owner : Entity.Null;

        /// <summary>Whether TLM's tools must leave the road or node alone because of what it belongs
        /// to: another road, an object, or a building whose roads the player has not opened to them
        /// (<see cref="EditableBuildingRoads"/>).</summary>
        public static bool IsLocked(EntityManager em, Entity road)
        {
            if (OwnerOf(em, road) == Entity.Null) return false;
            Entity building = TopBuilding(em, road);
            return building == Entity.Null || !em.HasComponent<EditableBuildingRoads>(building);
        }

        /// <summary>Keeps a building's road, and the nodes at its ends, at the height they are
        /// written at. The game fits a road on the ground that belongs to a building to the
        /// building's lot each time the ground there changes, unless road and nodes store a height
        /// over the building, be it zero, as the raised parts of such roads do
        /// (GroundHeightSystem.NetIterator, GenerateEdgesSystem.GenerateEdge). What has none gets
        /// zero, and <see cref="HeldHeight"/> says so. Nothing for a road that belongs to no
        /// building.</summary>
        public static void HoldHeight(EntityManager em, Entity road, bool arranged)
        {
            if (TopBuilding(em, road) == Entity.Null) return;
            var ends = em.GetComponentData<Edge>(road);
            Hold(em, road, arranged);
            Hold(em, ends.m_Start, arranged: false);
            Hold(em, ends.m_End, arranged: false);
        }

        private static void Hold(EntityManager em, Entity net, bool arranged)
        {
            if (!em.HasComponent<Game.Net.Elevation>(net))
            {
                em.AddComponentData(net, default(Game.Net.Elevation));
                Mark(em, net, arranged);
            }
            else if (arranged && em.HasComponent<HeldHeight>(net)) Mark(em, net, arranged: true);
        }

        private static void Mark(EntityManager em, Entity net, bool arranged)
        {
            var held = new HeldHeight { arranged = arranged };
            if (em.HasComponent<HeldHeight>(net)) em.SetComponentData(net, held);
            else em.AddComponentData(net, held);
        }

        /// <summary>Lets the game fit a road to the building's lot again that has nothing left to
        /// be held for, and its nodes with the last road that is held there.</summary>
        public static void FreeHeight(EntityManager em, Entity road)
        {
            if (!em.TryGetComponent(road, out HeldHeight held) || held.arranged) return;
            Free(em, road);
            var ends = em.GetComponentData<Edge>(road);
            if (!HasHeldRoad(em, ends.m_Start)) Free(em, ends.m_Start);
            if (!HasHeldRoad(em, ends.m_End)) Free(em, ends.m_End);
        }

        /// <summary>The road is no longer arranged (ArrangementUndo). It stays held while it has
        /// values of Junction Shape.</summary>
        public static void EndArrangement(EntityManager em, Entity road)
        {
            if (!em.HasComponent<HeldHeight>(road)) return;
            Mark(em, road, arranged: false);
            if (!em.HasComponent<RoadEndShape>(road)) FreeHeight(em, road);
        }

        private static void Free(EntityManager em, Entity net)
        {
            if (!em.HasComponent<HeldHeight>(net)) return;
            em.RemoveComponent<HeldHeight>(net);
            if (IsHeldAtZero(em, net)) em.RemoveComponent<Game.Net.Elevation>(net);
        }

        private static bool IsHeldAtZero(EntityManager em, Entity net)
            => em.TryGetComponent(net, out Game.Net.Elevation elevation) && math.all(elevation.m_Elevation == 0f);

        /// <summary>Whether a road of a building that stores a height ends at the node.</summary>
        private static bool HasHeldRoad(EntityManager em, Entity node)
        {
            if (!em.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return false;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (RoadArrangement.EndsAt(em, edge, node) && em.HasComponent<Game.Net.Elevation>(edge) && OwnerOf(em, edge) != Entity.Null) return true;
            }
            return false;
        }

        /// <summary>For a road that takes the values of <paramref name="old"/> along: the game gave
        /// it, and a node made with it, the stored heights of the old one, but not whose they
        /// are.</summary>
        public static void CarryHold(EntityManager em, Entity old, Entity made)
        {
            if (!em.TryGetComponent(old, out HeldHeight held)) return;
            if (IsHeldAtZero(em, made)) Mark(em, made, held.arranged);
            var ends = em.GetComponentData<Edge>(made);
            CarryHoldToNew(em, ends.m_Start);
            CarryHoldToNew(em, ends.m_End);
        }

        private static void CarryHoldToNew(EntityManager em, Entity node)
        {
            if (em.HasComponent<Created>(node) && IsHeldAtZero(em, node)) Mark(em, node, arranged: false);
        }

        /// <summary>Adds all roads of the building, of its upgrades and of what else stands on it
        /// to <paramref name="roads"/>.</summary>
        public static void Collect(EntityManager em, Entity owner, List<Entity> roads)
        {
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<Game.Net.SubNet> nets))
            {
                for (int i = 0; i < nets.Length; i++)
                {
                    Entity net = nets[i].m_SubNet;
                    if (em.HasComponent<Edge>(net) && em.HasComponent<Road>(net) && !em.HasComponent<Deleted>(net) && !roads.Contains(net)) roads.Add(net);
                }
            }
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<Game.Objects.SubObject> objects))
                for (int i = 0; i < objects.Length; i++) Collect(em, objects[i].m_SubObject, roads);
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<InstalledUpgrade> upgrades))
                for (int i = 0; i < upgrades.Length; i++) Collect(em, upgrades[i].m_Upgrade, roads);
        }

        /// <summary>Adds the roads and nodes the building's parking spaces are reached from, and the
        /// roads with such spaces. The game looks for the way to a space only among what the
        /// building owns (LaneConnectionSystem.FindParkingConnection).</summary>
        public static void CollectParkingWays(EntityManager em, Entity owner, HashSet<Entity> ways)
        {
            AddParkingWays(em, owner, ways);
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<Game.Net.SubNet> nets))
                for (int i = 0; i < nets.Length; i++) AddParkingWays(em, nets[i].m_SubNet, ways);
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<Game.Objects.SubObject> objects))
                for (int i = 0; i < objects.Length; i++) CollectParkingWays(em, objects[i].m_SubObject, ways);
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<InstalledUpgrade> upgrades))
                for (int i = 0; i < upgrades.Length; i++) CollectParkingWays(em, upgrades[i].m_Upgrade, ways);
        }

        private static void AddParkingWays(EntityManager em, Entity holder, HashSet<Entity> ways)
        {
            if (!em.TryGetBuffer(holder, true, out DynamicBuffer<Game.Net.SubLane> lanes)) return;
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i].m_SubLane;
                if (!em.HasComponent<Game.Net.ParkingLane>(lane) || !em.TryGetComponent(lane, out LaneConnection connection)) continue;
                AddWay(em, holder, connection.m_StartLane, ways);
                AddWay(em, holder, connection.m_EndLane, ways);
            }
        }

        private static void AddWay(EntityManager em, Entity holder, Entity lane, HashSet<Entity> ways)
        {
            if (!em.TryGetComponent(lane, out Owner owner) || owner.m_Owner == holder) return;
            ways.Add(owner.m_Owner);
            ways.Add(holder);
        }

        /// <summary>Whether the building works with this road: it is one of
        /// <paramref name="ways"/>, from <see cref="CollectParkingWays"/>, or ends at one, or
        /// <see cref="IsPartOfService"/>.</summary>
        public static bool IsServiceRoad(EntityManager em, Entity road, HashSet<Entity> ways)
        {
            var ends = em.GetComponentData<Edge>(road);
            return ways.Contains(road) || ways.Contains(ends.m_Start) || ways.Contains(ends.m_End) || IsPartOfService(em, road);
        }

        /// <summary>Whether the road does a part of the building's work that the game reads from the
        /// building's own roads: the parking spaces of a parking facility (ParkingFacilityAISystem),
        /// or a dam of a water power plant (PowerPlantAISystem.GetWaterProduction).</summary>
        public static bool IsPartOfService(EntityManager em, Entity road)
        {
            Entity owner = em.GetComponentData<Owner>(road).m_Owner;
            if (em.HasComponent<Game.Buildings.WaterPowered>(owner)
                && em.TryGetComponent(em.GetComponentData<PrefabRef>(road).m_Prefab, out PlaceableNetData placeable)
                && (placeable.m_PlacementFlags & (Game.Net.PlacementFlags.FlowLeft | Game.Net.PlacementFlags.FlowRight)) != 0) return true;
            if (!em.HasComponent<Game.Buildings.ParkingFacility>(owner)
                || !em.TryGetBuffer(road, true, out DynamicBuffer<Game.Net.SubLane> lanes)) return false;
            for (int i = 0; i < lanes.Length; i++)
                if (em.HasComponent<Game.Net.ParkingLane>(lanes[i].m_SubLane)) return true;
            return false;
        }

        /// <summary>Whether the building still finds a road once the roads in
        /// <paramref name="leaving"/> are no longer its own, <paramref name="road"/> being one of
        /// them. A building takes the nearest of its own roads however far away, and without one any
        /// road close to its front (RoadConnectionSystem.FindRoadConnectionJob).</summary>
        public static bool KeepsConnection(EntityManager em, Game.Net.SearchSystem search, Entity road, List<Entity> leaving)
        {
            Entity owner = em.GetComponentData<Owner>(road).m_Owner;
            if (!em.TryGetComponent(owner, out Building building) || building.m_RoadEdge != road) return true;
            if (em.TryGetBuffer(owner, true, out DynamicBuffer<Game.Net.SubNet> nets))
                for (int i = 0; i < nets.Length; i++)
                    if (!leaving.Contains(nets[i].m_SubNet) && CanServeBuildings(em, nets[i].m_SubNet)) return true;

            if (!em.TryGetComponent(em.GetComponentData<PrefabRef>(owner).m_Prefab, out BuildingData data)) return false;
            var transform = em.GetComponentData<Game.Objects.Transform>(owner);
            const Game.Prefabs.BuildingFlags kOnRoad = Game.Prefabs.BuildingFlags.CanBeOnRoad | Game.Prefabs.BuildingFlags.CanBeOnRoadArea;
            bool canBeOnRoad = (data.m_Flags & kOnRoad) != 0;
            float3 front = canBeOnRoad && (data.m_Flags & Game.Prefabs.BuildingFlags.CanBeRoadSide) == 0
                ? transform.m_Position
                : BuildingUtils.CalculateFrontPosition(transform, data.m_LotSize.y);
            NearbyNets.Collect(search, front, kRoadReach, s_Nearby);
            for (int i = 0; i < s_Nearby.Count; i++)
                if (CanServeBuildings(em, s_Nearby[i]) && IsWithinReach(em, s_Nearby[i], front, canBeOnRoad)) return true;
            return false;
        }

        /// <summary>Roads on the ground: the game connects no building to a bridge or a
        /// tunnel.</summary>
        private static bool CanServeBuildings(EntityManager em, Entity road)
        {
            if (!em.HasBuffer<ConnectedBuilding>(road) || em.HasComponent<Deleted>(road) || !em.HasComponent<EdgeGeometry>(road)) return false;
            return (EdgeFlags(em, road).m_General & (CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel)) == 0;
        }

        private static CompositionFlags EdgeFlags(EntityManager em, Entity road)
            => em.TryGetComponent(road, out Composition composition) && em.TryGetComponent(composition.m_Edge, out NetCompositionData data)
                ? data.m_Flags
                : default;

        /// <summary>The game's test: the front lies close to a kerb of the road or, for a building
        /// that can stand on a road, on it, and not on a side that is raised or lowered.</summary>
        private static bool IsWithinReach(EntityManager em, Entity road, float3 front, bool canBeOnRoad)
        {
            var geometry = em.GetComponentData<EdgeGeometry>(road);
            var start = em.GetComponentData<StartNodeGeometry>(road).m_Geometry;
            var end = em.GetComponentData<EndNodeGeometry>(road).m_Geometry;
            if (canBeOnRoad && (IsAcross(geometry.m_Start, front) || IsAcross(geometry.m_End, front))) return true;
            if (!IsClose(geometry.m_Start.m_Left, front) && !IsClose(geometry.m_Start.m_Right, front)
                && !IsClose(geometry.m_End.m_Left, front) && !IsClose(geometry.m_End.m_Right, front)
                && !IsClose(start.m_Left.m_Left, front) && !IsClose(start.m_Right.m_Right, front)
                && !IsClose(end.m_Left.m_Left, front) && !IsClose(end.m_Right.m_Right, front)) return false;

            var curve = em.GetComponentData<Curve>(road).m_Bezier;
            MathUtils.Distance(curve.xz, front.xz, out float t);
            bool onRight = math.dot(MathUtils.Right(MathUtils.Tangent(curve, t).xz), front.xz - MathUtils.Position(curve, t).xz) >= 0f;
            var flags = EdgeFlags(em, road);
            return ((onRight ? flags.m_Right : flags.m_Left) & (CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered)) == 0;
        }

        private static bool IsClose(Bezier4x3 kerb, float3 place) => MathUtils.Distance(kerb.xz, place.xz, out _) < kRoadReach;

        private static bool IsAcross(Segment segment, float3 place)
        {
            var left = segment.m_Left.xz;
            var right = segment.m_Right.xz;
            MathUtils.Distance(MathUtils.Lerp(left, right, 0.5f), place.xz, out float t);
            float distance = MathUtils.Distance(new Line2.Segment(MathUtils.Position(left, t), MathUtils.Position(right, t)), place.xz, out float across);
            return distance < kRoadReach && across > 0.01f && across < 0.99f;
        }
    }
}
