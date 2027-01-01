using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Pathfind;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// "Reset stuck vehicles" on the City tools tab: one run per press.
    ///
    ///   1. Finds the jams. A jam is a loop of standing vehicles, each blocked by the next
    ///      (Blocker). That needs no mark of the game's, so it also works with despawn
    ///      switched off. A vehicle that does carry the game's stuck mark (PathFlags.Stuck)
    ///      without standing in a loop, or in the queue of one, is a jam of its own.
    ///   2. Watches them for <see cref="kWatchSeconds"/>: whatever moves is only slow traffic.
    ///   3. Sends one vehicle of each jam for a new route from where it is (PathFlags.Obsolete,
    ///      as RouteReplanSystem does) and lets the others look for their way afresh.
    ///   4. After the same time again, removes that vehicle where the jam still stands. One whose
    ///      route is still being worked out by then keeps its request and is not removed.
    ///
    /// The method is that of DeadlockBreaker, which does this by itself all the time; there
    /// trains are removed without trying a new route first, here they get one like any other.
    /// While a run lasts, the game's stuck mark is taken off the vehicles of the jams it holds,
    /// so that the game does not remove them before their new route has had its chance.
    ///
    /// Registered with UpdateAfter&lt;this, StuckMovingObjectSystem&gt;, after JamDespawnSystem,
    /// so it sees only the marks the game is allowed to act on. Main thread; idle without a run.
    /// </summary>
    public partial class StuckVehicleSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        /// <summary>DeadlockBreaker's own waiting time, in seconds at the player's screen
        /// whatever the game speed.</summary>
        private const float kWatchSeconds = 15f;
        /// <summary>Squared distance in metres a standing vehicle may creep.</summary>
        private const float kCreepSq = 0.25f;
        /// <summary>Longest chain followed, the game's own (StuckMovingObjectSystem.IsBlocked).</summary>
        private const int kChainLength = 100;
        /// <summary>The game looks at each vehicle once in this many of its updates.</summary>
        private const int kGroups = 16;
        /// <summary>A mark older than this was not set again when the game last looked.</summary>
        private const uint kMarkFrames = 2 * kGroups * JamDespawnSystem.kFramesPerUpdate;

        private sealed class Jam
        {
            public readonly List<Entity> vehicles = new List<Entity>();
            public readonly List<float3> places = new List<float3>();
            // False: one vehicle, here because of the game's mark.
            public bool loop;
            public uint markedAt;
            // The one sent for a new route.
            public Entity chosen;
            // What was seen of it since: that no route was found, that it drove off.
            public bool noRoute;
            public bool moved;
        }

        private static StuckVehicleSystem s_Instance;
        private static int s_Serial;

        private SimulationSystem _simulationSystem;
        private EndFrameBarrier _endFrameBarrier;
        private EntityQuery _query;

        private bool _requested;
        private bool _running;
        private bool _sent;
        private int _groupsLeft;
        private uint _lastFrame;
        private float _seconds;
        private readonly List<Jam> _jams = new List<Jam>();
        // Every vehicle of a loop, and those queueing behind one: not jams of their own.
        private readonly HashSet<Entity> _inLoop = new HashSet<Entity>();
        private readonly HashSet<Entity> _queueing = new HashSet<Entity>();
        private readonly HashSet<Entity> _alone = new HashSet<Entity>();
        private readonly Dictionary<Entity, int> _seen = new Dictionary<Entity, int>();
        private readonly List<Entity> _path = new List<Entity>();

        /// <summary>True from a request until its run has finished.</summary>
        public static bool Busy => s_Instance != null && (s_Instance._requested || s_Instance._running);

        /// <summary>True once a run has finished in this city; then the two counts are its result.</summary>
        public static bool Finished { get; private set; }

        public static int Rerouted { get; private set; }

        public static int Removed { get; private set; }

        /// <summary>Goes up when a run is asked for or finishes; the UI watches it.</summary>
        public static int Serial => s_Serial;

        /// <summary>Asks for a run. False while one is going or no city is loaded.</summary>
        public static bool Request()
        {
            StuckVehicleSystem system = s_Instance;
            if (system == null || Busy || !CitySettingsSystem.HasCity || !GameManager.instance.gameMode.IsGame()) return false;
            system._requested = true;
            s_Serial++;
            return true;
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => JamDespawnSystem.kFramesPerUpdate;

        protected override void OnCreate()
        {
            base.OnCreate();
            s_Instance = this;
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _endFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<PathOwner>(), ComponentType.ReadWrite<Blocker>(), ComponentType.ReadOnly<UpdateFrame>() },
                Any = new[] { ComponentType.ReadOnly<Car>(), ComponentType.ReadOnly<Train>() },
                None = new[]
                {
                    ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadOnly<ParkedTrain>(), ComponentType.ReadOnly<OutOfControl>(),
                    ComponentType.ReadOnly<Destroyed>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                },
            });
        }

        protected override void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            base.OnDestroy();
        }

        // Entities of the city being left mean nothing in the next one.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _requested = false;
            Stop();
            Finished = false;
            Rerouted = 0;
            Removed = 0;
            s_Serial++;
        }

        private void Stop()
        {
            _running = false;
            _sent = false;
            _jams.Clear();
            _inLoop.Clear();
            _queueing.Clear();
            _alone.Clear();
        }

        protected override void OnUpdate()
        {
            if (!_requested && !_running) return;
            uint frame = _simulationSystem.frameIndex;
            if (_requested)
            {
                _requested = false;
                Stop();
                _running = true;
                _seconds = 0f;
                _groupsLeft = kGroups;
                Rerouted = 0;
                Removed = 0;
                FindLoops();
            }
            else
            {
                _seconds += (frame - _lastFrame) / 60f / math.max(1f, _simulationSystem.smoothSpeed);
            }
            _lastFrame = frame;

            if (_groupsLeft > 0)
            {
                _groupsLeft--;
                FindMarked(frame);
            }
            else if (_jams.Count == 0)
            {
                Finish();
                return;
            }
            HoldMarks(frame);
            if (_seconds < kWatchSeconds) return;

            if (!_sent)
            {
                SendForNewRoutes(frame);
                _sent = true;
                _seconds = 0f;
                return;
            }
            // A route can take a while to be worked out in a busy city.
            if (_seconds < 2f * kWatchSeconds && AnyRoutePending()) return;
            Settle(frame);
            Finish();
        }

        private void Finish()
        {
            Stop();
            Finished = true;
            s_Serial++;
            log.Info($"reset stuck vehicles: {Rerouted} got a new route, {Removed} removed");
        }

        // Every loop in the city. Each vehicle has at most one blocker, so one walk over all of
        // them that never enters a chain twice finds each loop once.
        private void FindLoops()
        {
            _seen.Clear();
            using var vehicles = _query.ToEntityArray(Allocator.Temp);
            for (int walk = 0; walk < vehicles.Length; walk++)
            {
                Entity vehicle = vehicles[walk];
                _path.Clear();
                while (true)
                {
                    if (_seen.TryGetValue(vehicle, out int earlier))
                    {
                        if (earlier == walk) AddLoop(_path.IndexOf(vehicle));
                        break;
                    }
                    _seen.Add(vehicle, walk);
                    _path.Add(vehicle);
                    if (!TryGetBlocker(vehicle, out Entity next)) break;
                    vehicle = next;
                }
            }
            _seen.Clear();
        }

        // The vehicles of the path from this index on.
        private void AddLoop(int from)
        {
            var jam = new Jam { loop = true };
            for (int i = from; i < _path.Count; i++)
            {
                jam.vehicles.Add(_path[i]);
                _inLoop.Add(_path[i]);
            }
            NotePlaces(jam);
            _jams.Add(jam);
        }

        // The vehicles the game has just marked stuck, and is allowed to remove.
        private void FindMarked(uint frame)
        {
            _query.SetSharedComponentFilter(JamDespawnSystem.GroupOf(frame));
            using var vehicles = _query.ToEntityArray(Allocator.Temp);
            using var owners = _query.ToComponentDataArray<PathOwner>(Allocator.Temp);
            _query.ResetFilter();
            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity vehicle = vehicles[i];
                if ((owners[i].m_State & PathFlags.Stuck) == 0 || _inLoop.Contains(vehicle) || _alone.Contains(vehicle)) continue;
                if (IsBehindParkedTrain(vehicle)) continue;
                if (EndsInLoop(vehicle))
                {
                    if (!_inLoop.Contains(vehicle)) _queueing.Add(vehicle);
                    continue;
                }
                var jam = new Jam { markedAt = frame };
                jam.vehicles.Add(vehicle);
                NotePlaces(jam);
                _jams.Add(jam);
                _alone.Add(vehicle);
            }
        }

        // Also adds the loop when it has closed since FindLoops.
        private bool EndsInLoop(Entity vehicle)
        {
            _path.Clear();
            for (int i = 0; i < kChainLength; i++)
            {
                if (_inLoop.Contains(vehicle)) return true;
                int at = _path.IndexOf(vehicle);
                if (at >= 0)
                {
                    AddLoop(at);
                    return true;
                }
                _path.Add(vehicle);
                if (!TryGetBlocker(vehicle, out Entity next)) return false;
                vehicle = next;
            }
            return false;
        }

        /// <summary>The vehicle this one stands behind, as DeadlockBreaker and the game count it.</summary>
        private bool TryGetBlocker(Entity vehicle, out Entity next)
        {
            next = Entity.Null;
            if (!EntityManager.TryGetComponent(vehicle, out Blocker blocker) || blocker.m_Blocker == Entity.Null) return false;
            if (blocker.m_Type == BlockerType.None || blocker.m_Type == BlockerType.Temporary || blocker.m_MaxSpeed >= JamDespawnSystem.kStandingSpeed) return false;
            Entity other = blocker.m_Blocker;
            // A trailer or carriage stands for the part that leads it.
            if (EntityManager.TryGetComponent(other, out Controller controller) && controller.m_Controller != Entity.Null) other = controller.m_Controller;
            if (other == vehicle || !IsOnTheWay(other)) return false;
            next = other;
            return true;
        }

        private bool IsOnTheWay(Entity vehicle)
            => EntityManager.Exists(vehicle)
               && (EntityManager.HasComponent<Car>(vehicle) || EntityManager.HasComponent<Train>(vehicle))
               && !EntityManager.HasComponent<ParkedCar>(vehicle) && !EntityManager.HasComponent<ParkedTrain>(vehicle)
               && !EntityManager.HasComponent<OutOfControl>(vehicle) && !EntityManager.HasComponent<Destroyed>(vehicle)
               && !EntityManager.HasComponent<Deleted>(vehicle) && !EntityManager.HasComponent<Temp>(vehicle);

        // The game takes the parked train away by itself, for which it needs the mark
        // (TransportTrainAISystem.cs:342-361). JamDespawnSystem leaves it on too.
        private bool IsBehindParkedTrain(Entity vehicle)
            => EntityManager.HasComponent<Train>(vehicle)
               && EntityManager.TryGetComponent(vehicle, out Blocker blocker) && EntityManager.HasComponent<ParkedTrain>(blocker.m_Blocker);

        // Keeps the game from removing the vehicles of the jams during the run.
        private void HoldMarks(uint frame)
        {
            for (int i = 0; i < _jams.Count; i++)
            {
                Jam jam = _jams[i];
                for (int j = 0; j < jam.vehicles.Count; j++)
                {
                    if (ClearMark(jam.vehicles[j])) jam.markedAt = frame;
                }
                if (jam.chosen != Entity.Null) Follow(jam);
            }
            foreach (Entity vehicle in _queueing) ClearMark(vehicle);
        }

        // Remembered, because the vehicle's own AI may take it off the road over a failed route:
        // it removes it, or parks a private car on the spot (PersonalCarAISystem.cs:290-323).
        private void Follow(Jam jam)
        {
            if (!IsOnTheWay(jam.chosen)) return;
            if (EntityManager.TryGetComponent(jam.chosen, out PathOwner owner) && (owner.m_State & PathFlags.Failed) != 0) jam.noRoute = true;
            if (HasMoved(jam, jam.vehicles.IndexOf(jam.chosen))) jam.moved = true;
        }

        private bool HasMoved(Jam jam, int index)
            => EntityManager.TryGetComponent(jam.vehicles[index], out Transform transform) && math.distancesq(transform.m_Position, jam.places[index]) > kCreepSq;

        private bool ClearMark(Entity vehicle)
        {
            if (!EntityManager.TryGetComponent(vehicle, out PathOwner owner) || (owner.m_State & PathFlags.Stuck) == 0 || IsBehindParkedTrain(vehicle)) return false;
            owner.m_State &= ~PathFlags.Stuck;
            EntityManager.SetComponentData(vehicle, owner);
            return true;
        }

        private void NotePlaces(Jam jam)
        {
            jam.places.Clear();
            for (int i = 0; i < jam.vehicles.Count; i++)
                jam.places.Add(EntityManager.TryGetComponent(jam.vehicles[i], out Transform transform) ? transform.m_Position : default);
        }

        // Nobody has moved or left since the places were noted, and what made it a jam still holds.
        private bool StillStands(Jam jam, uint frame)
        {
            for (int i = 0; i < jam.vehicles.Count; i++)
            {
                Entity vehicle = jam.vehicles[i];
                if (!IsOnTheWay(vehicle)) return false;
                if (HasMoved(jam, i)) return false;
                // Waiting for passengers or cargo is not being stuck.
                if (EntityManager.TryGetComponent(vehicle, out PublicTransport transport) && (transport.m_State & PublicTransportFlags.Boarding) != 0) return false;
                if (EntityManager.TryGetComponent(vehicle, out CargoTransport cargo) && (cargo.m_State & CargoTransportFlags.Boarding) != 0) return false;
            }
            if (!jam.loop) return frame - jam.markedAt <= kMarkFrames;
            Entity start = jam.vehicles[0];
            Entity at = start;
            for (int i = 0; i < jam.vehicles.Count; i++)
            {
                if (!TryGetBlocker(at, out at)) return false;
                if (at == start) return true;
            }
            return false;
        }

        private void SendForNewRoutes(uint frame)
        {
            for (int i = _jams.Count - 1; i >= 0; i--)
            {
                Jam jam = _jams[i];
                if (!StillStands(jam, frame))
                {
                    _jams.RemoveAt(i);
                    continue;
                }
                jam.chosen = Choose(jam.vehicles);
                for (int j = 0; j < jam.vehicles.Count; j++)
                {
                    // The others look again at what is in front of them.
                    if (jam.vehicles[j] != jam.chosen) EntityManager.SetComponentData(jam.vehicles[j], default(Blocker));
                }
                PathOwner owner = EntityManager.GetComponentData<PathOwner>(jam.chosen);
                if ((owner.m_State & (PathFlags.Pending | PathFlags.Scheduled)) == 0)
                {
                    owner.m_State |= PathFlags.Obsolete;
                    EntityManager.SetComponentData(jam.chosen, owner);
                }
                NotePlaces(jam);
            }
        }

        private bool AnyRoutePending()
        {
            for (int i = 0; i < _jams.Count; i++)
            {
                if (IsRoutePending(_jams[i].chosen)) return true;
            }
            return false;
        }

        private bool IsRoutePending(Entity vehicle)
            => EntityManager.TryGetComponent(vehicle, out PathOwner owner) && (owner.m_State & (PathFlags.Pending | PathFlags.Scheduled | PathFlags.Obsolete)) != 0;

        private void Settle(uint frame)
        {
            EntityCommandBuffer commands = default;
            for (int i = 0; i < _jams.Count; i++)
            {
                Jam jam = _jams[i];
                if (!IsOnTheWay(jam.chosen))
                {
                    // Gone or parked by itself: at its destination, or taken off the road by its
                    // own AI, which then happens without it ever having driven off.
                    if (jam.noRoute || !jam.moved) Removed++;
                    else Rerouted++;
                }
                // With the route still being worked out nothing has failed yet: the request stays.
                else if (StillStands(jam, frame) && !IsRoutePending(jam.chosen))
                {
                    if (!commands.IsCreated) commands = _endFrameBarrier.CreateCommandBuffer();
                    CityMaintenanceSystem.DeleteVehicle(EntityManager, commands, jam.chosen);
                    Removed++;
                }
                else
                {
                    Rerouted++;
                }
            }
        }

        // The vehicle whose loss would cost least, DeadlockBreaker's order: private and delivery
        // traffic first, then cargo transport, garbage trucks and hearses, then public transport
        // by its passengers, and emergency vehicles last.
        private Entity Choose(List<Entity> vehicles)
        {
            Entity best = vehicles[0];
            int bestCost = Cost(best);
            for (int i = 1; i < vehicles.Count; i++)
            {
                int cost = Cost(vehicles[i]);
                if (cost > bestCost || (cost == bestCost && vehicles[i].Index < best.Index)) continue;
                best = vehicles[i];
                bestCost = cost;
            }
            return best;
        }

        private int Cost(Entity vehicle)
        {
            int cost = 0;
            if (EntityManager.HasComponent<PublicTransport>(vehicle)) cost = 200 + CountPassengers(vehicle) * 10;
            else if (EntityManager.HasComponent<CargoTransport>(vehicle) || EntityManager.HasComponent<GarbageTruck>(vehicle) || EntityManager.HasComponent<Hearse>(vehicle)) cost = 100;
            bool emergency = EntityManager.HasComponent<FireEngine>(vehicle) || EntityManager.HasComponent<Ambulance>(vehicle) || EntityManager.HasComponent<PoliceCar>(vehicle)
                || (EntityManager.TryGetComponent(vehicle, out Car car) && (car.m_Flags & CarFlags.Emergency) != 0);
            return emergency ? cost + 100000 : cost;
        }

        private int CountPassengers(Entity vehicle)
        {
            if (!EntityManager.TryGetBuffer(vehicle, true, out DynamicBuffer<LayoutElement> layout) || layout.Length == 0)
                return EntityManager.TryGetBuffer(vehicle, true, out DynamicBuffer<Passenger> own) ? own.Length : 0;
            int count = 0;
            for (int i = 0; i < layout.Length; i++)
            {
                if (EntityManager.TryGetBuffer(layout[i].m_Vehicle, true, out DynamicBuffer<Passenger> passengers)) count += passengers.Length;
            }
            return count;
        }
    }
}
