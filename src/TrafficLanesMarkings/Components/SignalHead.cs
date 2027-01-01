using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// On a traffic light (Game.Objects.TrafficLight) of a junction with a program, on a road whose
    /// turns have different lights: which of the road's lights it shows, in place of those of every
    /// lane the game gave it. Written by Systems.Signals.SignalHeadSystem only;
    /// TrafficLightProgramSystem shows it. For whoever draws on the lights (SignalArrowSystem),
    /// <see cref="Turn"/> says which turn one is for. A traffic light without this component shows its whole road.
    ///
    /// Not saved: it is worked out from the program again after a load.
    /// </summary>
    public struct SignalHead : IComponentData
    {
        public Entity road;
        /// <summary>The ways through the junction from <see cref="road"/> it is for, by the
        /// vehicles whose light they have. They have the same light in every step, unless
        /// <see cref="mixed"/>.</summary>
        public VehicleMovements ways;
        /// <summary>Some of its ways have different lights in some step, and it is green while any
        /// of them is, as the game's are: a level crossing's barrier, which is for the whole road,
        /// or a light that several turns share because none could be added.</summary>
        public bool mixed;

        /// <summary>The one turn it is for (Left, Ahead, Right or UTurn), or None when it is for
        /// several. A U-turn that has the light of the left or right turn is not a second one: it
        /// is made from the same lane.</summary>
        public readonly SignalMovements Turn
        {
            get
            {
                var turns = ways.Of(SignalVehicles.All) & SignalMovements.Vehicles;
                if ((turns & (SignalMovements.Left | SignalMovements.Right)) != 0) turns &= ~SignalMovements.UTurn;
                return math.countbits((int)turns) == 1 ? turns : SignalMovements.None;
            }
        }
    }
}
