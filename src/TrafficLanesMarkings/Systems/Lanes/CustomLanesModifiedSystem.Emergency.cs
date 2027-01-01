using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;
using TrafficLanesMarkings.Components;

// TLM's part of the path-edge system for junction lanes kept for emergency vehicles on a call
// (Components/EmergencyLane, built by CustomLaneSystem.Emergency.cs). TlmRestrict
// (CustomLanesModifiedSystem.Restrictions.cs) sends every edge of such a lane here.
//
// Vehicles of other types are banned from the edge, as from a lane with a vehicle restriction. On a
// call or not is no type. But on a call the game plans a police car's, fire engine's or
// ambulance's route by time alone, and every other route of theirs by time, behaviour, money and
// comfort (FindNewPath in FireEngineAISystem, AmbulanceAISystem and PoliceCarAISystem, and the
// dispatch systems): the game's own way to tell them apart. So the edge costs more than any
// route in the three that a vehicle on a call does not count. What that leaves open is for
// EmergencyRouteSystem.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLanesModifiedSystem
{
	/// <summary>A vehicle type no vehicle of the game has. A route asked for with it does not go
	/// over a lane for vehicles on a call; the other edges closed to it are closed to every
	/// type.</summary>
	internal const CarTypes kTlmNotOnCall = (CarTypes)0x8000;

	private const CarTypes kTlmEmergencyVehicles = CarTypes.Ambulance | CarTypes.FireTruck | CarTypes.Police;

	// The longest routes cost some ten thousands. Not larger than needed: a vehicle whose call ends
	// on such a lane plans from there, and next to a huge number the rest of its route would be
	// lost in rounding.
	private const float kTlmNotOnCallCost = 1000000f;

	private ComponentLookup<EmergencyLane> m_TlmEmergencyLaneLookup;

	private bool m_TlmEmergencyLaneLookupCreated;

	private ComponentLookup<EmergencyLane> TlmEmergencyLaneLookup()
	{
		if (!m_TlmEmergencyLaneLookupCreated)
		{
			m_TlmEmergencyLaneLookup = GetComponentLookup<EmergencyLane>(isReadOnly: true);
			m_TlmEmergencyLaneLookupCreated = true;
		}
		m_TlmEmergencyLaneLookup.Update(this);
		return m_TlmEmergencyLaneLookup;
	}

	private static void TlmKeepForEmergencies(ref PathSpecification specification, ref PathSpecification secondary)
	{
		specification.m_Methods &= PathMethod.Road;
		specification.m_RestrictedVehicles |= kTlmAllVehicles & ~kTlmEmergencyVehicles;
		specification.m_Costs.m_Value.yzw += kTlmNotOnCallCost;
		// Ambulances are asked for with the costs of such lanes left out
		// (PathfindFlags.IgnoreParkPathCosts).
		specification.m_Flags &= ~EdgeFlags.ParkPath;
		// The maps of how well a place is served count road length times this
		// (PathUtils.CalculateCost); a vehicle's route does not.
		specification.m_Density = kTlmNotOnCallCost;
		// The edge for taxi rides. Without a method it is not made (ModificationJobs.CreateEdgesJob).
		secondary = default;
	}
}

}
