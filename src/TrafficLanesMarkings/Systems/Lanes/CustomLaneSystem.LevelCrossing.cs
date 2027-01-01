using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;

// TLM's part of the lane system: lights on the pedestrian crossings of a level crossing. The game
// signals a pedestrian crossing only where the junction has ordinary traffic lights; where a
// train or metro track runs through it signals the road lanes and the paths over the track, and
// people walk over the roads as they like (LaneSystem.CreateNodePedestrianLane). With a manual or
// timed program such a junction needs them: the program sets what they show
// (TrafficLightProgramSystem). While the program is stopped it keeps them green, and it always
// keeps them out of the signal groups of the tracks: the game puts them in, and people crossing a
// road would then ask for the track's green and close the level crossing.
//
// With the Timed Traffic Lights feature switched off for the city (m_TlmCity), or while another mod
// runs the lights (m_TlmProgramsStoodDown), they have no signal: no program would keep them out of
// the tracks' groups.
//
// TrafficLightProgramUtils.RebuildLevelCrossing has the junction built again when a program comes
// or goes, CityFeatureSystem when the feature is switched and after a load, ModConflicts when the
// lights change hands. A junction without a program never gets
// past the test below.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	private ComponentLookup<TrafficLightProgram> m_TlmLightProgramLookup;

	private bool m_TlmLightProgramLookupCreated;

	private ComponentLookup<TrafficLightProgram> TlmLightProgramLookup()
	{
		if (!m_TlmLightProgramLookupCreated)
		{
			m_TlmLightProgramLookup = GetComponentLookup<TrafficLightProgram>(isReadOnly: true);
			m_TlmLightProgramLookupCreated = true;
		}
		m_TlmLightProgramLookup.Update(this);
		return m_TlmLightProgramLookup;
	}

	// m_TlmLightPrograms, m_TlmProgramsStoodDown and m_TlmCity are declared in the generated half
	// (port script, 5f).
	private partial struct UpdateLanesJob
	{
		private bool TlmCrossingLights(Entity owner, CompositionFlags flags)
		{
			return (flags.m_General & CompositionFlags.General.LevelCrossing) != 0 && !m_TlmProgramsStoodDown && m_TlmCity.IsOn(Feature.TimedTrafficLights) && m_TlmLightPrograms.HasComponent(owner);
		}
	}
}
}
