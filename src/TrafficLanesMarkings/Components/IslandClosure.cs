using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// One way through a junction that a raised island (<see cref="MarkingFillKind.Island"/>) closes: a
    /// lane the junction would have and has not, because its path crosses the island. A buffer on the
    /// junction's node, written by CustomLaneSystem.Islands.cs each time it builds the junction's
    /// lanes, for the Lane Connectors tool and for the check of the next island
    /// (<see cref="Utilities.IslandLanes"/>). The driveways at the junction are listed as well, closed
    /// or not, because one that no lane is joined to any more leaves no other trace.
    ///
    /// Deliberately not saved: every junction with fills is built once after a load
    /// (MarkingAreaTopologySystem), which fills it in.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct IslandClosure : IBufferElementData
    {
        /// <summary>Where the lane would begin and end, as <see cref="Lane"/> has it.</summary>
        public PathNode start;
        public PathNode end;
        public Bezier4x3 curve;
        /// <summary>Width of the lane in metres.</summary>
        public float width;
        /// <summary>What would drive there as on a road; None for a lane that is only a track.</summary>
        public RoadTypes roadTypes;
        /// <summary>Trams or trains would drive there.</summary>
        public bool track;
        /// <summary>A track that would be driven both ways.</summary>
        public bool twoway;
        /// <summary>The game marks the lane unsafe; it joins no driveway to such a lane.</summary>
        public bool isUnsafe;
        /// <summary>Not a way that is closed but a driveway: <see cref="start"/> is its place and
        /// <see cref="curve"/> runs the way it points, into the junction when vehicles come out of it
        /// (<see cref="isSource"/>), else out of it.</summary>
        public bool isDriveway;
        public bool isSource;
    }
}
