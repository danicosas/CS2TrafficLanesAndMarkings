using System;
using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Components
{
    /// <summary>What a <see cref="RoadDressing"/> is about. Saved as a byte and part of the UI
    /// contract (hooks/useRoadDressing.ts); append only.</summary>
    public enum RoadDressingKind : byte
    {
        Streetlights = 1,
        /// <summary>One pillar of a bridge; a road or node can have several of these.</summary>
        Pillar = 2,
        /// <summary>A guardrail or fence along one side; one entry for each side that has one.</summary>
        Edging = 3,
        /// <summary>The overhead wires of a track and their poles.</summary>
        Wires = 4,
        /// <summary>Only a page of the window: what is changed on a sign is a
        /// <see cref="RoadSignEdit"/>.</summary>
        Signs = 5,
    }

    /// <summary>Where the streetlights of a road stand, left and right as seen along its edge.
    /// Saved in <see cref="RoadDressing.side"/> and part of the UI contract
    /// (hooks/useRoadDressing.ts); append only.</summary>
    public enum StreetlightSide : byte
    {
        /// <summary>No streetlights at all.</summary>
        None = 0,
        Left = 1,
        Right = 2,
        /// <summary>In pairs, face to face.</summary>
        Both = 3,
        /// <summary>On both sides, those of one side between those of the other.</summary>
        BothStaggered = 4,
        Median = 5,
    }

    /// <summary>What is hidden of a track's overhead line. Saved in
    /// <see cref="RoadDressing.side"/>; append only.</summary>
    [Flags]
    public enum OverheadParts : byte
    {
        None = 0,
        Wires = 1,
        Poles = 2,
    }

    /// <summary>What a pillar object is of the support it belongs to: the game builds a support of
    /// one column, or of a beam with one or two columns and perhaps a foot. Saved in
    /// <see cref="RoadDressing.part"/>; append only.</summary>
    public enum PillarPart : byte
    {
        None = 0,
        Column = 1,
        Beam = 2,
        Base = 3,
    }

    /// <summary>
    /// What the player put along a road in place of the road type's own; a buffer of these sits on
    /// the edge, one entry for each <see cref="RoadDressingKind"/> the player set there, for the
    /// pillars one for each that was changed. Pillars at a node belong to the node, so nodes can
    /// have the buffer too, with nothing but pillars in it. A kind that is added later is one more
    /// value of that enum and one more entry, so roads saved before it are read as they are.
    ///
    /// Each kind is put up again each time the game has rebuilt the road: streetlights by
    /// DressedLightSystem, pillars by DressedPillarSystem, edging by RoadEdgingSystem, and wires
    /// are kept hidden by OverheadWireSystem. A sound barrier is the game's own upgrade of the road
    /// and is not in here (SoundBarriers). The
    /// model is named the way the game names a prefab in a save (its type name and its name): an
    /// entry survives a change of the mod list, and one whose model is not installed waits, with
    /// what the game puts there in the meantime.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct RoadDressing : IBufferElementData, ISerializable
    {
        /// <summary><see cref="side"/> of a pillar that was deleted.</summary>
        public const byte kRemoved = 1;

        public RoadDressingKind kind;
        /// <summary>For streetlights a <see cref="StreetlightSide"/>, for edging Left or Right of
        /// it, for wires the <see cref="OverheadParts"/> that are hidden, for a pillar
        /// <see cref="kRemoved"/> or 0.</summary>
        public byte side;
        /// <summary>Metres from one to the next, on each side of the road.</summary>
        public float spacing;
        /// <summary>Both empty for the model of the road type.</summary>
        public FixedString64Bytes modelType;
        public FixedString128Bytes modelName;

        // The rest is for pillars only (since version 2).

        public PillarPart part;
        /// <summary>The number the game gives the support (Aligned), by which it knows it again
        /// when it rebuilds the road.</summary>
        public ushort index;
        /// <summary>Where the game puts the pillar. The entry is about the pillar the game puts
        /// here.</summary>
        public float3 place;
        /// <summary>Where it stands after the change.</summary>
        public float3 stands;
        /// <summary>The way the road ran there when <see cref="nudge"/> was last used; a road that
        /// runs the other way now has it turned round.</summary>
        public float2 heading;
        /// <summary>Metres to the right and forward along <see cref="heading"/>.</summary>
        public float2 nudge;

        private const int kVersion = 2;

        public readonly bool HasModel => !modelName.IsEmpty;

        /// <summary>The pillar was deleted.</summary>
        public readonly bool Removed => kind == RoadDressingKind.Pillar && side == kRemoved;

        public readonly bool Same(in RoadDressing other)
            => kind == other.kind && side == other.side && spacing == other.spacing
               && modelType.Equals(other.modelType) && modelName.Equals(other.modelName)
               && part == other.part && place.Equals(other.place) && nudge.Equals(other.nudge);

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write((byte)kind);
            writer.Write(side);
            writer.Write(spacing);
            writer.Write(modelType.ToString());
            writer.Write(modelName.ToString());
            writer.Write((byte)part);
            writer.Write(index);
            writer.Write(place);
            writer.Write(stands);
            writer.Write(heading);
            writer.Write(nudge);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out byte value);
            kind = (RoadDressingKind)value;
            reader.Read(out side);
            reader.Read(out spacing);
            reader.Read(out string type);
            reader.Read(out string name);
            modelType = default;
            modelType.CopyFromTruncated(type ?? "");
            modelName = default;
            modelName.CopyFromTruncated(name ?? "");
            part = PillarPart.None;
            index = 0;
            place = default;
            stands = default;
            heading = default;
            nudge = default;
            if (version < 2) return;
            reader.Read(out byte partValue);
            part = (PillarPart)partValue;
            reader.Read(out index);
            reader.Read(out place);
            reader.Read(out stands);
            reader.Read(out heading);
            reader.Read(out nudge);
        }
    }
}
