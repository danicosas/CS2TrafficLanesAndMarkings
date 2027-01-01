using Game.Objects;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>How the objects of a line are spread over it. Saved as a number
    /// (<see cref="LineSetting.Spread"/>); append only. The ways are those of the first game's
    /// Intersection Marking Tool.</summary>
    public enum ObjectSpread
    {
        /// <summary>The distance is exact, and what is left of the line is shared by its ends.</summary>
        Exact = 0,
        /// <summary>The same, with objects at the ends of the line too.</summary>
        ExactWithEnds = 1,
        /// <summary>The distance is fitted, so that the line is filled evenly.</summary>
        Fitted = 2,
        FittedWithEnds = 3,
    }

    /// <summary>At which ends of the line an object stands, for the two ways with ends. Saved as a
    /// number (<see cref="LineSetting.Ends"/>); append only.</summary>
    public enum ObjectEnds
    {
        Both = 0,
        Start = 1,
        End = 2,
    }

    /// <summary>On a prefab: a copy of another one for the objects of drawn lines
    /// (<see cref="Systems.Prefabs.ScaledModelSystem"/>), not one the player can pick.</summary>
    public struct ScaledModel : IComponentData
    {
        /// <summary>How many times larger its objects are than those of the other one.</summary>
        public float3 scale;
    }

    /// <summary>
    /// On an object, or a network lane, that stands there for a hand-drawn line of objects
    /// (<see cref="Systems.Dressing.LineObjectSystem"/>). It belongs to the junction or road of the
    /// line. Not serialized, and neither are these objects (Systems.Signals.TrainSignalSaveSystem):
    /// the line is saved, and they are put up again after a load.
    /// </summary>
    public struct LineObject : IComponentData
    {
        /// <summary>Fingerprint of everything that makes up the object.</summary>
        public int hash;
        /// <summary>Where it was put up. One that is elsewhere has become an object of the game: its
        /// SecondaryObjectSystem takes an object of the same model for one it wants to place.</summary>
        public Transform place;
    }
}
