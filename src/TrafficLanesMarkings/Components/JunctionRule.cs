using System;
using Colossal.Serialization.Entities;
using Unity.Entities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>Saved in <see cref="JunctionRule.flags"/>; append only.</summary>
    [Flags]
    public enum JunctionRuleFlags : ushort
    {
        None = 0,
        /// <summary>A U-turn where the game built none.</summary>
        AllowUTurn = 1,
        /// <summary>No U-turn where the game built one.</summary>
        BanUTurn = 2,
        /// <summary>Traffic going straight on may move one lane sideways inside the junction.</summary>
        LaneChange = 4,
        /// <summary>Turn on red towards the driving side (right, in right-hand traffic).</summary>
        TurnOnRedNear = 8,
        /// <summary>Turn on red across the road, between one-way streets.</summary>
        TurnOnRedFar = 16,
        /// <summary>The three below say "not here" where a city policy switches the rule on;
        /// without such a policy they change nothing.</summary>
        NoLaneChange = 32,
        NoTurnOnRedNear = 64,
        NoTurnOnRedFar = 128,
        /// <summary>Traffic may drive on into the junction also when there is no room behind it
        /// (EnterBlockedSystem); without it the game has it wait.</summary>
        EnterBlocked = 256,

        /// <summary>The two a node type can decide about (Utilities.JunctionTypeUtils).</summary>
        UTurn = AllowUTurn | BanUTurn,
        /// <summary>The rules that change which lanes the junction gets.</summary>
        Lanes = UTurn | LaneChange,
        TurnOnRed = TurnOnRedNear | TurnOnRedFar,
    }

    /// <summary>
    /// The Junction Restrictions the game's own road flags cannot express, for one road where
    /// it enters a junction; a buffer of these sits on the junction's node. The lane rules are
    /// applied by CustomLaneSystem.Connectors.cs (TlmApplyRules), turn on red by
    /// TurnOnRedSystem, entering a blocked junction by EnterBlockedSystem. Pedestrian crossings are not here: they are road-upgrade flags.
    /// </summary>
    [InternalBufferCapacity(0)]
    public struct JunctionRule : IBufferElementData, ISerializable
    {
        public Entity edge;
        public JunctionRuleFlags flags;

        // 2: the flags take two bytes.
        private const int kVersion = 2;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(edge);
            writer.Write((ushort)flags);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out edge);
            if (version < 2)
            {
                reader.Read(out byte one);
                flags = (JunctionRuleFlags)one;
                return;
            }
            reader.Read(out ushort value);
            flags = (JunctionRuleFlags)value;
        }
    }
}
