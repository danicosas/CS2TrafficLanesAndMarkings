using Game.Rendering;
using Game.Simulation;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// How the tools' overlays draw a flat shape at a place. At ground level it is projected onto the
    /// terrain, so that it follows slopes. On a bridge or ramp projection would drop it to the ground
    /// below, and in a tunnel it would lift it to the ground above, so there it is drawn at its
    /// true height; in tunnels only while the underground view is on. Made anew every frame.
    /// </summary>
    internal struct OverlayHeight
    {
        // Height above or below the terrain from which a shape counts as off the ground.
        private const float kOffGroundHeight = 0.75f;

        private TerrainHeightData _heights;
        private readonly bool _underground;

        public OverlayHeight(TerrainSystem terrain)
        {
            _heights = terrain.GetHeightData();
            _underground = TLMToolSystemBase.IsUndergroundShown;
        }

        public OverlayRenderSystem.StyleFlags StyleAt(float3 position)
        {
            float height = position.y - TerrainUtils.SampleHeight(ref _heights, position);
            return height > kOffGroundHeight || (_underground && height < -kOffGroundHeight)
                ? (OverlayRenderSystem.StyleFlags)0
                : OverlayRenderSystem.StyleFlags.Projected;
        }
    }
}
