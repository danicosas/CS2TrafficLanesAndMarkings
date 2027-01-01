using System.Collections.Generic;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Tool
{
    // What a tool keeps on the map while the tool box is open, whichever tool is active: what the
    // player changed with it, as a reminder. Icons come through CollectIcons
    // (OverlayLevel.Persistent), rings through this; the curves of Lane Connectors, the buttons of
    // Lane Arrows and the markings are drawn by the overlay systems of those tools.
    public abstract partial class TLMToolSystemBase
    {
        /// <summary>Adds the rings around what the player changed with this tool near the camera.
        /// Called by TLMToolOverlaySystem every frame the tool box is open and its switch is on
        /// (<see cref="PersistentOverlays"/>). Called for the active tool too: it leaves out what its
        /// <see cref="CollectRings"/> rings itself.</summary>
        public virtual void CollectPersistentRings(float3 cameraPosition, List<HoverRing> rings) { }
    }
}
