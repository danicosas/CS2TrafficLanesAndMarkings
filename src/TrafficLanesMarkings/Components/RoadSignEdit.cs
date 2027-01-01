using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>The signs TLM puts up by itself (Systems/Signs). Saved as a byte and part of the UI
    /// contract (hooks/useRoadSigns.ts); append only.</summary>
    public enum RoadSignKind : byte
    {
        None = 0,
        /// <summary>Over the road before an exit: which lanes lead where.</summary>
        Guide = 1,
        /// <summary>Further ahead of the exit, with the distance to it.</summary>
        Advance = 2,
        /// <summary>At the exit itself.</summary>
        Exit = 3,
        /// <summary>The names of the streets at a junction.</summary>
        Street = 4,
    }

    /// <summary>
    /// What the player changed on a sign: that it is hidden, or one of its texts. A buffer of these
    /// sits on the junction the sign is about. The signs themselves are not saved: RoadSignSystem
    /// works them out from the roads and looks here what the player made of them.
    ///
    /// The sign is known by its kind, its number and the way it stands in, not by the road: a road
    /// gets a new entity when it is split or replaced, the junction stays.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct RoadSignEdit : IBufferElementData, ISerializable
    {
        /// <summary><see cref="part"/> of an entry that hides the sign.</summary>
        public const byte kHide = 255;

        public RoadSignKind kind;
        /// <summary>Tells the signs of this kind apart that stand the same way at the
        /// junction.</summary>
        public byte number;
        /// <summary>For a sign on a highway the way traffic drives there, for street names the way
        /// from the junction to the corner.</summary>
        public float2 heading;
        /// <summary>Which of the sign's texts this is, or <see cref="kHide"/>.</summary>
        public byte part;
        /// <summary>What it says in place of the name TLM found.</summary>
        public FixedString128Bytes text;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)kind);
            writer.Write(number);
            writer.Write(heading);
            writer.Write(part);
            writer.Write(text.ToString());
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out byte value);
            kind = (RoadSignKind)value;
            reader.Read(out number);
            reader.Read(out heading);
            reader.Read(out part);
            reader.Read(out string read);
            text = default;
            text.CopyFromTruncated(read ?? "");
        }
    }
}
