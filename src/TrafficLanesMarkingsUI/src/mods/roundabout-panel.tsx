import {
  useRingRoads,
  useRoundabout,
  useRoundaboutLayout,
  cmdSetRoundaboutFollowGround,
  cmdSetRoundaboutLayout,
  cmdSetRoundaboutRadius,
  cmdSetRoundaboutRoad,
  RING_RADIUS_MAX,
  RING_RADIUS_MIN,
  RING_ROAD_SUGGESTED,
} from "../hooks/useRoundabout";
import { ROUNDABOUT_TOOL_KEY } from "../hooks/useToolbar";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { NumberField } from "../components/NumberField";
import { PickerWideTexts, RoadTypePicker } from "../components/RoadTypePicker";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import { SkippedLines } from "./adjust-roads-panel";
import { ToolMessage } from "./tool-message";
import { ControlRow, GroupBtn, WideLabel } from "../components/controls";
import { FitBody, Window } from "../components/Window";
import { ReportLine } from "./adjust-roads-panel.styles";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetRoundaboutLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// Shift+click on − or + changes the radius by this much, in metres: the step of the first
// game's Roundabout Builder.
const RADIUS_BIG_STEP = 8;

// The Roundabout builder window: shown while that tool is active, whether or not the tool box
// is open. The choices live in C# (RoundaboutToolSystem).
export const RoundaboutPanel = () => {
  const t = useT();
  const vm = useRoundabout();
  const roads = useRingRoads();
  const { ref, style, startDrag } = useWindowPlace(useRoundaboutLayout(), DEFAULT_POS, cmdSetRoundaboutLayout);

  if (!vm.active) return null;

  return (
    <Window ref={ref} style={style} title={t("roundabout.title")} onDrag={startDrag}>
      <FitBody>
        <NumberField
          label={t("roundabout.radius")}
          tooltip={t("roundabout.radius.tooltip")}
          unit="m"
          value={vm.radius}
          decimals={0}
          step={1}
          bigStep={RADIUS_BIG_STEP}
          min={RING_RADIUS_MIN}
          max={RING_RADIUS_MAX}
          onCommit={cmdSetRoundaboutRadius}
        />
        <ControlRow>
          <WideLabel>{t("roundabout.height")}</WideLabel>
          <Tooltip content={t("roundabout.height.level.tooltip")}>
            <GroupBtn $active={!vm.followGround} onClick={() => cmdSetRoundaboutFollowGround(false)}>
              {t("roundabout.height.level")}
            </GroupBtn>
          </Tooltip>
          <Tooltip content={t("roundabout.height.ground.tooltip")}>
            <GroupBtn $active={vm.followGround} onClick={() => cmdSetRoundaboutFollowGround(true)}>
              {t("roundabout.height.ground")}
            </GroupBtn>
          </Tooltip>
        </ControlRow>
        <RoadTypePicker
          roads={roads}
          value={vm.road}
          noneLabel={vm.suggested ? t("roundabout.road.suggested", { name: vm.suggested }) : t("roundabout.road.auto")}
          noneId={RING_ROAD_SUGGESTED}
          searchPlaceholder={t("editNetwork.connect.search")}
          nothingFound={t("roundabout.road.searchNone")}
          onChange={cmdSetRoundaboutRoad}
        />
        <PickerWideTexts>
          {/* What the last roundabout did not get. */}
          <SkippedLines skipped={vm.skipped} off={vm.leftOut} noLanes={vm.noLanes} t={t} />
          {vm.noRoomForApron && <ReportLine $muted>{t("roundabout.noRoomForApron")}</ReportLine>}
          <ToolMessage tool={ROUNDABOUT_TOOL_KEY} />
        </PickerWideTexts>
      </FitBody>
    </Window>
  );
};
