import {
  useEditNetwork,
  useEditNetworkLayout,
  useRoadTypes,
  cmdSetConnectLoopOtherSide,
  cmdSetConnectLoopRadius,
  cmdSetConnectRoad,
  cmdSetConnectShape,
  cmdSetEditNetworkLayout,
  cmdSetEditNetworkMode,
  cmdSetParallelDistance,
  cmdSetParallelLeft,
  cmdSetParallelRoad,
  cmdSetSplitRoad,
  cmdUndoArrange,
  CONNECT_SHAPE_CURVE,
  CONNECT_SHAPE_LOOP,
  EDIT_MODE_ADD_NODE,
  EDIT_MODE_CIRCLE,
  EDIT_MODE_CONNECT,
  EDIT_MODE_EVEN_SLOPE,
  EDIT_MODE_FLIP,
  EDIT_MODE_INTERSECT,
  EDIT_MODE_JOIN_NODES,
  EDIT_MODE_LINE,
  EDIT_MODE_PARALLEL,
  EDIT_MODE_REMOVE_NODE,
  EDIT_MODE_SPLIT_NODE,
  EDIT_MODE_UNLOCK,
  PARALLEL_DISTANCE_MAX,
  PARALLEL_DISTANCE_MIN,
  ROAD_OF_FIRST_END,
  ROAD_OF_STRETCH,
  ROAD_OF_WIDEST,
  type EditNetworkVM,
} from "../hooks/useEditNetwork";
import { EDIT_NETWORK_TOOL_KEY } from "../hooks/useToolbar";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { NumberField } from "../components/NumberField";
import { PickerWideTexts, RoadTypePicker } from "../components/RoadTypePicker";
import { Tooltip } from "../components/Tooltip";
import { useT, type StringKey } from "../i18n";
import { ControlRow, GroupBtn, WideLabel } from "../components/controls";
import { FitBody, Window } from "../components/Window";
import { ToolMessage } from "./tool-message";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetEditNetworkLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// A press of − or + changes the loop's radius by this much, in metres.
const RADIUS_STEP = 5;

interface ModeEntry {
  mode: number;
  name: StringKey;
  tooltip: StringKey;
}

const MODES: ModeEntry[] = [
  { mode: EDIT_MODE_ADD_NODE, name: "editNetwork.mode.add", tooltip: "editNetwork.mode.add.tooltip" },
  { mode: EDIT_MODE_REMOVE_NODE, name: "editNetwork.mode.remove", tooltip: "editNetwork.mode.remove.tooltip" },
  { mode: EDIT_MODE_CONNECT, name: "editNetwork.mode.connect", tooltip: "editNetwork.mode.connect.tooltip" },
  { mode: EDIT_MODE_PARALLEL, name: "editNetwork.mode.parallel", tooltip: "editNetwork.mode.parallel.tooltip" },
  { mode: EDIT_MODE_INTERSECT, name: "editNetwork.mode.intersect", tooltip: "editNetwork.mode.intersect.tooltip" },
];

// The modes that move nodes which are there already.
const ARRANGE_MODES: ModeEntry[] = [
  { mode: EDIT_MODE_EVEN_SLOPE, name: "editNetwork.mode.slope", tooltip: "editNetwork.mode.slope.tooltip" },
  { mode: EDIT_MODE_LINE, name: "editNetwork.mode.line", tooltip: "editNetwork.mode.line.tooltip" },
  { mode: EDIT_MODE_CIRCLE, name: "editNetwork.mode.circle", tooltip: "editNetwork.mode.circle.tooltip" },
];

// The modes that change which node a road ends at, which way it runs, or what it belongs to.
const NODE_MODES: ModeEntry[] = [
  { mode: EDIT_MODE_JOIN_NODES, name: "editNetwork.mode.join", tooltip: "editNetwork.mode.join.tooltip" },
  { mode: EDIT_MODE_SPLIT_NODE, name: "editNetwork.mode.split", tooltip: "editNetwork.mode.split.tooltip" },
  { mode: EDIT_MODE_FLIP, name: "editNetwork.mode.flip", tooltip: "editNetwork.mode.flip.tooltip" },
  { mode: EDIT_MODE_UNLOCK, name: "editNetwork.mode.unlock", tooltip: "editNetwork.mode.unlock.tooltip" },
];

const ModeRow = ({ modes, current }: { modes: ModeEntry[]; current: number }) => {
  const t = useT();
  return (
    <ControlRow>
      {modes.map(({ mode, name, tooltip }) => (
        <Tooltip key={mode} content={t(tooltip)}>
          <GroupBtn $active={current === mode} onClick={() => cmdSetEditNetworkMode(mode)}>
            {t(name)}
          </GroupBtn>
        </Tooltip>
      ))}
    </ControlRow>
  );
};

