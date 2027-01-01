using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using CarLane = Game.Net.CarLane;

// TLM's part of the lane system for roads with a center turn lane: a car lane driven both ways
// between the through lanes of the two directions (Systems/Prefabs/TurnLaneRoadSystem.cs makes
// such road types). Everything here is hand-written; the generated half (CustomLaneSystem.cs)
// calls it where the port script put "TLM:" lines (5i there). A road is known by its lanes, not
// by its name, so a road of another author with such a lane works the same way; every other road
// is built as before.
//
// The game would treat the lane as an ordinary one. What is different here:
//   1. Along the road, short lanes lead from the through lane beside the center lane into it
//      (TlmCreateEntries), made the way the game makes the short lanes into driveways. That is
//      where vehicles pull in. The last entry leaves room to wait before the next junction; the
//      first one ends an entry length further from its junction than the last one of the other
//      direction, so that vehicles of the two directions pull in past each other and not head
//      on. A road too short for both has none, and is then built as if the center lane were not
//      there for the through traffic: direct crossings (2) and turns (4) stay.
//   2. A driveway on the far side is left out of the reach of the through lanes, except before
//      the first entry (TlmCrossesCenter): vehicles turn into it from the center lane. Vehicles
//      that leave a driveway keep the game's lanes to both directions, because nothing leads
//      from the center lane back into the through lanes; that is also what keeps through traffic
//      out of it.
//   3. The curve between a driveway and the center lane is turned where the game bends it for
//      the wrong direction (TlmTurnCenter): it fits the curve to the way the lane is drawn, but
//      the vehicles that turn across oncoming traffic there drive against it on one side.
//   4. At a junction the center lane leads only into turns across oncoming traffic: left, or
//      right in left-hand traffic. Nothing leads into it there, because vehicles wait in it
//      facing that way. On a road with entries the through lanes beside it keep those turns as
//      a last resort, for vehicles that start behind the last entry (TlmApplyCenter): built the
//      way the game builds a turn the player banned with the road tool, which costs so much on
//      the way that everyone else takes the center lane. The player's arrows and connectors on
//      those lanes come after this and win.
//   5. Where a road only goes on in another piece of road, the center lane leads into the center
//      lane and nowhere else. Where the next road has none, and at a roundabout, it ends.
//   6. The center lane's own speed is half the road's, so it is never the quicker way
//      (TlmEdgeSpeed); a speed limit the player sets on the lane itself counts as it is.
//   7. It has a carriageway number of its own on the lanes (TlmCarriageway), so the game does
//      not end trips in it at buildings without a driveway, nor start them there.
//
// Tool previews (temporary copies) of a junction are left to the game, as in
// CustomLaneSystem.Connectors.cs; the junction itself is built again when the preview is applied.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	// Lengths in metres, along the center lane.
	private const float kTlmEntryLength = 20f;

	// Room for waiting vehicles between the last entry and the next junction.
	private const float kTlmWaitLength = 16f;

	// From the end of the road to where the first entry has reached the center lane. The last
	// entry of the other direction begins at this place and ends at kTlmWaitLength: the two run
	// beside each other, a lane's width apart, and the vehicles leave them in opposite directions.
	private const float kTlmFirstEntry = kTlmWaitLength + kTlmEntryLength;

	// Between two entries, about.
	private const float kTlmEntrySpacing = 40f;

	// What a turn into a driveway takes before the driveway: the game starts it the square root
	// of the distance away (CreateEdgeConnectionLane), 6 m for a driveway 36 m from the lane.
	private const float kTlmTurnLength = 6f;

	private const float kTlmCenterSpeed = 0.5f;

	// Not a number the game gives: it counts carriageways from 0.
	private const ushort kTlmCenterCarriageway = 0x80;

	/// <summary>A road with a center turn lane, by the lanes of its composition: the center lane,
	/// and the through lane nearest to it on either side, one that runs with the road and one
	/// that runs against it (LaneFlags.Invert).</summary>
	private struct TlmTurnLaneRoad
	{
		public NetCompositionLane m_Center;

		public NetCompositionLane m_With;

		public NetCompositionLane m_Against;
	}

	/// <summary>The center lane of one road at the junction being built.</summary>
	private struct TlmCenterLane
	{
		public ConnectPosition m_Position;

		// Three or more roads meet here; otherwise the road only goes on.
		public bool m_IsJunction;

		// The through lanes beside it make the turns across oncoming traffic only as a last
		// resort.
		public bool m_TakesTurns;
	}

	/// <summary>An entry on its way through the game's CreateEdgeConnectionLane, which makes the
	/// lane's entity: what TlmEntry puts in place of the course the game works out.</summary>
	private struct TlmEntryLane
	{
		public Curve m_Curve;

		public PathNode m_StartNode;

		public PathNode m_EndNode;

		public bool m_IsSet;
	}

	private partial struct UpdateLanesJob
	{
		private bool TlmTryGetTurnLane(Entity composition, out TlmTurnLaneRoad road)
		{
			road = default;
			if (!m_PrefabCompositionLanes.TryGetBuffer(composition, out var lanes))
			{
				return false;
			}
			const LaneFlags kind = LaneFlags.Slave | LaneFlags.Master | LaneFlags.Road | LaneFlags.Track | LaneFlags.Twoway | LaneFlags.BicyclesOnly;
			int center = -1;
			for (int i = 0; i < lanes.Length && center < 0; i++)
			{
				if ((lanes[i].m_Flags & kind) == (LaneFlags.Road | LaneFlags.Twoway) && TlmIsForCars(lanes[i]))
				{
					center = i;
				}
			}
			if (center < 0)
			{
				return false;
			}
			road.m_Center = lanes[center];
			float nearestWith = float.MaxValue;
			float nearestAgainst = float.MaxValue;
			for (int j = 0; j < lanes.Length; j++)
			{
				NetCompositionLane lane = lanes[j];
				if ((lane.m_Flags & (LaneFlags.Master | LaneFlags.Road | LaneFlags.Twoway | LaneFlags.BicyclesOnly)) != LaneFlags.Road || lane.m_Carriageway != road.m_Center.m_Carriageway || !TlmIsForCars(lane))
				{
					continue;
				}
				float distance = math.abs(lane.m_Position.x - road.m_Center.m_Position.x);
				if ((lane.m_Flags & LaneFlags.Invert) == 0)
				{
					if (distance < nearestWith)
					{
						nearestWith = distance;
						road.m_With = lane;
					}
				}
				else if (distance < nearestAgainst)
				{
					nearestAgainst = distance;
					road.m_Against = lane;
				}
			}
			return nearestWith != float.MaxValue && nearestAgainst != float.MaxValue
				&& (road.m_With.m_Position.x - road.m_Center.m_Position.x) * (road.m_Against.m_Position.x - road.m_Center.m_Position.x) < 0f;
		}

		private bool TlmIsForCars(NetCompositionLane lane)
		{
			return m_CarLaneData.TryGetComponent(lane.m_Lane, out var carLane) && (carLane.m_RoadTypes & RoadTypes.Car) != 0;
		}

		/// <summary>Whether <paramref name="lane"/> is the center turn lane of its road.</summary>
		private bool TlmIsCenter(Entity composition, NetCompositionLane lane)
		{
			return (lane.m_Flags & (LaneFlags.Road | LaneFlags.Twoway)) == (LaneFlags.Road | LaneFlags.Twoway) && TlmTryGetTurnLane(composition, out var road) && road.m_Center.m_Index == lane.m_Index;
		}

		private bool TlmIsCenterOf(Entity edge, NetCompositionLane lane)
		{
			return (lane.m_Flags & LaneFlags.Twoway) != 0 && m_CompositionData.TryGetComponent(edge, out var composition) && TlmIsCenter(composition.m_Edge, lane);
		}

		/// <summary>How many entries a road of this length has in each direction; 0 when an entry
		/// and the room to wait do not both fit.</summary>
		private static int TlmEntryCount(float length)
		{
			float span = length - kTlmFirstEntry - kTlmWaitLength;
			return span < 0f ? 0 : 1 + (int)math.round(span / kTlmEntrySpacing);
		}

		/// <summary>Where an entry has reached the center lane, in metres from the end of the road
		/// its traffic comes from. Every entry of one direction ends an entry length away from
		/// one of the other direction; a single one lies around the middle of the road for that.</summary>
		private static float TlmEntryEnd(float length, int index, int count)
		{
			if (count == 1)
			{
				return (length + kTlmEntryLength) * 0.5f;
			}
			return kTlmFirstEntry + (length - kTlmFirstEntry - kTlmWaitLength) * index / (count - 1);
		}

		// ---- Along the road ----

		/// <summary>Half the road's speed for the center lane, unless the player gave that lane a
		/// speed limit; every other lane has the speed TlmSpeed gives it.</summary>
		private float TlmEdgeSpeed(Entity edge, NetCompositionLane lane, float speed)
		{
			speed = TlmSpeed(edge, lane, speed);
			if (!TlmIsCenterOf(edge, lane))
			{
				return speed;
			}
			if (m_TlmCity.IsOn(Feature.SpeedLimits) && m_TlmSpeeds.TryGetBuffer(edge, out var limits))
			{
				for (int i = 0; i < limits.Length; i++)
				{
					if (limits[i].lane == lane.m_Index)
					{
						return speed;
					}
				}
			}
			return speed * kTlmCenterSpeed;
		}

		/// <summary>What to add to the carriageway number of a lane along a road
		/// (CarLane.m_CarriagewayGroup).</summary>
		private ushort TlmCarriageway(Entity edge, NetCompositionLane lane)
		{
			return TlmIsCenterOf(edge, lane) ? kTlmCenterCarriageway : (ushort)0;
		}

		/// <summary>How far to the right of the middle of the road a side connection starts, as
		/// CreateEdgeConnectionLanes works it out.</summary>
		private float TlmOffset(Entity edge, ConnectPosition connectPosition)
		{
			Bezier4x3 bezier = m_CurveData[edge].m_Bezier;
			float2 right = math.normalizesafe(MathUtils.Right(MathUtils.Tangent(bezier, connectPosition.m_CurvePosition).xz));
			return math.dot(right, (connectPosition.m_Position - MathUtils.Position(bezier, connectPosition.m_CurvePosition)).xz);
		}

		/// <summary>Whether the game is about to lead a through lane straight across the center
		/// lane into a driveway that vehicles can reach from the center lane.</summary>
		private bool TlmCrossesCenter(Entity edge, Segment start, Segment end, NetCompositionLane lane, ConnectPosition connectPosition, bool isSource)
		{
			if (isSource || (lane.m_Flags & (LaneFlags.Road | LaneFlags.Twoway)) != LaneFlags.Road || (connectPosition.m_RoadTypes & RoadTypes.Car) == 0)
			{
				return false;
			}
			if (!m_CompositionData.TryGetComponent(edge, out var composition) || !TlmTryGetTurnLane(composition.m_Edge, out var road))
			{
				return false;
			}
			bool isAgainst = (lane.m_Flags & LaneFlags.Invert) != 0;
			NetCompositionLane beside = isAgainst ? road.m_Against : road.m_With;
			float center = road.m_Center.m_Position.x;
			if (beside.m_Group != lane.m_Group || (beside.m_Position.x - center) * (TlmOffset(edge, connectPosition) - center) >= 0f)
			{
				return false;
			}
			float length = start.middleLength + end.middleLength;
			int count = TlmEntryCount(length);
			if (count == 0)
			{
				return false;
			}
			float toStart = MathUtils.Distance(MathUtils.Lerp(start.m_Left, start.m_Right, 0.5f), connectPosition.m_Position, out var t);
			float toEnd = MathUtils.Distance(MathUtils.Lerp(end.m_Left, end.m_Right, 0.5f), connectPosition.m_Position, out var t2);
			float along = toStart <= toEnd ? start.middleLength * t : start.middleLength + end.middleLength * t2;
			return (isAgainst ? length - along : along) >= TlmEntryEnd(length, 0, count) + kTlmTurnLength;
		}

		/// <summary>Turns the center lane round for the curve between it and a driveway, where the
		/// vehicles that use the curve drive against the way the lane is drawn: they turn across
		/// oncoming traffic, so the driveway is on their left, on their right in left-hand
		/// traffic. The caller turns the place on the lane back.</summary>
		private bool TlmTurnCenter(Entity edge, ref NetCompositionLane lane, ConnectPosition connectPosition)
		{
			if (!TlmIsCenterOf(edge, lane))
			{
				return false;
			}
			bool isRight = (TlmOffset(edge, connectPosition) > lane.m_Position.x) == ((lane.m_Flags & LaneFlags.Invert) == 0);
			if (isRight == m_LeftHandTraffic)
			{
				return false;
			}
			lane.m_Flags ^= LaneFlags.Invert;
			return true;
		}

		/// <summary>The same for a driveway that meets the road where two pieces of it join. Only
		/// a center lane that goes on is driven both ways there.</summary>
		private bool TlmTurnCenter(LaneBuffer laneBuffer, ref MiddleConnection connection)
		{
			NativeList<TlmCenterLane> centers = laneBuffer.m_Tlm.m_Centers;
			if (centers.Length == 0 || centers[0].m_IsJunction || (connection.m_TargetFlags & (LaneFlags.Slave | LaneFlags.Master | LaneFlags.Road | LaneFlags.Twoway)) != (LaneFlags.Road | LaneFlags.Twoway))
			{
				return false;
			}
			Bezier4x3 bezier = connection.m_TargetCurve.m_Bezier;
			float2 aside = (connection.m_ConnectPosition.m_Position - MathUtils.Position(bezier, connection.m_TargetCurvePos)).xz;
			bool isRight = math.dot(MathUtils.Right(MathUtils.Tangent(bezier, connection.m_TargetCurvePos).xz), aside) > 0f;
			if (isRight == m_LeftHandTraffic)
			{
				return false;
			}
			connection.m_TargetCurve.m_Bezier = MathUtils.Invert(bezier);
			connection.m_TargetCurvePos = 1f - connection.m_TargetCurvePos;
			return true;
		}

		/// <summary>Creates the entries of a road with a center turn lane. Where the through lanes
		/// share a path-finding lane (master), an entry is two lanes like a driveway's connection:
		/// one from the lane beside the center lane for driving, one from the master for planning,
		/// in one group.</summary>
		private void TlmCreateEntries(int jobIndex, ref int edgeLaneIndex, ref int connectionIndex, ref Unity.Mathematics.Random random, Entity owner, LaneBuffer laneBuffer, Entity composition, EdgeGeometry geometry, Segment combinedSegment, bool isSingleCurve, bool isTemp, Temp ownerTemp)
		{
			if (!TlmTryGetTurnLane(composition, out var road))
			{
				return;
			}
			float length = geometry.m_Start.middleLength + geometry.m_End.middleLength;
			int count = TlmEntryCount(length);
			if (count == 0)
			{
				return;
			}
			NetCompositionData prefabCompositionData = m_PrefabCompositionData[composition];
			CompositionData compositionData = GetCompositionData(composition);
			DynamicBuffer<NetCompositionLane> lanes = m_PrefabCompositionLanes[composition];
			NativeArray<TlmEntryLane> entry = laneBuffer.m_Tlm.m_Entry;
			for (int i = 0; i < 2; i++)
			{
				NetCompositionLane beside = i == 0 ? road.m_With : road.m_Against;
				for (int j = 0; j < count; j++)
				{
					float2 share = new float2(0f - kTlmEntryLength, 0f) + TlmEntryEnd(length, j, count);
					share = math.select(share, length - share, i != 0) / length;
					TlmPlace(owner, geometry, combinedSegment, isSingleCurve, prefabCompositionData, road.m_Center, share.y, i != 0, out var endPosition, out var endTangent, out var endNode);
					// Not a driveway: no road types, which keeps TlmCrossesCenter off it.
					ConnectPosition target = new ConnectPosition
					{
						m_LaneData = road.m_Center,
						m_Owner = owner,
						m_Position = endPosition,
						m_Tangent = -endTangent
					};
					for (int k = 0; k < lanes.Length; k++)
					{
						NetCompositionLane lane = lanes[k];
						if (lane.m_Index != beside.m_Index && ((lane.m_Flags & LaneFlags.Master) == 0 || lane.m_Group != beside.m_Group))
						{
							continue;
						}
						TlmPlace(owner, geometry, combinedSegment, isSingleCurve, prefabCompositionData, lane, share.x, i != 0, out var startPosition, out var startTangent, out var startNode);
						Curve curve = new Curve
						{
							m_Bezier = NetUtils.FitCurve(startPosition, startTangent, endTangent, endPosition)
						};
						curve.m_Length = MathUtils.Length(curve.m_Bezier);
						entry[0] = new TlmEntryLane
						{
							m_Curve = curve,
							m_StartNode = startNode,
							m_EndNode = endNode,
							m_IsSet = true
						};
						CreateEdgeConnectionLane(jobIndex, ref edgeLaneIndex, ref random, owner, laneBuffer, geometry.m_Start, geometry.m_End, prefabCompositionData, compositionData, lane, target, connectionIndex, isSingleCurve, useGroundPosition: false, isSource: false, isTemp, ownerTemp);
					}
					connectionIndex++;
				}
			}
			entry[0] = default;
		}

		/// <summary>The point of a lane at a share of the road's length, counted along the road;
		/// the direction of travel there, and the lane's path node, whose place is counted along
		/// the lane. Lanes and path nodes lie as CreateEdgeLane puts them: one lane for the whole
		/// road, or one for each half.</summary>
		private static void TlmPlace(Entity owner, EdgeGeometry geometry, Segment combinedSegment, bool isSingleCurve, NetCompositionData prefabCompositionData, NetCompositionLane lane, float share, bool isAgainst, out float3 position, out float3 tangent, out PathNode pathNode)
		{
			Segment segment = combinedSegment;
			byte segmentIndex = 2;
			if (!isSingleCurve)
			{
				float half = geometry.m_Start.middleLength / (geometry.m_Start.middleLength + geometry.m_End.middleLength);
				if (share < half)
				{
					segment = geometry.m_Start;
					segmentIndex = 1;
					share /= half;
				}
				else
				{
					segment = geometry.m_End;
					segmentIndex = 3;
					share = (share - half) / (1f - half);
				}
			}
			Bezier4x3 bezier = MathUtils.Lerp(segment.m_Left, segment.m_Right, lane.m_Position.x / math.max(1f, prefabCompositionData.m_Width) + 0.5f);
			position = MathUtils.Position(bezier, share);
			position.y += lane.m_Position.y;
			tangent = MathUtils.Tangent(bezier, share);
			tangent = MathUtils.Normalize(tangent, tangent.xz);
			tangent = math.select(tangent, -tangent, isAgainst);
			pathNode = new PathNode(owner, lane.m_Index, segmentIndex, math.select(share, 1f - share, (lane.m_Flags & LaneFlags.Invert) != 0));
		}

		/// <summary>Called by CreateEdgeConnectionLane before it makes the lane's entity: puts an
		/// entry's own course in. Vehicles signal, and give way to those already in the center
		/// lane.</summary>
		private void TlmEntry(LaneBuffer laneBuffer, ref Lane lane, ref Curve curve, ref CarLane carLane, float width)
		{
			TlmEntryLane entry = laneBuffer.m_Tlm.m_Entry[0];
			if (!entry.m_IsSet)
			{
				return;
			}
			lane.m_StartNode = entry.m_StartNode;
			lane.m_EndNode = entry.m_EndNode;
			curve = entry.m_Curve;
			carLane.m_Curviness = NetUtils.CalculateCurviness(curve, width);
			carLane.m_CarriagewayGroup |= kTlmCenterCarriageway;
			// Not a side connection: the game keeps road arrows and signs off those.
			carLane.m_Flags &= ~(CarLaneFlags.SideConnection | CarLaneFlags.TurnLeft | CarLaneFlags.TurnRight);
			carLane.m_Flags |= CarLaneFlags.Yield | (m_LeftHandTraffic ? CarLaneFlags.TurnRight : CarLaneFlags.TurnLeft);
		}

		// ---- Where roads meet ----

		/// <summary>Called for each junction before the game builds its car lanes, with all lanes
		/// that lead in and out. Takes the center lanes out of the lists where they do not belong
		/// and keeps the others for the source groups (TlmApplyCenter).</summary>
		private void TlmCenterLanes(LaneBuffer laneBuffer, NativeList<ConnectPosition> sources, NativeList<ConnectPosition> targets, bool isRoundabout, bool isTemp)
		{
			TlmHighwayJunction(laneBuffer, sources, targets, isRoundabout || isTemp);
			NativeList<TlmCenterLane> centers = laneBuffer.m_Tlm.m_Centers;
			centers.Clear();
			if (isTemp)
			{
				return;
			}
			for (int i = 0; i < sources.Length; i++)
			{
				if (TlmIsCenter(sources[i].m_EdgeComposition, sources[i].m_LaneData))
				{
					centers.Add(new TlmCenterLane
					{
						m_Position = sources[i]
					});
				}
			}
			if (centers.Length == 0)
			{
				return;
			}
			FixedList128Bytes<Entity> roads = default;
			TlmAddRoads(ref roads, sources);
			TlmAddRoads(ref roads, targets);
			bool isJunction = !isRoundabout && roads.Length > 2;
			bool goesOn = !isRoundabout && !isJunction && centers.Length > 1;
			if (!goesOn)
			{
				TlmRemoveCenters(targets, centers);
			}
			if (!goesOn && !isJunction)
			{
				TlmRemoveCenters(sources, centers);
				centers.Clear();
				return;
			}
			for (int j = 0; j < centers.Length; j++)
			{
				TlmCenterLane center = centers[j];
				center.m_IsJunction = isJunction;
				if (isJunction && m_EdgeGeometryData.TryGetComponent(center.m_Position.m_Owner, out var geometry))
				{
					center.m_TakesTurns = TlmEntryCount(geometry.m_Start.middleLength + geometry.m_End.middleLength) != 0;
				}
				centers[j] = center;
			}
		}

		private static void TlmAddRoads(ref FixedList128Bytes<Entity> roads, NativeList<ConnectPosition> positions)
		{
			for (int i = 0; i < positions.Length; i++)
			{
				ConnectPosition position = positions[i];
				bool skip = !TlmIsCarLane(position) || roads.Length == roads.Capacity;
				for (int j = 0; j < roads.Length && !skip; j++)
				{
					skip = roads[j] == position.m_Owner;
				}
				if (!skip)
				{
					roads.Add(position.m_Owner);
				}
			}
		}

		private static void TlmRemoveCenters(NativeList<ConnectPosition> positions, NativeList<TlmCenterLane> centers)
		{
			int count = 0;
			for (int i = 0; i < positions.Length; i++)
			{
				ConnectPosition position = positions[i];
				if (!TlmIsCenterAt(centers, position))
				{
					positions[count++] = position;
				}
			}
			positions.RemoveRange(count, positions.Length - count);
		}

		/// <summary>The center lane of the road end <paramref name="position"/> belongs to, or
		/// -1.</summary>
		private static int TlmCenterBeside(NativeList<TlmCenterLane> centers, ConnectPosition position)
		{
			for (int i = 0; i < centers.Length; i++)
			{
				ConnectPosition center = centers[i].m_Position;
				if (center.m_Owner == position.m_Owner && center.m_IsEnd == position.m_IsEnd)
				{
					return i;
				}
			}
			return -1;
		}

		/// <summary>Whether <paramref name="position"/> is a center lane itself.</summary>
		private static bool TlmIsCenterAt(NativeList<TlmCenterLane> centers, ConnectPosition position)
		{
			int num = TlmCenterBeside(centers, position);
			return num >= 0 && centers[num].m_Position.m_LaneData.m_Index == position.m_LaneData.m_Index;
		}

		/// <summary>The center lane that makes the turns across oncoming traffic for the source
		/// group <paramref name="source"/> is a lane of, or -1.</summary>
		private static int TlmTurnsTakenBy(NativeList<TlmCenterLane> centers, ConnectPosition source)
		{
			int num = TlmCenterBeside(centers, source);
			if (num < 0 || !centers[num].m_TakesTurns)
			{
				return -1;
			}
			NetCompositionLane center = centers[num].m_Position.m_LaneData;
			return center.m_Index != source.m_LaneData.m_Index && center.m_Carriageway == source.m_LaneData.m_Carriageway ? num : -1;
		}

		private bool TlmCrossesOncoming(ConnectPosition source, ConnectPosition target, out bool gentle)
		{
			return IsTurn(source, target, out var right, out gentle, out var uturn) && !uturn && right == m_LeftHandTraffic;
		}

		/// <summary>Drops the recorded connections of one source group that a center lane at the
		/// junction rules out, and makes the turns it takes over a last resort for the through
		/// lanes beside it: forbidden and unsafe, as the game records a banned turn
		/// (ProcessCarConnectPositions). Path-finding then adds the cost of a forbidden lane, and
		/// the arrows on the road leave the turn out. Not where the through lanes would have no
		/// other way on. A gentle turn stays theirs: it can be the main road's own bend.</summary>
		private void TlmApplyCenter(NativeList<TlmCenterLane> centers, NativeList<TlmPendingLane> pending, NativeList<ConnectPosition> sourceBuffer)
		{
			if (centers.Length == 0)
			{
				return;
			}
			ConnectPosition source = sourceBuffer[0];
			bool isJunction = centers[0].m_IsJunction;
			bool isCenter = TlmIsCenterAt(centers, source);
			int num = TlmTurnsTakenBy(centers, source);
			if (num >= 0)
			{
				bool staysOpen = false;
				for (int i = 0; i < pending.Length && !staysOpen; i++)
				{
					TlmPendingLane tlmPendingLane = pending[i];
					staysOpen = !tlmPendingLane.m_IsForbidden && !tlmPendingLane.m_IsUTurn && (!TlmCrossesOncoming(centers[num].m_Position, tlmPendingLane.m_Target, out var gentle) || gentle);
				}
				if (!staysOpen)
				{
					num = -1;
				}
			}
			for (int num2 = pending.Length - 1; num2 >= 0; num2--)
			{
				TlmPendingLane tlmPendingLane2 = pending[num2];
				bool keep = true;
				if (!isJunction)
				{
					keep = TlmIsCenterAt(centers, tlmPendingLane2.m_Target) == isCenter;
				}
				else if (isCenter)
				{
					keep = TlmCrossesOncoming(source, tlmPendingLane2.m_Target, out _);
				}
				else if (num >= 0 && !tlmPendingLane2.m_IsForbidden && TlmIsCarLane(tlmPendingLane2.m_Source) && TlmCrossesOncoming(centers[num].m_Position, tlmPendingLane2.m_Target, out var gentle2) && !gentle2)
				{
					tlmPendingLane2.m_IsForbidden = true;
					tlmPendingLane2.m_IsUnsafe = true;
					tlmPendingLane2.m_IsLastResort = true;
					// On a forbidden lane these ask for the game's no-turn sign (TlmMarkClosed);
					// the center lane beside it makes the turn.
					tlmPendingLane2.m_IsLeftLimit = false;
					tlmPendingLane2.m_IsRightLimit = false;
					pending[num2] = tlmPendingLane2;
				}
				if (!keep)
				{
					pending.RemoveAtSwapBack(num2);
				}
			}
		}
	}
}

}
