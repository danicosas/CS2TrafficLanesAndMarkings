using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// A train or metro track whose trains the player holds at its signal; a buffer of these sits
    /// on the junction the track leads to. The signals themselves are worked out from the tracks
    /// and not saved (Systems.Signals.TrainSignalSystem). The track is named as in a
    /// <see cref="LaneConnector"/>.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct TrainSignalHold : IBufferElementData, ISerializable
    {
        public Entity edge;
        public byte lane;
        /// <summary>LaneConnectorUtils.Signature of the tracks of <see cref="edge"/> when the signal
        /// was set.</summary>
        public uint signature;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(edge);
            writer.Write(lane);
            writer.Write(signature);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out edge);
            reader.Read(out lane);
            reader.Read(out signature);
        }
    }

    /// <summary>
    /// Tag on the posts of train signals. Not serialized, and neither are the posts
    /// (Systems.Signals.TrainSignalSaveSystem).
    /// </summary>
    public struct TrainSignalPost : IComponentData
    {
    }
}
