using Game;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Junction Shape: hands the roads with a stretch or a twist, and the surfaces of the junctions
    /// that were reshaped, to the game's GeometrySystem the way that system built them
    /// (<see cref="JunctionHeightSystem.RestoreGame"/>). <see cref="JunctionHeightSystem"/> puts
    /// back what the game did not build again right after it.
    ///
    /// First in Modification4, before the game's GeometrySystem and any other mod's in its place:
    /// run after one that has built the roads already, it would put older edges over the new ones.
    /// </summary>
    public partial class JunctionRestoreSystem : GameSystemBase
    {
        private JunctionHeightSystem _heights;

        protected override void OnCreate()
        {
            base.OnCreate();
            _heights = World.GetOrCreateSystemManaged<JunctionHeightSystem>();
        }

        protected override void OnUpdate() => _heights.RestoreGame();
    }
}
