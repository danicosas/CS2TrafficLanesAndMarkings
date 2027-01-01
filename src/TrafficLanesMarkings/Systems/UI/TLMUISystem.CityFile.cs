using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.City;
using TrafficLanesMarkings.Systems.City;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>A file the window lists.</summary>
    public class CityFileItemVM
    {
        public string folder = "";
        public string name = "";
        public string written = "";
    }

    /// <summary>One kind of settings of the opened file. <c>tied</c>: it sits on junctions or
    /// roads, <c>matching</c> of its <c>count</c> were found in this city. Once <c>done</c>,
    /// <c>applied</c> and <c>skipped</c> say what the import did, and <c>closedWays</c> and
    /// <c>openWays</c> what the raised islands of the markings do.</summary>
    public class CityFilePartVM
    {
        public string key = "";
        public bool tied;
        public int count;
        public int matching;
        public bool done;
        public int applied;
        public int skipped;
        public int closedWays;
        public int openWays;
    }

    /// <summary>The Export and import window (mods/city-file-window.tsx) and the buttons for the
    /// defaults of new cities. <c>folder</c> and <c>name</c> are what its fields start with,
    /// <c>ownFolder</c> is TLM's own; <c>opened</c> is the path of the file whose <c>parts</c> are
    /// shown, empty for none. <c>action</c>, <c>error</c> and <c>detail</c> are what was done last
    /// and what went wrong (CityFiles has the words). <c>defaults</c>: there are defaults for new
    /// cities; <c>defaultsAction</c> and <c>defaultsError</c> are what its buttons did
    /// last.</summary>
    public class CityFilesVM
    {
        public string folder = "";
        public string name = "";
        public string ownFolder = "";
        public CityFileItemVM[] files = Array.Empty<CityFileItemVM>();
        public string opened = "";
        public string openedCity = "";
        public int unknown;
        public bool imported;
        public CityFilePartVM[] parts = Array.Empty<CityFilePartVM>();
        public string action = "";
        public string error = "";
        public string detail = "";
        public string path = "";
        public int entries;
        public bool defaults;
        public string defaultsAction = "";
        public string defaultsError = "";
    }

    // The Export and import window: what CityFileSystem and NewCityDefaults do, for the UI. The
    // question before a file is replaced is asked here.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<CityFilesVM> _cityFiles;
        private ValueBindingHelper<ToolboxLayoutVM> _cityFileLayout;
        private readonly List<CityFileItem> _cityFileList = new List<CityFileItem>();
        private int _lastCityFileSerial = -1;
        // Something of the window changed that CityFileSystem does not count.
        private bool _cityFilesChanged;
        private string _defaultsAction = "";
        private string _defaultsError = "";

        private void CreateCityFileBindings()
        {
            _cityFiles = CreateBinding("GetCityFiles", new CityFilesVM());
            _cityFileLayout = CreateBinding("GetCityFileLayout", ParseSpeedPaletteLayout(Mod.Settings?.CityFileLayout));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetCityFileLayout", OnSetCityFileLayout);
            // When the window or the Maintenance tab opens: the files can have changed meanwhile.
            CreateTrigger("RefreshCityFiles", ReadCityFileList);
            CreateTrigger<string, string>("ExportCityFile", OnExportCityFile);
            CreateTrigger<string, string>("OpenCityFile", OnOpenCityFile);
            // The keys of the kinds, with commas between them.
            CreateTrigger<string>("ImportCityFile", OnImportCityFile);
            CreateTrigger("CloseCityFile", CityFileSystem.Close);
            CreateTrigger("SaveNewCityDefaults", OnSaveNewCityDefaults);
            CreateTrigger("ClearNewCityDefaults", OnClearNewCityDefaults);
        }

        private void OnSetCityFileLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = Math.Max(0, x), y = Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.CityFileLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _cityFileLayout.Value = vm;
        }

        private void ReadCityFileList()
        {
            _cityFileList.Clear();
            _cityFileList.AddRange(CityFiles.List());
            NewCityDefaults.Look();
            _cityFilesChanged = true;
        }

        private void OnExportCityFile(string folder, string name)
        {
            if (!CityFiles.TryBuild(folder, name, out string path, out string error))
            {
                CityFileSystem.Refuse(CityFileAction.Export, error);
                return;
            }
            if (!File.Exists(path))
            {
                Export();
                return;
            }
            // The dialog gives \ and * a meaning of its own.
            string text = CityToolText("ReplaceFile.Text").Replace("{FILE}", ModConflicts.Escape(path));
            ModConflicts.Confirm(CityToolText("ReplaceFile.Title"), text, CityToolText("ReplaceFile.Yes"), CityToolText("No"), Export);

            void Export()
            {
                if (!CityFileSystem.RequestExport(path)) log.Debug("ExportCityFile: refused, another action is running or no city is loaded");
            }
        }

        private void OnOpenCityFile(string folder, string name)
        {
            if (!CityFiles.TryBuild(folder, name, out string path, out string error)) CityFileSystem.Refuse(CityFileAction.Open, error);
            else if (!CityFileSystem.RequestOpen(path)) log.Debug("OpenCityFile: refused, another action is running or no city is loaded");
        }

        private void OnImportCityFile(string keys)
        {
            if (!CityFileSystem.RequestImport((keys ?? "").Split(',')))
                log.Debug("ImportCityFile: refused, nothing is picked, no file is open or another action is running");
        }

        private void OnSaveNewCityDefaults()
        {
            if (!CitySettingsSystem.HasCity) return;
            NewCityDefaults.Save(World, out _defaultsError);
            _defaultsAction = "save";
            _cityFilesChanged = true;
        }

        private void OnClearNewCityDefaults()
        {
            NewCityDefaults.Clear(out _defaultsError);
            _defaultsAction = "clear";
            _cityFilesChanged = true;
        }

        /// <summary>The folder of a file that was written or read is the one the window starts
        /// with next time.</summary>
        private static void RememberFolder(string path)
        {
            if (Mod.Settings == null) return;
            string folder = Path.GetDirectoryName(path);
            if (folder == CityFiles.Folder) folder = "";
            if (folder == Mod.Settings.CityFileFolder) return;
            Mod.Settings.CityFileFolder = folder;
            Mod.Settings.Apply();
        }

        private void RefreshCityFiles()
        {
            int serial = CityFileSystem.Serial;
            if (serial == _lastCityFileSerial && !_cityFilesChanged) return;
            CityFileResult last = CityFileSystem.Last;
            if (serial != _lastCityFileSerial && last.Ok && (last.action == CityFileAction.Export || last.action == CityFileAction.Open))
            {
                RememberFolder(last.path);
                if (last.action == CityFileAction.Export) ReadCityFileList();
            }
            // What the buttons for new cities did belongs to the city they were pressed in.
            if (!CitySettingsSystem.HasCity) _defaultsAction = _defaultsError = "";
            _lastCityFileSerial = serial;
            _cityFilesChanged = false;

            string folder = Mod.Settings?.CityFileFolder;
            var vm = new CityFilesVM
            {
                folder = string.IsNullOrEmpty(folder) ? CityFiles.Folder : folder,
                name = TrafficRules.FileNameOf(World.GetOrCreateSystemManaged<CityConfigurationSystem>().cityName),
                ownFolder = CityFiles.Folder,
                files = new CityFileItemVM[_cityFileList.Count],
                action = last.action == CityFileAction.None ? "" : last.action.ToString().ToLowerInvariant(),
                error = last.error ?? "",
                detail = last.detail ?? "",
                path = last.path ?? "",
                entries = last.entries,
                defaults = NewCityDefaults.Exists,
                defaultsAction = _defaultsAction,
                defaultsError = _defaultsError,
            };
            for (int i = 0; i < vm.files.Length; i++)
            {
                CityFileItem file = _cityFileList[i];
                vm.files[i] = new CityFileItemVM { folder = file.folder, name = file.name, written = file.written.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
            }
            OpenedCityFile opened = CityFileSystem.Opened;
            if (opened != null)
            {
                vm.opened = opened.path;
                vm.openedCity = opened.city;
                vm.unknown = opened.unknown;
                vm.imported = opened.imported;
                vm.parts = new CityFilePartVM[opened.parts.Count];
                for (int i = 0; i < vm.parts.Length; i++)
                {
                    CityFilePart part = opened.parts[i];
                    vm.parts[i] = new CityFilePartVM
                    {
                        key = part.kind.Key,
                        tied = part.kind.TiedToPlace,
                        count = part.entries.Count,
                        matching = part.entries.Matching,
                        done = opened.imported && part.chosen,
                        applied = part.applied,
                        skipped = part.skipped,
                        closedWays = (part.entries as IClosesWays)?.ClosedWays ?? 0,
                        openWays = (part.entries as IClosesWays)?.OpenWays ?? 0,
                    };
                }
            }
            _cityFiles.Value = vm;
        }
    }
}