// What Connect builds: the shape, the loop's size and side, and the road type.
const ConnectOptions = ({ vm }: { vm: EditNetworkVM }) => {
  const t = useT();
  const roads = useRoadTypes();
  return (
    <>
      <ControlRow>
        <WideLabel>{t("editNetwork.connect.shape")}</WideLabel>
        <Tooltip content={t("editNetwork.connect.curve.tooltip")}>
          <GroupBtn $active={vm.shape === CONNECT_SHAPE_CURVE} onClick={() => cmdSetConnectShape(CONNECT_SHAPE_CURVE)}>
            {t("editNetwork.connect.curve")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("editNetwork.connect.loop.tooltip")}>
          <GroupBtn $active={vm.shape === CONNECT_SHAPE_LOOP} onClick={() => cmdSetConnectShape(CONNECT_SHAPE_LOOP)}>
            {t("editNetwork.connect.loop")}
          </GroupBtn>
        </Tooltip>
      </ControlRow>
      {vm.shape === CONNECT_SHAPE_LOOP && (
        <ControlRow>
          <WideLabel>{t("editNetwork.connect.radius", { metres: vm.loopRadius })}</WideLabel>
          <Tooltip content={t("editNetwork.connect.radius.smaller")}>
            <GroupBtn onClick={() => cmdSetConnectLoopRadius(vm.loopRadius - RADIUS_STEP)}>−</GroupBtn>
          </Tooltip>
          <Tooltip content={t("editNetwork.connect.radius.larger")}>
            <GroupBtn onClick={() => cmdSetConnectLoopRadius(vm.loopRadius + RADIUS_STEP)}>+</GroupBtn>
          </Tooltip>
          <Tooltip content={t("editNetwork.connect.otherSide.tooltip")}>
            <GroupBtn $active={vm.loopOtherSide} onClick={() => cmdSetConnectLoopOtherSide(!vm.loopOtherSide)}>
              {t("editNetwork.connect.otherSide")}
            </GroupBtn>
          </Tooltip>
        </ControlRow>
      )}
      <RoadTypePicker
        roads={roads}
        value={vm.road}
        noneLabel={t("editNetwork.connect.sameRoad")}
        noneId={ROAD_OF_FIRST_END}
        searchPlaceholder={t("editNetwork.connect.search")}
        nothingFound={t("editNetwork.connect.searchNone")}
        onChange={cmdSetConnectRoad}
      />
    </>
  );
};

// What Parallel builds: how far from the stretch, on which side, and the road type.
const ParallelOptions = ({ vm }: { vm: EditNetworkVM }) => {
  const t = useT();
  const roads = useRoadTypes();
  return (
    <>
      <NumberField
        label={t("editNetwork.parallel.distance")}
        tooltip={t("editNetwork.parallel.distance.tooltip")}
        unit="m"
        value={vm.parallelDistance}
        decimals={0}
        step={1}
        bigStep={10}
        min={PARALLEL_DISTANCE_MIN}
        max={PARALLEL_DISTANCE_MAX}
        onCommit={cmdSetParallelDistance}
      />
      <ControlRow>
        <WideLabel>{t("editNetwork.parallel.side")}</WideLabel>
        <Tooltip content={t("editNetwork.parallel.side.tooltip")}>
          <GroupBtn $active={vm.parallelLeft} onClick={() => cmdSetParallelLeft(true)}>
            {t("editNetwork.parallel.left")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("editNetwork.parallel.side.tooltip")}>
          <GroupBtn $active={!vm.parallelLeft} onClick={() => cmdSetParallelLeft(false)}>
            {t("editNetwork.parallel.right")}
          </GroupBtn>
        </Tooltip>
      </ControlRow>
      <RoadTypePicker
        roads={roads}
        value={vm.parallelRoad}
        noneLabel={t("editNetwork.parallel.sameRoad")}
        noneId={ROAD_OF_STRETCH}
        searchPlaceholder={t("editNetwork.connect.search")}
        nothingFound={t("editNetwork.connect.searchNone")}
        onChange={cmdSetParallelRoad}
      />
    </>
  );
};

// The road Split node builds between the two nodes.
const SplitOptions = ({ vm }: { vm: EditNetworkVM }) => {
  const t = useT();
  const roads = useRoadTypes();
  return (
    <RoadTypePicker
      roads={roads}
      value={vm.splitRoad}
      noneLabel={t("editNetwork.split.sameRoad")}
      noneId={ROAD_OF_WIDEST}
      searchPlaceholder={t("editNetwork.connect.search")}
      nothingFound={t("editNetwork.connect.searchNone")}
      onChange={cmdSetSplitRoad}
    />
  );
};

// The Edit Network window: shown while that tool is active, whether or not the tool box is
// open. Which mode the tool is in, and the choices of Connect, Parallel and Split node; all of it lives in C#
// (EditNetworkToolSystem).
export const EditNetworkPanel = () => {
  const t = useT();
  const vm = useEditNetwork();
  const { ref, style, startDrag } = useWindowPlace(useEditNetworkLayout(), DEFAULT_POS, cmdSetEditNetworkLayout);

  if (!vm.active) return null;

  return (
    <Window ref={ref} style={style} title={t("editNetwork.title")} onDrag={startDrag}>
      <FitBody>
        <ModeRow modes={MODES} current={vm.mode} />
        <ModeRow modes={ARRANGE_MODES} current={vm.mode} />
        <ModeRow modes={NODE_MODES} current={vm.mode} />
        {vm.mode === EDIT_MODE_CONNECT && <ConnectOptions vm={vm} />}
        {vm.mode === EDIT_MODE_PARALLEL && <ParallelOptions vm={vm} />}
        {vm.mode === EDIT_MODE_SPLIT_NODE && <SplitOptions vm={vm} />}
        {vm.canUndoArrange && ARRANGE_MODES.some(({ mode }) => mode === vm.mode) && (
          <ControlRow>
            <Tooltip content={t("editNetwork.arrange.undo.tooltip")}>
              <GroupBtn onClick={cmdUndoArrange}>{t("editNetwork.arrange.undo")}</GroupBtn>
            </Tooltip>
          </ControlRow>
        )}
        <PickerWideTexts>
          <ToolMessage tool={EDIT_NETWORK_TOOL_KEY} />
        </PickerWideTexts>
      </FitBody>
    </Window>
  );
};
