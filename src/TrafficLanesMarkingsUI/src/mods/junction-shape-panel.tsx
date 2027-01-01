import {
  useJunctionShape,
  useJunctionShapeLayout,
  cmdPickRoadEnd,
  cmdResetJunctionShape,
  cmdRunJunctionShapeAction,
  cmdSetHoveredRoadEnd,
  cmdSetJunctionType,
  cmdSetJunctionShapeLayout,
  cmdSetRoadEndValue,
  ACTION_LINE_UP_LEFT,
  ACTION_LINE_UP_RIGHT,
  ACTION_MAKE_FLAT,
  ACTION_MAKE_SLOPED,
  ACTION_SHIFT_FROM_JUNCTIONS,
  ACTION_SHIFT_FROM_NEARBY,
  ACTION_SHIFT_SAME,
  ACTION_SQUARE,
  LEVEL_FLAT,
  LEVEL_GAME,
  LEVEL_MEET,
  LEVEL_OWN,
  MAX_ROTATION,
  MAX_SHIFT,
  MAX_SLOPE,
  MAX_STRETCH,
  MAX_TWIST,
  MIN_STRETCH,
  ROAD_END_LEVEL,
  ROAD_END_OFFSET,
  ROAD_END_ROTATION,
  ROAD_END_SHIFT,
  ROAD_END_SLOPE,
  ROAD_END_STRETCH,
  ROAD_END_TWIST,
  TYPE_BEND,
  TYPE_CROSSING,
  TYPE_CUSTOM,
  TYPE_END,
  TYPE_MIDDLE,
  TYPE_STRETCH,
  TYPE_U_TURN,
  JunctionShapeEndVM,
  JunctionShapeVM,
} from "../hooks/useJunctionShape";
import { JUNCTION_SHAPE_TOOL_KEY } from "../hooks/useToolbar";
import { useConfirm } from "../hooks/useConfirm";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { NumberField } from "../components/NumberField";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { ToolMessage } from "./tool-message";
import { ButtonRow, GroupBtn, Note, SectionTitle } from "../components/controls";
import { Window, WindowBody } from "../components/Window";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetJunctionShapeLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// A press of − or +, and one with Shift: metres, then degrees and percent.
const STEP = 1;
const BIG_STEP_METRES = 5;
const BIG_STEP_DEGREES = 10;
const BIG_STEP_PERCENT = 10;

// Text of a road end that cannot be changed (JunctionShapeEndVM.locked).
const LOCKED: Record<string, StringKey> = {
  owned: "junctionShape.locked.owned",
  fixed: "junctionShape.locked.fixed",
};

// The ways a road end can meet the junction in height, with their button texts. While none is
// chosen the height is the game's.
const LEVELS: { level: number; label: StringKey; tooltip: StringKey }[] = [
  { level: LEVEL_OWN, label: "junctionShape.level.own", tooltip: "junctionShape.level.own.tooltip" },
  { level: LEVEL_FLAT, label: "junctionShape.level.flat", tooltip: "junctionShape.level.flat.tooltip" },
  { level: LEVEL_MEET, label: "junctionShape.level.meet", tooltip: "junctionShape.level.meet.tooltip" },
];

// The node types with their button texts.
const TYPES: Record<number, { label: StringKey; tooltip: StringKey }> = {
  [TYPE_MIDDLE]: { label: "junctionShape.type.middle", tooltip: "junctionShape.type.middle.tooltip" },
  [TYPE_BEND]: { label: "junctionShape.type.bend", tooltip: "junctionShape.type.bend.tooltip" },
  [TYPE_STRETCH]: { label: "junctionShape.type.stretch", tooltip: "junctionShape.type.stretch.tooltip" },
  [TYPE_CROSSING]: { label: "junctionShape.type.crossing", tooltip: "junctionShape.type.crossing.tooltip" },
  [TYPE_U_TURN]: { label: "junctionShape.type.uTurn", tooltip: "junctionShape.type.uTurn.tooltip" },
  [TYPE_END]: { label: "junctionShape.type.end", tooltip: "junctionShape.type.end.tooltip" },
  [TYPE_CUSTOM]: { label: "junctionShape.type.custom", tooltip: "junctionShape.type.custom.tooltip" },
};

const PICKED: StringKey[] = ["junctionShape.pick", "junctionShape.picked.first", "junctionShape.picked.second"];

const ActionButton = ({ action, label, tooltip, disabled }: { action: number; label: StringKey; tooltip: StringKey; disabled?: boolean }) => {
  const t = useT();
  return (
    <Tooltip content={t(tooltip)}>
      <GroupBtn $disabled={disabled} onClick={() => !disabled && cmdRunJunctionShapeAction(action)}>
        {t(label)}
      </GroupBtn>
    </Tooltip>
  );
};

