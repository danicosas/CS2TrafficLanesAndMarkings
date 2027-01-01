import { Component, CSSProperties, ErrorInfo, MouseEvent as ReactMouseEvent, ReactNode, useCallback, useEffect, useRef, useState } from "react";
import { FloatingButton, Tooltip as GameTooltip } from "cs2/ui";
import {
  useToolbar,
  useToolboxLayout,
  useToolHint,
  useToolGuide,
  useUiOptions,
  useCityWindow,
  cmdToggleTool,
  cmdSetToolPersistent,
  cmdSetToolboxLayout,
  cmdSetToolboxOpen,
  cmdSetHintsVisible,
  cmdSetToolboxLocked,
  MARKINGS_TOOL_KEY,
  TRAFFIC_LIGHTS_TOOL_KEY,
  JUNCTION_RESTRICTIONS_TOOL_KEY,
  LANE_CONNECTORS_TOOL_KEY,
  LANE_ARROWS_TOOL_KEY,
  PRIORITY_SIGNS_TOOL_KEY,
  SPEED_LIMITS_TOOL_KEY,
  PARKING_RESTRICTIONS_TOOL_KEY,
  VEHICLE_RESTRICTIONS_TOOL_KEY,
  MANUAL_TRAFFIC_LIGHTS_TOOL_KEY,
  TIMED_TRAFFIC_LIGHTS_TOOL_KEY,
  ADJUST_ROADS_TOOL_KEY,
  EDIT_NETWORK_TOOL_KEY,
  JUNCTION_SHAPE_TOOL_KEY,
  ROAD_DRESSING_TOOL_KEY,
  ROUNDABOUT_TOOL_KEY,
  TRAIN_SIGNALS_TOOL_KEY,
  ToolButtonVM,
  ToolboxLayoutVM,
} from "../hooks/useToolbar";
import { useMessageDetail } from "../hooks/useIslands";
import { clamp, clampToScreen, useDrag, useKeepOnScreen, useScalePercent, WindowPos } from "../hooks/useWindowDrag";
import { Tooltip } from "../components/Tooltip";
import { Eye, EyeOff, Lock, Unlock } from "../components/icons";
import { tokens as T } from "../styles/tokens";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import mainIconSrc from "../assets/tlm.svg";
import markingIconSrc from "../assets/marking-tool.svg";
import trafficLightIconSrc from "../assets/traffic-light-tool.svg";
import junctionRestrictionsIconSrc from "../assets/junction-restrictions-tool.svg";
import laneConnectorsIconSrc from "../assets/lane-connectors-tool.svg";
import laneArrowsIconSrc from "../assets/lane-arrows-tool.svg";
import prioritySignsIconSrc from "../assets/priority-signs-tool.svg";
import speedLimitsIconSrc from "../assets/speed-limits-tool.svg";
import parkingRestrictionsIconSrc from "../assets/parking-restrictions-tool.svg";
import vehicleRestrictionsIconSrc from "../assets/vehicle-restrictions-tool.svg";
import manualTrafficLightsIconSrc from "../assets/manual-traffic-lights-tool.svg";
import timedTrafficLightsIconSrc from "../assets/timed-traffic-lights-tool.svg";
import adjustRoadsIconSrc from "../assets/adjust-roads-tool.svg";
import editNetworkIconSrc from "../assets/edit-network-tool.svg";
import junctionShapeIconSrc from "../assets/junction-shape-tool.svg";
import roadDressingIconSrc from "../assets/road-dressing-tool.svg";
import roundaboutIconSrc from "../assets/roundabout-tool.svg";
import trainSignalsIconSrc from "../assets/train-signals-tool.svg";
import cityIconSrc from "../assets/city-settings-tool.svg";
import { SpeedPalette } from "./speed-palette";
import { CityWindow } from "./city-window";
import { ToolGuide } from "./tool-guide";
import { HeaderBtn, Message, NoteLine } from "../components/controls";
import { Window } from "../components/Window";
import {
  BoxBody,
  EyeBtn,
  EyeSpot,
  HintTitle,
  HintUnderground,
  Hints,
  ResizeGrip,
  ToolBtn,
  ToolIcon,
  ToolSlot,
} from "./toolbox.styles";

// Icon, tooltip and name per tool, keyed by the C# tool's ToolKey. A tool C# reports that
// has no entry here gets no button, so add the entry together with the tool.
const TOOLS: Record<string, { icon: string; tooltip: StringKey; name: StringKey }> = {
  [MARKINGS_TOOL_KEY]: {
    icon: markingIconSrc,
    tooltip: "toolbar.tool.markings.tooltip",
    name: "toolbar.tool.markings.name",
  },
  [TRAFFIC_LIGHTS_TOOL_KEY]: {
    icon: trafficLightIconSrc,
    tooltip: "toolbar.tool.trafficLights.tooltip",
    name: "toolbar.tool.trafficLights.name",
  },
  [JUNCTION_RESTRICTIONS_TOOL_KEY]: {
    icon: junctionRestrictionsIconSrc,
    tooltip: "toolbar.tool.junctionRestrictions.tooltip",
    name: "toolbar.tool.junctionRestrictions.name",
  },
  [LANE_CONNECTORS_TOOL_KEY]: {
    icon: laneConnectorsIconSrc,
    tooltip: "toolbar.tool.laneConnectors.tooltip",
    name: "toolbar.tool.laneConnectors.name",
  },
  [LANE_ARROWS_TOOL_KEY]: {
    icon: laneArrowsIconSrc,
    tooltip: "toolbar.tool.laneArrows.tooltip",
    name: "toolbar.tool.laneArrows.name",
  },
  [PRIORITY_SIGNS_TOOL_KEY]: {
    icon: prioritySignsIconSrc,
    tooltip: "toolbar.tool.prioritySigns.tooltip",
    name: "toolbar.tool.prioritySigns.name",
  },
  [SPEED_LIMITS_TOOL_KEY]: {
    icon: speedLimitsIconSrc,
    tooltip: "toolbar.tool.speedLimits.tooltip",
    name: "toolbar.tool.speedLimits.name",
  },
  [PARKING_RESTRICTIONS_TOOL_KEY]: {
    icon: parkingRestrictionsIconSrc,
    tooltip: "toolbar.tool.parkingRestrictions.tooltip",
    name: "toolbar.tool.parkingRestrictions.name",
  },
  [VEHICLE_RESTRICTIONS_TOOL_KEY]: {
    icon: vehicleRestrictionsIconSrc,
    tooltip: "toolbar.tool.vehicleRestrictions.tooltip",
    name: "toolbar.tool.vehicleRestrictions.name",
  },
  [MANUAL_TRAFFIC_LIGHTS_TOOL_KEY]: {
    icon: manualTrafficLightsIconSrc,
    tooltip: "toolbar.tool.manualTrafficLights.tooltip",
    name: "toolbar.tool.manualTrafficLights.name",
  },
  [TIMED_TRAFFIC_LIGHTS_TOOL_KEY]: {
    icon: timedTrafficLightsIconSrc,
    tooltip: "toolbar.tool.timedTrafficLights.tooltip",
    name: "toolbar.tool.timedTrafficLights.name",
  },
  [ADJUST_ROADS_TOOL_KEY]: {
    icon: adjustRoadsIconSrc,
    tooltip: "toolbar.tool.adjustRoads.tooltip",
    name: "toolbar.tool.adjustRoads.name",
  },
  [EDIT_NETWORK_TOOL_KEY]: {
    icon: editNetworkIconSrc,
    tooltip: "toolbar.tool.editNetwork.tooltip",
    name: "toolbar.tool.editNetwork.name",
  },
  [JUNCTION_SHAPE_TOOL_KEY]: {
    icon: junctionShapeIconSrc,
    tooltip: "toolbar.tool.junctionShape.tooltip",
    name: "toolbar.tool.junctionShape.name",
  },
  [ROAD_DRESSING_TOOL_KEY]: {
    icon: roadDressingIconSrc,
    tooltip: "toolbar.tool.roadDressing.tooltip",
    name: "toolbar.tool.roadDressing.name",
  },
  [ROUNDABOUT_TOOL_KEY]: {
    icon: roundaboutIconSrc,
    tooltip: "toolbar.tool.roundabout.tooltip",
    name: "toolbar.tool.roundabout.name",
  },
  [TRAIN_SIGNALS_TOOL_KEY]: {
    icon: trainSignalsIconSrc,
    tooltip: "toolbar.tool.trainSignals.tooltip",
    name: "toolbar.tool.trainSignals.name",
  },
};

