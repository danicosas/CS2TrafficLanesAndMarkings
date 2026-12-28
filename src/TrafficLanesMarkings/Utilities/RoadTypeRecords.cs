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
    ///   roadline METRES LOOK     one line of the road type above: its lateral position
    ///                            (<see cref="MarkingEdgeLine.lateralM"/>) and what it looks
    ///                            like: game (as the game paints it), hidden, or the name of a
    ///                            <see cref="MarkingStyle"/>, such as YellowDashed; a style
    ///                            this version has no name for is written as its number
    /// Capitals do not matter in the keys and the looks; in the road type and its name they do.
    ///
    /// The static part writes; an instance reads the records of one file.
    /// </summary>
    internal sealed class RoadTypeRecords
    {
        private const string kTypeKey = "roadtype";
        private const string kLineKey = "roadline";
        private const string kGame = "game";
        private const string kHidden = "hidden";

        /// <summary>What was read so far, in the order of the file.</summary>
        public readonly List<RoadTypeLine> lines = new List<RoadTypeLine>();

        // The road type the next roadline belongs to; null when there is none, or when its
        // record could not be read.
        private string _prefabType;
        private string _prefabName;

        /// <summary>Whether two entries are for the same road type.</summary>
        public static bool SameType(in RoadTypeLine a, in RoadTypeLine b)
            => a.prefabName.Equals(b.prefabName) && a.prefabType.Equals(b.prefabType);

        /// <summary>Writes the records of <paramref name="entries"/>: each road type once, its
        /// lines left to right. Returns how many road types that was.</summary>
        public static int Append(StringBuilder text, IReadOnlyList<RoadTypeLine> entries)
        {
            int types = 0;
            var done = new HashSet<(FixedString64Bytes, FixedString128Bytes)>();
            var ofType = new List<RoadTypeLine>();
            for (int i = 0; i < entries.Count; i++)
            {
                RoadTypeLine first = entries[i];
                if (!done.Add((first.prefabType, first.prefabName))) continue;
                string name = first.prefabName.ToString().Replace('\n', ' ').Replace('\r', ' ').Trim();
                // Without a name the record could not be read back.
                if (first.prefabType.IsEmpty || name.Length == 0) continue;
                ofType.Clear();
                for (int k = i; k < entries.Count; k++)
                    if (SameType(entries[k], first)) ofType.Add(entries[k]);
                ofType.Sort((a, b) => a.lateralM.CompareTo(b.lateralM));

                text.Append(kTypeKey).Append(' ').Append(first.prefabType.ToString()).Append(' ').Append(name).Append('\n');
                for (int k = 0; k < ofType.Count; k++)
                {
                    text.Append(kLineKey).Append(' ').Append(ofType[k].lateralM.ToString("R", CultureInfo.InvariantCulture))
                        .Append(' ').Append(LookOf(ofType[k])).Append('\n');
                }
                types++;
            }
            return types;
        }

        /// <summary>The LOOK of an entry. A mode this version does not know leaves the line as
        /// the game paints it (<see cref="MarkingEdgeLineMode"/>), so that is what it says.</summary>
        public static string LookOf(in RoadTypeLine entry)
        {
            if (entry.mode == MarkingEdgeLineMode.Hidden) return kHidden;
            if (entry.mode != MarkingEdgeLineMode.Restyled) return kGame;
            return Enum.GetName(typeof(MarkingStyle), entry.style) ?? entry.style.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Reads one line of a file. False for one that is not a record of these.
        /// Throws FormatException, with the reason, for one that is but cannot be read; the
        /// lines after it can still be read, and a roadline after a roadtype that could not be
        /// is refused too, so it never lands on the type before.</summary>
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
            if (string.Equals(key, kLineKey, StringComparison.OrdinalIgnoreCase))
            {
                if (_prefabName == null) throw new FormatException("no readable road type above it");
                string metres = TakeWord(ref line);
                if (!float.TryParse(metres, NumberStyles.Float, CultureInfo.InvariantCulture, out float lateralM) || float.IsNaN(lateralM) || float.IsInfinity(lateralM))
                    throw new FormatException($"'{metres}' is not a position in metres");
                string look = TakeWord(ref line);
                if (!TryParseLook(look, out MarkingEdgeLineMode mode, out int style))
                    throw new FormatException($"'{look}' is not a look: game, hidden or the name of a line style");
                lines.Add(new RoadTypeLine(_prefabType, _prefabName, lateralM, mode, style));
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
