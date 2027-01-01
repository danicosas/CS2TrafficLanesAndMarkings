using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>What a sign is known by from one time the signs are worked out to the next, and in
    /// <see cref="RoadSignEdit"/>.</summary>
    public struct RoadSignId
    {
        // The cosine of 25 degrees: the same road after it was drawn again.
        private const float kSameWay = 0.9f;

        /// <summary>The junction the sign is about.</summary>
        public Entity node;
        public RoadSignKind kind;
        public byte number;
        public float2 heading;

        public readonly bool Is(in RoadSignId other) => node == other.node && Fits(other.kind, other.number, other.heading);

        public readonly bool Fits(RoadSignKind otherKind, byte otherNumber, float2 otherHeading)
            => kind == otherKind && number == otherNumber && SameWay(heading, otherHeading);

        /// <summary>Two signs that stand these ways are told apart by their numbers only.</summary>
        public static bool SameWay(float2 heading, float2 otherHeading) => math.dot(heading, otherHeading) > kSameWay;
    }

    /// <summary>Reading and writing what the player changed on signs (<see cref="RoadSignEdit"/>).
    /// Main thread only.</summary>
    public static class RoadSignUtils
    {
        /// <summary>The longest text a sign can be given.</summary>
        public const int kMaxText = 40;

        /// <summary>The junctions whose signs were changed here; RoadSignSystem works them out again
        /// and empties it.</summary>
        internal static readonly HashSet<Entity> Changed = new HashSet<Entity>();

        /// <summary>The entries about one sign.</summary>
        public static void Read(EntityManager em, in RoadSignId sign, List<RoadSignEdit> result)
        {
            result.Clear();
            if (!em.HasBuffer<RoadSignEdit>(sign.node)) return;
            var edits = em.GetBuffer<RoadSignEdit>(sign.node, isReadOnly: true);
            for (int i = 0; i < edits.Length; i++)
                if (sign.Fits(edits[i].kind, edits[i].number, edits[i].heading)) result.Add(edits[i]);
        }

        public static void SetHidden(EntityManager em, in RoadSignId sign, bool hidden)
        {
            if (hidden) Write(em, sign, RoadSignEdit.kHide, default);
            else Remove(em, sign, RoadSignEdit.kHide);
        }

        /// <summary>Gives a sign a text of the player's; an empty one gives it back the name TLM
        /// found.</summary>
        public static void SetText(EntityManager em, in RoadSignId sign, byte part, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length > kMaxText) text = text.Substring(0, kMaxText).TrimEnd();
            if (text.Length == 0)
            {
                Remove(em, sign, part);
                return;
            }
            FixedString128Bytes stored = default;
            stored.CopyFromTruncated(text);
            Write(em, sign, part, stored);
        }

        /// <summary>Takes everything the player changed off a sign. False when there was
        /// nothing.</summary>
        public static bool Reset(EntityManager em, in RoadSignId sign) => Remove(em, sign, null);

        /// <summary>Puts one entry in, in place of the one about the same part of the same
        /// sign.</summary>
        public static void Write(EntityManager em, in RoadSignId sign, byte part, FixedString128Bytes text)
        {
            var entry = new RoadSignEdit { kind = sign.kind, number = sign.number, heading = sign.heading, part = part, text = text };
            var edits = em.HasBuffer<RoadSignEdit>(sign.node) ? em.GetBuffer<RoadSignEdit>(sign.node) : em.AddBuffer<RoadSignEdit>(sign.node);
            Changed.Add(sign.node);
            for (int i = 0; i < edits.Length; i++)
            {
                if (edits[i].part != part || !sign.Fits(edits[i].kind, edits[i].number, edits[i].heading)) continue;
                edits[i] = entry;
                return;
            }
            edits.Add(entry);
        }

        private static bool Remove(EntityManager em, in RoadSignId sign, byte? part)
        {
            if (!em.HasBuffer<RoadSignEdit>(sign.node)) return false;
            var edits = em.GetBuffer<RoadSignEdit>(sign.node);
            bool removed = false;
            for (int i = edits.Length - 1; i >= 0; i--)
            {
                if ((part != null && edits[i].part != part.Value) || !sign.Fits(edits[i].kind, edits[i].number, edits[i].heading)) continue;
                edits.RemoveAt(i);
                removed = true;
            }
            if (edits.Length == 0) em.RemoveComponent<RoadSignEdit>(sign.node);
            if (removed) Changed.Add(sign.node);
            return removed;
        }
    }
}
