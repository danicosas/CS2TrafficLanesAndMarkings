using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Where the kerbs of a junction's roads, or of a road, were when the drawings on it were last
    /// worked out, in a buffer on the owner of the drawings.
    /// <see cref="Systems.Topology.MarkingMotionSystem"/> compares it with where they are now.
    /// Deliberately not saved: a city is worked out again after a load, which fills it in.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingRoadPoint : IBufferElementData
    {
        public Entity edge;
        // At a junction 0 and 1 are the left and right kerb where the road meets it, 2 and 3 the
        // kerbs halfway along the road. On a road the kerbs at its start, halfway and at its end.
        public int slot;
        public float3 position;
    }
}
