// Entry point: the game imports this .mjs, calls the default-exported `register` and mounts
// the components into the requested slots.
import { ModRegistrar } from "cs2/modding";
import "./index.scss";
import { TLMPanel } from "mods/tlm-panel";
import { Toolbar } from "mods/toolbar";
import { TrafficLightsPanel } from "mods/traffic-lights-panel";
import { AdjustRoadsPanel } from "mods/adjust-roads-panel";
import { EditNetworkPanel } from "mods/edit-network-panel";
import { JunctionShapePanel } from "mods/junction-shape-panel";
import { RoadDressingPanel } from "mods/road-dressing-panel";
import { RoundaboutPanel } from "mods/roundabout-panel";
import { startWorldIcons } from "hooks/worldIcons";
import { withInterfaceStyle } from "styles/interfaceStyle";
// Shown by the game's own info view list, which finds them in the mod's folder
// (InfoviewPrefabSystem.cs); imported only so that the build puts them there.
import "./assets/infoview-parking.svg";
import "./assets/infoview-transit-access.svg";

// Each part is wrapped in withInterfaceStyle, which applies the player's interface scale and
// window transparency.
const register: ModRegistrar = (moduleRegistry) => {
  // The toolbar button first: nothing after it may stop it from being registered.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(Toolbar));
  // The panel decides itself when to render (tool active and a node selected).
  moduleRegistry.append("GameTopRight", withInterfaceStyle(TLMPanel));
  // The Timed Traffic Lights window shows itself while that tool is active; it portals
  // to document.body like the Speed Limits window.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(TrafficLightsPanel));
  // The Adjust Roads panel shows itself while that tool is active, the same way.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(AdjustRoadsPanel));
  // The Edit Network window shows itself while that tool is active, the same way.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(EditNetworkPanel));
  // The Junction Shape window shows itself while that tool is active, the same way.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(JunctionShapePanel));
  // The Road Dressing window shows itself while that tool is active, the same way.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(RoadDressingPanel));
  // The Roundabout builder window shows itself while that tool is active, the same way.
  moduleRegistry.append("GameTopLeft", withInterfaceStyle(RoundaboutPanel));
  // Icons the tools pin to places in the city; drawn outside React (see hooks/worldIcons.ts).
  // Started last and guarded, so a failure here cannot take the UI down with it.
  try {
    startWorldIcons();
  } catch (e) {
    console.error("TrafficLanesMarkings UI: world icons failed to start", e);
  }
  console.log("TrafficLanesMarkings UI: registered (GameTopLeft toolbar + GameTopRight panel)");
};

export default register;
