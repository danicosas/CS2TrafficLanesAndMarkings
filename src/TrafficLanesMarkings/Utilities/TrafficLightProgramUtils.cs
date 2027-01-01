using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Signals;
using CarLane = Game.Net.CarLane;
using PathNode = Game.Pathfind.PathNode;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>One road at a junction with lights, as Manual and Timed Traffic Lights see it.</summary>
    public struct SignalApproach
    {
        public Entity edge;
        /// <summary>It is a train or metro track. No light of the program is for trains: it has
        /// at most the light of the footpath that crosses it.</summary>
        public bool rail;
        /// <summary>Unit direction in which the road leaves the junction.</summary>
        public float2 outward;
        /// <summary>Clockwise from north; approaches are listed in this order, train and metro
        /// tracks after the roads.</summary>
        public float angle;
        /// <summary>The ways through the junction from this road that have lanes with
        /// signals, by the vehicles whose light such a lane can go by
        /// (SignalGeometry.VehiclesOf), and with the cars Pedestrian when a signalled crossing
        /// lies over the road.</summary>
        public VehicleMovements ways;
        /// <summary>Trams drive in a lane of this road together with cars or buses, and go by its
        /// light.</summary>
        public bool tramsShareLane;
        /// <summary>Where this road's lanes enter the junction, and the middle of its
        /// crossing; zero when there is none.</summary>
        public float3 vehicleAnchor;
        public float3 crossingAnchor;
        // Approach indices, as bits, that Left, Ahead, Right and UTurn lead to, for Cars, then
        // for Buses, then for Trams. Empty until the first one is added.
        private FixedList64Bytes<int> _targets;

        /// <summary>The ways of all vehicles together, and the crossing.</summary>
        public readonly SignalMovements movements => ways.Of(SignalVehicles.All);

        /// <summary>The kinds of vehicles that can have lights of their own here: buses with a
        /// bus lane and trams with a track beside the road lanes, on a road where another kind
        /// has lanes too. As in Traffic Manager: President Edition (CustomSegmentLights
        /// .Housekeeping): with one kind only there is nothing to separate.</summary>
        public readonly SignalVehicles CanOwn
        {
            get
            {
                var kinds = ways.Kinds;
                return kinds == SignalVehicles.Buses || kinds == SignalVehicles.Trams ? SignalVehicles.None : kinds & SignalVehicles.Transit;
            }
        }

        private static int TargetIndex(SignalVehicles vehicles, SignalMovements movement)
            => math.tzcnt((int)vehicles) * 4 + math.tzcnt((int)movement);

        /// <summary>Approach indices one kind of vehicle reaches by one movement, as bits.</summary>
        public int TargetsOf(SignalVehicles vehicles, SignalMovements movement)
            => _targets.Length == 0 ? 0 : _targets[TargetIndex(vehicles, movement)];

        public void AddTarget(SignalVehicles vehicles, SignalMovements movement, int approach)
        {
            while (_targets.Length < 12) _targets.Add(0);
            _targets[TargetIndex(vehicles, movement)] |= 1 << approach;
        }
    }

    public enum TrafficLightPreset
    {
        /// <summary>Two steps, every vehicle light red.</summary>
        Empty,
        /// <summary>One step per road, all its directions at once.</summary>
        Split,
        /// <summary>Opposite roads together going ahead and turning to the kerb side, then
        /// their turns across the road as a protected step.</summary>
        Opposite,
    }

    public enum GroupResult
    {
        Ok,
        /// <summary>The junction's own program, and its group if it was in one, became one
        /// group with this one.</summary>
        Joined,
        NotEligible,
        SameGroup,
        Manual,
    }

    /// <summary>A copied program, by approach order, for Paste.</summary>
    public sealed class TrafficLightClipboard
    {
        public int approaches;
        /// <summary>How many of them are train or metro tracks.</summary>
        public int rails;
        public readonly List<TrafficLightStep> steps = new List<TrafficLightStep>();
        public readonly List<(byte step, int approach, RoadLights lights)> lights = new List<(byte, int, RoadLights)>();
    }

    /// <summary>
    /// Reading and writing <see cref="TrafficLightProgram"/> and its buffers, on the main
    /// thread: for the two tools, the panel, the validation system and the toggle tool. The
    /// signals themselves are set by TrafficLightProgramSystem.
    ///
    /// Steps are the same at every junction of a group (count, order, names, times); an edit
    /// to them is made at every member. Lights are per junction. The timeline (step, phase,
    /// run flags) is the leader's.
    /// </summary>
    public static partial class TrafficLightProgramUtils
    {
        private static readonly ILog log = Mod.log;

        public const ushort kDefaultMin = 10;
        public const ushort kDefaultMax = 30;
        public const ushort kMaxSeconds = 600;

        // ---- Where programs can be ----

        /// <summary>A junction with the game's traffic lights, also where a train or metro track
        /// runs through it. Not a moveable bridge or a crossing with a waterway: those keep the
        /// game's signals.</summary>
        public static bool CanHaveProgram(EntityManager em, Entity node)
        {
            if (node == Entity.Null || !em.Exists(node)) return false;
            if (em.HasComponent<Temp>(node) || em.HasComponent<Deleted>(node)) return false;
            if (!em.HasComponent<Game.Net.TrafficLights>(node) || !em.HasBuffer<SubLane>(node) || !em.HasBuffer<ConnectedEdge>(node)) return false;
            var flags = em.GetComponentData<Game.Net.TrafficLights>(node).m_Flags;
            if ((flags & (TrafficLightFlags.MoveableBridge | TrafficLightFlags.IsSubNode)) != 0) return false;
            return (flags & TrafficLightFlags.LevelCrossing) == 0 || !MeetsWater(em, node);
        }

        public static bool HasProgram(EntityManager em, Entity node)
            => node != Entity.Null && em.Exists(node) && em.HasComponent<TrafficLightProgram>(node);

        public static TrafficLightProgram Get(EntityManager em, Entity node) => em.GetComponentData<TrafficLightProgram>(node);

        /// <summary>The node whose timeline this one follows: itself unless it is a member of
        /// a group with a valid leader.</summary>
        public static Entity LeaderOf(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node)) return node;
            Entity leader = em.GetComponentData<TrafficLightProgram>(node).leader;
            if (leader == Entity.Null || leader == node || !HasProgram(em, leader)) return node;
            return em.GetComponentData<TrafficLightProgram>(leader).leader == Entity.Null ? leader : node;
        }

        /// <summary>Whether the program decides the junction's signals right now.</summary>
        public static bool IsActive(in TrafficLightProgram program)
            => program.kind == TrafficLightProgramKind.Manual
               || (program.flags & (TrafficLightProgramFlags.Running | TrafficLightProgramFlags.Test | TrafficLightProgramFlags.Hold)) != 0;

        // Created once per world: every EntityManager.CreateEntityQuery call makes a new query
        // that lives as long as the world.
        private static World s_queryWorld;
        private static EntityQuery s_query;

        private static EntityQuery ProgramQuery(EntityManager em)
        {
            if (s_queryWorld != em.World)
            {
                s_query = em.CreateEntityQuery(ComponentType.ReadOnly<TrafficLightProgram>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
                s_queryWorld = em.World;
            }
            return s_query;
        }

        /// <summary>Every junction that follows <paramref name="leader"/>'s timeline, the
        /// leader first.</summary>
        public static void CollectGroup(EntityManager em, Entity leader, List<Entity> members)
        {
            members.Clear();
            if (!HasProgram(em, leader)) return;
            members.Add(leader);
            using var nodes = ProgramQuery(em).ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i] != leader && em.GetComponentData<TrafficLightProgram>(nodes[i]).leader == leader)
                    members.Add(nodes[i]);
            }
        }

        // ---- The junction's roads and lanes ----

        /// <summary>Lists the roads of a junction with lights, clockwise from north, then the
        /// train and metro tracks, with the ways through it that have signals. False when there is
        /// nothing to show.</summary>
        public static bool CollectApproaches(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            approaches.Clear();
            if (!CanHaveProgram(em, node)) return false;
            float3 nodePosition = em.GetComponentData<Node>(node).m_Position;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || !em.HasComponent<Curve>(edge)) continue;
                var ends = em.GetComponentData<Edge>(edge);
                if (ends.m_Start != node && ends.m_End != node) continue;
                float2 outward = SignalGeometry.Outward(em.GetComponentData<Curve>(edge).m_Bezier, ends.m_Start == node);
                float angle = math.atan2(outward.x, outward.y);
                if (angle < 0f) angle += 2f * math.PI;
                approaches.Add(new SignalApproach { edge = edge, outward = outward, angle = angle });
            }
            if (approaches.Count == 0) return false;
            SortApproaches(em, node, approaches);

            var outwards = Outwards(approaches);
            var tracks = TracksAt(em, node, approaches);
            var busLanes = BusLanes(em, node, approaches);
            var vehicleSum = new float3[approaches.Count];
            var vehicleCount = new int[approaches.Count];
            var crossingSum = new float3[approaches.Count];
            var crossingCount = new int[approaches.Count];
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!Classify(em, approaches, outwards, tracks, nodePosition, busLanes, lane, out int a, out SignalVehicles vehicles, out SignalMovements movement, out int target)) continue;
                var approach = approaches[a];
                approach.ways.Add(vehicles, movement);
                Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
                if (movement == SignalMovements.Pedestrian)
                {
                    crossingSum[a] += MathUtils.Position(curve, 0.5f);
                    crossingCount[a]++;
                }
                else
                {
                    vehicleSum[a] += curve.a;
                    vehicleCount[a]++;
                    if (target >= 0 && vehicles != SignalVehicles.None) approach.AddTarget(vehicles, movement, target);
                    approach.tramsShareLane |= em.HasComponent<TrackLane>(lane) && em.HasComponent<CarLane>(lane);
                }
                approaches[a] = approach;
            }
            bool any = false;
            for (int a = 0; a < approaches.Count; a++)
            {
                var approach = approaches[a];
                if (vehicleCount[a] > 0) approach.vehicleAnchor = vehicleSum[a] / vehicleCount[a];
                if (crossingCount[a] > 0) approach.crossingAnchor = crossingSum[a] / crossingCount[a];
                approaches[a] = approach;
                any |= approach.movements != SignalMovements.None;
            }
            return any;
        }

        private static FixedList128Bytes<float2> Outwards(List<SignalApproach> approaches)
        {
            var outwards = new FixedList128Bytes<float2>();
            for (int i = 0; i < approaches.Count && outwards.Length < outwards.Capacity; i++) outwards.Add(approaches[i].outward);
            return outwards;
        }

        /// <summary>Where the bus lanes that lead into the junction end, as
        /// TrafficLightProgramSystem collects them.</summary>
        private static FixedList512Bytes<PathNode> BusLanes(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            var busLanes = new FixedList512Bytes<PathNode>();
            for (int a = 0; a < approaches.Count; a++)
            {
                Entity edge = approaches[a].edge;
                if (!em.HasBuffer<SubLane>(edge)) continue;
                float delta = em.GetComponentData<Edge>(edge).m_End == node ? 1f : 0f;
                var edgeLanes = em.GetBuffer<SubLane>(edge, isReadOnly: true);
                for (int l = 0; l < edgeLanes.Length && busLanes.Length < busLanes.Capacity; l++)
                {
                    Entity lane = edgeLanes[l].m_SubLane;
                    if (!em.HasComponent<CarLane>(lane) || (em.GetComponentData<CarLane>(lane).m_Flags & CarLaneFlags.PublicOnly) == 0) continue;
                    if (!em.HasComponent<EdgeLane>(lane) || em.GetComponentData<EdgeLane>(lane).m_EdgeDelta.y != delta) continue;
                    busLanes.Add(em.GetComponentData<Lane>(lane).m_EndNode);
                }
            }
            return busLanes;
        }

        private static int IndexOf(List<SignalApproach> approaches, int edgeIndex)
        {
            for (int i = 0; i < approaches.Count; i++)
            {
                if (approaches[i].edge.Index == edgeIndex) return i;
            }
            return -1;
        }

        /// <summary>The road and way through the junction a signalled lane belongs to and whose
        /// light it goes by, the same matching TrafficLightProgramSystem uses (SignalGeometry). A
        /// master lane goes by the lights of the lanes in its group, which are classified
        /// themselves: it names no vehicles. The lanes of trains and metros belong to no light
        /// of the program.</summary>
        private static bool Classify(EntityManager em, List<SignalApproach> approaches, in FixedList128Bytes<float2> outwards, in TrainTracks tracks, float3 nodePosition,
            in FixedList512Bytes<PathNode> busLanes, Entity lane, out int approach, out SignalVehicles vehicles, out SignalMovements movement, out int target)
        {
            approach = -1;
            vehicles = SignalVehicles.None;
            movement = SignalMovements.None;
            target = -1;
            if (!em.HasComponent<LaneSignal>(lane) || em.HasComponent<Deleted>(lane) || !em.HasComponent<Curve>(lane)) return false;
            Bezier4x3 curve = em.GetComponentData<Curve>(lane).m_Bezier;
            if (em.HasComponent<PedestrianLane>(lane))
            {
                bool crosswalk = (em.GetComponentData<PedestrianLane>(lane).m_Flags & PedestrianLaneFlags.Crosswalk) != 0;
                approach = tracks.CrossingRoad(crosswalk, em.GetComponentData<LaneSignal>(lane).m_GroupMask, nodePosition, curve, outwards);
                movement = SignalMovements.Pedestrian;
                // The bits of a crossing are with those of the cars.
                vehicles = SignalVehicles.Cars;
                return approach >= 0;
            }
            if (!em.HasComponent<Lane>(lane) || (tracks.Any && IsTrainLane(em, lane))) return false;
            var path = em.GetComponentData<Lane>(lane);
            approach = IndexOf(approaches, path.m_StartNode.GetOwnerIndex());
            if (approach < 0) return false;
            target = IndexOf(approaches, path.m_EndNode.GetOwnerIndex());
            movement = em.HasComponent<CarLane>(lane)
                ? SignalGeometry.MovementOf(em.GetComponentData<CarLane>(lane).m_Flags)
                : SignalGeometry.MovementOf(curve);
            if (!em.HasComponent<MasterLane>(lane)) vehicles = SignalGeometry.VehiclesOf(em.HasComponent<CarLane>(lane), path.m_StartNode, busLanes);
            return true;
        }

        // ---- Lights ----

        /// <summary>A road's lights in a step as stored: with PedestrianAuto the crossing is
        /// still to be worked out (<see cref="ShownLights"/>).</summary>
        private static RoadLights GetLights(EntityManager em, Entity node, byte step, Entity edge)
        {
            if (!em.HasBuffer<TrafficLightStepLight>(node)) return default;
            var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].step == step && lights[i].edge == edge) return lights[i].lights;
            }
            return default;
        }

        private static void SetLights(EntityManager em, Entity node, byte step, Entity edge, RoadLights roadLights)
        {
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].step != step || lights[i].edge != edge) continue;
                // Kept when nothing is green: a road without any entry is a new one to
                // FollowOnAddedRoads.
                lights[i] = new TrafficLightStepLight { edge = edge, step = step, lights = roadLights };
                return;
            }
            if (roadLights.green.Of(SignalVehicles.All) != SignalMovements.None || roadLights.own != SignalVehicles.None)
                lights.Add(new TrafficLightStepLight { edge = edge, step = step, lights = roadLights });
        }

        /// <summary>What each road shows in each step, by step and then in the order of
        /// <paramref name="approaches"/>, with the crossings that follow the vehicle lights
        /// worked out as in TrafficLightProgramSystem (<see cref="CrossingLights"/>); those
        /// keep their PedestrianAuto bit. Only the lights the road has; ways only buses or trams
        /// can go are with the car lights while they have none of their own.</summary>
        public static RoadLights[][] ShownLights(EntityManager em, Entity node, List<SignalApproach> approaches, bool leftHandTraffic)
        {
            var stored = new FixedList128Bytes<RoadLights>[StepCount(em, node)];
            for (int step = 0; step < stored.Length; step++)
            {
                for (int a = 0; a < approaches.Count; a++) stored[step].Add(default);
            }
            if (em.HasBuffer<TrafficLightStepLight>(node))
            {
                var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
                for (int i = 0; i < lights.Length; i++)
                {
                    int a = IndexOf(approaches, lights[i].edge.Index);
                    if (a >= 0 && lights[i].step < stored.Length) stored[lights[i].step][a] |= lights[i].lights;
                }
            }

            var crossings = new CrossingLights(approaches.Count);
            for (int a = 0; a < approaches.Count; a++)
            {
                for (int kind = 1; kind <= (int)SignalVehicles.Trams; kind <<= 1)
                {
                    var vehicles = (SignalVehicles)kind;
                    for (int bit = 1; bit <= (int)SignalMovements.UTurn; bit <<= 1)
                    {
                        var movement = (SignalMovements)bit;
                        if ((approaches[a].ways.Of(vehicles) & movement) != 0) crossings.AddWay(a, vehicles, movement, approaches[a].TargetsOf(vehicles, movement), leftHandTraffic);
                    }
                }
            }
            if (HasProgram(em, node) && Get(em, node).kind == TrafficLightProgramKind.Timed)
            {
                for (int step = 0; step < stored.Length; step++) crossings.AddStep(stored[step]);
            }

            var shown = new RoadLights[stored.Length][];
            for (int step = 0; step < stored.Length; step++)
            {
                crossings.Resolve(ref stored[step]);
                shown[step] = new RoadLights[approaches.Count];
                for (int a = 0; a < approaches.Count; a++) shown[step][a] = stored[step][a].LimitedTo(approaches[a].ways);
            }
            return shown;
        }

        /// <summary>Switches one light of one step: <paramref name="vehicles"/> is the kind whose
        /// light it is, Cars also for a crossing. When that step is the one on show, the
        /// change goes through the game's amber and all-red like a step change.
        /// PedestrianAuto switches the road's crossing between following the vehicle lights and
        /// by hand. As in Traffic Manager: President Edition, a crossing taken by hand, with
        /// that switch or by a click on its light, first keeps what it shows.</summary>
        public static void ToggleLight(EntityManager em, Entity node, byte step, Entity edge, SignalVehicles vehicles, SignalMovements movement, bool leftHandTraffic)
        {
            if (!HasProgram(em, node)) return;
            RoadLights lights = GetLights(em, node, step, edge);
            if (vehicles != SignalVehicles.Cars)
            {
                LeaveShownStep(em, LeaderOf(em, node), step);
                lights.green.Set(vehicles, lights.green.Of(vehicles) ^ movement);
                SetLights(em, node, step, edge, lights);
                log.Debug($"traffic light program: node {node.Index} step {step} edge {edge.Index} {vehicles} now {lights.green.Of(vehicles)}");
                return;
            }
            SignalMovements green = lights.green.cars;
            if ((green & SignalMovements.PedestrianAuto) != 0 && (movement & (SignalMovements.Pedestrian | SignalMovements.PedestrianAuto)) != 0)
            {
                var approaches = new List<SignalApproach>();
                if (!CollectApproaches(em, node, approaches)) return;
                int a = IndexOf(approaches, edge.Index);
                if (a < 0) return;
                green = (green & SignalMovements.Vehicles) | (ShownLights(em, node, approaches, leftHandTraffic)[step][a].green.cars & SignalMovements.Pedestrian);
            }
            else
            {
                LeaveShownStep(em, LeaderOf(em, node), step);
                green = movement == SignalMovements.PedestrianAuto ? FollowingVehicles(green) : green ^ movement;
            }
            lights.green.cars = green;
            SetLights(em, node, step, edge, lights);
            log.Debug($"traffic light program: node {node.Index} step {step} edge {edge.Index} now {green}");
        }

        private static SignalMovements FollowingVehicles(SignalMovements green)
            => (green & SignalMovements.Vehicles) | SignalMovements.PedestrianAuto;

        /// <summary>Has every crossing of the junction follow the vehicle lights, in every
        /// step; also one that is added to a road later.</summary>
        public static void SetCrossingsAuto(EntityManager em, Entity node)
        {
            var approaches = new List<SignalApproach>();
            if (!HasProgram(em, node) || !CollectApproaches(em, node, approaches)) return;
            Entity leader = LeaderOf(em, node);
            LeaveShownStep(em, leader, Get(em, leader).step);
            int count = StepCount(em, node);
            for (int step = 0; step < count; step++)
            {
                for (int a = 0; a < approaches.Count; a++)
                {
                    var lights = GetLights(em, node, (byte)step, approaches[a].edge);
                    lights.green.cars = FollowingVehicles(lights.green.cars);
                    SetLights(em, node, (byte)step, approaches[a].edge, lights);
                }
            }
            log.Debug($"traffic light program: node {node.Index} crossings follow the vehicle lights");
        }

        /// <summary>Whether every crossing of the junction follows the vehicle lights in every
        /// step. False without a crossing.</summary>
        public static bool AreCrossingsAuto(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            bool any = false;
            int count = StepCount(em, node);
            for (int a = 0; a < approaches.Count; a++)
            {
                if ((approaches[a].movements & SignalMovements.Pedestrian) == 0) continue;
                any = true;
                for (int step = 0; step < count; step++)
                {
                    if ((GetLights(em, node, (byte)step, approaches[a].edge).green.cars & SignalMovements.PedestrianAuto) == 0) return false;
                }
            }
            return any;
        }

        /// <summary>A road whose crossing follows the vehicle lights, everything else red.</summary>
        private static RoadLights AutoCrossing()
        {
            var lights = new RoadLights();
            lights.green.cars = SignalMovements.PedestrianAuto;
            return lights;
        }

        /// <summary>For a new program: every crossing follows the vehicle lights in the steps
        /// from 0 to <paramref name="count"/>. Stored for every road, as in the presets, so
        /// that a crossing added to one later follows them too.</summary>
        private static void AddAutoCrossings(List<SignalApproach> approaches, int count, List<TrafficLightStepLight> lights)
        {
            for (int step = 0; step < count; step++)
            {
                for (int a = 0; a < approaches.Count; a++)
                {
                    lights.Add(new TrafficLightStepLight { edge = approaches[a].edge, step = (byte)step, lights = AutoCrossing() });
                }
            }
        }

        /// <summary>After roads were added to the junction: where its program has crossings
        /// that follow the vehicle lights, those of <paramref name="roads"/> it has no lights
        /// for follow them too. A program from before there were such crossings stays as it
        /// is.</summary>
        public static void FollowOnAddedRoads(EntityManager em, Entity node, HashSet<Entity> roads)
        {
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            var known = new HashSet<Entity>();
            bool follows = false;
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].step == TrafficLightProgram.kSnapshotStep) continue;
                known.Add(lights[i].edge);
                follows |= (lights[i].lights.green.cars & SignalMovements.PedestrianAuto) != 0;
            }
            if (!follows) return;
            int count = StepCount(em, node);
            foreach (Entity road in roads)
            {
                if (known.Contains(road)) continue;
                for (int step = 0; step < count; step++)
                    lights.Add(new TrafficLightStepLight { edge = road, step = (byte)step, lights = AutoCrossing() });
            }
        }

        /// <summary>After a road changed which vehicles drive into the junction from it
        /// (<paramref name="before"/> and <paramref name="after"/>): takes the vehicle lights nobody
        /// goes by any more away, in every step. Buses and trams keep lights of their own only where
        /// they drove in before too; the car lights stay while any kind that drives in now goes by
        /// them, and the crossing stays. True when a step lost any.</summary>
        public static bool KeepVehicleLights(EntityManager em, Entity node, Entity road, SignalVehicles before, SignalVehicles after)
        {
            SignalVehicles kept = before & after;
            bool lost = false;
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].edge != road) continue;
                var entry = lights[i];
                var was = entry.lights.green;
                entry.lights.green.Set(SignalVehicles.Transit & ~kept, SignalMovements.None);
                entry.lights.own &= kept;
                if ((entry.lights.OnCarLights & after) == 0) entry.lights.green.cars &= ~SignalMovements.Vehicles;
                lights[i] = entry;
                if (entry.step == TrafficLightProgram.kSnapshotStep) continue;
                var now = entry.lights.green;
                lost |= was.cars != now.cars || was.buses != now.buses || was.trams != now.trams;
            }
            return lost;
        }

        /// <summary>Whether one of these kinds of vehicles has a green light from the road in some
        /// step.</summary>
        public static bool HasGreen(EntityManager em, Entity node, Entity road, SignalVehicles vehicles)
        {
            var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].edge == road && lights[i].step != TrafficLightProgram.kSnapshotStep
                    && (lights[i].lights.GreenFor(vehicles) & SignalMovements.Vehicles) != 0) return true;
            }
            return false;
        }

        /// <summary>Before the lights of a step change: when it is the one on show, the group
        /// goes from its present lights to the new ones through amber and all red.</summary>
        private static void LeaveShownStep(EntityManager em, Entity leader, byte step)
        {
            var program = Get(em, leader);
            if (!IsActive(program) || program.phase != TrafficLightPhase.Green || program.step != step || step == TrafficLightProgram.kSnapshotStep) return;
            TakeOver(em, leader, ref program, step);
            em.SetComponentData(leader, program);
        }

        /// <summary>Records what the junction's signals show now as the snapshot step, so a
        /// program that takes over leaves the game's green through amber.</summary>
        private static void SnapshotSignals(EntityManager em, Entity node)
        {
            var approaches = new List<SignalApproach>();
            if (!CollectApproaches(em, node, approaches)) return;
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = lights.Length - 1; i >= 0; i--)
            {
                if (lights[i].step == TrafficLightProgram.kSnapshotStep) lights.RemoveAt(i);
            }
            var shown = ReadSignals(em, node, approaches);
            lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int a = 0; a < approaches.Count; a++)
            {
                if (shown[a].AnyGreen)
                    lights.Add(new TrafficLightStepLight { edge = approaches[a].edge, step = TrafficLightProgram.kSnapshotStep, lights = shown[a] });
            }
        }

        /// <summary>Per approach, the ways that have a green signal now, for buses and trams as
        /// lights of their own wherever they have lanes of their own. Lanes in one of the game's
        /// signal groups <paramref name="asGreen"/> (bits) count as green.</summary>
        private static RoadLights[] ReadSignals(EntityManager em, Entity node, List<SignalApproach> approaches, int asGreen = 0)
        {
            var shown = new RoadLights[approaches.Count];
            for (int a = 0; a < approaches.Count; a++) shown[a].own = approaches[a].ways.Kinds & SignalVehicles.Transit;
            var outwards = Outwards(approaches);
            var tracks = TracksAt(em, node, approaches);
            var busLanes = BusLanes(em, node, approaches);
            float3 nodePosition = em.GetComponentData<Node>(node).m_Position;
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!Classify(em, approaches, outwards, tracks, nodePosition, busLanes, lane, out int a, out SignalVehicles vehicles, out SignalMovements movement, out _)) continue;
                var signal = em.GetComponentData<LaneSignal>(lane);
                if (signal.m_Signal == LaneSignalType.Go || (signal.m_GroupMask & asGreen) != 0) shown[a].green.Add(vehicles, movement);
            }
            return shown;
        }

        /// <summary>Starts the change-over from what the junctions show now to
        /// <paramref name="target"/>, for a timeline that was not deciding the signals.</summary>
        private static void TakeOver(EntityManager em, Entity leader, ref TrafficLightProgram program, byte target)
        {
            var members = new List<Entity>();
            CollectGroup(em, leader, members);
            for (int i = 0; i < members.Count; i++) SnapshotSignals(em, members[i]);
            program.step = TrafficLightProgram.kSnapshotStep;
            program.nextStep = target;
            program.phase = TrafficLightPhase.Amber;
            program.frames = 0;
        }

        // ---- Creating and removing ----

        private static void AddProgram(EntityManager em, Entity node, TrafficLightProgram program, List<TrafficLightStep> steps, List<TrafficLightStepLight> lights)
        {
            var approaches = new List<SignalApproach>();
            CollectApproaches(em, node, approaches);
            program.approachCount = (byte)math.min(255, approaches.Count);
            bool replaces = em.HasComponent<TrafficLightProgram>(node);
            if (replaces)
            {
                // A train that is passing keeps the junction closed for the new program too.
                var old = Get(em, node);
                program.trainPhase = old.trainPhase;
                program.trainFrames = old.trainFrames;
                em.SetComponentData(node, program);
            }
            else em.AddComponentData(node, program);
            var stepBuffer = em.HasBuffer<TrafficLightStep>(node) ? em.GetBuffer<TrafficLightStep>(node) : em.AddBuffer<TrafficLightStep>(node);
            stepBuffer.Clear();
            for (int i = 0; i < steps.Count; i++) stepBuffer.Add(steps[i]);
            var lightBuffer = em.HasBuffer<TrafficLightStepLight>(node) ? em.GetBuffer<TrafficLightStepLight>(node) : em.AddBuffer<TrafficLightStepLight>(node);
            lightBuffer.Clear();
            for (int i = 0; i < lights.Count; i++) lightBuffer.Add(lights[i]);
            if (!replaces) RebuildLevelCrossing(em, node);
        }

        /// <summary>Manual Traffic Lights: one step with the vehicle lights the junction shows
        /// now, or would without the train that is passing; its crossings follow them.</summary>
        public static bool CreateManual(EntityManager em, Entity node)
        {
            if (!CanHaveProgram(em, node) || HasProgram(em, node)) return false;
            var approaches = new List<SignalApproach>();
            if (!CollectApproaches(em, node, approaches)) return false;
            var shown = ReadSignals(em, node, approaches, GroupAfterTrain(em, node));
            var lights = new List<TrafficLightStepLight>();
            for (int a = 0; a < approaches.Count; a++)
            {
                var roadLights = new RoadLights();
                roadLights.green.cars = FollowingVehicles(shown[a].GreenFor(SignalVehicles.All));
                lights.Add(new TrafficLightStepLight { edge = approaches[a].edge, step = 0, lights = roadLights });
            }
            var steps = new List<TrafficLightStep> { NewStep(kDefaultMin, kDefaultMax) };
            AddProgram(em, node, new TrafficLightProgram { kind = TrafficLightProgramKind.Manual }, steps, lights);
            // A crossing that changes leaves its green through the game's change-over.
            var program = Get(em, node);
            TakeOver(em, node, ref program, 0);
            em.SetComponentData(node, program);
            log.Debug($"traffic light program: node {node.Index} manual control");
            return true;
        }

        /// <summary>Turns a manual setting into a timed program with that one step, stopped.</summary>
        public static bool ConvertToTimed(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node) || Get(em, node).kind != TrafficLightProgramKind.Manual) return false;
            // The rule for crossings that are never green (CrossingLights) starts to count: one
            // that changes does so through the change-over.
            LeaveShownStep(em, node, 0);
            var program = Get(em, node);
            program.kind = TrafficLightProgramKind.Timed;
            program.flags = TrafficLightProgramFlags.Hold;
            em.SetComponentData(node, program);
            return true;
        }

        /// <summary>Gives the junction a new timed program from a preset, stopped. Buses and
        /// trams keep the lights of their own they had there, set by the preset like the car
        /// lights. Refused for a junction in a group.</summary>
        public static bool CreateTimed(EntityManager em, Entity node, TrafficLightPreset preset, bool leftHandTraffic)
        {
            if (!CanHaveProgram(em, node) || InGroup(em, node)) return false;
            var approaches = new List<SignalApproach>();
            if (!CollectApproaches(em, node, approaches)) return false;
            var steps = new List<TrafficLightStep>();
            var lights = new List<TrafficLightStepLight>();
            var own = OwnLights(em, node, approaches);
            switch (preset)
            {
                case TrafficLightPreset.Split: BuildSplit(approaches, own, steps, lights); break;
                case TrafficLightPreset.Opposite: BuildOpposite(approaches, own, leftHandTraffic, steps, lights); break;
            }
            while (steps.Count < 2) AddPresetStep(approaches, own, new SignalMovements[approaches.Count], kDefaultMin, kDefaultMax, steps, lights);
            // Held on its first step while the timed tool has it; what was on show before,
            // the game's cycle or a manual setting, is left through amber.
            AddProgram(em, node, new TrafficLightProgram { kind = TrafficLightProgramKind.Timed, flags = TrafficLightProgramFlags.Hold }, steps, lights);
            var program = Get(em, node);
            TakeOver(em, node, ref program, 0);
            em.SetComponentData(node, program);
            log.Debug($"traffic light program: node {node.Index} timed from {preset}, {steps.Count} steps");
            return true;
        }

        /// <summary>Takes the junction's program away and gives it back to the game's cycle.
        /// A leader hands its group to the next member. <paramref name="reason"/>: for the log,
        /// when the junction is just being rebuilt and lost the program by that.</summary>
        public static bool Remove(EntityManager em, Entity node, string reason = null)
        {
            if (!HasProgram(em, node)) return false;
            LeaveGroup(em, node);
            em.RemoveComponent<TrafficLightProgram>(node);
            if (em.HasBuffer<TrafficLightStep>(node)) em.RemoveComponent<TrafficLightStep>(node);
            if (em.HasBuffer<TrafficLightStepLight>(node)) em.RemoveComponent<TrafficLightStepLight>(node);
            if (reason != null) log.Info($"traffic light program removed from node {node.Index}: {reason}");
            else
            {
                RebuildLevelCrossing(em, node);
                log.Debug($"traffic light program: node {node.Index} back to the game's cycle");
            }
            return true;
        }

        /// <summary>Gives <paramref name="to"/> the program of <paramref name="from"/>, whose roads
        /// go there (Edit Network, Join nodes): the steps, the lights of the roads in
        /// <paramref name="roads"/> under their new names, and the place in a group. The lights of
        /// other roads go. The roads <paramref name="to"/> has already count as added
        /// (TrafficLightProgramValidationSystem). Called before the game builds the junction, which
        /// then keeps its lights (TrafficLightUtils.KeepLights).</summary>
        public static void Move(EntityManager em, Entity from, Entity to, Dictionary<Entity, Entity> roads)
        {
            var program = Get(em, from);
            var lights = new List<TrafficLightStepLight>();
            var known = new HashSet<Entity>();
            var gone = new HashSet<Entity>();
            var source = em.GetBuffer<TrafficLightStepLight>(from, isReadOnly: true);
            for (int i = 0; i < source.Length; i++)
            {
                var light = source[i];
                if (!roads.TryGetValue(light.edge, out Entity road))
                {
                    if (light.step != TrafficLightProgram.kSnapshotStep) gone.Add(light.edge);
                    continue;
                }
                light.edge = road;
                known.Add(road);
                lights.Add(light);
            }
            var members = new List<Entity>();
            if (program.leader == Entity.Null) CollectGroup(em, from, members);
            AddProgram(em, to, program, StepsOf(em, from), lights);
            program.approachCount = (byte)math.min(255, known.Count);
            em.SetComponentData(to, program);

            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] == from) continue;
                var member = Get(em, members[i]);
                member.leader = to;
                em.SetComponentData(members[i], member);
            }
            em.RemoveComponent<TrafficLightProgram>(from);
            em.RemoveComponent<TrafficLightStep>(from);
            em.RemoveComponent<TrafficLightStepLight>(from);
            DroppedSettings.Add(DroppedKind.TrafficLightRoad, gone.Count);
            log.Info($"traffic light program moved from node {from.Index} to node {to.Index}: {known.Count} road(s)");
        }

        // ---- Run controls ----

        /// <summary>Running (saved) and Test (while the panel is open) let the timeline
        /// advance; Hold shows <paramref name="holdStep"/> and stands still.</summary>
        public static void SetRun(EntityManager em, Entity node, TrafficLightProgramFlags flag, bool on, byte holdStep = 0)
        {
            if (!HasProgram(em, node)) return;
            Entity leader = LeaderOf(em, node);
            var program = Get(em, leader);
            if (program.kind != TrafficLightProgramKind.Timed) return;
            bool wasActive = IsActive(program);
            program.flags = on ? program.flags | flag : program.flags & ~flag;
            if (flag == TrafficLightProgramFlags.Running && on) program.flags &= ~TrafficLightProgramFlags.Test;
            // A running timeline is not held on one step.
            if (flag != TrafficLightProgramFlags.Hold && on) program.flags &= ~TrafficLightProgramFlags.Hold;
            if (!wasActive && IsActive(program))
            {
                byte target = flag == TrafficLightProgramFlags.Hold ? holdStep : (program.step < StepCount(em, leader) ? program.step : (byte)0);
                TakeOver(em, leader, ref program, target);
            }
            em.SetComponentData(leader, program);
        }

        /// <summary>While the timed tool holds the junction, shows another step.</summary>
        public static void ShowStep(EntityManager em, Entity node, byte step)
        {
            if (!HasProgram(em, node)) return;
            Entity leader = LeaderOf(em, node);
            var program = Get(em, leader);
            if (program.kind != TrafficLightProgramKind.Timed) return;
            if ((program.flags & (TrafficLightProgramFlags.Running | TrafficLightProgramFlags.Test)) != 0) return;
            if ((program.flags & TrafficLightProgramFlags.Hold) == 0)
            {
                SetRun(em, node, TrafficLightProgramFlags.Hold, true, step);
                return;
            }
            if (program.phase == TrafficLightPhase.Green)
            {
                if (program.step == step) return;
                program.nextStep = step;
                program.phase = TrafficLightPhase.Amber;
                program.frames = 0;
            }
            else program.nextStep = step;
            em.SetComponentData(leader, program);
        }

        public static void Skip(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node)) return;
            Entity leader = LeaderOf(em, node);
            var program = Get(em, leader);
            if ((program.flags & (TrafficLightProgramFlags.Running | TrafficLightProgramFlags.Test)) == 0) return;
            program.flags |= TrafficLightProgramFlags.Skip;
            em.SetComponentData(leader, program);
        }

        /// <summary>Ends Test and Hold, which last only while the timed tool has the junction.</summary>
        public static void Release(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node)) return;
            Entity leader = LeaderOf(em, node);
            var program = Get(em, leader);
            program.flags &= ~(TrafficLightProgramFlags.Test | TrafficLightProgramFlags.Hold | TrafficLightProgramFlags.Skip);
            em.SetComponentData(leader, program);
        }

        // ---- Steps ----

        public static int StepCount(EntityManager em, Entity node)
            => em.HasBuffer<TrafficLightStep>(node) ? em.GetBuffer<TrafficLightStep>(node, isReadOnly: true).Length : 0;

        private static TrafficLightStep NewStep(ushort min, ushort max)
            => new TrafficLightStep { minSeconds = min, maxSeconds = max, change = TrafficLightStepChange.MoreWaiting, sensitivity = StepChange.kDefaultSensitivity };

        /// <summary>Inserts a step at one junction, every vehicle light red. Its crossings are
        /// automatic or by hand (then red), and buses and trams have lights of their own, as in
        /// the step before it, or after it at the start.</summary>
        private static void InsertRedStep(EntityManager em, Entity node, int index, TrafficLightStep step)
        {
            var steps = em.GetBuffer<TrafficLightStep>(node);
            index = math.min(index, steps.Length);
            steps.Insert(index, step);
            Renumber(em, node, s => s >= index ? s + 1 : s);
            int model = index > 0 ? index - 1 : index + 1;
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            int count = lights.Length;
            for (int i = 0; i < count; i++)
            {
                var light = lights[i];
                if (light.step != model) continue;
                var red = new RoadLights { own = light.lights.own };
                red.green.cars = light.lights.green.cars & SignalMovements.PedestrianAuto;
                if (red.green.cars != SignalMovements.None || red.own != SignalVehicles.None)
                    lights.Add(new TrafficLightStepLight { edge = light.edge, step = (byte)index, lights = red });
            }
        }

        /// <summary>Inserts a step with every vehicle light red after <paramref name="after"/>
        /// (-1: at the start), at every junction of the group. Returns the new step's index, or
        /// -1.</summary>
        public static int AddStep(EntityManager em, Entity node, int after, bool scramble = false)
        {
            if (!HasProgram(em, node)) return -1;
            Entity leader = LeaderOf(em, node);
            int count = StepCount(em, leader);
            if (count >= TrafficLightProgram.kMaxSteps) return -1;
            int index = math.clamp(after + 1, 0, count);
            var members = new List<Entity>();
            CollectGroup(em, leader, members);
            var approaches = new List<SignalApproach>();
            for (int m = 0; m < members.Count; m++)
            {
                Entity member = members[m];
                InsertRedStep(em, member, index, scramble ? NewStep(10, 15) : NewStep(kDefaultMin, kDefaultMax));
                if (!scramble || !CollectApproaches(em, member, approaches)) continue;
                for (int a = 0; a < approaches.Count; a++)
                {
                    if ((approaches[a].movements & SignalMovements.Pedestrian) == 0) continue;
                    var lights = GetLights(em, member, (byte)index, approaches[a].edge);
                    lights.green.cars = SignalMovements.Pedestrian;
                    SetLights(em, member, (byte)index, approaches[a].edge, lights);
                }
            }
            ShiftTimeline(em, leader, s => s >= index ? s + 1 : s);
            return index;
        }

        /// <summary>Removes a step at every junction of the group; the last one stays. A
        /// timeline that decides the signals and stood on that step, or was changing to it,
        /// changes over to the next step.</summary>
        public static bool RemoveStep(EntityManager em, Entity node, int index)
        {
            if (!HasProgram(em, node)) return false;
            Entity leader = LeaderOf(em, node);
            int count = StepCount(em, leader);
            if (count <= 1 || index < 0 || index >= count) return false;
            var members = new List<Entity>();
            CollectGroup(em, leader, members);
            for (int m = 0; m < members.Count; m++)
            {
                var steps = em.GetBuffer<TrafficLightStep>(members[m]);
                if (index < steps.Length) steps.RemoveAt(index);
                var lights = em.GetBuffer<TrafficLightStepLight>(members[m]);
                for (int i = lights.Length - 1; i >= 0; i--)
                {
                    if (lights[i].step == index) lights.RemoveAt(i);
                }
                Renumber(em, members[m], s => s > index ? s - 1 : s);
            }
            var program = Get(em, leader);
            if (program.step == index || program.nextStep == index)
            {
                if (IsActive(program))
                {
                    // The step was on show, or a change-over led to it. The junctions leave
                    // what they show now through amber and all red, like any step change,
                    // for the step that came after it (its number after the removal).
                    TakeOver(em, leader, ref program, (byte)(index % (count - 1)));
                }
                else
                {
                    program.step = (byte)math.min(index, count - 2);
                    program.nextStep = program.step;
                    program.phase = TrafficLightPhase.Green;
                    program.frames = 0;
                }
                em.SetComponentData(leader, program);
            }
            ShiftTimeline(em, leader, s => s > index ? s - 1 : s);
            return true;
        }

        /// <summary>Swaps a step with its neighbour (<paramref name="direction"/> -1 or +1).</summary>
        public static bool MoveStep(EntityManager em, Entity node, int index, int direction)
        {
            if (!HasProgram(em, node)) return false;
            Entity leader = LeaderOf(em, node);
            int count = StepCount(em, leader);
            int other = index + direction;
            if (index < 0 || index >= count || other < 0 || other >= count) return false;
            var members = new List<Entity>();
            CollectGroup(em, leader, members);
            for (int m = 0; m < members.Count; m++)
            {
                var steps = em.GetBuffer<TrafficLightStep>(members[m]);
                if (index < steps.Length && other < steps.Length)
                {
                    var swap = steps[index];
                    steps[index] = steps[other];
                    steps[other] = swap;
                }
                Renumber(em, members[m], s => s == index ? other : (s == other ? index : s));
            }
            ShiftTimeline(em, leader, s => s == index ? other : (s == other ? index : s));
            return true;
        }

        public static void RenameStep(EntityManager em, Entity node, int index, string name)
        {
            var fixedName = new FixedString32Bytes();
            if (!string.IsNullOrEmpty(name))
            {
                // Cut by characters until it fits: FixedString32Bytes holds 29 bytes of UTF-8.
                string trimmed = name.Trim();
                while (trimmed.Length > 0 && System.Text.Encoding.UTF8.GetByteCount(trimmed) > FixedString32Bytes.UTF8MaxLengthInBytes)
                    trimmed = trimmed.Substring(0, trimmed.Length - 1);
                if (trimmed.Length > 0) fixedName = new FixedString32Bytes(trimmed);
            }
            EditSteps(em, node, index, (ref TrafficLightStep step) => step.name = fixedName);
        }

        public static void SetStepTimes(EntityManager em, Entity node, int index, int minSeconds, int maxSeconds)
        {
            ushort min = (ushort)math.clamp(minSeconds, 1, kMaxSeconds);
            ushort max = (ushort)math.clamp(maxSeconds, min, kMaxSeconds);
            EditSteps(em, node, index, (ref TrafficLightStep step) =>
            {
                step.minSeconds = min;
                step.maxSeconds = max;
            });
        }

        /// <summary>What ends the step between its minimum and its maximum.</summary>
        public static void SetStepChange(EntityManager em, Entity node, int index, TrafficLightStepChange change)
            => EditSteps(em, node, index, (ref TrafficLightStep step) => step.change = change);

        public static void SetStepSensitivity(EntityManager em, Entity node, int index, float sensitivity)
        {
            float snapped = StepChange.SnapSensitivity(sensitivity);
            EditSteps(em, node, index, (ref TrafficLightStep step) => step.sensitivity = snapped);
        }

        private delegate void StepEdit(ref TrafficLightStep step);

        private static void EditSteps(EntityManager em, Entity node, int index, StepEdit edit)
        {
            if (!HasProgram(em, node)) return;
            var members = new List<Entity>();
            CollectGroup(em, LeaderOf(em, node), members);
            for (int m = 0; m < members.Count; m++)
            {
                var steps = em.GetBuffer<TrafficLightStep>(members[m]);
                if (index < 0 || index >= steps.Length) continue;
                var step = steps[index];
                edit(ref step);
                steps[index] = step;
            }
        }

        private static void Renumber(EntityManager em, Entity node, System.Func<int, int> map)
        {
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = 0; i < lights.Length; i++)
            {
                var light = lights[i];
                if (light.step == TrafficLightProgram.kSnapshotStep) continue;
                light.step = (byte)map(light.step);
                lights[i] = light;
            }
        }

        private static void ShiftTimeline(EntityManager em, Entity leader, System.Func<int, int> map)
        {
            var program = Get(em, leader);
            if (program.step != TrafficLightProgram.kSnapshotStep) program.step = (byte)map(program.step);
            if (program.nextStep != TrafficLightProgram.kSnapshotStep) program.nextStep = (byte)map(program.nextStep);
            em.SetComponentData(leader, program);
        }

        // ---- Groups ----

        public static bool InGroup(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node)) return false;
            if (LeaderOf(em, node) != node) return true;
            var members = new List<Entity>();
            CollectGroup(em, node, members);
            return members.Count > 1;
        }

        /// <summary>Adds <paramref name="node"/> to the group led by <paramref name="anyMember"/>'s
        /// leader. A junction without a program joins with the group's steps, every vehicle
        /// light red. One with a timed program brings it along, and the whole group it is in
        /// (<see cref="Join"/>).</summary>
        public static GroupResult AddToGroup(EntityManager em, Entity anyMember, Entity node)
        {
            if (!HasProgram(em, anyMember) || node == anyMember || !CanHaveProgram(em, node)) return GroupResult.NotEligible;
            Entity leader = LeaderOf(em, anyMember);
            var leaderProgram = Get(em, leader);
            if (leaderProgram.kind != TrafficLightProgramKind.Timed) return GroupResult.Manual;
            if (HasProgram(em, node))
            {
                if (Get(em, node).kind != TrafficLightProgramKind.Timed) return GroupResult.Manual;
                Entity other = LeaderOf(em, node);
                if (other == leader) return GroupResult.SameGroup;
                Join(em, leader, other);
                return GroupResult.Joined;
            }
            var steps = StepsOf(em, leader);
            var lights = new List<TrafficLightStepLight>();
            var approaches = new List<SignalApproach>();
            if (CollectApproaches(em, node, approaches)) AddAutoCrossings(approaches, steps.Count, lights);
            AddProgram(em, node, new TrafficLightProgram { kind = TrafficLightProgramKind.Timed }, steps, lights);
            if (IsActive(leaderProgram)) SnapshotSignals(em, node);
            var program = Get(em, node);
            program.leader = leader;
            program.flags = TrafficLightProgramFlags.None;
            em.SetComponentData(node, program);
            log.Debug($"traffic light program: node {node.Index} joined the group of node {leader.Index}");
            return GroupResult.Ok;
        }

        private static List<TrafficLightStep> StepsOf(EntityManager em, Entity node)
        {
            var steps = new List<TrafficLightStep>();
            var buffer = em.GetBuffer<TrafficLightStep>(node, isReadOnly: true);
            for (int i = 0; i < buffer.Length; i++) steps.Add(buffer[i]);
            return steps;
        }

        /// <summary>Makes one group, led by <paramref name="leader"/>, of two; either can be a
        /// single junction. The steps are brought in line as in Traffic Manager: President
        /// Edition (TimedTrafficLights.Join): the side with fewer steps gets the missing ones
        /// from the other, every vehicle light red; the times and the sensitivity of each step
        /// become the mean over all junctions; its condition is the one set away from the
        /// default, or the default when the two differ; and the group is stopped.</summary>
        private static void Join(EntityManager em, Entity leader, Entity other)
        {
            var members = new List<Entity>();
            var others = new List<Entity>();
            CollectGroup(em, leader, members);
            CollectGroup(em, other, others);
            var steps = StepsOf(em, leader);
            var otherSteps = StepsOf(em, other);
            AddMissingSteps(em, members, steps.Count, otherSteps);
            AddMissingSteps(em, others, otherSteps.Count, steps);

            int count = math.max(steps.Count, otherSteps.Count);
            float ours = members.Count, theirs = others.Count, all = ours + theirs;
            var merged = new List<TrafficLightStep>();
            for (int i = 0; i < count; i++)
            {
                // A step one side lacked is the other's: the mean of the two is that step.
                var a = i < steps.Count ? steps[i] : otherSteps[i];
                var b = i < otherSteps.Count ? otherSteps[i] : steps[i];
                var step = a;
                if (step.name.Length == 0) step.name = b.name;
                step.minSeconds = (ushort)math.max(1, (int)((a.minSeconds * ours + b.minSeconds * theirs) / all));
                step.maxSeconds = (ushort)math.max((int)step.minSeconds, (int)((a.maxSeconds * ours + b.maxSeconds * theirs) / all));
                step.sensitivity = math.max(StepChange.kMinSensitivity, (a.sensitivity * ours + b.sensitivity * theirs) / all);
                if (a.change == TrafficLightStepChange.MoreWaiting) step.change = b.change;
                else if (b.change != TrafficLightStepChange.MoreWaiting && b.change != a.change) step.change = TrafficLightStepChange.MoreWaiting;
                merged.Add(step);
            }

            members.AddRange(others);
            for (int m = 0; m < members.Count; m++)
            {
                var buffer = em.GetBuffer<TrafficLightStep>(members[m]);
                buffer.Clear();
                for (int i = 0; i < merged.Count; i++) buffer.Add(merged[i]);
                var program = Get(em, members[m]);
                program.leader = members[m] == leader ? Entity.Null : leader;
                program.flags = TrafficLightProgramFlags.None;
                em.SetComponentData(members[m], program);
            }
            log.Debug($"traffic light program: the group of node {other.Index} ({others.Count}) joined that of node {leader.Index}, {merged.Count} steps, stopped");
        }

        private static void AddMissingSteps(EntityManager em, List<Entity> members, int count, List<TrafficLightStep> from)
        {
            for (int i = count; i < from.Count; i++)
            {
                for (int m = 0; m < members.Count; m++) InsertRedStep(em, members[m], i, from[i]);
            }
        }

        /// <summary>Takes the junction out of its group; it keeps its program, stopped. A
        /// leader hands the group and its timeline to the next member.</summary>
        public static void LeaveGroup(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node)) return;
            var program = Get(em, node);
            if (program.leader != Entity.Null)
            {
                program.leader = Entity.Null;
                program.flags = TrafficLightProgramFlags.None;
                em.SetComponentData(node, program);
                return;
            }
            var members = new List<Entity>();
            CollectGroup(em, node, members);
            if (members.Count < 2) return;
            Entity heir = members[1];
            var heirProgram = Get(em, heir);
            heirProgram.leader = Entity.Null;
            heirProgram.flags = program.flags;
            heirProgram.step = program.step;
            heirProgram.nextStep = program.nextStep;
            heirProgram.phase = program.phase;
            heirProgram.frames = program.frames;
            em.SetComponentData(heir, heirProgram);
            for (int i = 2; i < members.Count; i++)
            {
                var member = Get(em, members[i]);
                member.leader = heir;
                em.SetComponentData(members[i], member);
            }
            program.flags = TrafficLightProgramFlags.None;
            em.SetComponentData(node, program);
            log.Debug($"traffic light program: node {heir.Index} now leads the group of node {node.Index}");
        }

        // ---- Copy, paste, rotate ----

        public static TrafficLightClipboard Copy(EntityManager em, Entity node)
        {
            if (!HasProgram(em, node) || Get(em, node).kind != TrafficLightProgramKind.Timed) return null;
            var approaches = new List<SignalApproach>();
            if (!CollectApproaches(em, node, approaches)) return null;
            var clipboard = new TrafficLightClipboard { approaches = approaches.Count, rails = RailCount(approaches) };
            var steps = em.GetBuffer<TrafficLightStep>(node, isReadOnly: true);
            for (int i = 0; i < steps.Length; i++) clipboard.steps.Add(steps[i]);
            var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].step == TrafficLightProgram.kSnapshotStep) continue;
                int a = IndexOf(approaches, lights[i].edge.Index);
                if (a >= 0) clipboard.lights.Add((lights[i].step, a, lights[i].lights));
            }
            return clipboard;
        }

        public static bool CanPaste(EntityManager em, Entity node, TrafficLightClipboard clipboard)
        {
            return clipboard != null && !InGroup(em, node) && HasRoadsOf(em, node, clipboard);
        }

        /// <summary>Whether the junction can have a program and has as many roads, and as many
        /// train or metro tracks, as the copied one.</summary>
        private static bool HasRoadsOf(EntityManager em, Entity node, TrafficLightClipboard clipboard)
        {
            var approaches = new List<SignalApproach>();
            return CollectApproaches(em, node, approaches) && approaches.Count == clipboard.approaches && RailCount(approaches) == clipboard.rails;
        }

        /// <summary>Replaces the junction's program with the copied one, road by road in the
        /// same clockwise order, stopped.</summary>
        public static bool Paste(EntityManager em, Entity node, TrafficLightClipboard clipboard)
        {
            if (!CanPaste(em, node, clipboard)) return false;
            var approaches = new List<SignalApproach>();
            CollectApproaches(em, node, approaches);
            var lights = new List<TrafficLightStepLight>();
            for (int i = 0; i < clipboard.lights.Count; i++)
            {
                var (step, a, roadLights) = clipboard.lights[i];
                // Lights of their own for buses and trams only where they have lanes of their own.
                roadLights.own &= approaches[a].ways.Kinds;
                roadLights.green.cars &= approaches[a].movements | SignalMovements.Pedestrian | SignalMovements.PedestrianAuto;
                roadLights.green.buses &= approaches[a].ways.buses;
                roadLights.green.trams &= approaches[a].ways.trams;
                lights.Add(new TrafficLightStepLight { edge = approaches[a].edge, step = step, lights = roadLights });
            }
            AddProgram(em, node, new TrafficLightProgram { kind = TrafficLightProgramKind.Timed, flags = TrafficLightProgramFlags.Hold }, clipboard.steps, lights);
            var program = Get(em, node);
            TakeOver(em, node, ref program, 0);
            em.SetComponentData(node, program);
            log.Debug($"traffic light program: pasted to node {node.Index}");
            return true;
        }

        /// <summary>Puts a program from a file on the junction (Systems.City.LightProgramFileKind):
        /// pasted as a copy is, then by hand or timed, running or stopped, as it was. Unlike a
        /// copy it also goes on a junction in a group, which leaves the group first.</summary>
        public static bool PasteSaved(EntityManager em, Entity node, TrafficLightClipboard saved, TrafficLightProgramKind kind, bool running)
        {
            if (!HasRoadsOf(em, node, saved)) return false;
            LeaveGroup(em, node);
            if (!Paste(em, node, saved)) return false;
            if (kind == TrafficLightProgramKind.Manual)
            {
                var program = Get(em, node);
                program.kind = TrafficLightProgramKind.Manual;
                program.flags = TrafficLightProgramFlags.None;
                em.SetComponentData(node, program);
                return true;
            }
            Release(em, node);
            if (running) SetRun(em, node, TrafficLightProgramFlags.Running, true);
            return true;
        }

        /// <summary>Moves every road's lights to the next road clockwise
        /// (<paramref name="direction"/> +1) or anticlockwise (-1). Train and metro tracks are
        /// passed over and keep theirs.</summary>
        public static bool Rotate(EntityManager em, Entity node, int direction)
        {
            if (!HasProgram(em, node)) return false;
            var approaches = new List<SignalApproach>();
            if (!CollectApproaches(em, node, approaches)) return false;
            approaches.RemoveAll(approach => approach.rail);
            if (approaches.Count < 2) return false;
            int n = approaches.Count;
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = 0; i < lights.Length; i++)
            {
                var light = lights[i];
                if (light.step == TrafficLightProgram.kSnapshotStep) continue;
                int a = IndexOf(approaches, light.edge.Index);
                if (a < 0) continue;
                light.edge = approaches[((a + direction) % n + n) % n].edge;
                lights[i] = light;
            }
            log.Debug($"traffic light program: node {node.Index} rotated {direction}");
            return true;
        }

        // ---- Presets ----

        // The crossings follow the vehicle lights, as in every new program (AddAutoCrossings).
        private static void AddPresetStep(List<SignalApproach> approaches, SignalVehicles[] own, SignalMovements[] green, ushort min, ushort max,
            List<TrafficLightStep> steps, List<TrafficLightStepLight> lights)
        {
            byte index = (byte)steps.Count;
            if (index >= TrafficLightProgram.kMaxSteps) return;
            for (int a = 0; a < approaches.Count; a++)
            {
                var roadLights = new RoadLights { own = own[a] };
                roadLights.green.cars = FollowingVehicles(green[a] & approaches[a].movements);
                if (roadLights.Owns(SignalVehicles.Buses)) roadLights.green.buses = green[a] & approaches[a].ways.buses;
                if (roadLights.Owns(SignalVehicles.Trams)) roadLights.green.trams = green[a] & approaches[a].ways.trams;
                lights.Add(new TrafficLightStepLight { edge = approaches[a].edge, step = index, lights = roadLights });
            }
            steps.Add(NewStep(min, max));
        }

        private static void BuildSplit(List<SignalApproach> approaches, SignalVehicles[] own, List<TrafficLightStep> steps, List<TrafficLightStepLight> lights)
        {
            for (int a = 0; a < approaches.Count; a++)
            {
                if ((approaches[a].movements & SignalMovements.Vehicles) == 0) continue;
                var green = new SignalMovements[approaches.Count];
                green[a] = SignalMovements.Vehicles;
                AddPresetStep(approaches, own, green, kDefaultMin, kDefaultMax, steps, lights);
            }
        }

        private static void BuildOpposite(List<SignalApproach> approaches, SignalVehicles[] own, bool leftHandTraffic, List<TrafficLightStep> steps, List<TrafficLightStepLight> lights)
        {
            SignalMovements near = leftHandTraffic ? SignalMovements.Left : SignalMovements.Right;
            SignalMovements far = (leftHandTraffic ? SignalMovements.Right : SignalMovements.Left) | SignalMovements.UTurn;
            int n = approaches.Count;
            var partner = new int[n];
            for (int i = 0; i < n; i++) partner[i] = -1;
            // Most opposite pairs first.
            while (true)
            {
                int bestA = -1, bestB = -1;
                float bestDot = -0.7f;
                for (int a = 0; a < n; a++)
                {
                    if (partner[a] >= 0 || (approaches[a].movements & SignalMovements.Vehicles) == 0) continue;
                    for (int b = a + 1; b < n; b++)
                    {
                        if (partner[b] >= 0 || (approaches[b].movements & SignalMovements.Vehicles) == 0) continue;
                        float dot = math.dot(approaches[a].outward, approaches[b].outward);
                        if (dot < bestDot)
                        {
                            bestDot = dot;
                            bestA = a;
                            bestB = b;
                        }
                    }
                }
                if (bestA < 0) break;
                partner[bestA] = bestB;
                partner[bestB] = bestA;
            }
            for (int a = 0; a < n; a++)
            {
                if ((approaches[a].movements & SignalMovements.Vehicles) == 0) continue;
                int b = partner[a];
                if (b >= 0 && b < a) continue;
                var green = new SignalMovements[n];
                if (b < 0)
                {
                    green[a] = SignalMovements.Vehicles;
                    AddPresetStep(approaches, own, green, kDefaultMin, 25, steps, lights);
                    continue;
                }
                green[a] = SignalMovements.Ahead | near;
                green[b] = SignalMovements.Ahead | near;
                AddPresetStep(approaches, own, green, kDefaultMin, kDefaultMax, steps, lights);
                if (((approaches[a].movements | approaches[b].movements) & far) == 0) continue;
                var turns = new SignalMovements[n];
                turns[a] = far | near;
                turns[b] = far | near;
                AddPresetStep(approaches, own, turns, 5, 15, steps, lights);
            }
        }
    }
}
