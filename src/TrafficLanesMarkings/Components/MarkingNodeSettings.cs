using System;
using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>Whether a junction gets the markings TLM derives from its traffic rules. Saved
    /// as a byte in <see cref="MarkingNodeSettings.autoMode"/>; append only.</summary>
    public enum MarkingAutoMode : byte
    {
        Automatic = 0,
        Manual = 1,
    }

    /// <summary>
    /// Marking settings of one junction, on its node. A node without it is automatic. Nodes
    /// that already had hand-drawn markings when this was introduced get Manual once after
    /// loading (AutoMarkingSystem), so nothing appears on top of existing work; the marking
    /// tool gives a node Automatic explicitly when the player first draws on it.
    /// </summary>
    public struct MarkingNodeSettings : IComponentData, ISerializable
    {
        public MarkingAutoMode autoMode;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)autoMode);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out byte value);
            autoMode = (MarkingAutoMode)value;
        }
    }

    /// <summary>Saved in <see cref="MarkingApproach.flags"/>; append only.</summary>
    [Flags]
    public enum MarkingApproachFlags : byte
    {
        None = 0,
        /// <summary>The game's crosswalk paint across this road is not drawn; the crossing
        /// itself, and pedestrians on it, stay.</summary>
        HideCrosswalkPaint = 1,
    }

    /// <summary>The pattern TLM paints on the crosswalk across a road, in place of the game's
    /// paint. Saved as a byte in <see cref="MarkingApproach.crosswalk"/>; append only. A new one
    /// also needs its picture and mesh (LineMeshSystem), its clones (CrosswalkCloneSystem), and
    /// its name and preview in the panel (crosswalkStyles.tsx, strings.ts).</summary>
    public enum CrosswalkStyle : byte
    {
        GamePaint = 0,
        Zebra = 1,
        ZebraStuds = 2,
        DoubleZebra = 3,
        Ladder = 4,
        ParallelLines = 5,
        Solid = 6,
        ChessBoard = 7,
    }

    /// <summary>
    /// Marking settings of one road where it enters a junction, in a buffer on the junction's
    /// node, one entry per road that has any. Read by CrosswalkPaintSystem and AutoMarkingSystem.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct MarkingApproach : IBufferElementData, ISerializable
    {
        public Entity edge;
        public MarkingApproachFlags flags;
        public CrosswalkStyle crosswalk;

        // Version 2 added the crosswalk style.
        private const int kVersion = 2;

        /// <summary>False for a road with nothing set, which needs no entry.</summary>
        public bool HasSetting => flags != MarkingApproachFlags.None || crosswalk != CrosswalkStyle.GamePaint;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(edge);
            writer.Write((byte)flags);
            writer.Write((byte)crosswalk);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out edge);
            reader.Read(out byte value);
            flags = (MarkingApproachFlags)value;
            if (version >= 2)
            {
                reader.Read(out byte style);
                crosswalk = (CrosswalkStyle)style;
            }
        }
    }
}
