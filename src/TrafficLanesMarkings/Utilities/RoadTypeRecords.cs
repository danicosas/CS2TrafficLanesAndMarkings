using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Collections;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The defaults per road type for the game's lines along a road (<see cref="RoadTypeLine"/>)
    /// as text records, the same in a pack's file (<see cref="RoadDefaultsFile"/>) and in the
    /// export of a city's markings (Systems.City.CityMarkings), so an author can copy the
    /// lines of an export into a pack's file as they are. One record per line, numbers in the
    /// invariant culture:
    ///   roadtype TYPE NAME       starts a road type: the prefab's type name (one word, such as
    ///                            RoadPrefab), then the prefab's name, spaces allowed, to the
    ///                            end of the line
    ///   roadline METRES LOOK     one line of the road type above: its lateral position on the
    ///                            road without upgrades in a city that drives on the right
    ///                            (<see cref="RoadTypeLineMeasure.PlainRoad"/>) and what it looks
    ///                            like: game (as the game paints it), hidden, or the name of a
    ///                            <see cref="MarkingStyle"/>, such as YellowDashed; a style
    ///                            this version has no name for is written as its number. After a
    ///                            style can come its colour, width and settings
    ///                            (<see cref="LineLooks.ToText"/>), such as
    ///                            colour=FF8800;width=0.25
    ///   roadsection SECTION METRES LOOK
    ///                            the same for a line that only an upgraded road has: the number
    ///                            of the road section it is in, counted from 0 in the order of the
    ///                            prefab's sections, and its position from the middle of that
    ///                            section (<see cref="RoadTypeLineMeasure.Section"/>)
    ///   roadpositions plain      written once, above the records: in the exports, a roadline
    ///                            before it, and every one of a file without it, is where the line
    ///                            was seen (<see cref="RoadTypeLineMeasure.AsSeen"/>), as exports
    ///                            had it before this record. It says nothing new in a pack's file
    /// Capitals do not matter in the keys and the looks; in the road type and its name they do.
    ///
    /// The static part writes; an instance reads the records of one file.
    /// </summary>
    internal sealed class RoadTypeRecords
    {
        private const string kTypeKey = "roadtype";
        private const string kLineKey = "roadline";
        private const string kSectionKey = "roadsection";
        private const string kPositionsKey = "roadpositions";
        private const string kPlain = "plain";
        private const string kGame = "game";
        private const string kHidden = "hidden";

        /// <summary>What was read so far, in the order of the file.</summary>
        public readonly List<RoadTypeLine> lines = new List<RoadTypeLine>();

        // The road type the next roadline belongs to; null when there is none, or when its
        // record could not be read.
        private string _prefabType;
        private string _prefabName;
        private bool _asSeen;

        /// <param name="asSeen">For an export of a city: what a roadline above a roadpositions
        /// record, or without one, is measured from.</param>
        public RoadTypeRecords(bool asSeen = false)
        {
            _asSeen = asSeen;
        }

        /// <summary>Whether two entries are for the same road type.</summary>
        public static bool SameType(in RoadTypeLine a, in RoadTypeLine b)
            => a.prefabName.Equals(b.prefabName) && a.prefabType.Equals(b.prefabType);

        /// <summary>Writes the records of <paramref name="entries"/>: each road type once, its
        /// lines left to right. Returns how many road types that was.</summary>
        public static int Append(StringBuilder text, IReadOnlyList<RoadTypeLine> entries)
        {
            var types = new HashSet<(FixedString64Bytes, FixedString128Bytes)>();
            Append(text, entries, asSeen: true, types);
            var plain = new StringBuilder();
            Append(plain, entries, asSeen: false, types);
            if (plain.Length > 0) text.Append(kPositionsKey).Append(' ').Append(kPlain).Append('\n').Append(plain);
            return types.Count;
        }

        /// <summary>Writes the entries that were measured as seen, or the others, and adds their
        /// road types to <paramref name="types"/>.</summary>
        private static void Append(StringBuilder text, IReadOnlyList<RoadTypeLine> entries, bool asSeen, HashSet<(FixedString64Bytes, FixedString128Bytes)> types)
        {
            var done = new HashSet<(FixedString64Bytes, FixedString128Bytes)>();
            var ofType = new List<RoadTypeLine>();
            for (int i = 0; i < entries.Count; i++)
            {
                RoadTypeLine first = entries[i];
                if ((first.measure == RoadTypeLineMeasure.AsSeen) != asSeen) continue;
                if (!done.Add((first.prefabType, first.prefabName))) continue;
                string name = first.prefabName.ToString().Replace('\n', ' ').Replace('\r', ' ').Trim();
                // Without a name the record could not be read back.
                if (first.prefabType.IsEmpty || name.Length == 0) continue;
                ofType.Clear();
                for (int k = i; k < entries.Count; k++)
                    if ((entries[k].measure == RoadTypeLineMeasure.AsSeen) == asSeen && SameType(entries[k], first)) ofType.Add(entries[k]);
                ofType.Sort((a, b) => a.measure != b.measure ? a.measure.CompareTo(b.measure)
                    : a.section != b.section ? a.section.CompareTo(b.section) : a.lateralM.CompareTo(b.lateralM));

                text.Append(kTypeKey).Append(' ').Append(first.prefabType.ToString()).Append(' ').Append(name).Append('\n');
                for (int k = 0; k < ofType.Count; k++)
                {
                    if (ofType[k].measure == RoadTypeLineMeasure.Section)
                        text.Append(kSectionKey).Append(' ').Append(ofType[k].section.ToString(CultureInfo.InvariantCulture));
                    else
                        text.Append(kLineKey);
                    text.Append(' ').Append(ofType[k].lateralM.ToString("R", CultureInfo.InvariantCulture))
                        .Append(' ').Append(LookOf(ofType[k])).Append('\n');
                }
                types.Add((first.prefabType, first.prefabName));
            }
        }

        /// <summary>The LOOK of an entry. A mode this version does not know leaves the line as
        /// the game paints it (<see cref="MarkingEdgeLineMode"/>), so that is what it says.</summary>
        public static string LookOf(in RoadTypeLine entry)
        {
            if (entry.mode == MarkingEdgeLineMode.Hidden) return kHidden;
            if (entry.mode != MarkingEdgeLineMode.Restyled) return kGame;
            string style = Enum.GetName(typeof(MarkingStyle), entry.style) ?? entry.style.ToString(CultureInfo.InvariantCulture);
            return entry.look.IsDefault ? style : style + " " + LineLooks.ToText(entry.look);
        }

        /// <summary>Reads one line of a file. False for one that is not a record of these.
        /// Throws FormatException, with the reason, for one that is but cannot be read; the
        /// lines after it can still be read, and a roadline after a roadtype that could not be
        /// is refused too, so it never lands on the type before. The same goes for a
        /// roadsection.</summary>
        public bool TryRead(string line)
        {
            line = line.Trim();
            string key = TakeWord(ref line);
            if (string.Equals(key, kTypeKey, StringComparison.OrdinalIgnoreCase))
            {
                _prefabType = null;
                _prefabName = null;
                string type = TakeWord(ref line);
                if (line.Length == 0) throw new FormatException("a road type needs its prefab's type and its name");
                _prefabType = type;
                _prefabName = line;
                return true;
            }
            if (string.Equals(key, kPositionsKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(TakeWord(ref line), kPlain, StringComparison.OrdinalIgnoreCase)) throw new FormatException("the only word for the positions is " + kPlain);
                _asSeen = false;
                return true;
            }
            bool ofSection = string.Equals(key, kSectionKey, StringComparison.OrdinalIgnoreCase);
            if (ofSection || string.Equals(key, kLineKey, StringComparison.OrdinalIgnoreCase))
            {
                if (_prefabName == null) throw new FormatException("no readable road type above it");
                int section = 0;
                if (ofSection)
                {
                    string number = TakeWord(ref line);
                    if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out section))
                        throw new FormatException($"'{number}' is not the number of a road section");
                }
                string metres = TakeWord(ref line);
                if (!float.TryParse(metres, NumberStyles.Float, CultureInfo.InvariantCulture, out float lateralM) || float.IsNaN(lateralM) || float.IsInfinity(lateralM))
                    throw new FormatException($"'{metres}' is not a position in metres");
                string look = TakeWord(ref line);
                if (!TryParseLook(look, out MarkingEdgeLineMode mode, out int style))
                    throw new FormatException($"'{look}' is not a look: game, hidden or the name of a line style");
                string settings = TakeWord(ref line);
                MarkingLineLook own = mode == MarkingEdgeLineMode.Restyled && settings.IndexOf('=') > 0 ? LineLooks.Parse(settings) : default;
                RoadTypeLineMeasure measure = ofSection ? RoadTypeLineMeasure.Section : _asSeen ? RoadTypeLineMeasure.AsSeen : RoadTypeLineMeasure.PlainRoad;
                lines.Add(new RoadTypeLine(_prefabType, _prefabName, lateralM, mode, style, measure, section, own));
                return true;
            }
            return false;
        }

        /// <summary>Takes the first word off a trimmed line and leaves the rest, trimmed.</summary>
        private static string TakeWord(ref string line)
        {
            int end = line.IndexOfAny(MarkingPresetFile.kSeparators);
            string word = end < 0 ? line : line.Substring(0, end);
            line = end < 0 ? "" : line.Substring(end).Trim();
            return word;
        }

        private static bool TryParseLook(string look, out MarkingEdgeLineMode mode, out int style)
        {
            style = 0;
            mode = MarkingEdgeLineMode.Game;
            if (string.Equals(look, kGame, StringComparison.OrdinalIgnoreCase)) return true;
            mode = MarkingEdgeLineMode.Hidden;
            if (string.Equals(look, kHidden, StringComparison.OrdinalIgnoreCase)) return true;
            mode = MarkingEdgeLineMode.Restyled;
            // Not Enum.TryParse: it also takes several names with commas between them.
            foreach (MarkingStyle known in Enum.GetValues(typeof(MarkingStyle)))
            {
                if (!string.Equals(look, known.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                style = (int)known;
                return true;
            }
            return int.TryParse(look, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out style);
        }
    }
}
