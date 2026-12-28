using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Systems.Emission;

namespace TrafficLanesMarkings.Components
{
    /// <summary>
    /// A default for one of the game's lines along every road of one type (prefab), used where
    /// the road has no <see cref="MarkingEdgeLine"/> of its own for that line. The city's
    /// defaults are a buffer of these on the game's city entity, next to
    /// <see cref="RoadTypeSpeed"/>, one entry per road type and line; the defaults of packs are
    /// the same entries, held in memory only. <see cref="RoadTypeLineSystem"/> owns both.
    ///
    /// The type is named as <see cref="RoadTypeSpeed"/> names it (PrefabID: the prefab's type
    /// name and its name), so an entry survives save and load and a change of the mod list; an
    /// entry of a type that is not installed is kept and does nothing. The line is named by its
    /// lateral position as <see cref="MarkingEdgeLine.lateralM"/> is, without a lane layout: a
    /// type has several (upgrades, bridges), and where a layout has no boundary at the position
    /// the entry does nothing.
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

        private const int kVersion = 1;

        public RoadTypeLine(string prefabType, string prefabName, float lateralM, MarkingEdgeLineMode mode, int style)
        {
            this.prefabType = default;
            this.prefabType.CopyFromTruncated(prefabType ?? "");
            this.prefabName = default;
            this.prefabName.CopyFromTruncated(prefabName ?? "");
            this.lateralM = lateralM;
            this.mode = mode;
            this.style = style;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(prefabType.ToString());
            writer.Write(prefabName.ToString());
            writer.Write(lateralM);
            writer.Write((byte)mode);
            writer.Write(style);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out string type);
            reader.Read(out string name);
            reader.Read(out lateralM);
            reader.Read(out byte value);
            mode = (MarkingEdgeLineMode)value;
            reader.Read(out style);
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
