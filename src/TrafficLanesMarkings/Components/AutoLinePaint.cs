using System;
using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// Which options for the automatic lines (edge line, yellow left line, parking lines) the
    /// roads of a city are painted with, on the game's city entity. The game saves the painted
    /// lanes, so options that changed while the city was not loaded leave old paint on its roads:
    /// AutoLineSystem compares this with the options and has the roads painted again. A city
    /// without it is from before there was one, or new.
    /// </summary>
    public struct AutoLinePaint : IComponentData, ISerializable, IEquatable<AutoLinePaint>
    {
        /// <summary>The roads are not all painted with the same options, or it is not known with
        /// which: no options have this value.</summary>
        public const int kMixed = -1;

        /// <summary>0 for no edge line, else its style + 1.</summary>
        public int edge;
        /// <summary>1 while the left edges are yellow.</summary>
        public int yellowLeft;
        /// <summary>0 for no parking lines, else a number for their two styles.</summary>
        public int parking;

        public static AutoLinePaint Unknown => new AutoLinePaint { edge = kMixed, yellowLeft = kMixed, parking = kMixed };

        public bool Equals(AutoLinePaint other) => edge == other.edge && yellowLeft == other.yellowLeft && parking == other.parking;

        public override bool Equals(object obj) => obj is AutoLinePaint other && Equals(other);

        public override int GetHashCode() => (edge * 397 ^ yellowLeft) * 397 ^ parking;

        // 2: lines that go along a road end at a junction.
        private const int kVersion = 2;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(edge);
            writer.Write(yellowLeft);
            writer.Write(parking);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out edge);
            reader.Read(out yellowLeft);
            reader.Read(out parking);
            if (version < 2)
            {
                // The junctions still have those lines: AutoLineSystem paints them once more.
                if (edge != 0) edge = kMixed;
                if (yellowLeft != 0) yellowLeft = kMixed;
            }
        }
    }
}
