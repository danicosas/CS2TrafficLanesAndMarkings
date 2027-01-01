using Game.Common;
using Game.Pathfind;
using Game.Vehicles;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;

// TLM's part of the path-edge system: vehicle restrictions (Components/VehicleRestriction).
// Everything here is hand-written; the other half of this partial class
// (CustomLanesModifiedSystem.cs) is generated from the game's LanesModifiedSystem by
// tools/port-lanesmodifiedsystem.ps1, which inserts the calls to TlmRestrict ("TLM:" there).
//
// A path edge carries the vehicle types that may not use it (PathSpecification.m_RestrictedVehicles);
// the route planner drops such an edge for a request of one of those types
// (PathfindJobs.DisallowConnection). The game fills the field from the lane's prefab. TlmRestrict
// adds the types the player banned on that lane. A car lane has a second edge for taxi rides,
// which people plan with their own vehicle type; it is closed to everyone when taxis are
// banned and left alone otherwise, so banning cars does not stop a car owner taking a taxi.
// Bicycles are no vehicle type; for them the bicycle method is taken off the edge, as the game
// does where a road or a district forbids them (PathUtils.GetCarDriveSpecification).
// With the Vehicle Restrictions feature switched off for the city (m_TlmCity) nothing is added.
//
// Discouraged vehicles get the game's own rule for heavy or private traffic on the edge: a cost
// for the requests that do not ignore it, so they stay away unless the trip starts or ends there
// or there is no other way. The method of the mod Street Truck Ban, for single roads.
//
// A private street gets the game's rule against through traffic in the same way, on the edges
// of all its car lanes and on their taxi edges, where the game's district policy puts it too
// (LanesModifiedSystem hands the same rules to GetCarDriveSpecification and
// GetTaxiDriveSpecification): taxis do not ignore this one.
//
// The bus-lane policy (PolicyId.BusLanes, the same m_TlmCity) adds private cars and trucks to
// the banned types of every bus lane. The game only makes such a lane cost private traffic
// extra: PathUtils.GetCarDriveSpecification gives a PublicOnly car lane the ForbidPrivateTraffic
// rule (PathUtils.cs:975-978), a cost for the requests that do not ignore it, and no district
// policy sets that rule (LanesModifiedSystem.GetRuleFlags), so the rule on a road edge is the
// mark of a bus lane here, as long as it is read before the discouraged rules are added. Taxis,
// buses, service and emergency vehicles keep their access.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLanesModifiedSystem
{
	private ComponentLookup<Owner> m_TlmOwnerLookup;

	private BufferLookup<VehicleRestriction> m_TlmRestrictionLookup;

	private bool m_TlmLookupsCreated;

	private void TlmCreateLookups()
	{
		if (!m_TlmLookupsCreated)
		{
			m_TlmOwnerLookup = GetComponentLookup<Owner>(isReadOnly: true);
			m_TlmRestrictionLookup = GetBufferLookup<VehicleRestriction>(isReadOnly: true);
			m_TlmLookupsCreated = true;
		}
	}

	private ComponentLookup<Owner> TlmOwnerLookup()
	{
		TlmCreateLookups();
		m_TlmOwnerLookup.Update(this);
		return m_TlmOwnerLookup;
	}

	private BufferLookup<VehicleRestriction> TlmRestrictionLookup()
	{
		TlmCreateLookups();
		m_TlmRestrictionLookup.Update(this);
		return m_TlmRestrictionLookup;
	}

	/// <summary>Stays on a bicycle lane's edge when bicycles are banned from it. An edge without
	/// any method is not created (ModificationJobs.CreateEdgesJob), and could then not be opened
	/// again by an update. No airway leads to such a lane, but the searches that send out fire
	/// engines, ambulances and police cars ask for this method together with the road
	/// (FireRescueDispatchSystem.cs:406), so <see cref="TlmCloseToBicycles"/> closes the edge to
	/// every vehicle type as well.</summary>
	private const PathMethod kTlmClosedMethod = PathMethod.Flying;

	private const CarTypes kTlmAllVehicles = (CarTypes)ushort.MaxValue;

	/// <summary>What the edge of a lane for motor vehicles has at least one of
	/// (VehicleUtils.GetPathMethods).</summary>
	private const PathMethod kTlmDriving = PathMethod.Road | PathMethod.MediumRoad;

	/// <summary>Finds what the player set for a lane and for its whole road, as one. The lane's
	/// index within its edge is in its middle path node.</summary>
	private static bool TlmTryFind(Entity lane, PathNode middleNode, ComponentLookup<Owner> owners, BufferLookup<VehicleRestriction> restrictions, out VehicleRestriction restriction)
	{
		restriction = default;
		if (!owners.TryGetComponent(lane, out var owner) || !restrictions.TryGetBuffer(owner.m_Owner, out var buffer))
		{
			return false;
		}
		// Lanes along an edge keep their lane index in the low byte and a small segment
		// number above it; the edge's short connection lanes count down from 65535.
		int laneIndex = middleNode.GetLaneIndex();
		if ((laneIndex >> 8) >= 64)
		{
			return false;
		}
		int index = laneIndex & 0xFF;
		bool found = false;
		for (int i = 0; i < buffer.Length; i++)
		{
			VehicleRestriction entry = buffer[i];
			if (entry.lane == VehicleRestriction.kWholeRoad)
			{
				restriction.privateStreet |= entry.privateStreet;
				found = true;
			}
			else if (entry.lane == index)
			{
				restriction.banned = entry.banned;
				restriction.discouraged = entry.discouraged;
				found = true;
			}
		}
		return found;
	}

	/// <summary>Puts what the player set for a lane on its two path edges. The second is the
	/// taxi's, or on some bicycle lanes the bicycle's; taxis ignore both discouraged rules
	/// (VehicleUtils.GetIgnoredPathfindRulesTaxiDefaults), so only the first gets
	/// them. The rule of a private street goes on both. It is for car lanes only: the edges of a
	/// road's sidewalks, parking lanes and tracks come through here as well.</summary>
	private static void TlmApply(in VehicleRestriction restriction, ref PathSpecification specification, ref PathSpecification secondary)
	{
		if (restriction.privateStreet && (specification.m_Methods & kTlmDriving) != 0)
		{
			specification.m_Rules |= VehicleRestriction.kThroughTrafficRule;
			secondary.m_Rules |= VehicleRestriction.kThroughTrafficRule;
		}
		CarTypes banned = VehicleRestriction.ToCarTypes(restriction.banned);
		specification.m_RestrictedVehicles |= banned;
		secondary.m_RestrictedVehicles |= TlmTaxiEdge(banned);
		if ((restriction.banned & VehicleKinds.Bicycles) != 0)
		{
			TlmCloseToBicycles(ref specification);
			TlmCloseToBicycles(ref secondary);
		}
		specification.m_Rules |= VehicleRestriction.ToRuleFlags(restriction.discouraged);
	}

	private static void TlmCloseToBicycles(ref PathSpecification specification)
	{
		if ((specification.m_Methods & PathMethod.Bicycle) == 0)
		{
			return;
		}
		specification.m_Methods &= ~PathMethod.Bicycle;
		if (specification.m_Methods == 0)
		{
			specification.m_Methods = kTlmClosedMethod;
			specification.m_RestrictedVehicles = kTlmAllVehicles;
		}
	}

	private static CarTypes TlmTaxiEdge(CarTypes banned)
	{
		return (banned & CarTypes.Taxi) != 0 ? kTlmAllVehicles : CarTypes.None;
	}

	/// <summary>The bus-lane policy's ban for one path edge: private cars and trucks on a bus
	/// lane, nothing anywhere else.</summary>
	private static CarTypes TlmBusLaneBan(in PathSpecification specification)
	{
		if ((specification.m_Methods & PathMethod.Road) == 0 || (specification.m_Rules & RuleFlags.ForbidPrivateTraffic) == 0)
		{
			return CarTypes.None;
		}
		return CarTypes.PersonalCar | CarTypes.DeliveryTruck | CarTypes.WorkCar;
	}

	private partial struct AddPathEdgeJob
	{
		private void TlmRestrict(ref CreateActionData action)
		{
			// A junction lane, which has no restriction of the player's.
			if (m_TlmEmergencyLanes.HasComponent(action.m_Owner))
			{
				TlmKeepForEmergencies(ref action.m_Specification, ref action.m_SecondarySpecification);
				return;
			}
			if (!m_TlmCity.IsOn(Feature.VehicleRestrictions))
			{
				return;
			}
			if (m_TlmCity.IsSet(PolicyId.BusLanes))
			{
				action.m_Specification.m_RestrictedVehicles |= TlmBusLaneBan(in action.m_Specification);
			}
			// After the bus-lane policy, which knows a bus lane by a rule this may add.
			if (TlmTryFind(action.m_Owner, action.m_MiddleNode, m_TlmOwners, m_TlmRestrictions, out VehicleRestriction restriction))
			{
				TlmApply(in restriction, ref action.m_Specification, ref action.m_SecondarySpecification);
			}
		}
	}

	private partial struct UpdatePathEdgeJob
	{
		private void TlmRestrict(ref UpdateActionData action)
		{
			// A junction lane, which has no restriction of the player's.
			if (m_TlmEmergencyLanes.HasComponent(action.m_Owner))
			{
				TlmKeepForEmergencies(ref action.m_Specification, ref action.m_SecondarySpecification);
				return;
			}
			if (!m_TlmCity.IsOn(Feature.VehicleRestrictions))
			{
				return;
			}
			if (m_TlmCity.IsSet(PolicyId.BusLanes))
			{
				action.m_Specification.m_RestrictedVehicles |= TlmBusLaneBan(in action.m_Specification);
			}
			// After the bus-lane policy, which knows a bus lane by a rule this may add.
			if (TlmTryFind(action.m_Owner, action.m_MiddleNode, m_TlmOwners, m_TlmRestrictions, out VehicleRestriction restriction))
			{
				TlmApply(in restriction, ref action.m_Specification, ref action.m_SecondarySpecification);
			}
		}
	}
}

}
