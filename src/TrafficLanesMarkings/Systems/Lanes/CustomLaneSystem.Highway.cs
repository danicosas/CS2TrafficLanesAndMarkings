using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;

// TLM's part of the lane system for the policy "fixed lanes where highways split and merge"
// (PolicyId.HighwayLaneRules), as the highway rules of Traffic Manager: President Edition do it.
// Hand-written; CustomLaneSystem.Connectors.cs calls it, and TlmCenterLanes, the one call the
// generated half makes per junction with all lanes at hand.
//
// Where it applies: only one-way roads with the game's highway rules meet, three or more, and
// either one of them comes in or one goes out; no traffic lights, level crossing, roundabout or
// priority signs of the player's.
//
// The rule: all lanes that come in and all lanes that go out are counted from the inner side
// (left in right-hand traffic, right in left-hand traffic), over the roads side by side, and lane
// n leads into lane n. So at a split the inner road gets the inner lanes and the exit the outer
// ones, and at a merge the ramp's lanes come after those of the main road. When there are more
// lanes on one side, the outermost lane of the other takes the rest: it splits, or they merge
// into it.
//
// The game's recorded connections that fit are kept as they are, the others are dropped and the
// missing ones added. Lanes with connectors of the player's take no part; the player's arrows
// and lane-change rule come after this and win.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	// How far back along a road that comes in its place among the others is judged, in metres:
	// at the junction itself a ramp can already lie beside the main road.
	private const float kTlmHighwayLookBack = 10f;

	private partial struct UpdateLanesJob
	{
		/// <summary>Called for each junction before the game builds its car lanes: puts the car
		/// lanes that lead in into m_HighwaySources when the rule applies, and leaves the list
		/// empty otherwise.</summary>
		private void TlmHighwayJunction(LaneBuffer laneBuffer, NativeList<ConnectPosition> sources, NativeList<ConnectPosition> targets, bool isExcluded)
		{
			NativeList<ConnectPosition> highwaySources = laneBuffer.m_Tlm.m_HighwaySources;
			highwaySources.Clear();
			if (isExcluded || !m_TlmCity.IsSet(PolicyId.HighwayLaneRules))
			{
				return;
			}
			FixedList128Bytes<Entity> roadsIn = default;
			FixedList128Bytes<Entity> roadsOut = default;
			TlmAddRoads(ref roadsIn, sources);
			TlmAddRoads(ref roadsOut, targets);
			if (roadsIn.Length == 0 || roadsOut.Length == 0 || roadsIn.Length + roadsOut.Length < 3 || (roadsIn.Length > 1 && roadsOut.Length > 1))
			{
				return;
			}
			if (!TlmAreOneWayHighways(sources, roadsOut) || !TlmAreOneWayHighways(targets, roadsIn))
			{
				return;
			}
			for (int i = 0; i < sources.Length; i++)
			{
				ConnectPosition source = sources[i];
				if (TlmIsCarLane(source) && (source.m_LaneData.m_Flags & LaneFlags.Master) == 0)
				{
					highwaySources.Add(in source);
				}
			}
		}

		/// <summary>Whether every car lane in the list is one of a highway that has no lanes the
		/// other way (<paramref name="opposite"/>: the roads with such lanes), at a junction
		/// without signals.</summary>
		private bool TlmAreOneWayHighways(NativeList<ConnectPosition> lanes, FixedList128Bytes<Entity> opposite)
		{
			const CompositionFlags.General signals = CompositionFlags.General.TrafficLights | CompositionFlags.General.LevelCrossing | CompositionFlags.General.Roundabout;
			for (int i = 0; i < lanes.Length; i++)
			{
				ConnectPosition lane = lanes[i];
				if (!TlmIsCarLane(lane))
				{
					continue;
				}
				if ((lane.m_CompositionData.m_RoadFlags & Game.Prefabs.RoadFlags.UseHighwayRules) == 0)
				{
					return false;
				}
				if (m_PrefabCompositionData.TryGetComponent(lane.m_NodeComposition, out var composition) && (composition.m_Flags.m_General & signals) != 0)
				{
					return false;
				}
				for (int j = 0; j < opposite.Length; j++)
				{
					if (opposite[j] == lane.m_Owner)
					{
						return false;
					}
				}
			}
			return true;
		}

		/// <summary>Whether the rule applies at the junction being built. Priority signs of the
		/// player's end it, as in Traffic Manager: President Edition.</summary>
		private bool TlmHasHighwayRules(Entity owner, LaneBuffer laneBuffer)
		{
			if (laneBuffer.m_Tlm.m_HighwaySources.Length == 0)
			{
				return false;
			}
			return !(m_TlmCity.IsOn(Feature.PrioritySigns) && m_TlmSigns.TryGetBuffer(owner, out var signs) && signs.Length != 0);
		}

		/// <summary>The recorded connections of one road that comes in, put in order by the
		/// rule.</summary>
		private void TlmApplyHighway(NativeList<ConnectPosition> highwaySources, NativeList<TlmPendingLane> pending, NativeList<ConnectPosition> sourceBuffer, NativeList<ConnectPosition> targetBuffer, DynamicBuffer<LaneConnector> connectors, bool hasConnectors, RoadTypes roadPassThrough, CompositionFlags intersectionFlags, int yield)
		{
			int sourceCount = TlmCountCarLanes(sourceBuffer);
			int targetCount = TlmCountCarLanes(targetBuffer);
			if (sourceCount == 0 || targetCount == 0)
			{
				return;
			}
			int before = TlmLanesInside(highwaySources, sourceBuffer[0].m_GroupIndex, targetBuffer);
			int total = highwaySources.Length;
			NativeList<TlmPendingLane> lanes = new NativeList<TlmPendingLane>(8, Allocator.Temp);
			int lastSource = -1;
			int lastTarget = -1;
			ushort lastGroup = 0;
			int count = math.max(total, targetCount);
			for (int i = 0; i < count; i++)
			{
				int source = math.min(i, total - 1) - before;
				int target = math.min(i, targetCount - 1);
				if (source < 0 || source >= sourceCount)
				{
					continue;
				}
				// The buffers run from left to right.
				int sourceIndex = TlmNthCarLane(sourceBuffer, 0, sourceBuffer.Length, m_LeftHandTraffic ? (sourceCount - 1 - source) : source);
				int targetIndex = TlmNthCarLane(targetBuffer, 0, targetBuffer.Length, m_LeftHandTraffic ? (targetCount - 1 - target) : target);
				ConnectPosition sourcePosition = sourceBuffer[sourceIndex];
				ConnectPosition targetPosition = targetBuffer[targetIndex];
				// A second lane from, or into, one that has its lane on that road already.
				bool isExtra = lastSource >= 0 && lastGroup == targetPosition.m_GroupIndex && (lastSource == sourceIndex || lastTarget == targetIndex);
				lastSource = sourceIndex;
				lastTarget = targetIndex;
				lastGroup = targetPosition.m_GroupIndex;
				if ((hasConnectors && TlmHasConnectors(connectors, sourcePosition)) || (sourcePosition.m_RoadTypes & targetPosition.m_RoadTypes) == 0)
				{
					continue;
				}
				TlmPendingLane lane = TlmRecordedLike(pending, sourcePosition, targetPosition, sourceIndex, targetIndex, roadPassThrough, intersectionFlags, yield);
				lane.m_IsUnsafe = isExtra || lane.m_IsForbidden;
				lane.m_IsMergeLeft = isExtra && m_LeftHandTraffic;
				lane.m_IsMergeRight = isExtra && !m_LeftHandTraffic;
				lane.m_IsLeftLimit = sourceIndex == 0 && targetIndex == 0;
				lane.m_IsRightLimit = sourceIndex == sourceBuffer.Length - 1 && targetIndex == targetBuffer.Length - 1;
				lanes.Add(in lane);
			}
			for (int num = pending.Length - 1; num >= 0; num--)
			{
				if (TlmIsCarLane(pending[num].m_Source) && TlmIsCarLane(pending[num].m_Target))
				{
					pending.RemoveAtSwapBack(num);
				}
			}
			for (int j = 0; j < lanes.Length; j++)
			{
				TlmPendingLane lane2 = lanes[j];
				pending.Add(in lane2);
			}
			lanes.Dispose();
		}

		/// <summary>The connection the game recorded for these two lanes. Without one, a new
		/// connection that turns, yields and is banned like the game's other connections from
		/// this road to that one.</summary>
		private TlmPendingLane TlmRecordedLike(NativeList<TlmPendingLane> pending, ConnectPosition source, ConnectPosition target, int sourceIndex, int targetIndex, RoadTypes roadPassThrough, CompositionFlags intersectionFlags, int yield)
		{
			int like = -1;
			for (int i = 0; i < pending.Length; i++)
			{
				TlmPendingLane lane = pending[i];
				if (!lane.m_Counts || lane.m_Target.m_GroupIndex != target.m_GroupIndex || !TlmIsCarLane(lane.m_Source) || !TlmIsCarLane(lane.m_Target))
				{
					continue;
				}
				if (lane.m_SourceIndex == sourceIndex && lane.m_TargetIndex == targetIndex)
				{
					return lane;
				}
				like = i;
			}
			TlmPendingLane result;
			if (like >= 0)
			{
				result = pending[like];
			}
			else
			{
				bool isTurn = IsTurn(source, target, out var right, out var gentle, out var uturn);
				result = new TlmPendingLane
				{
					m_IntersectionFlags = intersectionFlags,
					m_RoadPassThrough = roadPassThrough,
					m_Yield = yield,
					m_IsTurn = isTurn,
					m_IsRight = right,
					m_IsGentle = gentle,
					m_IsUTurn = uturn,
					m_Counts = true
				};
			}
			result.m_Source = source;
			result.m_Target = target;
			result.m_Group = (uint)(source.m_GroupIndex | (target.m_GroupIndex << 16));
			result.m_SourceIndex = sourceIndex;
			result.m_TargetIndex = targetIndex;
			return result;
		}

		private static int TlmCountCarLanes(NativeList<ConnectPosition> buffer)
		{
			int count = 0;
			for (int i = 0; i < buffer.Length; i++)
			{
				if (TlmIsCarLane(buffer[i]))
				{
					count++;
				}
			}
			return count;
		}

		/// <summary>How many of the lanes that lead in lie on the inner side of the road
		/// <paramref name="group"/>.</summary>
		private int TlmLanesInside(NativeList<ConnectPosition> highwaySources, ushort group, NativeList<ConnectPosition> targetBuffer)
		{
			float2 position = default;
			float2 direction = default;
			int targetCount = 0;
			for (int i = 0; i < targetBuffer.Length; i++)
			{
				ConnectPosition target = targetBuffer[i];
				if (TlmIsCarLane(target))
				{
					position += target.m_Position.xz;
					// The tangent of a lane that leads out points back into the junction.
					direction -= math.normalizesafe(target.m_Tangent.xz);
					targetCount++;
				}
			}
			position /= (float)math.max(1, targetCount);
			direction = math.normalizesafe(direction);
			float side = TlmSide(highwaySources, group, position, direction);
			int count = 0;
			for (int j = 0; j < highwaySources.Length; j++)
			{
				ushort other = highwaySources[j].m_GroupIndex;
				if (other == group)
				{
					continue;
				}
				float otherSide = TlmSide(highwaySources, other, position, direction);
				bool isLeft = otherSide < side || (otherSide == side && other < group);
				if (isLeft != m_LeftHandTraffic)
				{
					count++;
				}
			}
			return count;
		}

		/// <summary>From which side a road joins the one that goes out: the angle between
		/// straight behind it and the road, below zero on the left.</summary>
		private static float TlmSide(NativeList<ConnectPosition> highwaySources, ushort group, float2 position, float2 direction)
		{
			float2 from = default;
			for (int i = 0; i < highwaySources.Length; i++)
			{
				ConnectPosition source = highwaySources[i];
				if (source.m_GroupIndex == group)
				{
					from += source.m_Position.xz - source.m_Tangent.xz * kTlmHighwayLookBack - position;
				}
			}
			return math.atan2(math.dot(MathUtils.Right(direction), from), 0f - math.dot(direction, from));
		}
	}
}

}
