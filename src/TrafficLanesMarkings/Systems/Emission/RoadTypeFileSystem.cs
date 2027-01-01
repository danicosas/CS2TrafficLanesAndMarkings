using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Colossal.PSI.Environment;
using Colossal.Serialization.Entities;
using Game;
using Game.SceneFlow;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Finds the files with defaults per road type (<see cref="RoadDefaultsFile"/>) and gives
    /// what they say to <see cref="RoadTypeLineSystem.SetPackLayer"/>. Four places; for a line
    /// of a road type that several files set, the later one counts:
    ///   1. TLM's own folder, that of the running copy, *.tlm.txt at its top level: defaults
    ///      TLM carries for road packs that ship no file (RoadDefaults in the source);
    ///   2. every active mod and asset pack of the playset, *.tlm.txt at the top level of its
    ///      folder, in the order of their Paradox ids, so the winner is the same every time;
    ///   3. local mods, Mods\FOLDER\*.tlm.txt under the user data path, for testing a pack
    ///      before it is published;
    ///   4. the player's own folder, <see cref="RoadDefaultsFile.Folder"/>, *.txt.
    /// Copies of TLM itself are left out of 2 and 3: a subscribed copy can be active next to
    /// the local one that runs, and its files must not win over anything.
    ///
    /// The files are read when the mod loads; before every city load, so its roads load with
    /// the right defaults; after the playset or the state of a mod changed, in a running city
    /// too; and when the marking tool is switched on, if the player's folder changed. Never
    /// per frame.
    /// </summary>
    public partial class RoadTypeFileSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        /// <summary>An active mod or asset pack of the playset.</summary>
        private struct Pack
        {
            public ulong number;
            public string id;
            public string name;
            public string folder;
        }

        /// <summary>A line of a road type as the packs before set it, and the last one that did.</summary>
        private struct PackLine
        {
            public RoadTypeLine line;
            public string pack;
        }

        /// <summary>TLM's own dll: a folder with it at the top level is a copy of TLM.</summary>
        private const string kOwnDll = nameof(TrafficLanesMarkings) + ".dll";

        private static RoadTypeFileSystem s_Instance;
        private static ParadoxModsDataSource s_Source;
        // Set by the game's event, which can come on another thread.
        private static volatile bool s_ModsChanged;

        // Kept from the last time the game's list could be read.
        private readonly List<Pack> _packs = new List<Pack>();
        // What SetPackLayer was last given, and the player's files as they were then.
        private List<RoadTypeLine> _given = new List<RoadTypeLine>();
        private string _playerFiles = "";
        private bool _warnedOwnFolder;

        /// <summary>Reads the files again if those in the player's folder are not the ones last
        /// read. For the marking tool, when it is switched on.</summary>
        public static void RefreshIfPlayerFilesChanged()
        {
            if (s_Instance != null && s_Instance._playerFiles != Describe(FilesIn(RoadDefaultsFile.Folder, RoadDefaultsFile.kPlayerExtension)))
                s_Instance.ReadAll("the player's files changed");
        }

        /// <summary>Stops listening to the game's list of mods (Mod.OnDispose).</summary>
        public static void Unsubscribe()
        {
            if (s_Source != null) s_Source.onAfterActivePlaysetOrModStatusChanged -= OnModsChanged;
            s_Source = null;
        }

        private static void OnModsChanged() => s_ModsChanged = true;

        protected override void OnCreate()
        {
            base.OnCreate();
            s_Instance = this;
            ReadAll("the mod loaded");
        }

        protected override void OnDestroy()
        {
            Unsubscribe();
            if (s_Instance == this) s_Instance = null;
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (mode.IsGameOrEditor()) ReadAll("a city is loading");
        }

        protected override void OnUpdate()
        {
            if (s_ModsChanged) ReadAll("the active mods changed");
        }

        private void ReadAll(string reason)
        {
            // Before the list is read: a change during it is read again.
            s_ModsChanged = false;
            RefreshPacks();

            var entries = new List<RoadTypeLine>();
            // No LogConflicts for these: they are there to be overridden.
            int files = ReadFiles(OwnFiles(), entries);
            var set = new List<PackLine>();
            for (int i = 0; i < _packs.Count; i++)
            {
                int first = entries.Count;
                files += ReadFiles(FilesIn(_packs[i].folder, RoadDefaultsFile.kPackExtension), entries);
                LogConflicts(set, entries, first, $"{_packs[i].name} ({_packs[i].id})");
            }

            foreach (string folder in LocalMods())
                files += ReadFiles(FilesIn(folder, RoadDefaultsFile.kPackExtension), entries);

            CreatePlayerFolder();
            List<string> own = FilesIn(RoadDefaultsFile.Folder, RoadDefaultsFile.kPlayerExtension);
            // Before they are read: a change during it is seen the next time.
            _playerFiles = Describe(own);
            files += ReadFiles(own, entries);

            log.Info($"road type files: {entries.Count} default(s) from {files} file(s), read because {reason}");
            if (SameEntries(entries, _given)) return;
            _given = entries;
            RoadTypeLineSystem.SetPackLayer(entries);
        }

        /// <summary>Returns how many of the files gave a default.</summary>
        private static int ReadFiles(List<string> files, List<RoadTypeLine> into)
        {
            int gave = 0;
            for (int i = 0; i < files.Count; i++)
            {
                int count = RoadDefaultsFile.Read(files[i], into);
                if (count == 0) continue;
                gave++;
                log.Info($"road type files: {files[i]}: {count} default(s)");
            }
            return gave;
        }

        /// <summary>Says in the log where a pack sets a line of a road type otherwise than a
        /// pack before it. <paramref name="entries"/> from <paramref name="first"/> on are the
        /// pack's.</summary>
        private static void LogConflicts(List<PackLine> set, List<RoadTypeLine> entries, int first, string pack)
        {
            for (int i = first; i < entries.Count; i++)
            {
                RoadTypeLine entry = entries[i];
                int at = set.FindIndex(s => s.line.SameLine(entry) && RoadTypeRecords.SameType(s.line, entry));
                if (at < 0)
                {
                    set.Add(new PackLine { line = entry, pack = pack });
                    continue;
                }
                string before = RoadTypeRecords.LookOf(set[at].line);
                string now = RoadTypeRecords.LookOf(entry);
                if (set[at].pack != pack && before != now)
                    log.Info($"road type files: two packs set the line at {entry.lateralM.ToString(CultureInfo.InvariantCulture)} m of '{entry.prefabName}' ({entry.prefabType}): '{now}' of {pack} counts, not '{before}' of {set[at].pack}");
                set[at] = new PackLine { line = entry, pack = pack };
            }
        }

        // ---- Where the files are ----

        /// <summary>The files in the folder of the running copy of TLM; none, with one warning
        /// per session, when that folder cannot be found.</summary>
        private List<string> OwnFiles()
        {
            string reason = "the game does not list it";
            try
            {
                if (Mod.Instance != null && GameManager.instance.modManager.TryGetExecutableAsset(Mod.Instance, out var asset))
                {
                    string folder = Path.GetDirectoryName(asset.path);
                    if (Directory.Exists(folder)) return FilesIn(folder, RoadDefaultsFile.kPackExtension);
                    reason = $"no folder for '{asset.path}'";
                }
            }
            catch (Exception e)
            {
                reason = e.Message;
            }
            if (!_warnedOwnFolder) log.Warn($"road type files: the mod's own folder could not be found, its files are left out: {reason}");
            _warnedOwnFolder = true;
            return new List<string>();
        }

        /// <summary>Whether a folder holds a copy of TLM, the running one or another.</summary>
        private static bool IsOwnCopy(string folder)
        {
            try
            {
                return File.Exists(Path.Combine(folder, kOwnDll));
            }
            catch (ArgumentException)
            {
                // Not a path; FilesIn says so.
                return false;
            }
        }

        /// <summary>The active mods and packs as the game lists them, lowest id first, without
        /// copies of TLM. Without the Paradox platform there are none; when the list cannot be read, the last one
        /// stays.</summary>
        private void RefreshPacks()
        {
            try
            {
                var source = AssetDatabase<ParadoxMods>.instance?.dataSource as ParadoxModsDataSource;
                if (source != s_Source)
                {
                    Unsubscribe();
                    if (source != null) source.onAfterActivePlaysetOrModStatusChanged += OnModsChanged;
                    s_Source = source;
                }
                var packs = new List<Pack>();
                if (source != null)
                {
                    foreach (var mod in source.GetActiveMods())
                    {
                        if (string.IsNullOrEmpty(mod.path) || IsOwnCopy(mod.path)) continue;
                        // An id that is no number goes last.
                        if (!ulong.TryParse(mod.id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number)) number = ulong.MaxValue;
                        packs.Add(new Pack { number = number, id = mod.id ?? "", name = mod.displayName ?? "", folder = mod.path });
                    }
                }
                packs.Sort((a, b) => a.number != b.number ? a.number.CompareTo(b.number) : string.CompareOrdinal(a.id, b.id));
                _packs.Clear();
                _packs.AddRange(packs);
            }
            catch (Exception e)
            {
                log.Warn($"road type files: the active mods could not be listed, {_packs.Count} known from before: {e.Message}");
            }
        }

        /// <summary>The folders of the local mods in name order, without copies of TLM.</summary>
        private static List<string> LocalMods()
        {
            var folders = new List<string>();
            try
            {
                string root = Path.Combine(EnvPath.kUserDataPath, "Mods");
                if (!Directory.Exists(root)) return folders;
                foreach (string folder in Directory.GetDirectories(root))
                {
                    // Hidden, or set aside.
                    string name = Path.GetFileName(folder);
                    if (name.StartsWith(".") || name.StartsWith("~")) continue;
                    if (IsOwnCopy(folder)) continue;
                    folders.Add(folder);
                }
                folders.Sort(CompareNames);
            }
            catch (Exception e)
            {
                log.Warn($"road type files: the local mods could not be listed: {e.Message}");
            }
            return folders;
        }

        /// <summary>So that players find it.</summary>
        private static void CreatePlayerFolder()
        {
            try
            {
                Directory.CreateDirectory(RoadDefaultsFile.Folder);
            }
            catch (Exception e)
            {
                log.Warn($"road type files: {RoadDefaultsFile.Folder} could not be created: {e.Message}");
            }
        }

        /// <summary>The files at the top level of a folder whose name ends with
        /// <paramref name="extension"/>, in name order; none when the folder is missing.</summary>
        private static List<string> FilesIn(string folder, string extension)
        {
            var files = new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return files;
                foreach (string file in Directory.GetFiles(folder))
                    if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) files.Add(file);
                files.Sort(CompareNames);
            }
            catch (Exception e)
            {
                log.Warn($"road type files: {folder} could not be listed: {e.Message}");
            }
            return files;
        }

        private static int CompareNames(string a, string b)
        {
            int order = string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : string.CompareOrdinal(a, b);
        }

        /// <summary>Names, sizes and write times of files, to see whether any changed.</summary>
        private static string Describe(List<string> files)
        {
            var text = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                text.Append(files[i]);
                try
                {
                    var info = new FileInfo(files[i]);
                    text.Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Gone or closed to us since it was listed; the next look sees that.
                    text.Append("|?");
                }
                text.Append('\n');
            }
            return text.ToString();
        }

        private static bool SameEntries(List<RoadTypeLine> a, List<RoadTypeLine> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].lateralM != b[i].lateralM || a[i].measure != b[i].measure || a[i].section != b[i].section || a[i].mode != b[i].mode || a[i].style != b[i].style || !a[i].look.Equals(b[i].look) || !RoadTypeRecords.SameType(a[i], b[i])) return false;
            }
            return true;
        }
    }
}
