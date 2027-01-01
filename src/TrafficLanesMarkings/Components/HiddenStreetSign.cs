using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Marks a street sign of the game's that is hidden, with the game's own Overridden tag, because
    /// one of TLM's with the real names stands there (Systems/Signs/HiddenStreetSigns). The game uses
    /// that tag of its own accord, so only what is marked is shown again. Saved, because the game saves
    /// the tag. No data, so no version.
    /// </summary>
    public struct HiddenStreetSign : IComponentData, IEmptySerializable
    {
    }
}