// The types this junction can have. The end of a road can have only the one.
const NodeType = ({ vm }: { vm: JunctionShapeVM }) => {
  const t = useT();
  return (
    <>
      <SectionTitle>{t("junctionShape.type")}</SectionTitle>
      <ButtonRow>
        {vm.types.filter((type) => TYPES[type]).map((type) => (
          <Tooltip key={type} content={t(TYPES[type].tooltip)}>
            <GroupBtn $active={vm.type === type} onClick={() => vm.type !== type && cmdSetJunctionType(type)}>
              {t(TYPES[type].label)}
            </GroupBtn>
          </Tooltip>
        ))}
      </ButtonRow>
      {!vm.canShape && <Note>{t("junctionShape.type.fixed")}</Note>}
    </>
  );
};

// The whole junction flat, or along the slope of its main road.
const JunctionSlope = () => {
  const t = useT();
  return (
    <>
      <SectionTitle>{t("junctionShape.whole")}</SectionTitle>
      <ButtonRow>
        <ActionButton action={ACTION_MAKE_FLAT} label="junctionShape.makeFlat" tooltip="junctionShape.makeFlat.tooltip" />
        <ActionButton action={ACTION_MAKE_SLOPED} label="junctionShape.makeSloped" tooltip="junctionShape.makeSloped.tooltip" />
      </ButtonRow>
    </>
  );
};

// The buttons that line roads up. The last three need a node where only two roads meet.
const LineUp = ({ ends, canCut }: { ends: JunctionShapeEndVM[]; canCut: boolean }) => {
  const t = useT();
  const picked = ends.filter((end) => end.picked > 0).length;
  return (
    <>
      <SectionTitle>{t("junctionShape.lineUp")}</SectionTitle>
      <ButtonRow>
        <ActionButton
          action={ACTION_LINE_UP_LEFT}
          label="junctionShape.lineUp.left"
          tooltip={picked === 0 ? "junctionShape.lineUp.pickFirst" : "junctionShape.lineUp.left.tooltip"}
          disabled={picked === 0}
        />
        <ActionButton
          action={ACTION_LINE_UP_RIGHT}
          label="junctionShape.lineUp.right"
          tooltip={picked === 0 ? "junctionShape.lineUp.pickFirst" : "junctionShape.lineUp.right.tooltip"}
          disabled={picked === 0}
        />
        {canCut && <ActionButton action={ACTION_SQUARE} label="junctionShape.square" tooltip="junctionShape.square.tooltip" />}
      </ButtonRow>
      {ends.length === 2 && (
        <>
          <SectionTitle>{t("junctionShape.shiftAlong")}</SectionTitle>
          <ButtonRow>
            <ActionButton
              action={ACTION_SHIFT_FROM_NEARBY}
              label="junctionShape.shiftAlong.nearby"
              tooltip="junctionShape.shiftAlong.nearby.tooltip"
            />
            <ActionButton
              action={ACTION_SHIFT_FROM_JUNCTIONS}
              label="junctionShape.shiftAlong.junctions"
              tooltip="junctionShape.shiftAlong.junctions.tooltip"
            />
            <ActionButton
              action={ACTION_SHIFT_SAME}
              label="junctionShape.shiftAlong.same"
              tooltip="junctionShape.shiftAlong.same.tooltip"
            />
          </ButtonRow>
        </>
      )}
    </>
  );
};

