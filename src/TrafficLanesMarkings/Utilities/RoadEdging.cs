using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// What stands along the sides of a road: nothing, the game's sound barrier
    /// (<see cref="SoundBarriers"/>), or a guardrail or fence (<see cref="RoadDressing"/> of the kind
    /// Edging). A side has one of them at a time. All return whether something changed. Main thread.
    /// </summary>
    public static class RoadEdging
    {
        /// <summary>Puts the model an entry names on one side or both.</summary>
        public static bool SetModel(EntityManager em, Entity edge, RoadSides sides, RoadDressing named)
        {
            bool changed = SoundBarriers.Set(em, edge, sides, on: false);
            if ((sides & RoadSides.Left) != 0) changed |= RoadDressingUtils.Set(em, edge, On(RoadSides.Left, named));
            if ((sides & RoadSides.Right) != 0) changed |= RoadDressingUtils.Set(em, edge, On(RoadSides.Right, named));
            return changed;
        }

        private static RoadDressing On(RoadSides side, in RoadDressing named)
            => new RoadDressing { kind = RoadDressingKind.Edging, side = (byte)side, modelType = named.modelType, modelName = named.modelName };

        public static bool SetBarrier(EntityManager em, Entity edge, RoadSides sides)
            => RoadDressingUtils.RemoveEdging(em, edge, sides) | SoundBarriers.Set(em, edge, sides, on: true);

        public static bool Clear(EntityManager em, Entity edge, RoadSides sides)
            => RoadDressingUtils.RemoveEdging(em, edge, sides) | SoundBarriers.Set(em, edge, sides, on: false);
    }
}