// Hint lines per hint key (TLMToolSystemBase.HintKey): what the mouse and keys do in the
// tool's current step. Shown in the hints panel under the tool buttons.
const HINTS: Record<string, StringKey[]> = {
  "markings": ["hint.markings.select", "hint.common.escClose"],
  "markings.node": [
    "hint.markings.node.dot",
    "hint.markings.node.other",
    "hint.markings.node.area",
    "hint.markings.node.symbol",
    "hint.markings.node.drag",
    "hint.markings.node.offset",
    "hint.markings.node.copy",
    "hint.common.escBack",
  ],
  // The style picked for the next line has objects, and none is chosen.
  "markings.objects": [
    "hint.markings.objects",
    "hint.markings.node.dot",
    "hint.markings.node.area",
    "hint.markings.node.drag",
    "hint.common.escBack",
  ],
  "markings.source": ["hint.markings.source.dot", "hint.markings.source.repeat", "hint.markings.node.offset", "hint.common.escBack"],
  "markings.symbol": ["hint.markings.symbol.place", "hint.markings.symbol.edit", "hint.markings.symbol.pick", "hint.common.escBack"],
  "markings.area": ["hint.markings.area.add", "hint.markings.area.undo", "hint.markings.area.close", "hint.common.escBack"],
  // The next area becomes a raised island: at a junction, and along a road.
  "markings.area.island": ["hint.markings.area.add", "hint.markings.area.undo", "hint.markings.area.close", "hint.markings.area.island", "hint.common.escBack"],
  // At a junction whose lanes the game or another mod builds.
  "markings.area.island.noClosing": ["hint.markings.area.add", "hint.markings.area.undo", "hint.markings.area.close", "hint.markings.area.island.noClosing", "hint.common.escBack"],
  "markings.area.island.edge": ["hint.markings.area.add", "hint.markings.area.undo", "hint.markings.area.close", "hint.markings.area.island.edge", "hint.common.escBack"],
  "markings.drag": ["hint.markings.drag.release", "hint.markings.drag.shift", "hint.markings.drag.cancel"],
  "markings.edge": [
    "hint.markings.node.dot",
    "hint.markings.edge.other",
    "hint.markings.node.area",
    "hint.markings.node.symbol",
    "hint.markings.node.drag",
    "hint.markings.edge.rows",
    "hint.markings.edge.shift",
    "hint.markings.edge.copy",
    "hint.common.escBack",
  ],
  "trafficLights": [
    "hint.trafficLights.click",
    "hint.trafficLights.icons",
    "hint.trafficLights.zoom",
    "hint.common.rightClickClose",
  ],
  "junctionRestrictions": [
    "hint.junctionRestrictions.select",
    "hint.junctionRestrictions.summary",
    "hint.common.rightClickClose",
  ],
  "junctionRestrictions.selected": [
    "hint.junctionRestrictions.toggle",
    "hint.junctionRestrictions.rules",
    "hint.junctionRestrictions.icons",
    "hint.junctionRestrictions.reset",
    "hint.common.rightClickBack",
  ],
  // The same while this mod does not build the lanes: crossings and blocked junctions only.
  "junctionRestrictions.noLanes": [
    "hint.junctionRestrictions.select",
    "hint.junctionRestrictions.summary",
    "hint.junctionRestrictions.noLanes",
    "hint.common.rightClickClose",
  ],
  "junctionRestrictions.selected.noLanes": [
    "hint.junctionRestrictions.toggle",
    "hint.junctionRestrictions.noLanes",
    "hint.junctionRestrictions.icons",
    "hint.junctionRestrictions.reset",
    "hint.common.rightClickBack",
  ],
  "laneConnectors": [
    "hint.laneConnectors.select",
    "hint.laneConnectors.summary",
    "hint.common.rightClickClose",
  ],
  "laneConnectors.node": [
    "hint.laneConnectors.source",
    "hint.laneConnectors.legend",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  "laneConnectors.node.shared": [
    "hint.laneConnectors.source",
    "hint.laneConnectors.shared",
    "hint.laneConnectors.legend",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  // A raised island of the marking editor closes connections at the junction.
  "laneConnectors.node.island": [
    "hint.laneConnectors.source",
    "hint.laneConnectors.legend",
    "hint.laneConnectors.island",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  "laneConnectors.node.shared.island": [
    "hint.laneConnectors.source",
    "hint.laneConnectors.shared",
    "hint.laneConnectors.legend",
    "hint.laneConnectors.island",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  "prioritySigns": [
    "hint.prioritySigns.select",
    "hint.prioritySigns.summary",
    "hint.common.rightClickClose",
  ],
  "prioritySigns.selected": [
    "hint.prioritySigns.cycle",
    "hint.prioritySigns.fill",
    "hint.prioritySigns.route",
    "hint.prioritySigns.icons",
    "hint.prioritySigns.reset",
    "hint.common.rightClickBack",
  ],
  "speedLimits": [
    "hint.speedLimits.pick",
    "hint.speedLimits.click",
    "hint.speedLimits.route",
    "hint.speedLimits.namedRoad",
    "hint.speedLimits.ctrl",
    "hint.speedLimits.keys",
    "hint.speedLimits.icons",
    "hint.common.rightClickClose",
  ],
  "speedLimits.lane": [
    "hint.speedLimits.pick",
    "hint.speedLimits.clickLane",
    "hint.speedLimits.route",
    "hint.speedLimits.namedRoad",
    "hint.speedLimits.ctrl",
    "hint.speedLimits.keys",
    "hint.speedLimits.icons",
    "hint.common.rightClickClose",
  ],
  "speedLimits.type": [
    "hint.speedLimits.pick",
    "hint.speedLimits.clickType",
    "hint.speedLimits.typeReset",
    "hint.speedLimits.keys",
    "hint.speedLimits.icons",
    "hint.common.rightClickClose",
  ],
  "parkingRestrictions": [
    "hint.parkingRestrictions.click",
    "hint.parkingRestrictions.route",
    "hint.parkingRestrictions.effect",
    "hint.parkingRestrictions.icons",
    "hint.common.rightClickClose",
  ],
  "vehicleRestrictions": [
    "hint.vehicleRestrictions.point",
    "hint.vehicleRestrictions.summary",
    "hint.vehicleRestrictions.privateMarker",
    "hint.common.rightClickClose",
  ],
  "vehicleRestrictions.road": [
    "hint.vehicleRestrictions.click",
    "hint.vehicleRestrictions.discouraged",
    "hint.vehicleRestrictions.scope",
    "hint.vehicleRestrictions.twoStates",
    "hint.vehicleRestrictions.kinds",
    "hint.vehicleRestrictions.bicycles",
    "hint.vehicleRestrictions.rows",
    "hint.vehicleRestrictions.route",
    "hint.vehicleRestrictions.hard",
    "hint.vehicleRestrictions.private",
    "hint.common.rightClickBack",
  ],
  "vehicleRestrictions.private": [
    "hint.vehicleRestrictions.private.effect",
    "hint.vehicleRestrictions.private.pass",
    "hint.vehicleRestrictions.private.transport",
    "hint.vehicleRestrictions.private.click",
    "hint.vehicleRestrictions.private.route",
    "hint.common.rightClickBack",
  ],
  "laneArrows": ["hint.laneArrows.select", "hint.common.rightClickClose"],
  "laneArrows.selected": [
    "hint.laneArrows.toggle",
    "hint.laneArrows.legend",
    "hint.laneArrows.layouts",
    "hint.laneArrows.reset",
    "hint.common.rightClickBack",
  ],
  "manualTrafficLights": [
    "hint.manualTrafficLights.select",
    "hint.manualTrafficLights.summary",
    "hint.common.rightClickClose",
  ],
  "manualTrafficLights.selected": [
    "hint.manualTrafficLights.click",
    "hint.manualTrafficLights.lights",
    "hint.trafficLightPrograms.crossing",
    "hint.trafficLightPrograms.transit",
    "hint.trafficLightPrograms.trains",
    "hint.trafficLightPrograms.posts",
    "hint.manualTrafficLights.auto",
    "hint.manualTrafficLights.stays",
    "hint.common.rightClickBack",
  ],
  "timedTrafficLights": [
    "hint.timedTrafficLights.select",
    "hint.timedTrafficLights.summary",
    "hint.common.rightClickClose",
  ],
  "timedTrafficLights.selected": [
    "hint.timedTrafficLights.click",
    "hint.trafficLightPrograms.crossing",
    "hint.trafficLightPrograms.transit",
    "hint.trafficLightPrograms.trains",
    "hint.trafficLightPrograms.posts",
    "hint.timedTrafficLights.panel",
    "hint.timedTrafficLights.reset",
    "hint.common.rightClickBack",
  ],
  "timedTrafficLights.group": [
    "hint.timedTrafficLights.group.click",
    "hint.timedTrafficLights.group.back",
  ],
  "trainSignals": [
    "hint.trainSignals.select",
    "hint.trainSignals.summary",
    "hint.common.rightClickClose",
  ],
  "trainSignals.selected": [
    "hint.trainSignals.click",
    "hint.trainSignals.icons",
    "hint.trainSignals.brake",
    "hint.trainSignals.twoWay",
    "hint.trainSignals.reset",
    "hint.trainSignals.stays",
    "hint.common.rightClickBack",
  ],
  "adjustRoads": [
    "hint.adjustRoads.click",
    "hint.adjustRoads.street",
    "hint.common.rightClickClose",
  ],
  "adjustRoads.route": [
    "hint.adjustRoads.drag",
    "hint.adjustRoads.extend",
    "hint.adjustRoads.shorten",
    "hint.adjustRoads.new",
    "hint.adjustRoads.panel",
    "hint.adjustRoads.remove",
    "hint.common.rightClickBack",
  ],
  "adjustRoads.drag": [
    "hint.adjustRoads.dragging",
    "hint.adjustRoads.release",
    "hint.adjustRoads.dragBack",
  ],
  "editNetwork": [
    "hint.editNetwork.click",
    "hint.editNetwork.keeps",
    "hint.common.rightClickClose",
  ],
  "editNetwork.remove": [
    "hint.editNetwork.remove.click",
    "hint.editNetwork.remove.keeps",
    "hint.common.rightClickClose",
  ],
  "editNetwork.connect": [
    "hint.editNetwork.connect.first",
    "hint.editNetwork.connect.shape",
    "hint.common.rightClickClose",
  ],
  "editNetwork.connect.second": [
    "hint.editNetwork.connect.second",
    "hint.editNetwork.connect.oneWay",
    "hint.common.rightClickBack",
  ],
  "editNetwork.connect.build": [
    "hint.editNetwork.connect.build",
    "hint.editNetwork.connect.change",
    "hint.editNetwork.connect.keeps",
    "hint.common.rightClickBack",
  ],
  "editNetwork.parallel": [
    "hint.editNetwork.parallel.first",
    "hint.editNetwork.parallel.window",
    "hint.common.rightClickClose",
  ],
  "editNetwork.parallel.last": [
    "hint.editNetwork.parallel.last",
    "hint.editNetwork.parallel.oneWay",
    "hint.common.rightClickBack",
  ],
  "editNetwork.parallel.build": [
    "hint.editNetwork.connect.build",
    "hint.editNetwork.parallel.change",
    "hint.editNetwork.parallel.loose",
    "hint.common.rightClickBack",
  ],
  "editNetwork.intersect": [
    "hint.editNetwork.intersect.click",
    "hint.editNetwork.intersect.keeps",
    "hint.common.rightClickClose",
  ],
  "editNetwork.slope": [
    "hint.editNetwork.parallel.first",
    "hint.editNetwork.slope.what",
    "hint.common.rightClickClose",
  ],
  "editNetwork.line": [
    "hint.editNetwork.parallel.first",
    "hint.editNetwork.line.what",
    "hint.common.rightClickClose",
  ],
  "editNetwork.arrange.last": [
    "hint.editNetwork.parallel.last",
    "hint.editNetwork.arrange.ends",
    "hint.common.rightClickBack",
  ],
  "editNetwork.slope.apply": [
    "hint.editNetwork.slope.apply",
    "hint.editNetwork.arrange.sides",
    "hint.editNetwork.arrange.keeps",
    "hint.common.rightClickBack",
  ],
  "editNetwork.line.apply": [
    "hint.editNetwork.arrange.apply",
    "hint.editNetwork.arrange.sides",
    "hint.editNetwork.arrange.keeps",
    "hint.common.rightClickBack",
  ],
  "editNetwork.circle": [
    "hint.editNetwork.circle.first",
    "hint.editNetwork.circle.what",
    "hint.common.rightClickClose",
  ],
  "editNetwork.circle.next": [
    "hint.editNetwork.circle.next",
    "hint.editNetwork.circle.close",
    "hint.editNetwork.circle.drop",
    "hint.common.rightClickBack",
  ],
  "editNetwork.circle.apply": [
    "hint.editNetwork.arrange.apply",
    "hint.editNetwork.arrange.sides",
    "hint.editNetwork.arrange.keeps",
    "hint.common.rightClickBack",
  ],
  "editNetwork.join": [
    "hint.editNetwork.join.first",
    "hint.editNetwork.join.what",
    "hint.common.rightClickClose",
  ],
  "editNetwork.join.second": [
    "hint.editNetwork.join.second",
    "hint.editNetwork.join.settings",
    "hint.common.rightClickBack",
  ],
  "editNetwork.split": [
    "hint.editNetwork.split.node",
    "hint.editNetwork.split.what",
    "hint.common.rightClickClose",
  ],
  "editNetwork.split.roads": [
    "hint.editNetwork.split.roads",
    "hint.editNetwork.split.window",
    "hint.common.rightClickBack",
  ],
  "editNetwork.split.place": [
    "hint.editNetwork.split.place",
    "hint.editNetwork.split.height",
    "hint.editNetwork.split.change",
    "hint.editNetwork.split.settings",
    "hint.common.rightClickBack",
  ],
  "editNetwork.flip": [
    "hint.editNetwork.flip.click",
    "hint.editNetwork.flip.settings",
    "hint.common.rightClickClose",
  ],
  "editNetwork.unlock": [
    "hint.editNetwork.unlock.click",
    "hint.editNetwork.unlock.all",
    "hint.editNetwork.unlock.city",
    "hint.editNetwork.unlock.lot",
    "hint.common.rightClickClose",
  ],
  "editNetwork.unlock.offer": [
    "hint.editNetwork.unlock.offer",
    "hint.editNetwork.unlock.tools",
    "hint.editNetwork.unlock.bought",
    "hint.editNetwork.unlock.later",
    "hint.common.rightClickClose",
  ],
  "editNetwork.unlock.marked": [
    "hint.editNetwork.unlock.marked",
    "hint.editNetwork.unlock.bought",
    "hint.editNetwork.unlock.later",
    "hint.common.rightClickClose",
  ],
  "roundabout": [
    "hint.roundabout.press",
    "hint.roundabout.type",
    "hint.roundabout.road",
    "hint.common.rightClickClose",
  ],
  "roundabout.picked": [
    "hint.roundabout.build",
    "hint.roundabout.inside",
    "hint.roundabout.setup",
    "hint.roundabout.settings",
    "hint.common.rightClickBack",
  ],
  "junctionShape": [
    "hint.junctionShape.select",
    "hint.common.rightClickClose",
  ],
  "junctionShape.selected": [
    "hint.junctionShape.type",
    "hint.junctionShape.values",
    "hint.junctionShape.section",
    "hint.junctionShape.slope",
    "hint.junctionShape.lineUp",
    "hint.junctionShape.row",
    "hint.junctionShape.other",
    "hint.junctionShape.reset",
    "hint.common.rightClickBack",
  ],
  "roadDressing": [
    "hint.roadDressing.pick",
    "hint.roadDressing.click",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.rings",
    "hint.roadDressing.junctions",
    "hint.roadDressing.resetKey",
    "hint.common.rightClickClose",
  ],
  "roadDressing.reset": [
    "hint.roadDressing.reset",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.resetOff",
    "hint.common.rightClickClose",
  ],
  "roadDressing.pillars": [
    "hint.roadDressing.pillars.click",
    "hint.roadDressing.pillars.rings",
    "hint.roadDressing.resetKey",
    "hint.common.rightClickClose",
  ],
  "roadDressing.pillars.selected": [
    "hint.roadDressing.pillars.window",
    "hint.roadDressing.pillars.delete",
    "hint.roadDressing.pillars.other",
    "hint.common.rightClickBack",
  ],
  "roadDressing.pillars.reset": [
    "hint.roadDressing.pillars.reset",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.pillars.resetOne",
    "hint.roadDressing.pillars.resetOff",
    "hint.common.rightClickClose",
  ],
  "roadDressing.edging": [
    "hint.roadDressing.edging.pick",
    "hint.roadDressing.edging.click",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.edging.rings",
    "hint.roadDressing.resetKey",
    "hint.common.rightClickClose",
  ],
  "roadDressing.edging.reset": [
    "hint.roadDressing.edging.reset",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.edging.resetOff",
    "hint.common.rightClickClose",
  ],
  "roadDressing.wires": [
    "hint.roadDressing.wires.pick",
    "hint.roadDressing.wires.click",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.wires.city",
    "hint.roadDressing.resetKey",
    "hint.common.rightClickClose",
  ],
  "roadDressing.wires.reset": [
    "hint.roadDressing.wires.reset",
    "hint.roadDressing.route",
    "hint.roadDressing.street",
    "hint.roadDressing.wires.resetOff",
    "hint.common.rightClickClose",
  ],
  "roadDressing.signs": [
    "hint.roadDressing.signs.click",
    "hint.roadDressing.signs.rings",
    "hint.roadDressing.signs.city",
    "hint.roadDressing.signs.resetKey",
    "hint.common.rightClickClose",
  ],
  "roadDressing.signs.selected": [
    "hint.roadDressing.signs.text",
    "hint.roadDressing.signs.empty",
    "hint.roadDressing.signs.delete",
    "hint.roadDressing.signs.other",
    "hint.common.rightClickBack",
  ],
  "roadDressing.signs.reset": [
    "hint.roadDressing.signs.reset",
    "hint.roadDressing.signs.resetOff",
    "hint.common.rightClickClose",
  ],
  "laneConnectors.lane": [
    "hint.laneConnectors.target",
    "hint.laneConnectors.rule",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  "laneConnectors.lane.track": [
    "hint.laneConnectors.target",
    "hint.laneConnectors.track",
    "hint.laneConnectors.twoway",
    "hint.laneConnectors.rule",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
  "laneConnectors.lane.both": [
    "hint.laneConnectors.target",
    "hint.laneConnectors.both",
    "hint.laneConnectors.rule",
    "hint.laneConnectors.keys",
    "hint.laneConnectors.back",
  ],
};

// Text per message key (TLMToolSystemBase.MessageKey). Also read by the tools' own windows
// (tool-message.tsx), which are on screen with the tool box closed.
export const MESSAGES: Record<string, StringKey> = {
  "trafficLights.levelCrossing": "message.trafficLights.levelCrossing",
  "trafficLights.roundabout": "message.trafficLights.roundabout",
  "trafficLights.program": "message.trafficLights.program",
  "trafficLights.programStoodDown": "message.trafficLights.programStoodDown",
  "prioritySigns.signals": "message.prioritySigns.signals",
  "prioritySigns.roundabout": "message.prioritySigns.roundabout",
  "prioritySigns.route": "message.prioritySigns.route",
  "prioritySigns.routeNone": "message.prioritySigns.routeNone",
  "speedLimits.routeLanes": "message.speedLimits.routeLanes",
  "speedLimits.typeSet": "message.speedLimits.typeSet",
  "speedLimits.typeReset": "message.speedLimits.typeReset",
  "vehicleRestrictions.routeLanes": "message.vehicleRestrictions.routeLanes",
  "vehicleRestrictions.privateLanes": "message.vehicleRestrictions.privateLanes",
  "laneArrows.roundabout": "message.laneArrows.roundabout",
  "laneArrows.locked": "message.laneArrows.locked",
  "laneArrows.lastArrow": "message.laneArrows.lastArrow",
  "laneArrows.layout": "message.laneArrows.layout",
  "laneArrows.layoutReset": "message.laneArrows.layoutReset",
  "laneArrows.noLayout": "message.laneArrows.noLayout",
  "laneConnectors.roundabout": "message.laneConnectors.roundabout",
  "laneConnectors.incompatible": "message.laneConnectors.incompatible",
  "laneConnectors.trackBend": "message.laneConnectors.trackBend",
  "laneConnectors.island": "message.laneConnectors.island",
  "laneConnectors.stay.both": "message.laneConnectors.stay.both",
  "laneConnectors.stay.forward": "message.laneConnectors.stay.forward",
  "laneConnectors.stay.backward": "message.laneConnectors.stay.backward",
  "laneConnectors.stay.none": "message.laneConnectors.stay.none",
  "laneConnectors.stay.noStraight": "message.laneConnectors.stay.noStraight",
  "laneConnectors.stay.tooMany": "message.laneConnectors.stay.tooMany",
  "trafficLightPrograms.noLights": "message.trafficLightPrograms.noLights",
  "trafficLightPrograms.bridge": "message.trafficLightPrograms.bridge",
  "trafficLightPrograms.tramsShareLane": "message.trafficLightPrograms.tramsShareLane",
  "manualTrafficLights.timed": "message.manualTrafficLights.timed",
  "trainSignals.noSignals": "message.trainSignals.noSignals",
  "timedTrafficLights.groupAdded": "message.timedTrafficLights.groupAdded",
  "timedTrafficLights.groupJoined": "message.timedTrafficLights.groupJoined",
  "timedTrafficLights.groupSame": "message.timedTrafficLights.groupSame",
  "timedTrafficLights.groupManual": "message.timedTrafficLights.groupManual",
  "timedTrafficLights.inGroup": "message.timedTrafficLights.inGroup",
  "timedTrafficLights.copied": "message.timedTrafficLights.copied",
  "timedTrafficLights.pasteMismatch": "message.timedTrafficLights.pasteMismatch",
  "timedTrafficLights.lastStep": "message.timedTrafficLights.lastStep",
  "markings.copied": "message.markings.copied",
  "markings.copied.road": "message.markings.copied.road",
  "markings.nothingToCopy": "message.markings.nothingToCopy",
  "markings.nothingToCopy.road": "message.markings.nothingToCopy.road",
  "markings.nothingCopied": "message.markings.nothingCopied",
  "markings.pasteConfirm": "message.markings.pasteConfirm",
  "markings.pasteConfirm.road": "message.markings.pasteConfirm.road",
  "markings.pasteNoMatch": "message.markings.pasteNoMatch",
  "markings.pasteNoMatch.road": "message.markings.pasteNoMatch.road",
  "markings.junctionCopy": "message.markings.junctionCopy",
  "markings.roadCopy": "message.markings.roadCopy",
  "markings.presetSaved": "message.markings.presetSaved",
  "markings.presetNothing": "message.markings.presetNothing",
  "markings.presetNothing.road": "message.markings.presetNothing.road",
  "markings.presetBadName": "message.markings.presetBadName",
  "markings.presetReplaceConfirm": "message.markings.presetReplaceConfirm",
  "markings.presetNameTaken": "message.markings.presetNameTaken",
  "markings.presetOtherKind": "message.markings.presetOtherKind",
  "markings.presetOtherKind.road": "message.markings.presetOtherKind.road",
  "markings.presetFileFailed": "message.markings.presetFileFailed",
  "markings.presetUnreadable": "message.markings.presetUnreadable",
  "markings.presetConfirm": "message.markings.presetConfirm",
  "markings.presetConfirm.road": "message.markings.presetConfirm.road",
  "markings.presetNoMatch": "message.markings.presetNoMatch",
  "markings.presetNoMatch.road": "message.markings.presetNoMatch.road",
  "markings.symbol.noText": "message.markings.symbol.noText",
  "markings.symbol.noNumber": "message.markings.symbol.noNumber",
  "markings.symbol.noLane": "message.markings.symbol.noLane",
  "markings.symbol.noRoom": "message.markings.symbol.noRoom",
  "markings.templateSaved": "message.markings.templateSaved",
  "markings.templateBadName": "message.markings.templateBadName",
  "markings.templateReplaceConfirm": "message.markings.templateReplaceConfirm",
  "markings.templateNameTaken": "message.markings.templateNameTaken",
  "markings.templateFileFailed": "message.markings.templateFileFailed",
  "markings.templateUnreadable": "message.markings.templateUnreadable",
  "markings.island.closes": "message.markings.island.closes",
  "markings.island.onLane": "message.markings.island.onLane",
  "markings.island.noClosing": "message.markings.island.noClosing",
  "adjustRoads.middle": "message.adjustRoads.middle",
  "adjustRoads.noJoin": "message.adjustRoads.noJoin",
  "adjustRoads.routeLost": "message.adjustRoads.routeLost",
  "adjustRoads.street": "message.adjustRoads.street",
  "adjustRoads.noWay": "message.adjustRoads.noWay",
  "adjustRoads.oneRoad": "message.adjustRoads.oneRoad",
  "adjustRoads.pinned": "message.adjustRoads.pinned",
  "adjustRoads.pinLost": "message.adjustRoads.pinLost",
  "editNetwork.tooClose": "message.editNetwork.tooClose",
  "editNetwork.notRoad": "message.editNetwork.notRoad",
  "editNetwork.owned": "message.editNetwork.owned",
  "editNetwork.unsupported": "message.editNetwork.unsupported",
  "editNetwork.refused": "message.editNetwork.refused",
  "editNetwork.remove.point": "message.editNetwork.remove.point",
  "editNetwork.remove.count": "message.editNetwork.remove.count",
  "editNetwork.remove.owned": "message.editNetwork.remove.owned",
  "editNetwork.remove.unsupported": "message.editNetwork.remove.unsupported",
  "editNetwork.remove.different": "message.editNetwork.remove.different",
  "editNetwork.remove.opposite": "message.editNetwork.remove.opposite",
  "editNetwork.remove.loop": "message.editNetwork.remove.loop",
  "editNetwork.remove.tooLong": "message.editNetwork.remove.tooLong",
  "editNetwork.remove.height": "message.editNetwork.remove.height",
  "editNetwork.remove.refused": "message.editNetwork.remove.refused",
  "junctionShape.roundabout": "message.junctionShape.roundabout",
  "junctionShape.levelCrossing": "message.junctionShape.levelCrossing",
  "junctionShape.fixedSize": "message.junctionShape.fixedSize",
  "junctionShape.owned": "message.junctionShape.owned",
  "junctionShape.preview": "message.junctionShape.preview",
  "junctionShape.outside": "message.junctionShape.outside",
  "junctionShape.atClosest": "message.junctionShape.atClosest",
  "junctionShape.tooShort": "message.junctionShape.tooShort",
  "junctionShape.shiftLimit": "message.junctionShape.shiftLimit",
  "junctionShape.locked": "message.junctionShape.locked",
  "junctionShape.nothingToChange": "message.junctionShape.nothingToChange",
  "junctionShape.byType": "message.junctionShape.byType",
  "junctionShape.noUTurn": "message.junctionShape.noUTurn",
  "junctionShape.medianClosed": "message.junctionShape.medianClosed",
  "junctionRestrictions.byType": "message.junctionRestrictions.byType",
  "roadDressing.notRoad": "message.roadDressing.notRoad",
  "roadDressing.owned": "message.roadDressing.owned",
  "roadDressing.tunnel": "message.roadDressing.tunnel",
  "roadDressing.noMedian": "message.roadDressing.noMedian",
  "roadDressing.noModel": "message.roadDressing.noModel",
  "roadDressing.routePart": "message.roadDressing.routePart",
  "roadDressing.nothingToReset": "message.roadDressing.nothingToReset",
  "roadDressing.nothingChanged": "message.roadDressing.nothingChanged",
  "roadDressing.pillars.none": "message.roadDressing.pillars.none",
  "roadDressing.pillars.fixed": "message.roadDressing.pillars.fixed",
  "roadDressing.pillars.owned": "message.roadDressing.pillars.owned",
  "roadDressing.edging.pick": "message.roadDressing.edging.pick",
  "roadDressing.edging.tunnel": "message.roadDressing.edging.tunnel",
  "roadDressing.edging.barrierRoadType": "message.roadDressing.edging.barrierRoadType",
  "roadDressing.edging.barrierRaised": "message.roadDressing.edging.barrierRaised",
  "roadDressing.edging.routePart": "message.roadDressing.edging.routePart",
  "roadDressing.wires.none": "message.roadDressing.wires.none",
  "roadDressing.wires.routePart": "message.roadDressing.wires.routePart",
  "roadDressing.signs.none": "message.roadDressing.signs.none",
  "roadDressing.signs.off": "message.roadDressing.signs.off",
  "roundabout.point": "message.roundabout.point",
  "roundabout.owned": "message.roundabout.owned",
  "roundabout.fixed": "message.roundabout.fixed",
  "roundabout.unsupported": "message.roundabout.unsupported",
  "roundabout.track": "message.roundabout.track",
  "roundabout.noRoad": "message.roundabout.noRoad",
  "roundabout.tooSmall": "message.roundabout.tooSmall",
  "roundabout.tooClose": "message.roundabout.tooClose",
  "roundabout.roadEnds": "message.roundabout.roadEnds",
  "roundabout.tooLarge": "message.roundabout.tooLarge",
  "roundabout.tooLong": "message.roundabout.tooLong",
  "roundabout.steep": "message.roundabout.steep",
  "roundabout.height": "message.roundabout.height",
  "roundabout.ground": "message.roundabout.ground",
  "roundabout.refused": "message.roundabout.refused",
  "editNetwork.connect.point": "message.editNetwork.connect.point",
  "editNetwork.connect.notRoad": "message.editNetwork.connect.notRoad",
  "editNetwork.connect.owned": "message.editNetwork.connect.owned",
  "editNetwork.connect.unsupported": "message.editNetwork.connect.unsupported",
  "editNetwork.connect.same": "message.editNetwork.connect.same",
  "editNetwork.connect.joined": "message.editNetwork.connect.joined",
  "editNetwork.connect.tooClose": "message.editNetwork.connect.tooClose",
  "editNetwork.connect.steep": "message.editNetwork.connect.steep",
  "editNetwork.connect.loopInside": "message.editNetwork.connect.loopInside",
  "editNetwork.connect.loopSteep": "message.editNetwork.connect.loopSteep",
  "editNetwork.connect.loopTight": "message.editNetwork.connect.loopTight",
  "editNetwork.connect.ground": "message.editNetwork.connect.ground",
  "editNetwork.connect.refused": "message.editNetwork.connect.refused",
  "editNetwork.parallel.point": "message.editNetwork.parallel.point",
  "editNetwork.parallel.notRoad": "message.editNetwork.parallel.notRoad",
  "editNetwork.parallel.same": "message.editNetwork.parallel.same",
  "editNetwork.parallel.noPath": "message.editNetwork.parallel.noPath",
  "editNetwork.parallel.unsupported": "message.editNetwork.parallel.unsupported",
  "editNetwork.parallel.tight": "message.editNetwork.parallel.tight",
  "editNetwork.parallel.ground": "message.editNetwork.parallel.ground",
  "editNetwork.parallel.refused": "message.editNetwork.parallel.refused",
  "editNetwork.intersect.none": "message.editNetwork.intersect.none",
  "editNetwork.intersect.owned": "message.editNetwork.intersect.owned",
  "editNetwork.intersect.unsupported": "message.editNetwork.intersect.unsupported",
  "editNetwork.intersect.shared": "message.editNetwork.intersect.shared",
  "editNetwork.intersect.height": "message.editNetwork.intersect.height",
  "editNetwork.intersect.tooClose": "message.editNetwork.intersect.tooClose",
  "editNetwork.intersect.raised": "message.editNetwork.intersect.raised",
  "editNetwork.intersect.refused": "message.editNetwork.intersect.refused",
  "editNetwork.arrange.between": "message.editNetwork.arrange.between",
  "editNetwork.arrange.owned": "message.editNetwork.arrange.owned",
  "editNetwork.arrange.unsupported": "message.editNetwork.arrange.unsupported",
  "editNetwork.arrange.steep": "message.editNetwork.arrange.steep",
  "editNetwork.arrange.tooShort": "message.editNetwork.arrange.tooShort",
  "editNetwork.arrange.tooLong": "message.editNetwork.arrange.tooLong",
  "editNetwork.arrange.ground": "message.editNetwork.arrange.ground",
  "editNetwork.arrange.low": "message.editNetwork.arrange.low",
  "editNetwork.arrange.kind": "message.editNetwork.arrange.kind",
  "editNetwork.arrange.outside": "message.editNetwork.arrange.outside",
  "editNetwork.arrange.water": "message.editNetwork.arrange.water",
  "editNetwork.arrange.lot": "message.editNetwork.arrange.lot",
  "editNetwork.arrange.refused": "message.editNetwork.arrange.refused",
  "editNetwork.arrange.undoGone": "message.editNetwork.arrange.undoGone",
  "editNetwork.circle.picked": "message.editNetwork.circle.picked",
  "editNetwork.circle.notConnected": "message.editNetwork.circle.notConnected",
  "editNetwork.circle.wide": "message.editNetwork.circle.wide",
  "editNetwork.join.point": "message.editNetwork.join.point",
  "editNetwork.join.same": "message.editNetwork.join.same",
  "editNetwork.join.alone": "message.editNetwork.join.alone",
  "editNetwork.join.count": "message.editNetwork.join.count",
  "editNetwork.join.loop": "message.editNetwork.join.loop",
  "editNetwork.split.point": "message.editNetwork.split.point",
  "editNetwork.split.count": "message.editNetwork.split.count",
  "editNetwork.split.full": "message.editNetwork.split.full",
  "editNetwork.split.pick": "message.editNetwork.split.pick",
  "editNetwork.split.tooClose": "message.editNetwork.split.tooClose",
  "editNetwork.split.type": "message.editNetwork.split.type",
  "editNetwork.move.owned": "message.editNetwork.move.owned",
  "editNetwork.move.unsupported": "message.editNetwork.move.unsupported",
  "editNetwork.move.fixed": "message.editNetwork.move.fixed",
  "editNetwork.move.tooFar": "message.editNetwork.move.tooFar",
  "editNetwork.move.tooShort": "message.editNetwork.move.tooShort",
  "editNetwork.move.tooLong": "message.editNetwork.move.tooLong",
  "editNetwork.move.steep": "message.editNetwork.move.steep",
  "editNetwork.move.ground": "message.editNetwork.move.ground",
  "editNetwork.move.height": "message.editNetwork.move.height",
  "editNetwork.move.refused": "message.editNetwork.move.refused",
  "editNetwork.flip.point": "message.editNetwork.flip.point",
  "editNetwork.flip.owned": "message.editNetwork.flip.owned",
  "editNetwork.flip.unsupported": "message.editNetwork.flip.unsupported",
  "editNetwork.flip.refused": "message.editNetwork.flip.refused",
  "editNetwork.unlock.point": "message.editNetwork.unlock.point",
  "editNetwork.unlock.free": "message.editNetwork.unlock.free",
  "editNetwork.unlock.other": "message.editNetwork.unlock.other",
  "editNetwork.unlock.unsupported": "message.editNetwork.unlock.unsupported",
  "editNetwork.unlock.outside": "message.editNetwork.unlock.outside",
  "editNetwork.unlock.service": "message.editNetwork.unlock.service",
  "editNetwork.unlock.connection": "message.editNetwork.unlock.connection",
  "editNetwork.unlock.refused": "message.editNetwork.unlock.refused",
  "editNetwork.unlock.done": "message.editNetwork.unlock.done",
  "editNetwork.unlock.doneSome": "message.editNetwork.unlock.doneSome",
  "editNetwork.unlock.markOn": "message.editNetwork.unlock.markOn",
  "editNetwork.unlock.markOff": "message.editNetwork.unlock.markOff",
  "editNetwork.building.service": "message.editNetwork.building.service",
  "editNetwork.building.upgrade": "message.editNetwork.building.upgrade",
  "editNetwork.building.mixed": "message.editNetwork.building.mixed",
  "editNetwork.building.height": "message.editNetwork.building.height",
};

// Shown when no tool is active.
const IDLE_HINTS: StringKey[] = ["hint.idle.pick"];

// Smallest box a resize can produce, in UI pixels. The CSS min-width / min-height in
// components/Window.tsx (in rem, so they follow the UI scale) are the real floor; this only
// stops the stored size from going to zero or negative.
const MIN_SIZE = 40;

// The floating window with one button per tool and, below them, the hints panel for the
// active tool. Dragged by its title bar, resized by the grip in the bottom-right corner,
// unless the lock button in the title bar is on: then both do nothing and the grip is not
// shown.
//
// The eye on a tool's button keeps what the player changed with that tool on the map while the
// box is open, whichever tool is active; a tool that leaves nothing behind has none.
//
// After the tools comes the button of the city window, when a city is loaded: it opens a
// window, not a tool, so it is lit while that window is open.
type ToolBoxProps = {
  tools: ToolButtonVM[];
  // Gets the box's element, and null when it is gone: the guide card stands beside it.
  onBox: (el: HTMLElement | null) => void;
  onClose: () => void;
  cityAvailable: boolean;
  cityOpen: boolean;
  onToggleCity: () => void;
};

const ToolBox = ({ tools, onBox, onClose, cityAvailable, cityOpen, onToggleCity }: ToolBoxProps) => {
  const t = useT();
  const saved = useToolboxLayout();
  const hint = useToolHint();
  const { hintsVisible, toolboxLocked } = useUiOptions();
  const hintLines = hint.tool ? HINTS[hint.hint] ?? [] : IDLE_HINTS;
  const hintTitle = hint.tool && TOOLS[hint.tool] ? t(TOOLS[hint.tool].name) : null;
  const message = hint.message ? MESSAGES[hint.message] : undefined;
  const messageDetail = useMessageDetail();
  const { live, begin, end, place } = useDrag<ToolboxLayoutVM>(cmdSetToolboxLayout);
  const boxRef = useRef<HTMLElement | null>(null);

  const rect = live ?? saved;
  // The size the player gave the box goes with the interface scale, but not past the screen.
  const scale = useScalePercent();
  const width = Math.min((rect.w * scale) / rect.scale, window.innerWidth);
  const height = Math.min((rect.h * scale) / rect.scale, window.innerHeight);

  const moveTo = useCallback(
    (pos: WindowPos) => place({ x: pos.x, y: pos.y, w: width, h: height, scale }),
    [place, width, height, scale],
  );
  const keepOnScreen = useKeepOnScreen(rect.scale, moveTo);
  const setBox = useCallback(
    (el: HTMLElement | null) => {
      boxRef.current = el;
      keepOnScreen(el);
      onBox(el);
    },
    [keepOnScreen, onBox],
  );

  const startGesture = (kind: "move" | "resize") => (e: ReactMouseEvent<HTMLDivElement>) => {
    const el = boxRef.current;
    if (!el || toolboxLocked) return;
    const r = el.getBoundingClientRect();
    // A move keeps "fit content" (0) when the box was never resized; a resize starts from
    // the size the box has on screen.
    const start: ToolboxLayoutVM = {
      x: r.left,
      y: r.top,
      w: kind === "resize" ? r.width : width,
      h: kind === "resize" ? r.height : height,
      scale,
    };
    begin(e, (dx, dy) =>
      kind === "move"
        ? { ...start, ...clampToScreen({ x: start.x + dx, y: start.y + dy }) }
        : {
            ...start,
            w: clamp(start.w + dx, MIN_SIZE, window.innerWidth - start.x),
            h: clamp(start.h + dy, MIN_SIZE, window.innerHeight - start.y),
          },
    );
  };

  // Locking the box ends a drag or resize that is under way, so nothing stays stuck to the
  // pointer.
  useEffect(() => {
    if (toolboxLocked) end();
  }, [toolboxLocked, end]);

  // No inline position until the box has been placed: the styled default applies. A saved
  // position is clamped again, in case the resolution or UI scale changed since.
  const style: CSSProperties = {};
  if (rect.x >= 0 && rect.y >= 0) {
    const shown = clampToScreen(rect);
    style.left = shown.x;
    style.top = shown.y;
  }
  if (width > 0) style.width = width;
  if (height > 0) style.height = height;
  // As in useWindowPlace: a scaled box can be taller than the screen, and scrolls then.
  if (scale !== 100) {
    style.maxHeight = window.innerHeight;
    style.overflowY = "auto";
  }

  return (
    <Window
      ref={setBox}
      style={style}
      title={t("toolbox.title")}
      onDrag={startGesture("move")}
      onClose={onClose}
      closeTooltip={t("toolbox.close.tooltip")}
      buttons={
        // Both lit when on, dim when not.
        <>
          <Tooltip content={t(hintsVisible ? "toolbox.hints.hide.tooltip" : "toolbox.hints.show.tooltip")}>
            <HeaderBtn $dim={!hintsVisible} onClick={() => cmdSetHintsVisible(!hintsVisible)}>
              ?
            </HeaderBtn>
          </Tooltip>
          <Tooltip content={t(toolboxLocked ? "toolbox.unlock.tooltip" : "toolbox.lock.tooltip")}>
            <HeaderBtn $dim={!toolboxLocked} onClick={() => cmdSetToolboxLocked(!toolboxLocked)}>
              {/* The colour is a prop: inside SVG the button's does not count. */}
              {toolboxLocked ? <Lock size={13} /> : <Unlock size={13} color={T.colorTextDim} />}
            </HeaderBtn>
          </Tooltip>
        </>
      }
      overlay={!toolboxLocked && <ResizeGrip onMouseDown={startGesture("resize")} />}
    >
      <BoxBody>
        {tools.map((tool) => {
          const def = TOOLS[tool.key];
          if (!def) return null;
          return (
            <ToolSlot key={tool.key}>
              <Tooltip content={t(def.tooltip)}>
                <ToolBtn $active={tool.active} onClick={() => cmdToggleTool(tool.key)}>
                  <ToolIcon src={def.icon} />
                </ToolBtn>
              </Tooltip>
              {tool.canPersist && (
                <EyeSpot>
                  <Tooltip content={t(tool.persistent ? "toolbox.keep.on.tooltip" : "toolbox.keep.off.tooltip")}>
                    <EyeBtn $active={tool.persistent} onClick={() => cmdSetToolPersistent(tool.key, !tool.persistent)}>
                      {tool.persistent ? <Eye size={11} /> : <EyeOff size={11} color={T.colorTextDim} />}
                    </EyeBtn>
                  </Tooltip>
                </EyeSpot>
              )}
            </ToolSlot>
          );
        })}
        {cityAvailable && (
          <Tooltip content={t("toolbar.city.tooltip")}>
            <ToolBtn $active={cityOpen} onClick={onToggleCity}>
              <ToolIcon src={cityIconSrc} />
            </ToolBtn>
          </Tooltip>
        )}
      </BoxBody>
      {/* A refusal message is shown even with the hints hidden: it answers a click. So is the
          underground view: the surface cannot be clicked while it is on. */}
      {(hintsVisible || message || hint.underground) && (
        <Hints>
          {hintsVisible && hintTitle && <HintTitle>{hintTitle}</HintTitle>}
          {hint.underground && (
            <HintUnderground>
              {hint.undergroundKey ? t("hint.underground.on", { key: hint.undergroundKey }) : t("hint.underground.onNoKey")}
            </HintUnderground>
          )}
          {hintsVisible && hintLines.map((key) => <NoteLine key={key}>{t(key)}</NoteLine>)}
          {hintsVisible && hint.tool && !hint.underground && hint.undergroundKey && (
            <NoteLine>{t("hint.underground.off", { key: hint.undergroundKey })}</NoteLine>
          )}
          {message && <Message>{t(message, { detail: messageDetail })}</Message>}
        </Hints>
      )}
    </Window>
  );
};

// Keeps a crash in the tool box, city window or speed palette from unmounting the toolbar
// button with them: the failed part renders nothing until the next try.
class ToolbarPartBoundary extends Component<{ name: string; children: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error(`TrafficLanesMarkings ${this.props.name} crashed:`, error, info);
  }
  render() { return this.state.failed ? null : this.props.children; }
}

// TLM's entry in the game's top-left button row: a single button that opens and closes the
// tool box. The tools themselves live in the box, not in the row, so the row stays short
// next to other mods' buttons. The tool box key (rebindable in the mod options) does the
// same as a click on the button.
//
// Built on the vanilla FloatingButton, the component the game uses for tool toggles. The
// tooltip wraps the button: FloatingButton ignores its own tooltipLabel prop here.
export const Toolbar = () => {
  const { tools, toolboxTick } = useToolbar();
  const city = useCityWindow();
  const t = useT();
  const [open, setOpen] = useState(false);
  const [cityOpen, setCityOpen] = useState(false);
  const [box, setBox] = useState<HTMLElement | null>(null);
  const guide = useToolGuide();
  const anyToolActive = tools.some((tool) => tool.active);

  // The tool box key. C# counts its presses (toolboxTick, from 1 up) and the box flips when
  // the count rises, adjusted while rendering like the panel's seen values. The first count
  // seen is where C# stands, not a press, so it is only recorded; the same goes for the first
  // real count after the binding's 0 placeholder, so a rebuilt UI does not flip the box.
  const [seenToolboxTick, setSeenToolboxTick] = useState<number | null>(null);
  if (toolboxTick !== seenToolboxTick) {
    setSeenToolboxTick(toolboxTick);
    if (seenToolboxTick !== null && seenToolboxTick !== 0 && toolboxTick > seenToolboxTick) setOpen(!open);
  }

  // C# draws persistent overlays only while the tool box is open.
  useEffect(() => {
    cmdSetToolboxOpen(open);
    return () => cmdSetToolboxOpen(false);
  }, [open]);

  return (
    <>
      <GameTooltip tooltip={t("toolbar.main.tooltip")}>
        <FloatingButton
          src={mainIconSrc}
          selected={open || anyToolActive}
          onSelect={() => setOpen(!open)}
        />
      </GameTooltip>
      {open && (
        <ToolbarPartBoundary name="tool box">
        <ToolBox
          tools={tools}
          onBox={setBox}
          onClose={() => setOpen(false)}
          cityAvailable={city.available}
          cityOpen={cityOpen}
          onToggleCity={() => setCityOpen(!cityOpen)}
        />
        </ToolbarPartBoundary>
      )}
      {/* The first time a tool is opened, tool box open or not. */}
      {TOOLS[guide] && (
        <ToolbarPartBoundary name="tool guide">
          <ToolGuide key={guide} tool={guide} title={t(TOOLS[guide].name)} box={box} />
        </ToolbarPartBoundary>
      )}
      {/* Stays open when the tool box is closed; gone when the city is. */}
      {cityOpen && city.available && (
        <ToolbarPartBoundary name="city window">
          <CityWindow city={city} onClose={() => setCityOpen(false)} />
        </ToolbarPartBoundary>
      )}
      {/* Shows itself while the Speed Limits tool is active, tool box open or not. */}
      <ToolbarPartBoundary name="speed palette">
        <SpeedPalette />
      </ToolbarPartBoundary>
    </>
  );
};
