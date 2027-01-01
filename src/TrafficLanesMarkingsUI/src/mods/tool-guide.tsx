// The guide of a tool: a card beside the tool box with what the tool does and what to click
// first, shown the first time the tool is opened. C# decides when (TLMUISystem.Guide.cs).

import { useEffect, useState } from "react";
import { createPortal } from "react-dom";
import {
  cmdCloseToolGuide,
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
} from "../hooks/useToolbar";
import { clamp } from "../hooks/useWindowDrag";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { Btn } from "../components/controls";
import { FitBody, Frame } from "../components/Window";
import { GuideButtons, GuideCard, GuideLine } from "./tool-guide.styles";

// Lines per tool, keyed by the C# tool's ToolKey. A new tool needs an entry here.
const GUIDES: Record<string, StringKey[]> = {
  [MARKINGS_TOOL_KEY]: ["guide.markings.what", "guide.markings.first", "guide.markings.more"],
  [TRAFFIC_LIGHTS_TOOL_KEY]: ["guide.trafficLights.what", "guide.trafficLights.first"],
  [JUNCTION_RESTRICTIONS_TOOL_KEY]: ["guide.junctionRestrictions.what", "guide.junctionRestrictions.first", "guide.junctionRestrictions.more"],
  [LANE_CONNECTORS_TOOL_KEY]: ["guide.laneConnectors.what", "guide.laneConnectors.first", "guide.laneConnectors.more"],
  [LANE_ARROWS_TOOL_KEY]: ["guide.laneArrows.what", "guide.laneArrows.first", "guide.laneArrows.more"],
  [PRIORITY_SIGNS_TOOL_KEY]: ["guide.prioritySigns.what", "guide.prioritySigns.first", "guide.prioritySigns.more"],
  [SPEED_LIMITS_TOOL_KEY]: ["guide.speedLimits.what", "guide.speedLimits.first", "guide.speedLimits.more"],
  [PARKING_RESTRICTIONS_TOOL_KEY]: ["guide.parkingRestrictions.what", "guide.parkingRestrictions.first", "guide.parkingRestrictions.more"],
  [VEHICLE_RESTRICTIONS_TOOL_KEY]: ["guide.vehicleRestrictions.what", "guide.vehicleRestrictions.first", "guide.vehicleRestrictions.more"],
  [MANUAL_TRAFFIC_LIGHTS_TOOL_KEY]: ["guide.manualTrafficLights.what", "guide.manualTrafficLights.first", "guide.manualTrafficLights.more"],
  [TIMED_TRAFFIC_LIGHTS_TOOL_KEY]: ["guide.timedTrafficLights.what", "guide.timedTrafficLights.first", "guide.timedTrafficLights.more"],
  [TRAIN_SIGNALS_TOOL_KEY]: ["guide.trainSignals.what", "guide.trainSignals.first", "guide.trainSignals.more"],
  [ADJUST_ROADS_TOOL_KEY]: ["guide.adjustRoads.what", "guide.adjustRoads.first", "guide.adjustRoads.more"],
  [EDIT_NETWORK_TOOL_KEY]: ["guide.editNetwork.what", "guide.editNetwork.first", "guide.editNetwork.more"],
  [JUNCTION_SHAPE_TOOL_KEY]: ["guide.junctionShape.what", "guide.junctionShape.first", "guide.junctionShape.more"],
  [ROAD_DRESSING_TOOL_KEY]: ["guide.roadDressing.what", "guide.roadDressing.first", "guide.roadDressing.more"],
  [ROUNDABOUT_TOOL_KEY]: ["guide.roundabout.what", "guide.roundabout.first", "guide.roundabout.more"],
};

// Between the card and the tool box, and between the card and the screen edge, in pixels.
const GAP = 6;
// How often the card looks whether the tool box moved or changed its size, in ms.
const FOLLOW_MS = 200;

interface CardPlace {
  left: number;
  top: number;
}

// Below the tool box, else above it, right of it or left of it: the first side with room. The
// tools' windows open on its right.
const beside = (box: DOMRect, card: DOMRect): CardPlace => {
  const right = window.innerWidth - card.width - GAP;
  const bottom = window.innerHeight - card.height - GAP;
  const left = clamp(box.left, GAP, right);
  const top = clamp(box.top, GAP, bottom);
  if (box.bottom + GAP <= bottom) return { left, top: box.bottom + GAP };
  if (box.top - card.height - GAP >= GAP) return { left, top: box.top - card.height - GAP };
  if (box.right + GAP <= right) return { left: box.right + GAP, top };
  if (box.left - card.width - GAP >= GAP) return { left: box.left - card.width - GAP, top };
  return { left, top: bottom };
};

// `box`: the tool box on screen, or null while it is closed; the card then has the place where
// the tool box opens (GuideCard).
export const ToolGuide = ({ tool, title, box }: { tool: string; title: string; box: HTMLElement | null }) => {
  const t = useT();
  const [card, setCard] = useState<HTMLElement | null>(null);
  const [place, setPlace] = useState<CardPlace | null>(null);

  useEffect(() => {
    if (!box || !card) {
      setPlace(null);
      return;
    }
    const follow = () => {
      const next = beside(box.getBoundingClientRect(), card.getBoundingClientRect());
      setPlace((prev) => (prev && prev.left === next.left && prev.top === next.top ? prev : next));
    };
    const first = window.setTimeout(follow, 0);
    const timer = window.setInterval(follow, FOLLOW_MS);
    return () => {
      window.clearTimeout(first);
      window.clearInterval(timer);
    };
  }, [box, card]);

  const lines = GUIDES[tool];
  if (!lines) return null;

  return createPortal(
    <GuideCard ref={setCard} style={place ?? undefined}>
      <Frame title={title}>
        <FitBody>
          {lines.map((line) => (
            <GuideLine key={line}>{t(line)}</GuideLine>
          ))}
          <GuideButtons>
            <Btn $active onClick={cmdCloseToolGuide}>
              {t("guide.close")}
            </Btn>
          </GuideButtons>
        </FitBody>
      </Frame>
    </GuideCard>,
    document.body,
  );
};
