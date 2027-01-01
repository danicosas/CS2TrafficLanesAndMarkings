using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Colossal.Logging;
using Colossal.PSI.Environment;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// A file with defaults per road type, shipped by a road pack, shipped with TLM itself
    /// (RoadDefaults in the source) or put in <see cref="Folder"/> by the player;
    /// Systems.Emission.RoadTypeFileSystem looks for them and has their order. Read only: TLM
    /// writes none.
    ///
    /// A text file, one record per line, numbers in the invariant culture:
    ///   TLM road defaults / version N
    ///   roadtype, roadline                 as in <see cref="RoadTypeRecords"/>
    ///   roadsection                        the same; a file with these is version 2
    /// Empty lines and lines that start with # are skipped after the first line. A line with a
    /// key this version does not know is ignored, in a file of a higher version too: the same
    /// file is meant to carry other defaults per road type later. A known key that cannot be
    /// read costs its own line only.
    /// </summary>
    internal static class RoadDefaultsFile
    {
        private static readonly ILog log = Mod.log;

        /// <summary>What the name of a pack's file ends with, and of TLM's own.</summary>
        public const string kPackExtension = ".tlm.txt";
        /// <summary>The same for a file in the player's folder.</summary>
        public const string kPlayerExtension = ".txt";
        private const string kHeader = "TLM road defaults";
        private const string kVersionKey = "version";

        /// <summary>The player's own files: in the mod's folder under the game's user data path,
        /// next to the traffic rules (TrafficRules.Folder).</summary>
        public static string Folder => Path.Combine(EnvPath.kUserDataPath, "ModsData", nameof(TrafficLanesMarkings), "RoadTypes");

        /// <summary>Reads a file into <paramref name="into"/>, in its order. Returns how many
        /// lines of road types it gave. Never throws: what cannot be read is skipped with a
        /// warning in the log.</summary>
        public static int Read(string path, List<RoadTypeLine> into)
        {
            var records = new RoadTypeRecords();
            try
            {
                // Takes a byte order mark off, and either line ending.
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length == 0 || lines[0].Trim() != kHeader)
                {
                    log.Warn($"road type files: {path} skipped: its first line is not '{kHeader}'");
                    return 0;
                }
                for (int n = 1; n < lines.Length; n++)
                {
                    string line = lines[n].Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    try
                    {
                        if (records.TryRead(line)) continue;
                        // The number itself changes nothing: whatever is known is read.
                        string[] t = line.Split(MarkingPresetFile.kSeparators, StringSplitOptions.RemoveEmptyEntries);
                        if (string.Equals(t[0], kVersionKey, StringComparison.OrdinalIgnoreCase)
                            && (t.Length < 2 || !int.TryParse(t[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                            throw new FormatException("not a version number");
                    }
                    catch (FormatException e)
                    {
                        log.Warn($"road type files: {path}: line {n + 1} skipped: '{line}': {e.Message}");
                    }
                }
            }
            catch (Exception e)
            {
                log.Warn($"road type files: {path} could not be read: {e.Message}");
                return 0;
            }
            into.AddRange(records.lines);
            return records.lines.Count;
        }
    }
}
