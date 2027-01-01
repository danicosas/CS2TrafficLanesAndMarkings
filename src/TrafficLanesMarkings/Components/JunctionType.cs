using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>What kind of node a junction is, as in the first game's Node Controller. Which
    /// types a junction can have, which values each leaves to the player and what it does besides:
    /// Utilities.JunctionTypeUtils. The numbers are saved and part of the UI contract
    /// (hooks/useJunctionShape.ts); append only.</summary>
    public enum JunctionTypeKind : byte
    {
        None = 0,
        /// <summary>The road runs on without a junction ("Nodeless" in the first game's last
        /// versions).</summary>
        Middle = 1,
        /// <summary>A corner, or a change of width, of one road.</summary>
        Bend = 2,
        /// <summary>Two road types in a line, joined as one road.</summary>
        Stretch = 3,
        /// <summary>A pedestrian crossing in the middle of a road.</summary>
        Crossing = 4,
        /// <summary>A place in the middle of a road where vehicles turn round.</summary>
        UTurn = 5,
        /// <summary>Where a road ends.</summary>
        End = 6,
        /// <summary>Everything is the player's.</summary>
        Custom = 7,
    }

    /// <summary>
    /// The node type the player chose for a junction, on its node. A junction whose type is the
    /// one it has by itself (JunctionTypeUtils.Get) has no such component. The values that go with
    /// a type are those of the road ends (<see cref="RoadEndShape"/>).
    /// </summary>
    public struct JunctionType : IComponentData, ISerializable
    {
        public JunctionTypeKind kind;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)kind);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out byte value);
            kind = (JunctionTypeKind)value;
        }
    }
}
