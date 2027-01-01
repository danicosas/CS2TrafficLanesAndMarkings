using Colossal.Mathematics;
using Game.Net;
using Game.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using GameTrafficLights = Game.Net.TrafficLights;
using NetTrafficLightState = Game.Net.TrafficLightState;
using PropState = Game.Objects.TrafficLightState;
using TrafficLight = Game.Objects.TrafficLight;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>A junction's state for the game's own signal functions
    /// (TrafficLightSystem.UpdateLaneSignal and UpdateTrafficLightState) with virtual signal
    /// groups in place of the game's: 1 = green in the step being left, 2 = green in the step
    /// coming, 3 = nothing that has to stop for a train.</summary>
    public static class VirtualCycle
    {
        public static GameTrafficLights At(NetTrafficLightState state, TrafficLightFlags flags = 0, byte next = 2)
            => new GameTrafficLights { m_State = state, m_Flags = flags, m_CurrentSignalGroup = 1, m_NextSignalGroup = next };
    }

    /// <summary>
    /// The train and metro tracks through one level crossing, read from its lanes: the game
    /// puts tracks in signal groups of their own there, and leaves a pedestrian lane out of
    /// the groups of the tracks it crosses (TrafficLightInitializationSystem.cs,
    /// ProcessVehicleLaneGroups and ProcessPedestrianLaneGroups). Empty at any other junction.
    /// Roads and tracks are numbered as in the lists the caller matches lanes to.
    /// </summary>
    public struct TrainTracks
    {
        // The game's signal groups of the tracks, as bits.
        private int _groups;
        private int _tracks;
        private int _roads;

        /// <summary>Whether trains or metros run through the junction.</summary>
        public readonly bool Any => _groups != 0;
        /// <summary>The listed ones that are nothing but train or metro track, as bits.</summary>
        public readonly int Rails => _tracks & ~_roads;

        public void AddTrainLane(int gameGroups, int from, int to)
        {
            _groups |= gameGroups;
            _tracks |= Bit(from) | Bit(to);
        }

        public void AddRoadLane(int from, int to) => _roads |= Bit(from) | Bit(to);

        private static int Bit(int index) => index >= 0 ? 1 << index : 0;

        /// <summary>Whether the game stops a lane with these signal groups for a train. Not for
        /// the crossings over the roads, which TrafficLightProgramSystem takes out of the
        /// tracks' groups.</summary>
        public readonly bool StopsForTrains(int gameGroups) => (gameGroups & _groups) != _groups;

        /// <summary>The road or track a signalled pedestrian lane lies across, or -1. At a level
        /// crossing the game also signals the paths beside the roads: one that crosses a track
        /// is that track's crossing, one that crosses nothing belongs to none and keeps the
        /// game's signal, which is always green.</summary>
        public readonly int CrossingRoad(bool crosswalk, int gameGroups, float3 nodePosition, Bezier4x3 lane, in FixedList128Bytes<float2> outward)
        {
            if (!Any) return SignalGeometry.CrossingRoad(nodePosition, lane, outward);
            if (crosswalk) return SignalGeometry.CrossingRoad(nodePosition, lane, outward, ~Rails);
            return StopsForTrains(gameGroups) ? SignalGeometry.CrossingRoad(nodePosition, lane, outward, Rails) : -1;
        }
    }

    /// <summary>
    /// What a train does to a junction with a program. The game's cycle runs on underneath
    /// (TrafficLightProgramSystem), and at a level crossing it is what sees a train coming: the
    /// train asks for its track far enough ahead, no road vehicle outranks it, and the cycle
    /// leaves the roads for the track and comes back when nothing asks for the track any more
    /// (TrafficLightSystem.GetNextSignalGroup). <see cref="TrafficLightProgram.trainPhase"/>
    /// repeats that cycle for the lanes that stop for trains, with the game's own durations and
    /// through its own functions, on top of what the program shows:
    ///
    ///   Green: no train, the program alone.
    ///   Amber: the game's Ending. Green lights turn flashing amber, the others are red.
    ///   AllRed: closed, flashing red and barriers down, until the train is gone, and then for
    ///     as long as the game's Ending and Changing back to the roads take.
    ///   Starting: the game's Beginning, towards what the program shows by then. It waits for a
    ///     change of step to be through its amber and red, which the crossings over the roads
    ///     and trams on their own track are still going through: they never stopped for the
    ///     train. When a step ends before Starting does, the program's own change-over follows
    ///     at once.
    ///
    /// The program's clock is not stopped. As in Traffic Manager: President Edition, whose timed
    /// simulation replaces the level crossing's own (LevelCrossingSimulationStepPatch) and counts
    /// frames whatever drives through, the junction goes on at the step its clock has reached.
    ///
    /// It is a cycle of its own and not the game's state as it is because trams on their own
    /// track are in the tracks' groups too: the game closes the crossing for them, the program
    /// does not.
    /// </summary>
    public static class TrainCrossing
    {
        // The virtual signal group none of the lanes that stop is in.
        private const byte kTrainGroup = 3;

        public static bool IsTrain(TrackTypes types) => (types & (TrackTypes.Train | TrackTypes.Subway)) != 0;

        /// <summary>The signal group the game's cycle has given the green or is changing to, as
        /// a bit.</summary>
        public static int Target(in GameTrafficLights lights)
        {
            int group = lights.m_State == NetTrafficLightState.Ongoing ? lights.m_CurrentSignalGroup : lights.m_NextSignalGroup;
            return group > 0 ? 1 << (group - 1) : 0;
        }

        /// <summary>Whether a train was coming or passing at the last update.</summary>
        public static bool IsTrainThere(in TrafficLightProgram program)
            => program.trainPhase == TrafficLightPhase.Amber || (program.trainPhase == TrafficLightPhase.AllRed && program.trainFrames == 0);

        /// <summary>One update of the junction's train phase. <paramref name="stepPhase"/>:
        /// where the program's timeline stands, Green while it is stopped.</summary>
        public static void Advance(ref TrafficLightProgram program, bool train, TrafficLightPhase stepPhase)
        {
            bool leavingStep = stepPhase == TrafficLightPhase.Amber || stepPhase == TrafficLightPhase.AllRed;
            switch (program.trainPhase)
            {
                case TrafficLightPhase.Green:
                    if (train) Next(ref program, TrafficLightPhase.Amber);
                    break;
                case TrafficLightPhase.Amber:
                    program.trainFrames += TrafficLightProgramSystem.kFramesPerUpdate;
                    if (program.trainFrames >= TrafficLightProgramSystem.kAmberFrames) Next(ref program, TrafficLightPhase.AllRed);
                    break;
                case TrafficLightPhase.AllRed:
                    program.trainFrames = train ? 0 : program.trainFrames + TrafficLightProgramSystem.kFramesPerUpdate;
                    if (program.trainFrames >= TrafficLightProgramSystem.kAmberFrames + TrafficLightProgramSystem.kAllRedFrames && !leavingStep)
                        Next(ref program, TrafficLightPhase.Starting);
                    break;
                case TrafficLightPhase.Starting:
                    if (train)
                    {
                        Next(ref program, TrafficLightPhase.Amber);
                        break;
                    }
                    program.trainFrames += TrafficLightProgramSystem.kFramesPerUpdate;
                    if (leavingStep || (program.trainFrames >= TrafficLightProgramSystem.kStartingFrames && stepPhase == TrafficLightPhase.Green)) Next(ref program, TrafficLightPhase.Green);
                    break;
            }
        }

        private static void Next(ref TrafficLightProgram program, TrafficLightPhase phase)
        {
            program.trainPhase = phase;
            program.trainFrames = 0;
        }

        /// <summary>The signal of a lane that stops for trains, from what the program gives it
        /// (its virtual groups in m_GroupMask).</summary>
        public static void Hold(ref LaneSignal signal, TrafficLightPhase trainPhase)
        {
            if (trainPhase == TrafficLightPhase.Green) return;
            if (trainPhase == TrafficLightPhase.Amber)
            {
                TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Ending, next: kTrainGroup), ref signal);
                return;
            }
            signal.m_Signal = LaneSignalType.Stop;
            if (trainPhase == TrafficLightPhase.Starting) TrafficLightSystem.UpdateLaneSignal(VirtualCycle.At(NetTrafficLightState.Beginning), ref signal);
        }

        /// <summary>The same for a traffic light prop.</summary>
        public static void Hold(ref TrafficLight light, TrafficLightPhase trainPhase)
        {
            const TrafficLightFlags flags = TrafficLightFlags.LevelCrossing;
            switch (trainPhase)
            {
                case TrafficLightPhase.Amber:
                    TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Ending, flags, kTrainGroup), ref light);
                    break;
                case TrafficLightPhase.AllRed:
                    TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Changing, flags, kTrainGroup), ref light);
                    break;
                case TrafficLightPhase.Starting:
                    light.m_State = PropState.None;
                    TrafficLightSystem.UpdateTrafficLightState(VirtualCycle.At(NetTrafficLightState.Beginning, flags), ref light);
                    break;
            }
        }

        /// <summary>A prop's state with a green pedestrian light.</summary>
        public const PropState kPedestriansGo = (PropState)((int)PropState.Green << 4);

        /// <summary>A prop's vehicle light with the pedestrian light of
        /// <paramref name="open"/>: the crossings that have lights lie over the roads and do not
        /// stop for trains. The pedestrian light is in the second four bits.</summary>
        public static PropState WithPedestrians(PropState held, PropState open)
            => (PropState)(((int)held & 0xF) | ((int)open & 0xF0));
    }
}
