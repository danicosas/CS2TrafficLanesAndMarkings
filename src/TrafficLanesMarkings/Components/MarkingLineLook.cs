using System;
using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Components
{
    /// <summary>One value of a <see cref="MarkingLineLook"/>. The numbers are bits in a saved line:
    /// append only. Which styles have which settings, their own values and the limits are in
    /// <see cref="LineLooks"/>.</summary>
    public enum LineSetting : byte
    {
        /// <summary>0xRRGGBBAA.</summary>
        Colour = 0,
        /// <summary>Of the right one of two lines; 0: the colour of the left one.</summary>
        SecondColour = 1,
        Width = 2,
        Dash = 3,
        SecondDash = 4,
        Gap = 5,
        /// <summary>From the middle of one line of a double line to the middle of the other.</summary>
        Spacing = 6,
        /// <summary>0: the double line lies on both sides of the drawn one, 1: to its left, 2: to
        /// its right.</summary>
        Alignment = 7,
        /// <summary>1: the two sides are swapped.</summary>
        Invert = 8,
        /// <summary>1: the solid line lies on the drawn one, the dashed line beside it.</summary>
        SolidInCentre = 9,
        ToothBase = 10,
        ToothHeight = 11,
        ToothGap = 12,
        /// <summary>Whole degrees.</summary>
        ToothAngle = 13,
        Step = 14,
        Reach = 15,
        /// <summary>1: the zigzag goes to the right of the drawn line, 0: to its left.</summary>
        RightSide = 16,
        /// <summary>1: the zigzag begins and ends at its outer side, 0: on the drawn line.</summary>
        FromOutside = 17,
        Height = 18,
        // The wear of the paint, in whole percent.
        /// <summary>How strongly the paint is mottled.</summary>
        Texture = 19,
        /// <summary>How much of the paint is cracked.</summary>
        Cracks = 20,
        /// <summary>Size of the cracks, 100 for their usual one.</summary>
        CracksScale = 21,
        /// <summary>How much of the paint is gone in patches.</summary>
        Voids = 22,
        /// <summary>Size of the patches, 100 for their usual one.</summary>
        VoidsScale = 23,

        // From here on for lines of objects (MarkingStyle.Props and the next ones), saved apart from
        // those above (MarkingLineLook.WriteObjects). Lengths in whole centimetres. Three that belong
        // together are a range: from, to (MarkingLineLook.kSame: no range), and whether the values run
        // from the first object to the last one (1) or are picked by chance (0).
        /// <summary>From one object to the next; 0: the length of the object.</summary>
        Every = 24,
        /// <summary>Of the line, before the first object.</summary>
        StartGap = 25,
        EndGap = 26,
        /// <summary>To the right of the line.</summary>
        Shift = 27,
        ShiftTo = 28,
        ShiftOrder = 29,
        /// <summary>Whole degrees, clockwise seen from above.</summary>
        Turn = 30,
        TurnTo = 31,
        TurnOrder = 32,
        /// <summary>1: turned from the direction of the line, 0: from north.</summary>
        FollowLine = 33,
        /// <summary>Whole degrees to the right of the line.</summary>
        Lean = 34,
        LeanTo = 35,
        LeanOrder = 36,
        /// <summary>Whole degrees back, away from where the line goes.</summary>
        Pitch = 37,
        PitchTo = 38,
        PitchOrder = 39,
        /// <summary>1: as steep as the line, and the three before do not count.</summary>
        PitchOfLine = 40,
        /// <summary>Above the surface.</summary>
        Raise = 41,
        RaiseTo = 42,
        RaiseOrder = 43,
        /// <summary>Percent.</summary>
        Size = 44,
        SizeTo = 45,
        SizeOrder = 46,
        /// <summary>Percent of the places that get an object.</summary>
        Chance = 47,
        /// <summary>An ObjectSpread.</summary>
        Spread = 48,
        /// <summary>An ObjectEnds.</summary>
        Ends = 49,
        LeastCount = 50,
        MostCount = 51,
        /// <summary>0: as the model has it, -1: <see cref="Colour"/>, above: that one of the colours of
        /// the model.</summary>
        ColourChoice = 52,
        // The size of a decal; 0: its own.
        DecalWidth = 53,
        DecalLength = 54,
        DecalHeight = 55,
        /// <summary>Percent.</summary>
        NetWidth = 56,
        /// <summary>A longer network line is made of pieces of this length at most.</summary>
        Repeat = 57,
        /// <summary>1: the network runs the other way.</summary>
        Flip = 58,
        /// <summary>How often a decal shows its picture next to each other, in hundredths.</summary>
        DecalTilesAcross = 59,
        DecalTilesAlong = 60,
    }

    /// <summary>
    /// What the player changed about the look of a line: its colour, its width and the settings of its
    /// style. A setting without a value is drawn as the style has it, so the default value of this
    /// struct is a line that looks like its style. Lengths are whole millimetres, which makes two looks
    /// that are drawn the same equal. For a line of objects also their settings and which object it is.
    /// </summary>
    public struct MarkingLineLook : IEquatable<MarkingLineLook>
    {
        public const int kSettings = 61;
        /// <summary>The end of a range without one: the same value as its beginning.</summary>
        public const int kSame = short.MinValue;

        // The settings of paint; those after them are of lines of objects.
        private const int kPaintSettings = 24;
        private const int kObjectSettings = kSettings - kPaintSettings;

        // A bit per LineSetting that has a value; the values of the others are 0.
        private uint _set;
        private FixedList128Bytes<int> _values;
        private ulong _objectSet;
        private FixedList128Bytes<short> _objectValues;

        /// <summary>The object of a line of objects, named the way the game names a prefab in a save: an
        /// asset that is not installed keeps its name. Both empty: none picked.</summary>
        public FixedString64Bytes modelType;
        public FixedString128Bytes modelName;

        public bool IsDefault => _set == 0 && !HasObjects;

        public bool HasModel => !modelName.IsEmpty;

        private bool HasObjects => _objectSet != 0 || HasModel;

        public bool Has(LineSetting setting) => (int)setting < kPaintSettings
            ? (_set & (1u << (int)setting)) != 0
            : (_objectSet & (1ul << ((int)setting - kPaintSettings))) != 0;

        /// <summary>The player's value, 0 without one.</summary>
        public int Get(LineSetting setting) => !Has(setting) ? 0
            : (int)setting < kPaintSettings ? _values[(int)setting] : _objectValues[(int)setting - kPaintSettings];

        public void Set(LineSetting setting, int value)
        {
            int at = (int)setting - kPaintSettings;
            if (at >= 0)
            {
                if (_objectValues.Length < kObjectSettings) _objectValues.Length = kObjectSettings;
                _objectValues[at] = (short)value;
                _objectSet |= 1ul << at;
                return;
            }
            if (_values.Length < kPaintSettings) _values.Length = kPaintSettings;
            _values[(int)setting] = value;
            _set |= 1u << (int)setting;
        }

        public void Clear(LineSetting setting)
        {
            if (!Has(setting)) return;
            int at = (int)setting - kPaintSettings;
            if (at >= 0)
            {
                _objectValues[at] = 0;
                _objectSet &= ~(1ul << at);
                return;
            }
            _values[(int)setting] = 0;
            _set &= ~(1u << (int)setting);
        }

        public bool Equals(MarkingLineLook other)
        {
            if (_set != other._set || _objectSet != other._objectSet) return false;
            if (!modelType.Equals(other.modelType) || !modelName.Equals(other.modelName)) return false;
            for (int i = 0; i < kSettings; i++)
                if (Get((LineSetting)i) != other.Get((LineSetting)i)) return false;
            return true;
        }

        public override bool Equals(object other) => other is MarkingLineLook look && Equals(look);

        public override int GetHashCode()
        {
            var h = Fnv1a.Create();
            AddTo(ref h);
            return h.Value32;
        }

        /// <summary>Adds the look to a fingerprint; one without values leaves it as it is, so the
        /// fingerprints of lines without a look are those of the versions before there were
        /// any.</summary>
        public void AddTo(ref Fnv1a h)
        {
            if (IsDefault) return;
            h.Add(_set);
            for (int i = 0; i < kPaintSettings; i++)
                if (Has((LineSetting)i)) h.Add(_values[i]);
            if (!HasObjects) return;
            h.Add((uint)_objectSet);
            h.Add((uint)(_objectSet >> 32));
            for (int i = kPaintSettings; i < kSettings; i++)
                if (Has((LineSetting)i)) h.Add(Get((LineSetting)i));
            h.Add(modelType.GetHashCode());
            h.Add(modelName.GetHashCode());
        }

        /// <summary>The paint. What only a line of objects has goes with
        /// <see cref="WriteObjects"/>.</summary>
        public void Write<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(_set);
            for (int i = 0; i < kPaintSettings; i++)
                if (Has((LineSetting)i)) writer.Write(_values[i]);
        }

        /// <summary>A setting this version does not know is read and left out.</summary>
        public void Read<TReader>(TReader reader) where TReader : IReader
        {
            this = default;
            reader.Read(out uint set);
            for (int i = 0; i < 32; i++)
            {
                if ((set & (1u << i)) == 0) continue;
                reader.Read(out int value);
                if (i < kPaintSettings) Set((LineSetting)i, value);
            }
        }

        /// <summary>The settings of a line of objects and which object it is.</summary>
        public void WriteObjects<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write((uint)_objectSet);
            writer.Write((uint)(_objectSet >> 32));
            for (int i = kPaintSettings; i < kSettings; i++)
                if (Has((LineSetting)i)) writer.Write(Get((LineSetting)i));
            writer.Write(modelType.ToString());
            writer.Write(modelName.ToString());
        }

        /// <summary>After <see cref="Read"/>, which empties the look. A setting this version does not
        /// know is read and left out.</summary>
        public void ReadObjects<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out uint low);
            reader.Read(out uint high);
            ulong set = low | ((ulong)high << 32);
            for (int i = 0; i < 64; i++)
            {
                if ((set & (1ul << i)) == 0) continue;
                reader.Read(out int value);
                if (i < kObjectSettings) Set((LineSetting)(i + kPaintSettings), value);
            }
            reader.Read(out string type);
            reader.Read(out string name);
            modelType.CopyFromTruncated(type ?? "");
            modelName.CopyFromTruncated(name ?? "");
        }
    }

    /// <summary>
    /// On a painted marking lane of a line with a look of its own (<see cref="MarkingLineLook"/>). The
    /// lane is made with the prefab of the line's style; <see cref="Systems.Emission.LinePaintSystem"/>
    /// then gives it the prefab that has the look. A saved city holds the style's prefab and this
    /// component, never the other prefab, which is only made in the session.
    /// </summary>
    public struct LinePaint : IComponentData, ISerializable
    {
        // A MarkingStyle value.
        public int style;
        public MarkingLineLook look;

        // Not saved. Both Null until the lane has the prefab with the look: then the one it was made
        // with, and that one.
        public Entity stylePrefab;
        public Entity lookPrefab;

        private const int kVersion = 1;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(style);
            look.Write(writer);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int _);
            reader.Read(out style);
            look = default;
            look.Read(reader);
            stylePrefab = Entity.Null;
            lookPrefab = Entity.Null;
        }
    }
}
