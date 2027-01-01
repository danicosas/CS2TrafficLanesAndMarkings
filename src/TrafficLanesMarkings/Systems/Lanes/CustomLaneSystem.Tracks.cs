using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;

// TLM's part of the lane system for lane connectors on tram, train and metro tracks
// (LaneConnector with ConnectorKinds.Track). Hand-written; CustomLaneSystem.Connectors.cs calls it.
//
// After a junction's car lanes the game connects its tracks (ProcessTrackConnectPositions): every
// track that comes in, with every track of the same kind it can reach on a bend it can take. The
// player only chooses among these, so a choice is made by leaving the others out: CreateNodeLane
// builds no lane for a connection that is closed here, and all the rest is as the game has it.
// Switches, crossings and buffer stops follow from the lanes that are there (LaneOverlapSystem).
//
// Where cars and trams share a lane, one junction lane can carry both, and it is made with the
// car lanes. There a closed track connection leaves the lane to the cars alone (TlmCloseTrack).
// The other way round, a tram may go where the connectors for cars lead no car: the game makes it
// a lane of its own then, as it did before.
//
// Between two tracks that are driven both ways the game builds one lane, whose direction it
// chooses itself, so an open or closed connection is open or closed both ways.
namespace TrafficLanesMarkings.Systems.Lanes
{

public partial class CustomLaneSystem
{
	private partial struct UpdateLanesJob
	{
		/// <summary>Whether the player's connectors leave no way for trams and trains from the one
		/// track to the other. Tool previews are left to the game, as for cars (TlmBeginGroup).</summary>
		private bool TlmTrackClosed(Entity owner, ConnectPosition source, ConnectPosition target, bool isTemp)
		{
			if (isTemp || !m_TlmCity.IsOn(Feature.LaneConnectors) || !m_TlmConnectors.TryGetBuffer(owner, out var connectors))
			{
				return false;
			}
			bool twoway = (source.m_LaneData.m_Flags & target.m_LaneData.m_Flags & LaneFlags.Twoway) != 0;
			bool closed = false;
			for (int i = 0; i < connectors.Length; i++)
			{
				LaneConnector connector = connectors[i];
				if (connector.kind != ConnectorKinds.Track)
				{
					continue;
				}
				if (connector.sourceEdge == source.m_Owner && connector.sourceLane == source.m_LaneData.m_Index)
				{
					if (TlmIsTarget(connector, target))
					{
						return false;
					}
					closed = true;
				}
				else if (twoway && connector.sourceEdge == target.m_Owner && connector.sourceLane == target.m_LaneData.m_Index)
				{
					if (TlmIsTarget(connector, source))
					{
						return false;
					}
					closed = true;
				}
			}
			return closed;
		}

		/// <summary>Takes the track out of a car lane that is about to be built between two lanes
		/// that cars and trams share: tracks of two kinds do not connect (CanConnectTrack), and
		/// nothing else reads the kind there.</summary>
		private void TlmCloseTrack(Entity owner, ref ConnectPosition source, ref ConnectPosition target, bool isTemp)
		{
			if ((source.m_LaneData.m_Flags & target.m_LaneData.m_Flags & LaneFlags.Track) != 0 && TlmTrackClosed(owner, source, target, isTemp))
			{
				source.m_TrackTypes = TrackTypes.None;
				target.m_TrackTypes = TrackTypes.Tram;
			}
		}
	}
}

}
