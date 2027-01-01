import { useEffect } from "react";
import { bindValue, useValue, trigger } from "cs2/api";
import { BINDING_GROUP } from "../bindingGroup";
import type { ToolboxLayoutVM } from "./useToolbar";

// The Export and import window and the defaults for new cities: mirrors CityFilesVM and its
// parts (TLMUISystem.CityFile.cs).

export interface CityFileItemVM {
  folder: string;
  name: string;
  written: string;
}

export interface CityFilePartVM {
  key: string;       // ICityFileKind.Key; its name is "cityFile.kind.<key>"
  tied: boolean;     // sits on junctions or roads, which another city may not have
  count: number;
  matching: number;  // of these, found in this city
  done: boolean;     // imported: applied and skipped count
  applied: number;
  skipped: number;
  closedWays: number; // by raised islands that came with the markings
  openWays: number;   // lanes whose only way on stays open over one
}

export interface CityFilesVM {
  folder: string;    // what the fields start with
  name: string;
  ownFolder: string;
  files: CityFileItemVM[];
  opened: string;    // path of the opened file, empty for none
  openedCity: string;
  unknown: number;   // kinds of settings in it that this version does not know
  imported: boolean;
  parts: CityFilePartVM[];
  action: string;    // what was done last: "export", "open", "import" or empty
  error: string;     // empty when it went well
  detail: string;
  path: string;
  entries: number;
  defaults: boolean; // there are defaults for new cities
  defaultsAction: string; // "save", "clear" or empty
  defaultsError: string;
}

const NO_FILES: CityFilesVM = {
  folder: "",
  name: "",
  ownFolder: "",
  files: [],
  opened: "",
  openedCity: "",
  unknown: 0,
  imported: false,
  parts: [],
  action: "",
  error: "",
  detail: "",
  path: "",
  entries: 0,
  defaults: false,
  defaultsAction: "",
  defaultsError: "",
};
const NO_LAYOUT: ToolboxLayoutVM = { x: -1, y: -1, w: 0, h: 0, scale: 100 };

const FILES_BINDING = bindValue<CityFilesVM>(BINDING_GROUP, "GetCityFiles", NO_FILES);
const LAYOUT_BINDING = bindValue<ToolboxLayoutVM>(BINDING_GROUP, "GetCityFileLayout", NO_LAYOUT);

export const useCityFiles = (): CityFilesVM => {
  const files = useValue(FILES_BINDING);
  return files && Array.isArray(files.files) && Array.isArray(files.parts) ? files : NO_FILES;
};

// Where the player last dragged the window (x = -1: never moved); w and h unused.
export const useCityFileLayout = (): ToolboxLayoutVM => useValue(LAYOUT_BINDING) ?? NO_LAYOUT;

// Saves the window position to the mod settings. Sent once when a drag ends.
export const cmdSetCityFileLayout = (x: number, y: number) => {
  trigger(BINDING_GROUP, "SetCityFileLayout", Math.round(x), Math.round(y));
};

// Has C# look again which files there are, once when what shows them opens.
export const useFreshCityFiles = () => {
  useEffect(() => {
    trigger(BINDING_GROUP, "RefreshCityFiles");
  }, []);
};

// Asks first, in the game's own confirmation window, when the file is there already.
export const cmdExportCityFile = (folder: string, name: string) => {
  trigger(BINDING_GROUP, "ExportCityFile", folder, name);
};

// Reads the file and looks it up in the city; changes nothing.
export const cmdOpenCityFile = (folder: string, name: string) => {
  trigger(BINDING_GROUP, "OpenCityFile", folder, name);
};

// Puts these kinds of the opened file on the city.
export const cmdImportCityFile = (keys: string[]) => {
  trigger(BINDING_GROUP, "ImportCityFile", keys.join(","));
};

export const cmdCloseCityFile = () => {
  trigger(BINDING_GROUP, "CloseCityFile");
};

export const cmdSaveNewCityDefaults = () => {
  trigger(BINDING_GROUP, "SaveNewCityDefaults");
};

export const cmdClearNewCityDefaults = () => {
  trigger(BINDING_GROUP, "ClearNewCityDefaults");
};
