using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Marks a junction lane that only emergency vehicles on a call may use: a connection the
    /// game would have built and that lane connectors or lane arrows took away, kept while the
    /// policy "Emergency vehicles ignore lane connectors" is on. Put on by CustomLaneSystem.Emergency.cs when it
    /// makes the lane; the lane goes away with it. Read where a lane would otherwise count for
    /// everybody: its path edge (CustomLanesModifiedSystem.Emergency.cs), markings, the lane tools.
    ///
    /// Saved with the lane, because the game does not build a junction's lanes again on a load.
    /// It has no data, so no version either.
    /// </summary>
    public struct EmergencyLane : IComponentData, IEmptySerializable
    {
    }
}
