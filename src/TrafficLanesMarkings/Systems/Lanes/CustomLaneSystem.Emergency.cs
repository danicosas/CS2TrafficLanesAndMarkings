using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Tool;
using CarLane = Game.Net.CarLane;
using Edge = Game.Net.Edge;

// TLM's part of the lane system for the policy "emergency vehicles ignore lane connectors"
// (PolicyId.EmergencyIgnoreConnectors). Hand-written; CustomLaneSystem.Connectors.cs and three
// calls in the generated half use it ("TLM:" there).
//
// The connections the game asked for and the player's lane connectors or lane arrows took away
// (the arrows of the turning-lane policy too) are built after all, next to the others and for
// emergency vehicles on a call only. In Traffic Manager: President Edition a vehicle on a call
// ignores lane arrows as well (LaneArrowManager.EXT_VEHICLE_TYPES); its connectors bind everyone.
// Not brought back, because it is not theirs: a turn a center turn lane or the highway rule
// moved elsewhere, and a U-turn the approach's rule or the policy bans.
//
// Who may drive on such a lane is a matter of its path edge
// (CustomLanesModifiedSystem.Emergency.cs, EmergencyRouteSystem). The game picks a vehicle's lane
// only among the lanes of the group its route goes through (CarLaneSelectIterator), and there it
// has no way to keep one lane for one kind of vehicle. So these lanes are a group of their own,
// with their own master lane, and nobody else's route ever has it.
//
// What keeps them out of everything else:
//   - They are Unsafe, as the game's own lanes that are there but do not count. The game leaves
//     those out where it works out the arrows, merges and approach of a road's lanes
//     (LaneOverlapSystem.CollectLaneDirectionsJob), signs (SecondaryObjectSystem), stops and
//     driveways, and how many lanes a lane crosses. Not Forbidden: that brings arrows and
//     no-turn signs (SecondaryObjectSystem.AddNodeLanes). Only a master lane is, which no sign looks at.
//   - They have the flags of a stop sign and of a yield sign. No lane of the game has both, so it
//     is theirs to give way to every lane of regular traffic they cross, one with a stop sign
//     included (LaneOverlapSystem.CheckOverlaps compares the first, then the second), and
//     nobody slows down for an empty one. A vehicle on a call goes first there by its own
//     priority (VehicleUtils.GetPriority), as at any stop sign.
//   - They have no signal, so they are in no signal group
//     (TrafficLightInitializationSystem.FillLaneBuffers). A vehicle on a call does not wait at a
//     red light anyway (CarLaneSpeedIterator.IterateNextLane). The one signal it does wait at is
//     that of a moveable bridge, so there they have it: it stops the vehicle at the open bridge,
//     and the bridge waits until they are empty (TrafficLightSystem.IsEmpty). They add no phase:
//     a bridge has its fixed groups, and a lane belongs to that of the road it comes from
//     (ProcessMoveableBridgeLanes).
//   - They carry the tag EmergencyLane, which TLM's marking pass and lane tools skip, and have
//     nothing to draw.
//   - Their group numbers come after all others in the junction's list of lanes, and their lane
//     indices are out of the game's range, so the other lanes are the same with and without them.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	// Added to a group number. The game's are a road's lane group and, above it, the number of the
	// road at the junction, for the source and for the target (GetNodeConnectPositions).
	private const uint kTlmEmergencyGroup = 0x80000000u;

	// The game counts a junction's lanes from 0, with 256 for each road that comes in.
	private const int kTlmEmergencyIndex = 0x8000;

	// CreateNodeLane's number for a stop sign (TlmYield).
	private const int kTlmStop = 2;

	/// <summary>Whether lanes for emergency vehicles are built now: the policy is set, and
	/// TLM's own system makes the path edges. Without it such a lane would be open to
	/// everyone.</summary>
	public static bool EmergencyLanesOn => CitySettingsSystem.IsSet(PolicyId.EmergencyIgnoreConnectors)
		&& !Mod.Settings.UseVanillaLanesModifiedSystem && !ModConflicts.IsToolBlocked(VehicleRestrictionToolSystem.kToolKey);

	private partial struct UpdateLanesJob
	{
		/// <summary>Leaves in <paramref name="removed"/> the car connections of one source group
		/// that are not among those that get built (<paramref name="pending"/>).</summary>
		private static void TlmKeepRemoved(NativeList<TlmPendingLane> removed, NativeList<TlmPendingLane> pending, bool uTurnBanned)
		{
			for (int num = removed.Length - 1; num >= 0; num--)
			{
				TlmPendingLane lane = removed[num];
				if (!TlmIsCarLane(lane.m_Source) || !TlmIsCarLane(lane.m_Target) || (uTurnBanned && lane.m_IsUTurn) || TlmHasPending(pending, lane.m_SourceIndex, lane.m_TargetIndex))
				{
					removed.RemoveAtSwapBack(num);
				}
			}
		}

		/// <summary>Where two roads meet end to end the game joins lanes that touch without a
		/// lane in between, and the two carriageways with them: everyone passes there, and there
		/// is nothing a lane of its own could lead over.</summary>
		private static void TlmForgetRemoved(NativeList<TlmPendingLane> removed, uint group)
		{
			for (int num = removed.Length - 1; num >= 0; num--)
			{
				if (removed[num].m_Group == group)
				{
					removed.RemoveAtSwapBack(num);
				}
			}
		}

		/// <summary>Called when the game is through with one source group, master lanes included:
		/// builds what TlmEndGroup left in m_Removed. <paramref name="source"/> and
		/// <paramref name="targets"/> are the lanes routes are planned on: the master lane of a
		/// carriageway, or its only lane. <paramref name="random"/> is a copy, so what the game
		/// draws after this stays the same.</summary>
		private void TlmEmergencyLanes(int jobIndex, int firstLaneIndex, Unity.Mathematics.Random random, Entity owner, LaneBuffer laneBuffer, NativeList<MiddleConnection> middleConnections, ConnectPosition source, NativeList<ConnectPosition> targets, CompositionFlags intersectionFlags, Temp ownerTemp)
		{
			NativeList<TlmPendingLane> removed = laneBuffer.m_Tlm.m_Removed;
			if (removed.Length == 0)
			{
				return;
			}
			NativeArray<int> forEmergencies = laneBuffer.m_Tlm.m_ForEmergencies;
			forEmergencies[0] = 1;
			removed.Sort<TlmPendingLane, TlmPendingComparer>(default);
			int nodeLaneIndex = kTlmEmergencyIndex | firstLaneIndex;
			int num = 0;
			while (num < removed.Length)
			{
				TlmPendingLane first = removed[num];
				ushort laneIndex = 0;
				bool any = false;
				// The game's penalty for a turn banned with the road tool, when there is nothing else.
				bool isForbidden = true;
				for (; num < removed.Length && removed[num].m_Group == first.m_Group; num++)
				{
					TlmPendingLane lane = removed[num];
					if (TlmEmergencyLane(jobIndex, ref nodeLaneIndex, ref random, owner, laneBuffer, middleConnections, lane.m_Source, lane.m_Target, intersectionFlags, first.m_Group, ++laneIndex, isForbidden: false, ownerTemp))
					{
						any = true;
						isForbidden &= lane.m_IsForbidden;
					}
				}
				for (int i = 0; i < targets.Length && any; i++)
				{
					ConnectPosition target = targets[i];
					if (target.m_GroupIndex == first.m_Target.m_GroupIndex && (target.m_RoadTypes & source.m_RoadTypes) != 0 && ((source.m_LaneData.m_Flags | target.m_LaneData.m_Flags) & LaneFlags.Master) != 0)
					{
						TlmEmergencyLane(jobIndex, ref nodeLaneIndex, ref random, owner, laneBuffer, middleConnections, source, target, intersectionFlags, first.m_Group, 0, isForbidden, ownerTemp);
						break;
					}
				}
			}
			removed.Clear();
			forEmergencies[0] = 0;
		}

		private bool TlmEmergencyLane(int jobIndex, ref int nodeLaneIndex, ref Unity.Mathematics.Random random, Entity owner, LaneBuffer laneBuffer, NativeList<MiddleConnection> middleConnections, ConnectPosition source, ConnectPosition target, CompositionFlags intersectionFlags, uint group, ushort laneIndex, bool isForbidden, Temp ownerTemp)
		{
			intersectionFlags.m_General &= ~CompositionFlags.General.TrafficLights;
			// Tracks in two lanes connect only when they are of one kind (CanConnectTrack), and
			// trams are not to follow here.
			source.m_TrackTypes = TrackTypes.None;
			target.m_TrackTypes = TrackTypes.Tram;
			// The game puts a sign where a lane leads into a road with another speed limit, or
			// onto a highway.
			source.m_CompositionData.m_SpeedLimit = target.m_CompositionData.m_SpeedLimit;
			source.m_CompositionData.m_RoadFlags |= target.m_CompositionData.m_RoadFlags & Game.Prefabs.RoadFlags.UseHighwayRules;
			bool isTurn = IsTurn(source, target, out var right, out var gentle, out var uturn);
			float curviness = -1f;
			bool isSkipped = false;
			return CreateNodeLaneVanilla(jobIndex, ref nodeLaneIndex, ref random, ref curviness, ref isSkipped, owner, laneBuffer, middleConnections, source, target, intersectionFlags, group | kTlmEmergencyGroup, laneIndex, isUnsafe: true, isForbidden, isTemp: false, trackOnly: false, kTlmStop, ownerTemp, isTurn, right, gentle, uturn, isRoundabout: false, isLeftLimit: false, isRightLimit: false, isMergeLeft: false, isMergeRight: false, fixedTangents: false, RoadTypes.None);
		}

		/// <summary>Whether the lane that is being created is one of these.</summary>
		private static bool TlmIsForEmergencies(LaneBuffer laneBuffer)
		{
			return laneBuffer.m_Tlm.m_ForEmergencies[0] != 0;
		}

		/// <summary>Called for each junction lane when its flags are settled: what one for
		/// emergency vehicles has of a signal and of the right of way (see the top of this
		/// file).</summary>
		private void TlmEmergencyRules(LaneBuffer laneBuffer, Entity node, ref bool hasSignal, ref CarLane carLane)
		{
			if (!TlmIsForEmergencies(laneBuffer))
			{
				return;
			}
			hasSignal &= TlmIsAtWater(node);
			carLane.m_Flags |= CarLaneFlags.Yield;
		}

		/// <summary>Whether a waterway meets the junction, which is where moveable bridges are:
		/// looked for as CompositionSelectSystem.GetNodeFlags does for a level crossing, also at
		/// the end of the road the junction is part of.</summary>
		private bool TlmIsAtWater(Entity node)
		{
			if (TlmMeetsWaterway(node))
			{
				return true;
			}
			if (!m_OwnerData.TryGetComponent(node, out Owner owner) || !m_EdgeData.TryGetComponent(owner.m_Owner, out Edge edge))
			{
				return false;
			}
			float3 position = m_NodeData[node].m_Position;
			Curve curve = m_CurveData[owner.m_Owner];
			bool isStart = math.distancesq(position, curve.m_Bezier.a) <= math.distancesq(position, curve.m_Bezier.d);
			return TlmMeetsWaterway(isStart ? edge.m_Start : edge.m_End);
		}

		private bool TlmMeetsWaterway(Entity node)
		{
			EdgeIterator edges = new EdgeIterator(Entity.Null, node, m_Edges, m_EdgeData, m_TempData, m_HiddenData);
			while (edges.GetNext(out EdgeIteratorValue value))
			{
				if (m_PrefabGeometryData.TryGetComponent(m_PrefabRefData[value.m_Edge].m_Prefab, out NetGeometryData geometry) && (geometry.m_MergeLayers & Layer.Waterway) != 0)
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>Called for each new junction lane. One the game finds again in the next
		/// rebuild has the tag already: its lane index is that of no other lane.</summary>
		private void TlmMarkEmergency(int jobIndex, LaneBuffer laneBuffer, Entity lane)
		{
			if (TlmIsForEmergencies(laneBuffer))
			{
				m_CommandBuffer.AddComponent<EmergencyLane>(jobIndex, lane, default);
				m_CommandBuffer.RemoveComponent(jobIndex, lane, in m_HideLaneTypes);
			}
		}
	}
}

}
