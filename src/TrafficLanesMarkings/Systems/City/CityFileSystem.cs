using System;
using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.SceneFlow;

namespace TrafficLanesMarkings.Systems.City
{
    internal enum CityFileAction
    {
        None,
        Export,
        Open,
        Import,
    }

    /// <summary>What the last action of the Export and import window did. <c>error</c> is one of
    /// the words of <see cref="CityFiles"/>, empty when it went well; <c>detail</c> the system's
    /// or the reader's own message for it; <c>entries</c> how many settings an export
    /// wrote.</summary>
    internal struct CityFileResult
    {
        public CityFileAction action;
        public string path;
        public string error;
        public string detail;
        public int entries;

        public readonly bool Ok => string.IsNullOrEmpty(error);
    }

    /// <summary>One kind of settings of an opened file.</summary>
    internal sealed class CityFilePart
    {
        public ICityFileKind kind;
        public ICityFileEntries entries;
        /// <summary>The player asked for it; <see cref="applied"/> and <see cref="skipped"/>
        /// count then.</summary>
        public bool chosen;
        public int applied;
        public int skipped;
    }

    /// <summary>A file that was read and looked up in the loaded city.</summary>
    internal sealed class OpenedCityFile
    {
        public string path;
        /// <summary>The name of the city it was written in.</summary>
        public string city;
        public readonly List<CityFilePart> parts = new List<CityFilePart>();
        /// <summary>Kinds of settings in it that this version of the mod does not know.</summary>
        public int unknown;
        /// <summary>It was put on the city: the parts say what became of it.</summary>
        public bool imported;
    }

    /// <summary>
    /// The actions of the Export and import window: writes a <see cref="CityFile"/>, opens one,
    /// which looks everything in it up in the loaded city without changing anything, and puts the
    /// kinds the player picked from an opened one on the city. Works as
    /// <see cref="CityMaintenanceSystem"/> does: a request is carried out on this system's next
    /// update, in Modification1, so what it tags is rebuilt by the game in the same frame, and an
    /// import handles a limited number of settings per frame. A kind starts in a new frame, when
    /// what the one before it changed is built.
    ///
    /// Also starts a new city from the player's defaults (<see cref="NewCityDefaults"/>), once it
    /// has finished loading: as an import, so every change takes effect the way it does when it is
    /// made by hand. By its second update every system that follows a setting has seen the city as
    /// it was loaded, and takes what changes after that for a change (PolicyRebuildSystem.Compare).
    /// </summary>
    public partial class CityFileSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Settings put on the city per frame.
        private const int kBatch = 100;

        private static CityFileSystem s_Instance;
        private static int s_Serial;
        private static CityFileResult s_Last;
        private static OpenedCityFile s_Opened;

        private CityFileAction _requested;
        private string _path;
        private bool _startNewCity;

        // The import that is running, with where it is.
        private OpenedCityFile _importing;
        private int _part;
        private int _cursor;

        /// <summary>True from a request until it is done.</summary>
        public static bool Busy => s_Instance != null
            && (s_Instance._requested != CityFileAction.None || s_Instance._importing != null || s_Instance._startNewCity);

        /// <summary>Goes up when anything the window shows changed.</summary>
        public static int Serial => s_Serial;

        internal static CityFileResult Last => s_Last;

        /// <summary>The file the window shows; null for none.</summary>
        internal static OpenedCityFile Opened => s_Opened;

        private static bool CanStart => s_Instance != null && !Busy && !CityMaintenanceSystem.Busy
            && CitySettingsSystem.HasCity && GameManager.instance.gameMode.IsGame();

        /// <summary>Writes everything to a file, over one that is there. False while another
        /// action is running or no city is loaded.</summary>
        internal static bool RequestExport(string path) => Request(CityFileAction.Export, path);

        /// <summary>Reads a file and looks it up in the city, in place of the one that was
        /// open.</summary>
        internal static bool RequestOpen(string path) => Request(CityFileAction.Open, path);

        /// <summary>Puts the kinds with these keys from the opened file on the city.</summary>
        internal static bool RequestImport(ICollection<string> keys)
        {
            if (s_Opened == null || s_Opened.imported || !CanStart) return false;
            bool any = false;
            foreach (CityFilePart part in s_Opened.parts)
            {
                part.chosen = keys.Contains(part.kind.Key);
                any |= part.chosen;
            }
            return any && Request(CityFileAction.Import, s_Opened.path);
        }

        private static bool Request(CityFileAction action, string path)
        {
            if (!CanStart) return false;
            s_Instance._requested = action;
            s_Instance._path = path;
            s_Serial++;
            return true;
        }

        internal static void Close()
        {
            if (Busy) return;
            s_Opened = null;
            s_Last = default;
            s_Serial++;
        }

        /// <summary>Shows a refusal in the window for an action that was not started.</summary>
        internal static void Refuse(CityFileAction action, string error)
        {
            s_Last = new CityFileResult { action = action, path = "", error = error, detail = "" };
            s_Serial++;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            s_Instance = this;
        }

