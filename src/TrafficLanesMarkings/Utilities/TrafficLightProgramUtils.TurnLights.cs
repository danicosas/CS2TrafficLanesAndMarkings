using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>One light of a road: the ways from it that are green in the same steps.</summary>
    public struct TurnLight
    {
        /// <summary>Index of the road in the list of approaches.</summary>
        public int approach;
        public VehicleMovements ways;
        /// <summary>The steps in which it is green, as bits.</summary>
        public int green;

        public readonly bool IsFor(in SignalLane lane)
            => lane.approach == approach && (ways.Of(lane.vehicles) & lane.movement) != 0;
    }

    /// <summary>One lane with a signal that leads vehicles into the junction.</summary>
    public struct SignalLane
    {
        public int approach;
        /// <summary>Whose light it goes by (SignalGeometry.VehiclesOf).</summary>
        public SignalVehicles vehicles;
        public SignalMovements movement;
        /// <summary>False for a track of its own.</summary>
        public bool roadLane;
        /// <summary>Only bicycles drive it: it starts or ends at a bicycle lane, whose prefab it then
        /// has (LaneSystem.CreateNodeLane).</summary>
        public bool bicyclesOnly;
        /// <summary>The game's flags of a road lane; none for a track.</summary>
        public CarLaneFlags flags;
        public Bezier4x3 curve;
        public LaneSignal signal;
    }

    // What the traffic lights on the posts have to tell apart (Systems.Signals.SignalHeadSystem).
    public static partial class TrafficLightProgramUtils
    {
        /// <summary>The different lights of every road in the junction's program: ways that are
        /// green in the same steps share one, whoever drives there. Returns the approaches, as
        /// bits, whose turns have different lights in any step, for cars or for buses or trams
        /// with lights of their own.</summary>
        public static int CollectTurnLights(EntityManager em, Entity node, List<SignalApproach> approaches, List<TurnLight> turnLights)
        {
            turnLights.Clear();
            if (!HasProgram(em, node) || !em.HasBuffer<TrafficLightStepLight>(node)) return 0;
            int count = math.min(StepCount(em, node), TrafficLightProgram.kMaxSteps);
            var stored = new RoadLights[count, approaches.Count];
            var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
            for (int i = 0; i < lights.Length; i++)
            {
                int a = IndexOf(approaches, lights[i].edge.Index);
                if (a >= 0 && lights[i].step < count) stored[lights[i].step, a] |= lights[i].lights;
            }
            var own = OwnLights(em, node, approaches);
            int different = 0;
            for (int a = 0; a < approaches.Count; a++)
            {
                bool differ = AddTurnLights(stored, count, approaches[a], a, SignalVehicles.All & ~own[a], turnLights);
                if ((own[a] & SignalVehicles.Buses) != 0) differ |= AddTurnLights(stored, count, approaches[a], a, SignalVehicles.Buses, turnLights);
                if ((own[a] & SignalVehicles.Trams) != 0) differ |= AddTurnLights(stored, count, approaches[a], a, SignalVehicles.Trams, turnLights);
                if (differ) different |= 1 << a;
            }
            return different;
        }

        /// <summary>Adds the ways of vehicles that go by the same row of lights. Returns whether
        /// these are not all green in the same steps.</summary>
        private static bool AddTurnLights(RoadLights[,] stored, int count, in SignalApproach approach, int index, SignalVehicles vehicles, List<TurnLight> turnLights)
        {
            int first = -1;
            bool differ = false;
            for (int bit = 1; bit <= (int)SignalMovements.UTurn; bit <<= 1)
            {
                var movement = (SignalMovements)bit;
                if ((approach.ways.Of(vehicles) & movement) == 0) continue;
                int green = 0;
                for (int step = 0; step < count; step++)
                {
                    if ((stored[step, index].GreenFor(vehicles) & movement) != 0) green |= 1 << step;
                }
                if (first < 0) first = green;
                differ |= green != first;

                int same = turnLights.Count - 1;
                while (same >= 0 && (turnLights[same].approach != index || turnLights[same].green != green)) same--;
                var light = same >= 0 ? turnLights[same] : new TurnLight { approach = index, green = green };
                light.ways.Add(vehicles, movement);
                if (same >= 0) turnLights[same] = light;
                else turnLights.Add(light);
            }
            return differ;
        }

        /// <summary>The lanes of cars, buses and trams into the junction that have a signal,
        /// matched to the program's lights as TrafficLightProgramSystem does. Without those of
        /// trains and metros, and without the master lanes, which only stand for others.</summary>
        public static void CollectSignalLanes(EntityManager em, Entity node, List<SignalApproach> approaches, List<SignalLane> lanes)
        {
            lanes.Clear();
            var outwards = Outwards(approaches);
            var tracks = TracksAt(em, node, approaches);
            var busLanes = BusLanes(em, node, approaches);
            float3 nodePosition = em.GetComponentData<Node>(node).m_Position;
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!Classify(em, approaches, outwards, tracks, nodePosition, busLanes, lane, out int a, out SignalVehicles vehicles, out SignalMovements movement, out _)) continue;
                if (movement == SignalMovements.Pedestrian || vehicles == SignalVehicles.None) continue;
                lanes.Add(new SignalLane
                {
                    approach = a,
                    vehicles = vehicles,
                    movement = movement,
                    roadLane = em.HasComponent<CarLane>(lane),
                    bicyclesOnly = IsForBicyclesOnly(em, lane),
                    flags = em.HasComponent<CarLane>(lane) ? em.GetComponentData<CarLane>(lane).m_Flags : 0,
                    curve = em.GetComponentData<Curve>(lane).m_Bezier,
                    signal = em.GetComponentData<LaneSignal>(lane),
                });
            }
        }

        private static bool IsForBicyclesOnly(EntityManager em, Entity lane)
        {
            if (!em.HasComponent<CarLane>(lane)) return false;
            Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
            return em.HasComponent<CarLaneData>(prefab) && em.GetComponentData<CarLaneData>(prefab).m_RoadTypes == RoadTypes.Bicycle;
        }
    }
}
