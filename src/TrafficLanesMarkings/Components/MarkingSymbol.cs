using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>What a <see cref="MarkingSymbol"/> shows. Saved as a byte; append only. Mirrored by
    /// SYMBOL_KIND in useMarkingSymbols.ts.</summary>
    public enum RoadSymbolKind : byte
    {
        /// <summary>The player's own words: <see cref="MarkingSymbol.text"/>.</summary>
        Text = 0,
        /// <summary>A speed number: digits in <see cref="MarkingSymbol.text"/>.</summary>
        Number = 1,
        /// <summary>The word BUS.</summary>
        Bus = 2,
        Bicycle = 3,
        Straight = 4,
        Left = 5,
        Right = 6,
        StraightLeft = 7,
        StraightRight = 8,
        LeftRight = 9,
        /// <summary>To the side traffic turns round on: left, or right in left-hand traffic.</summary>
        UTurn = 10,
    }

    /// <summary>Saved as a byte; append only.</summary>
    public enum RoadSymbolColour : byte
    {
        White = 0,
        Yellow = 1,
    }

    /// <summary>
    /// A symbol or a short text the player placed on a lane with the marking editor, one entry
    /// each, in a buffer on the junction or road that was being edited, like its
    /// <see cref="MarkingLine"/>s. On a road <see cref="edge"/> is the road itself, at a junction
    /// one of the roads that meet there.
    ///
    /// The lane is named by where its middle is across the road (<see cref="lateralM"/>, metres of
    /// the road type from the middle, positive towards the edge's right side), the place along it
    /// by its distance from one end of the road: at a junction the end at the junction, on a road
    /// the end that was nearer. Which way the symbol points is not stored: it follows the traffic
    /// of the lane (<see cref="Geometry.RoadSymbolLayout"/>).
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingSymbol : IBufferElementData, ISerializable
    {
        public Entity edge;
        public float lateralM;
        /// <summary><see cref="distanceM"/> is counted from the edge's end, not from its start.</summary>
        public bool atEnd;
        /// <summary>From that end of the road to the middle of the symbol, along the middle of the road.</summary>
        public float distanceM;
        public RoadSymbolKind kind;
        public RoadSymbolColour colour;
        /// <summary>Capital letters, digits and spaces; empty for a kind without a text.</summary>
        public FixedString32Bytes text;

        /// <summary>Longest text: more letters across one lane cannot be read. Mirrored by
        /// SYMBOL_TEXT_MAX in useMarkingSymbols.ts.</summary>
        public const int kMaxTextLength = 10;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(edge);
            writer.Write(lateralM);
            writer.Write(atEnd);
            writer.Write(distanceM);
            writer.Write((byte)kind);
            writer.Write((byte)colour);
            writer.Write(text.ToString());
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out edge);
            reader.Read(out lateralM);
            reader.Read(out atEnd);
            reader.Read(out distanceM);
            reader.Read(out byte kindValue);
            kind = (RoadSymbolKind)kindValue;
            reader.Read(out byte colourValue);
            colour = (RoadSymbolColour)colourValue;
            reader.Read(out string value);
            text = default;
            text.CopyFromTruncated(value ?? "");
        }
    }

    /// <summary>
    /// On a road whose painted lane arrows are not the game's own choice
    /// (<see cref="Systems.Lanes.LaneArrowPaintSystem"/>): a fingerprint of what was painted when
    /// the game last built the road's arrows. After a load it says whether they are still right.
    /// </summary>
    public struct LaneArrowPaint : IComponentData, ISerializable
    {
        public int hash;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(hash);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out hash);
        }
    }

    /// <summary>
    /// Tag on every sublane spawned by <see cref="Systems.Emission.MarkingSymbolEmissionSystem"/>,
    /// keyed by <c>(owner, itemIndex, bank)</c>, as <see cref="TLMAutoLink"/>. Not serialized: the
    /// system works every owner out again after a load and removes the untagged copies.
    /// </summary>
    public struct TLMSymbolLink : IComponentData
    {
        public Entity owner;
        public int itemIndex;
        public int bank;
        public int hash;
    }
}
