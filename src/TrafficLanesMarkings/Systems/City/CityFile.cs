using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using Colossal.PSI.Environment;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>One kind of settings in a <see cref="CityFile"/>: its lines, without the one that
    /// starts it.</summary>
    internal sealed class CityFileSection
    {
        public string key;
        public int version;
        public readonly List<string> lines = new List<string>();
    }

    /// <summary>
    /// Everything TLM saves with a city as it goes to a file and comes back, for the Export and
    /// import window (<see cref="CityFileSystem"/>) and for the defaults of new cities
    /// (<see cref="NewCityDefaults"/>).
    ///
    /// A text file, numbers in the invariant culture:
    ///   TLM city / version N / city NAME
    ///   section KEY VERSION          starts the settings of one kind; the lines below it, up to
    ///                                the next one, are that kind's own
    /// What a kind writes is its own business (<see cref="ICityFileKind"/>, one class each, listed
    /// in <see cref="CityFileKinds"/>). A kind that is added later is one more section, and one
    /// whose lines change gets a higher version of its own; the version of the file stays. A
    /// section of an unknown kind, or of a newer version than this copy of the mod reads, is
    /// left out and counted.
    ///
    /// Files of the two older exports, <see cref="CityMarkings"/> and <see cref="TrafficRules"/>,
    /// are read as if they were written this way.
    /// </summary>
    internal sealed class CityFile
    {
        private const int kFileVersion = 1;
        private const string kHeader = "TLM city";
        private const string kSection = "section ";
        // As much of a file as is looked at before all of it is read: it can be any file.
        private const int kHeaderChars = 64;

        public string city = "";
        public readonly List<CityFileSection> sections = new List<CityFileSection>();

        /// <summary>The text of a file with these kinds of settings of the loaded city.
        /// <paramref name="entries"/> is how many settings that is.</summary>
        public static string Collect(CityFileContext context, IEnumerable<ICityFileKind> kinds, out int entries)
        {
            entries = 0;
            var text = new StringBuilder();
            text.Append(kHeader).Append('\n');
            text.Append("version ").Append(kFileVersion).Append('\n');
            text.Append("city ").Append(context.city.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
            foreach (ICityFileKind kind in kinds)
            {
                var part = new StringBuilder();
                int count = kind.Collect(context, part);
                if (count == 0) continue;
                entries += count;
                text.Append(kSection).Append(kind.Key).Append(' ').Append(kind.Version).Append('\n').Append(part);
            }
            return text.ToString();
        }

        /// <summary>Reads a file with settings of a city, of any of the three formats. Throws
        /// FormatException, with a message for the player, for anything else.</summary>
        public static CityFile Read(string path)
        {
            switch (HeaderOf(path))
            {
                case kHeader: break;
                case CityMarkings.kHeader: return FromMarkings(CityMarkings.Read(path));
                case TrafficRules.kHeader: return FromRules(TrafficRules.Read(path));
                default: throw new FormatException("not a file with TLM settings");
            }

            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length < 2 || !lines[1].StartsWith("version ")
                || !int.TryParse(lines[1].Substring(8).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int version))
                throw new FormatException("not a file with TLM settings");
            if (version < 1 || version > kFileVersion)
                throw new FormatException($"file version {version} is not one this version of the mod reads (up to {kFileVersion})");

            var file = new CityFile();
            CityFileSection section = null;
            for (int n = 2; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(kSection))
                {
                    string[] t = line.Split(MarkingPresetFile.kSeparators, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length != 3 || !int.TryParse(t[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int sectionVersion))
                        throw new FormatException($"line {n + 1} cannot be read: '{line}'");
                    section = new CityFileSection { key = t[1], version = sectionVersion };
                    file.sections.Add(section);
                }
                else if (section != null) section.lines.Add(line);
                else if (line.StartsWith("city ")) file.city = line.Substring(5);
            }
            return file;
        }

        private static string HeaderOf(string path)
        {
            using var reader = new StreamReader(path, Encoding.UTF8);
            var start = new char[kHeaderChars];
            string text = new string(start, 0, reader.ReadBlock(start, 0, start.Length));
            int end = text.IndexOf('\n');
            return (end < 0 ? text : text.Substring(0, end)).Trim();
        }

        private static CityFile FromMarkings(CityMarkings markings)
        {
            var file = new CityFile { city = markings.city };
            var types = new StringBuilder();
            RoadTypeRecords.Append(types, markings.typeLines);
            file.Add(CityFileKinds.RoadLines, types);
            var places = new StringBuilder();
            markings.AppendPlaces(places);
            file.Add(CityFileKinds.Markings, places);
            return file;
        }

        private static CityFile FromRules(TrafficRules rules)
        {
            var file = new CityFile { city = rules.city };
            if (rules.unknownLines > 0) Mod.log.Warn($"city file: {rules.unknownLines} line(s) of a traffic rules export are of a kind this version does not know, left out");
            foreach (ICityFileKind kind in CityFileKinds.All)
            {
                if (!(kind is TrafficRuleFileKind ruleKind)) continue;
                TrafficRules part = rules.Select(ruleKind.Rules);
                if (part.rules.Count == 0) continue;
                var text = new StringBuilder();
                part.AppendRecords(text);
                file.Add(kind, text);
            }
            return file;
        }

        private void Add(ICityFileKind kind, StringBuilder text)
        {
            if (text.Length == 0) return;
            var section = new CityFileSection { key = kind.Key, version = kind.Version };
            section.lines.AddRange(text.ToString().Split('\n'));
            sections.Add(section);
        }

        /// <summary>Hands the lines of a section to <paramref name="read"/>, trimmed, empty ones
        /// left out. A line it cannot read becomes a FormatException that names it.</summary>
        public static void ReadLines(IReadOnlyList<string> lines, Action<string> read)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                try
                {
                    read(line);
                }
                catch (Exception e) when (e is FormatException || e is OverflowException || e is IndexOutOfRangeException)
                {
                    throw new FormatException($"this line cannot be read: '{line}'");
                }
            }
        }
    }

    /// <summary>A file with settings of a city in one of TLM's own folders.</summary>
    internal struct CityFileItem
    {
        public string folder;
        public string name;
        public DateTime written;
    }

    /// <summary>Where the files are: the path the player types, TLM's own folder and what is in
    /// it, and what went wrong with a file in a word the window has a text for.</summary>
    internal static class CityFiles
    {
        /// <summary>Added to a name typed without ".txt".</summary>
        public const string kExtension = ".tlm-city.txt";
        private const string kTextExtension = ".txt";

        public const string kErrorFolder = "folder";
        public const string kErrorName = "name";
        public const string kErrorNoFile = "noFile";
        public const string kErrorAccess = "access";
        public const string kErrorFormat = "format";
        public const string kErrorOther = "io";

        /// <summary>The mod's own folder under the game's user data path, next to the traffic
        /// rules (TrafficRules.Folder).</summary>
        public static string Folder => Path.Combine(EnvPath.kUserDataPath, "ModsData", nameof(TrafficLanesMarkings), "Cities");

        /// <summary>The path of a file as typed: a full folder path, quotes around it allowed as
        /// Windows copies it, and a name. False, with one of the errors above, for a path that
        /// cannot be one.</summary>
        public static bool TryBuild(string folder, string name, out string path, out string error)
        {
            path = "";
            folder = (folder ?? "").Trim().Trim('"').Trim();
            name = (name ?? "").Trim().TrimEnd('.');
            error = kErrorFolder;
            bool drive = folder.Length >= 3 && folder[1] == ':' && (folder[2] == '\\' || folder[2] == '/');
            if (!drive && !folder.StartsWith("\\\\")) return false;
            try
            {
                folder = Path.GetFullPath(folder);
            }
            catch (Exception e) when (IsFileError(e))
            {
                return false;
            }

            error = kErrorName;
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || MarkingPresetFile.IsDeviceName(name)) return false;
            if (!name.EndsWith(kTextExtension, StringComparison.OrdinalIgnoreCase)) name += kExtension;
            path = Path.Combine(folder, name);
            error = "";
            return true;
        }

        public static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        /// <summary>The files in TLM's own folder and those of the two older exports, by
        /// name.</summary>
        public static List<CityFileItem> List()
        {
            var items = new List<CityFileItem>();
            AddFiles(Folder, items);
            AddFiles(CityMarkings.Folder, items);
            AddFiles(TrafficRules.Folder, items);
            return items;
        }

        private static void AddFiles(string folder, List<CityFileItem> into)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                var found = new List<CityFileItem>();
                foreach (string file in Directory.GetFiles(folder))
                {
                    if (!file.EndsWith(kTextExtension, StringComparison.OrdinalIgnoreCase)) continue;
                    found.Add(new CityFileItem { folder = folder, name = Path.GetFileName(file), written = File.GetLastWriteTime(file) });
                }
                found.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
                into.AddRange(found);
            }
            catch (Exception e) when (IsFileError(e))
            {
                Mod.log.Warn($"city file: {folder} could not be listed: {e.Message}");
            }
        }

        public static bool IsFileError(Exception e)
            => e is IOException || e is UnauthorizedAccessException || e is SecurityException || e is ArgumentException || e is NotSupportedException;

        /// <summary>The word for an exception of <see cref="IsFileError"/>, or for a
        /// FormatException.</summary>
        public static string ErrorOf(Exception e)
        {
            switch (e)
            {
                case FormatException _: return kErrorFormat;
                case FileNotFoundException _: return kErrorNoFile;
                case DirectoryNotFoundException _:
                case DriveNotFoundException _:
                case PathTooLongException _:
                case ArgumentException _:
                case NotSupportedException _: return kErrorFolder;
                case UnauthorizedAccessException _:
                case SecurityException _: return kErrorAccess;
                default: return kErrorOther;
            }
        }
    }
}
