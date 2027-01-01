using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Marks an overhead wire or a pole that TLM hides with the game's own Overridden tag
    /// (OverheadWireSystem). The game uses that tag for objects of its own accord, so only what is
    /// marked is shown again. Saved, because the game saves the tag. No data, so no version.
    /// </summary>
    public struct HiddenWire : IComponentData, IEmptySerializable
    {
    }
}
