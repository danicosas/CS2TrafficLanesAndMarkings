import {
  useSpeedPalette,
  useSpeedPaletteLayout,
  cmdSetSpeedPick,
  cmdSetSpeedLaneMode,
  cmdSetSpeedTypeMode,
  cmdSetSpeedUnit,
  cmdSetSpeedUnderground,
  cmdSetSpeedPaletteLayout,
  SPEED_PICK_RESET,
  SPEED_PICK_UNLIMITED,
} from "../hooks/useToolbar";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import { ControlRow, GroupBtn } from "../components/controls";
import { FitBody, Window } from "../components/Window";
import { RowSpacer, SpeedBtn, SpeedGrid, SpeedRing } from "./speed-palette.styles";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetSpeedPaletteLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// The Speed Limits window: shown while that tool is active, whether or not the tool box is
// open. Road, lane or road type mode, km/h or mph, the underground view, and the speed the
// next click on the map applies. What is picked lives in C# (SpeedLimitToolSystem), because
// the tool's keys change it too.
export const SpeedPalette = () => {
  const t = useT();
  const palette = useSpeedPalette();
  const { ref, style, startDrag } = useWindowPlace(useSpeedPaletteLayout(), DEFAULT_POS, cmdSetSpeedPaletteLayout);

  if (!palette.active) return null;

  const roadMode = !palette.laneMode && !palette.typeMode;

  return (
    <Window ref={ref} style={style} title={t("speed.title")} onDrag={startDrag}>
      <FitBody>
        <ControlRow>
          <Tooltip content={t("speed.mode.road.tooltip")}>
            <GroupBtn
              $active={roadMode}
              onClick={() => {
                cmdSetSpeedTypeMode(false);
                cmdSetSpeedLaneMode(false);
              }}
            >
              {t("speed.mode.road")}
            </GroupBtn>
          </Tooltip>
          <Tooltip content={t("speed.mode.lane.tooltip")}>
            <GroupBtn $active={palette.laneMode} onClick={() => cmdSetSpeedLaneMode(true)}>
              {t("speed.mode.lane")}
            </GroupBtn>
          </Tooltip>
          <Tooltip content={t("speed.mode.type.tooltip")}>
            <GroupBtn $active={palette.typeMode} onClick={() => cmdSetSpeedTypeMode(true)}>
              {t("speed.mode.type")}
            </GroupBtn>
          </Tooltip>
          <RowSpacer />
          <Tooltip content={t("speed.unit.tooltip")}>
            <GroupBtn $active={!palette.mph} onClick={() => cmdSetSpeedUnit(false)}>
              {t("speed.unit.kmh")}
            </GroupBtn>
          </Tooltip>
          <Tooltip content={t("speed.unit.tooltip")}>
            <GroupBtn $active={palette.mph} onClick={() => cmdSetSpeedUnit(true)}>
              {t("speed.unit.mph")}
            </GroupBtn>
          </Tooltip>
        </ControlRow>
        <SpeedGrid>
          {palette.values.map((value) => (
            <SpeedRing key={value} $naSign={palette.naSigns} $active={palette.pick === value}>
              <SpeedBtn $naSign={palette.naSigns} onClick={() => cmdSetSpeedPick(value)}>
                {value}
              </SpeedBtn>
            </SpeedRing>
          ))}
        </SpeedGrid>
        <ControlRow>
          <Tooltip content={t("speed.reset.tooltip")}>
            <GroupBtn $active={palette.pick === SPEED_PICK_RESET} onClick={() => cmdSetSpeedPick(SPEED_PICK_RESET)}>
              {t("speed.reset")}
            </GroupBtn>
          </Tooltip>
          <Tooltip content={t("speed.unlimited.tooltip")}>
            <GroupBtn
              $active={palette.pick === SPEED_PICK_UNLIMITED}
              onClick={() => cmdSetSpeedPick(SPEED_PICK_UNLIMITED)}
            >
              {t("speed.unlimited")}
            </GroupBtn>
          </Tooltip>
          <RowSpacer />
          <Tooltip content={t("speed.underground.tooltip")}>
            <GroupBtn $active={palette.underground} onClick={() => cmdSetSpeedUnderground(!palette.underground)}>
              {t("speed.underground")}
            </GroupBtn>
          </Tooltip>
        </ControlRow>
      </FitBody>
    </Window>
  );
};