        protected override void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            base.OnDestroy();
        }

        // Junctions and roads of the city being left mean nothing in the next one.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (Busy) log.Info("city file: dropped, another city is loading");
            _requested = CityFileAction.None;
            _startNewCity = false;
            _importing = null;
            s_Opened = null;
            s_Last = default;
            s_Serial++;
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _startNewCity = purpose == Purpose.NewGame && mode.IsGame() && NewCityDefaults.Look();
        }

        protected override void OnUpdate()
        {
            if (_importing != null)
            {
                Step();
                return;
            }
            if (_startNewCity)
            {
                _startNewCity = false;
                StartNewCity();
                return;
            }
            if (_requested == CityFileAction.None) return;
            CityFileAction action = _requested;
            _requested = CityFileAction.None;
            switch (action)
            {
                case CityFileAction.Export:
                    Export();
                    break;
                case CityFileAction.Open:
                    s_Opened = TryOpen(_path, out CityFileResult result);
                    Finish(result);
                    break;
                case CityFileAction.Import:
                    // Starts working in the next frame.
                    Begin(s_Opened);
                    break;
            }
        }

        private void Finish(CityFileResult result)
        {
            s_Last = result;
            s_Serial++;
            if (!result.Ok) log.Warn($"city file: {result.action} of {result.path} failed ({result.error}): {result.detail}");
        }

        private static CityFileResult Failure(CityFileAction action, string path, Exception e)
            => new CityFileResult { action = action, path = path, error = CityFiles.ErrorOf(e), detail = e.Message };

        private void Export()
        {
            string text = CityFile.Collect(new CityFileContext(World), CityFileKinds.All, out int entries);
            try
            {
                CityFiles.Write(_path, text);
            }
            catch (Exception e) when (CityFiles.IsFileError(e))
            {
                Finish(Failure(CityFileAction.Export, _path, e));
                return;
            }
            log.Info($"city file: {entries} settings written to {_path}");
            Finish(new CityFileResult { action = CityFileAction.Export, path = _path, entries = entries });
        }

        /// <summary>Null, with the reason as the result, for a file that cannot be read.</summary>
        private OpenedCityFile TryOpen(string path, out CityFileResult result)
        {
            result = new CityFileResult { action = CityFileAction.Open, path = path };
            CityFile file;
            try
            {
                file = CityFile.Read(path);
            }
            catch (Exception e) when (CityFiles.IsFileError(e) || e is FormatException)
            {
                result = Failure(CityFileAction.Open, path, e);
                return null;
            }

            var context = new CityFileContext(World);
            var opened = new OpenedCityFile { path = path, city = file.city };
            try
            {
                for (int i = 0; i < file.sections.Count; i++)
                {
                    CityFileSection section = file.sections[i];
                    ICityFileKind kind = CityFileKinds.Find(section.key);
                    if (kind == null || section.version > kind.Version)
                    {
                        opened.unknown++;
                        log.Info($"city file: '{section.key}' version {section.version} is not known to this version of the mod, left out");
                        continue;
                    }
                    ICityFileEntries entries = kind.Open(context, section.lines);
                    if (entries.Count == 0) continue;
                    opened.parts.Add(new CityFilePart { kind = kind, entries = entries });
                    log.Info($"city file: {section.key}: {entries.Matching} of {entries.Count} found in this city");
                }
            }
            catch (FormatException e)
            {
                result = Failure(CityFileAction.Open, path, e);
                return null;
            }
            // In the order they have to go on, whatever the order in the file.
            opened.parts.Sort((a, b) => Array.IndexOf(CityFileKinds.All, a.kind).CompareTo(Array.IndexOf(CityFileKinds.All, b.kind)));
            return opened;
        }

        private void StartNewCity()
        {
            OpenedCityFile defaults = TryOpen(NewCityDefaults.FilePath, out CityFileResult result);
            if (defaults == null)
            {
                log.Warn($"city file: the defaults for new cities could not be read ({result.error}): {result.detail}");
                s_Serial++;
                return;
            }
            defaults.parts.RemoveAll(part => part.kind.TiedToPlace);
            foreach (CityFilePart part in defaults.parts) part.chosen = true;
            log.Info($"city file: new city, starts from {defaults.path}");
            Begin(defaults);
        }

        private void Begin(OpenedCityFile file)
        {
            _importing = file;
            _part = 0;
            _cursor = 0;
        }

        private void Step()
        {
            while (_part < _importing.parts.Count && !_importing.parts[_part].chosen) _part++;
            if (_part >= _importing.parts.Count)
            {
                OpenedCityFile done = _importing;
                _importing = null;
                done.imported = true;
                if (done == s_Opened) Finish(new CityFileResult { action = CityFileAction.Import, path = done.path });
                else s_Serial++;
                return;
            }

            CityFilePart part = _importing.parts[_part];
            part.entries.BeginBatch();
            int end = Math.Min(_cursor + kBatch, part.entries.Count);
            for (; _cursor < end; _cursor++)
            {
                if (part.entries.Apply(_cursor)) part.applied++;
                else part.skipped++;
            }
            if (_cursor < part.entries.Count) return;
            log.Info($"city file: {part.kind.Key}: {part.applied} applied, {part.skipped} skipped, from {_importing.path}");
            _part++;
            _cursor = 0;
        }
    }
}
