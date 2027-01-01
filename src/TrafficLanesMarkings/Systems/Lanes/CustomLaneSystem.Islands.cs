using Colossal.Mathematics;
using Game.Net;
using Game.Pathfind;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;

// TLM's part of the lane system for the raised islands of the marking editor
// (MarkingFillKind.Island). Hand-written; four lines of the generated half use it ("TLM:" there).
//
// Nothing in the game keeps a vehicle out of a place: it drives along lanes, and where a road has a
// raised median the road's own parts simply leave the lanes out (NetPieceFlags.BlockTraffic,
// CompositionState.BlockUTurn). So an island is real when no lane leads over it, which is what a
// lane connector does to a connection as well: CreateNodeLane makes no lane for one whose path, the
// curve the game has just worked out and the width of the lane on it, crosses an island. That goes
// for every lane that is made there: cars, buses, trams, trains and bicycles, a roundabout's too, and
// for the short lanes between a driveway at the junction and a lane inside it (TlmSideOnIsland).
// Crossings for pedestrians are made elsewhere (CreateNodePedestrianLane) and stay.
//
// The lane a group of lanes is planned on (the master lane) has a path of its own, between the
// others; no vehicle follows it. It goes when the last of its lanes went, because the island closed
// them: routes would still lead through it. The game makes it after them, at a junction
// and at a roundabout.
//
// The islands are those of the last frame's outlines (MarkingAreaPiece, which is saved), so a city
// has its lanes right after a load. What is closed is listed in IslandClosure on the node.
//
// A way over an island that is listed in IslandOpenWay is made all the same: it is a lane's only way
// on, and the player has not been asked (IslandCheckSystem).
//
// Tool previews (temporary copies) of a junction are left to the game, as in
// CustomLaneSystem.Connectors.cs; the junction itself is built again when the preview is applied.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	/// <summary>Read access to the fills of junctions and roads for this update's job.</summary>
	private struct TlmIslandData
	{
		[ReadOnly]
		public BufferLookup<MarkingArea> m_Areas;

		[ReadOnly]
		public BufferLookup<MarkingAreaPiece> m_Pieces;

		[ReadOnly]
		public BufferLookup<MarkingAreaPieceVertex> m_Vertices;

		[ReadOnly]
		public BufferLookup<IslandClosure> m_Closures;

		[ReadOnly]
		public BufferLookup<IslandOpenWay> m_OpenWays;
	}

	private TlmIslandData m_TlmIslandLookups;

	private bool m_TlmIslandLookupsCreated;

	private TlmIslandData TlmIslandLookups()
	{
		if (!m_TlmIslandLookupsCreated)
		{
			m_TlmIslandLookups.m_Areas = GetBufferLookup<MarkingArea>(isReadOnly: true);
			m_TlmIslandLookups.m_Pieces = GetBufferLookup<MarkingAreaPiece>(isReadOnly: true);
			m_TlmIslandLookups.m_Vertices = GetBufferLookup<MarkingAreaPieceVertex>(isReadOnly: true);
			m_TlmIslandLookups.m_Closures = GetBufferLookup<IslandClosure>(isReadOnly: true);
			m_TlmIslandLookups.m_OpenWays = GetBufferLookup<IslandOpenWay>(isReadOnly: true);
			m_TlmIslandLookupsCreated = true;
		}
		m_TlmIslandLookups.m_Areas.Update(this);
		m_TlmIslandLookups.m_Pieces.Update(this);
		m_TlmIslandLookups.m_Vertices.Update(this);
		m_TlmIslandLookups.m_Closures.Update(this);
		m_TlmIslandLookups.m_OpenWays.Update(this);
		return m_TlmIslandLookups;
	}

	private partial struct UpdateLanesJob
	{
		/// <summary>Called before the lanes of a junction are built: finds its islands and starts
		/// the list of what they close, with the driveways at the junction.</summary>
		private void TlmBeginIslands(int jobIndex, LaneBuffer laneBuffer, Entity node, NativeList<MiddleConnection> middleConnections, bool isTemp)
		{
			NativeList<int2> islands = laneBuffer.m_Tlm.m_Islands;
			islands.Clear();
			laneBuffer.m_Tlm.m_IslandOpen.Clear();
			laneBuffer.m_Tlm.m_IslandClosed.Clear();
			if (isTemp)
			{
				return;
			}
			if (m_TlmIslands.m_Areas.TryGetBuffer(node, out var areas) && m_TlmIslands.m_Pieces.TryGetBuffer(node, out var pieces) && m_TlmIslands.m_Vertices.TryGetBuffer(node, out var vertices))
			{
				for (int i = 0; i < pieces.Length; i++)
				{
					MarkingAreaPiece piece = pieces[i];
					if (piece.visible && piece.vertexCount >= 3 && piece.firstVertex >= 0 && piece.firstVertex + piece.vertexCount <= vertices.Length && piece.areaIndex >= 0 && piece.areaIndex < areas.Length && areas[piece.areaIndex].IsIsland)
					{
						islands.Add(new int2(piece.firstVertex, piece.vertexCount));
					}
				}
			}
			if (islands.Length != 0)
			{
				// Empties the one that is there.
				m_CommandBuffer.AddBuffer<IslandClosure>(jobIndex, node);
				for (int i = 0; i < middleConnections.Length; i++)
				{
					ConnectPosition driveway = middleConnections[i].m_ConnectPosition;
					// The lane routes are planned on is no driveway of its own.
					if (driveway.m_RoadTypes == RoadTypes.None || (driveway.m_LaneData.m_Flags & LaneFlags.Master) != 0)
					{
						continue;
					}
					bool isSource = middleConnections[i].m_IsSource;
					float3 ahead = driveway.m_Position + driveway.m_Tangent;
					m_CommandBuffer.AppendToBuffer(jobIndex, node, new IslandClosure
					{
						start = new PathNode(driveway.m_Owner, driveway.m_LaneData.m_Index, driveway.m_SegmentIndex),
						curve = isSource ? NetUtils.StraightCurve(driveway.m_Position, ahead) : NetUtils.StraightCurve(ahead, driveway.m_Position),
						width = TlmDrivewayWidth(driveway),
						roadTypes = driveway.m_RoadTypes,
						isDriveway = true,
						isSource = isSource
					});
				}
			}
			else if (m_TlmIslands.m_Closures.HasBuffer(node))
			{
				m_CommandBuffer.RemoveComponent<IslandClosure>(jobIndex, node);
			}
		}

		/// <summary>Called for each junction lane when its curve is settled: whether an island keeps
		/// it from being made.</summary>
		private bool TlmOnIsland(int jobIndex, LaneBuffer laneBuffer, Entity node, ConnectPosition source, ConnectPosition target, LaneFlags laneFlags, uint group, Bezier4x3 curve, float width, bool isUnsafe)
		{
			NativeList<int2> islands = laneBuffer.m_Tlm.m_Islands;
			if (islands.Length == 0)
			{
				return false;
			}
			NativeList<uint> open = laneBuffer.m_Tlm.m_IslandOpen;
			NativeList<uint> closed = laneBuffer.m_Tlm.m_IslandClosed;
			if ((laneFlags & LaneFlags.Master) != 0)
			{
				return TlmHasGroup(closed, group) && !TlmHasGroup(open, group);
			}
			if (!TlmCrossesIsland(islands, node, curve, width))
			{
				open.Add(in group);
				return false;
			}
			// A lane for emergency vehicles on a call is not a way that was there.
			bool isWay = !TlmIsForEmergencies(laneBuffer);
			PathNode start = new PathNode(source.m_Owner, source.m_LaneData.m_Index, source.m_SegmentIndex);
			PathNode end = new PathNode(target.m_Owner, target.m_LaneData.m_Index, target.m_SegmentIndex);
			if (isWay && TlmStaysOpen(node, start, end, curve))
			{
				open.Add(in group);
				return false;
			}
			closed.Add(in group);
			if (isWay)
			{
				m_CommandBuffer.AppendToBuffer(jobIndex, node, new IslandClosure
				{
					start = start,
					end = end,
					curve = curve,
					width = width,
					roadTypes = (laneFlags & LaneFlags.Road) != 0 ? (source.m_RoadTypes & target.m_RoadTypes) : RoadTypes.None,
					track = (laneFlags & LaneFlags.Track) != 0,
					twoway = (laneFlags & LaneFlags.Road) == 0 && (source.m_LaneData.m_Flags & target.m_LaneData.m_Flags & LaneFlags.Twoway) != 0,
					isUnsafe = isUnsafe
				});
			}
			return true;
		}

		/// <summary>Whether this way over an island is one that is kept open.</summary>
		private bool TlmStaysOpen(Entity node, PathNode start, PathNode end, Bezier4x3 curve)
		{
			if (m_TlmIslands.m_OpenWays.TryGetBuffer(node, out var ways))
			{
				for (int i = 0; i < ways.Length; i++)
				{
					if (ways[i].IsWay(start, end, curve.a, curve.d))
					{
						return true;
					}
				}
			}
			return false;
		}

		/// <summary>The same for the way out of a driveway.</summary>
		private bool TlmStaysOpen(Entity node, ConnectPosition driveway)
		{
			if (m_TlmIslands.m_OpenWays.TryGetBuffer(node, out var ways))
			{
				PathNode place = new PathNode(driveway.m_Owner, driveway.m_LaneData.m_Index, driveway.m_SegmentIndex);
				for (int i = 0; i < ways.Length; i++)
				{
					if (ways[i].IsDriveway(place, driveway.m_Position))
					{
						return true;
					}
				}
			}
			return false;
		}

		/// <summary>The width of the lane to or from a driveway or path.</summary>
		private float TlmDrivewayWidth(ConnectPosition driveway)
		{
			Entity lane = driveway.m_LaneData.m_Lane;
			if ((driveway.m_LaneData.m_Flags & LaneFlags.Pedestrian) != 0)
			{
				lane = m_PedestrianLaneData[lane].m_NotWalkLanePrefab;
			}
			m_NetLaneData.TryGetComponent(lane, out NetLaneData netLaneData);
			return netLaneData.m_Width;
		}

		private bool TlmCrossesIsland(NativeList<int2> islands, Entity node, Bezier4x3 curve, float width)
		{
			NativeArray<float3> vertices = m_TlmIslands.m_Vertices[node].Reinterpret<float3>().AsNativeArray();
			for (int i = 0; i < islands.Length; i++)
			{
				if (IslandGeometry.CrossesLane(curve, width, vertices.GetSubArray(islands[i].x, islands[i].y)))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>Called where the game has found that the lane being made is the nearest one yet to
		/// a driveway or path at the junction: whether an island lies between the two, so that the next
		/// nearest lane is taken, or none. The lane routes are planned on needs no look: the game
		/// leaves it out when no other of its group is joined (CreateNodeConnectionLanes).</summary>
		private bool TlmSideOnIsland(LaneBuffer laneBuffer, Entity node, MiddleConnection connection, Curve curve, float curvePosition, LaneFlags laneFlags)
		{
			NativeList<int2> islands = laneBuffer.m_Tlm.m_Islands;
			if (islands.Length == 0 || (laneFlags & LaneFlags.Master) != 0)
			{
				return false;
			}
			connection.m_TargetCurve = curve;
			connection.m_TargetCurvePos = curvePosition;
			connection.m_TargetFlags = laneFlags | (connection.m_ConnectPosition.m_LaneData.m_Flags & (LaneFlags.Slave | LaneFlags.Master));
			TlmTurnCenter(laneBuffer, ref connection);
			return TlmCrossesIsland(islands, node, DrivewayCurve.Join(connection.m_TargetCurve.m_Bezier, connection.m_TargetCurvePos, connection.m_ConnectPosition.m_Position, connection.m_ConnectPosition.m_Tangent, connection.m_IsSource), TlmDrivewayWidth(connection.m_ConnectPosition))
				&& !(connection.m_IsSource && TlmStaysOpen(node, connection.m_ConnectPosition));
		}

		private static bool TlmHasGroup(NativeList<uint> groups, uint group)
		{
			for (int i = 0; i < groups.Length; i++)
			{
				if (groups[i] == group)
				{
					return true;
				}
			}
			return false;
		}
	}
}

}
