using System;
using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>What a lane connector is for. Bits, because a lane that cars and trams share has
    /// both; a stored <see cref="LaneConnector"/> has exactly one. Saved as a number: never
    /// renumber.</summary>
    [Flags]
    public enum ConnectorKinds : byte
    {
        None = 0,
        /// <summary>Car lanes: everything that drives on the road.</summary>
        Road = 1,
        /// <summary>Tram, train and metro tracks.</summary>
        Track = 2,
    }

    /// <summary>
    /// One lane connection the player drew with the Lane Connectors tool: vehicles in
    /// <c>sourceLane</c> of <c>sourceEdge</c> may drive through the junction into
    /// <c>targetLane</c> of <c>targetEdge</c>. A buffer of these sits on the junction's node.
    ///
    /// A source lane that has at least one entry connects only to its entries; a lane with none
    /// keeps the connections the game gives it. That goes for cars and for tracks by themselves:
    /// on a lane they share, the entries of one <c>kind</c> say nothing about the other.
    /// CustomLaneSystem.Connectors.cs applies those for cars, CustomLaneSystem.Tracks.cs those
    /// for tracks.
    ///
    /// Between two tracks that are driven both ways the game has one lane for both directions, so
    /// there an entry holds for both.
    ///
    /// Lanes are named the way the game's own LaneSystem names them (its ConnectionKey): the
    /// edge and the lane's index in that edge's composition (<c>NetCompositionLane.m_Index</c>).
    /// That index means something else once the road's lane layout changes, so each end also
    /// stores a fingerprint of the layout it was drawn on (<c>LaneConnectorUtils.Signature</c>, of
    /// the car lanes or of the tracks);
    /// LaneConnectorValidationSystem drops entries whose edge is gone or changed.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct LaneConnector : IBufferElementData, ISerializable
    {
        public Entity sourceEdge;
        public Entity targetEdge;
        public byte sourceLane;
        public byte targetLane;
        public uint sourceSignature;
        public uint targetSignature;
        public ConnectorKinds kind;

        // 2: kind. Before that every connector was one for cars.
        private const int kVersion = 2;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(sourceEdge);
            writer.Write(targetEdge);
            writer.Write(sourceLane);
            writer.Write(targetLane);
            writer.Write(sourceSignature);
            writer.Write(targetSignature);
            writer.Write((byte)kind);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out sourceEdge);
            reader.Read(out targetEdge);
            reader.Read(out sourceLane);
            reader.Read(out targetLane);
            reader.Read(out sourceSignature);
            reader.Read(out targetSignature);
            kind = ConnectorKinds.Road;
            if (version >= 2)
            {
                reader.Read(out byte saved);
                kind = (ConnectorKinds)saved;
            }
        }
    }
}