// One road end with the values its junction's node type leaves to the player. Hovering it rings
// that end on the map.
const RoadEnd = ({ end, number, vm }: { end: JunctionShapeEndVM; number: number; vm: JunctionShapeVM }) => {
  const t = useT();
  return (
    <div onMouseEnter={() => cmdSetHoveredRoadEnd(end.id)} onMouseLeave={() => cmdSetHoveredRoadEnd(-1)}>
      <SectionTitle>{t("approach.title", { n: number })}</SectionTitle>
      <ButtonRow>
        <Tooltip content={t("junctionShape.pick.tooltip")}>
          <GroupBtn $active={end.picked > 0} onClick={() => cmdPickRoadEnd(end.id)}>
            {t(PICKED[end.picked] ?? "junctionShape.pick")}
          </GroupBtn>
        </Tooltip>
      </ButtonRow>
      {end.locked !== "" ? (
        <Note>{t(LOCKED[end.locked] ?? "junctionShape.locked.fixed")}</Note>
      ) : (
        <>
          {end.hasOffset && (
            <NumberField
              label={t("junctionShape.offset")}
              tooltip={t("junctionShape.offset.tooltip")}
              unit={t("unit.metres")}
              value={end.offset}
              decimals={1}
              step={STEP}
              bigStep={BIG_STEP_METRES}
              min={end.minOffset}
              max={end.maxOffset}
              // Without an offset the number is the game's own and there is nothing to reset.
              resetTo={end.offsetSet ? 0 : end.offset}
              resetTooltip={t("junctionShape.offset.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_OFFSET, v)}
            />
          )}
          {vm.canShape && (
            <NumberField
              label={t("junctionShape.shift")}
              tooltip={t("junctionShape.shift.tooltip")}
              unit={t("unit.metres")}
              value={end.shift}
              decimals={1}
              step={STEP}
              bigStep={BIG_STEP_METRES}
              min={-MAX_SHIFT}
              max={MAX_SHIFT}
              resetTo={0}
              resetTooltip={t("junctionShape.shift.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_SHIFT, v)}
            />
          )}
          {vm.canRotate && (
            <NumberField
              label={t("junctionShape.rotation")}
              tooltip={t("junctionShape.rotation.tooltip")}
              unit={t("unit.degrees")}
              value={end.rotation}
              decimals={1}
              step={STEP}
              bigStep={BIG_STEP_DEGREES}
              min={-MAX_ROTATION}
              max={MAX_ROTATION}
              resetTo={0}
              resetTooltip={t("junctionShape.rotation.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_ROTATION, v)}
            />
          )}
          {vm.canShape && (
            <NumberField
              label={t("junctionShape.slope")}
              tooltip={t("junctionShape.slope.tooltip")}
              unit={t("unit.degrees")}
              value={end.slope}
              decimals={1}
              step={STEP}
              bigStep={BIG_STEP_DEGREES}
              min={-MAX_SLOPE}
              max={MAX_SLOPE}
              resetTo={end.baseSlope}
              resetTooltip={t("junctionShape.slope.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_SLOPE, v)}
            />
          )}
          {vm.canLevel && (
            <ButtonRow>
              {LEVELS.filter(({ level }) => level !== LEVEL_MEET || end.canMeet || end.level === LEVEL_MEET).map(({ level, label, tooltip }) => (
                <Tooltip key={level} content={t(tooltip)}>
                  <GroupBtn
                    $active={end.level === level}
                    onClick={() => cmdSetRoadEndValue(end.id, ROAD_END_LEVEL, end.level === level ? LEVEL_GAME : level)}
                  >
                    {t(label)}
                  </GroupBtn>
                </Tooltip>
              ))}
            </ButtonRow>
          )}
          {vm.canShape && (
            <NumberField
              label={t("junctionShape.stretch")}
              tooltip={t("junctionShape.stretch.tooltip")}
              unit={t("unit.percent")}
              value={end.stretch}
              decimals={0}
              step={STEP}
              bigStep={BIG_STEP_PERCENT}
              min={MIN_STRETCH}
              max={MAX_STRETCH}
              resetTo={100}
              resetTooltip={t("junctionShape.stretch.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_STRETCH, v)}
            />
          )}
          {vm.canShape && (
            <NumberField
              label={t("junctionShape.twist")}
              tooltip={t("junctionShape.twist.tooltip")}
              unit={t("unit.degrees")}
              value={end.twist}
              decimals={1}
              step={STEP}
              bigStep={BIG_STEP_DEGREES}
              min={-MAX_TWIST}
              max={MAX_TWIST}
              resetTo={0}
              resetTooltip={t("junctionShape.twist.reset")}
              onCommit={(v) => cmdSetRoadEndValue(end.id, ROAD_END_TWIST, v)}
            />
          )}
        </>
      )}
    </div>
  );
};

// Takes every value of the junction back; needs a second press to confirm.
const ResetButton = ({ changed }: { changed: boolean }) => {
  const t = useT();
  const confirm = useConfirm();
  const tooltip = !changed
    ? "junctionShape.reset.nothing"
    : confirm.armed
      ? "junctionShape.reset.confirm"
      : "junctionShape.reset.tooltip";
  return (
    <Tooltip content={t(tooltip)}>
      <GroupBtn $armed={confirm.armed} $disabled={!changed} onClick={() => changed && confirm.press(cmdResetJunctionShape)}>
        {t("junctionShape.reset")}
      </GroupBtn>
    </Tooltip>
  );
};

// The Junction Shape window: shown while that tool is active, whether or not the tool box is
// open. The selected junction and its values live in C# (JunctionShapeToolSystem).
export const JunctionShapePanel = () => {
  const t = useT();
  const vm = useJunctionShape();
  const { ref, style, startDrag } = useWindowPlace(useJunctionShapeLayout(), DEFAULT_POS, cmdSetJunctionShapeLayout);

  if (!vm.active) return null;

  return (
    <Window ref={ref} style={style} title={t("junctionShape.title")} onDrag={startDrag}>
      <WindowBody width={390} maxHeight="640rem">
        {vm.ends.length === 0 ? (
          <Note>{t("junctionShape.select")}</Note>
        ) : (
          <>
            <NodeType vm={vm} />
            {vm.canLevel && <JunctionSlope />}
            {vm.canShape && <LineUp ends={vm.ends} canCut={vm.canRotate} />}
            {vm.ends.map((end, i) => (
              <RoadEnd key={end.id} end={end} number={i + 1} vm={vm} />
            ))}
            <ButtonRow>
              <ResetButton changed={vm.changed} />
            </ButtonRow>
          </>
        )}
        <ToolMessage tool={JUNCTION_SHAPE_TOOL_KEY} />
      </WindowBody>
    </Window>
  );
};
