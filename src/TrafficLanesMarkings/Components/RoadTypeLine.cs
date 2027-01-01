using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Emission;

namespace TrafficLanesMarkings.Components
{
    /// <summary>What <see cref="RoadTypeLine.lateralM"/> is measured from. Saved as a byte;
    /// append only.</summary>
    public enum RoadTypeLineMeasure : byte
    {
        /// <summary>The middle of the road without upgrades, in a city that drives on the right.</summary>
        PlainRoad = 0,
        /// <summary>The middle of the road section <see cref="RoadTypeLine.section"/>, to the right
        /// in a city that drives on the right: for a line that only an upgraded road has.</summary>
        Section = 1,
        /// <summary>The middle of the road as it was seen, whichever side the city drives on: what
        /// was saved or exported before there were the other two. Becomes one of them once the road
        /// type is known (RoadTypeLineSystem).</summary>
        AsSeen = 2,
    }

    /// <summary>
    /// A default for one of the game's lines along every road of one type (prefab), used where
    /// the road has no <see cref="MarkingEdgeLine"/> of its own for that line. The city's
    /// defaults are a buffer of these on the game's city entity, next to
    /// <see cref="RoadTypeSpeed"/>, one entry per road type and line; the defaults of packs are
    /// the same entries, held in memory only. <see cref="RoadTypeLineSystem"/> owns both.
    ///
    /// The type is named as <see cref="RoadTypeSpeed"/> names it (PrefabID: the prefab's type
    /// name and its name), so an entry survives save and load and a change of the mod list; an
    /// entry of a type that is not installed is kept and does nothing; a type that is renamed in a
    /// running city takes its entries along (RoadTypeNameSystem). The line is named by its lateral
    /// position on the road without upgrades. A type has several lane layouts (upgrades, bridges,
    /// mirrored where the city drives on the left): <see cref="RoadTypeLineMap"/> finds the line on
    /// each of them, and where a layout does not have it the entry does nothing.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct RoadTypeLine : IBufferElementData, ISerializable
    {
        public FixedString64Bytes prefabType;
        public FixedString128Bytes prefabName;
        public float lateralM;
        public MarkingEdgeLineMode mode;
        // A MarkingStyle value, used when mode is Restyled.
        public int style;
        // With it, the colour, width and settings of the style that the player changed.
        public MarkingLineLook look;
        public RoadTypeLineMeasure measure;
        // Used when measure is Section: the section's place in the road type's own list.
        public int section;

        // 2: measure and section. 3: look.
        private const int kVersion = 3;

        public RoadTypeLine(string prefabType, string prefabName, float lateralM, MarkingEdgeLineMode mode, int style,
            RoadTypeLineMeasure measure = RoadTypeLineMeasure.PlainRoad, int section = 0, MarkingLineLook look = default)
        {
            this.prefabType = default;
            this.prefabType.CopyFromTruncated(prefabType ?? "");
            this.prefabName = default;
            this.prefabName.CopyFromTruncated(prefabName ?? "");
            this.lateralM = lateralM;
            this.mode = mode;
            this.style = style;
            this.measure = measure;
            this.section = section;
            this.look = look;
        }

        /// <summary>Whether two entries of one road type are for the same line.</summary>
        public bool SameLine(in RoadTypeLine other)
            => measure == other.measure && (measure != RoadTypeLineMeasure.Section || section == other.section)
               && math.abs(lateralM - other.lateralM) < MarkingEdgeLine.kMatchM;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(prefabType.ToString());
            writer.Write(prefabName.ToString());
            writer.Write(lateralM);
            writer.Write((byte)mode);
            writer.Write(style);
            writer.Write((byte)measure);
            writer.Write(section);
            look.Write(writer);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out string type);
            reader.Read(out string name);
            reader.Read(out lateralM);
            reader.Read(out byte value);
            mode = (MarkingEdgeLineMode)value;
            reader.Read(out style);
            measure = RoadTypeLineMeasure.AsSeen;
            section = 0;
            if (version >= 2)
            {
                reader.Read(out byte from);
                measure = (RoadTypeLineMeasure)from;
                reader.Read(out section);
            }
            look = default;
            if (version >= 3) look.Read(reader);
            prefabType = default;
            prefabType.CopyFromTruncated(type ?? "");
            prefabName = default;
            prefabName.CopyFromTruncated(name ?? "");
        }
    }

    /// <summary>
    /// What the roads of one type were last painted with: a fingerprint of the type's default
    /// lines, city and packs together, in a buffer on the city entity. The game saves the
    /// painted lanes, so a pack file that changed between two sessions leaves old paint on the
    /// roads; <see cref="RoadTypeLineSystem"/> repaints the types whose fingerprint is no longer
    /// the current one. A type without an entry was painted without defaults.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct RoadTypeLinePaint : IBufferElementData, ISerializable
    {
        public FixedString64Bytes prefabType;
        public FixedString128Bytes prefabName;
        public ulong fingerprint;

        /// <summary>A repaint was replaced by another one halfway, so the roads are a mix; no
        /// set of lines has this fingerprint.</summary>
        public const ulong kMixed = ulong.MaxValue;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(prefabType.ToString());
            writer.Write(prefabName.ToString());
            writer.Write(fingerprint);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out string type);
            reader.Read(out string name);
            reader.Read(out fingerprint);
            prefabType = default;
            prefabType.CopyFromTruncated(type ?? "");
            prefabName = default;
            prefabName.CopyFromTruncated(name ?? "");
        }
    }
}
