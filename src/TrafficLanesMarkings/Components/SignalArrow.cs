using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>The arrows a traffic light can show. The pictures are named after them
    /// (tools/make-line-pictures.py). A U-turn to the left is that of right-hand traffic.</summary>
    public enum SignalArrowShape : byte
    {
        None,
        Left,
        Right,
        Ahead,
        AheadLeft,
        AheadRight,
        UTurnLeft,
        UTurnRight,
    }

    /// <summary>
    /// On a traffic light (Game.Objects.TrafficLight) whose lanes all turn the same way: the arrow
    /// its lamps show. A traffic light without it keeps its round lamps. Written by
    /// Systems.Signals.SignalArrowSystem only and drawn by SignalArrowRenderSystem.
    ///
    /// Not saved: it is worked out from the lanes and their signals again after a load.
    /// </summary>
    public struct SignalArrow : IComponentData
    {
        public SignalArrowShape shape;
        /// <summary>Where the lamps of this kind of traffic light are: the first one's place in
        /// SignalLenses.All, and how many there are.</summary>
        public byte firstLens;
        public byte lensCount;
    }
}
