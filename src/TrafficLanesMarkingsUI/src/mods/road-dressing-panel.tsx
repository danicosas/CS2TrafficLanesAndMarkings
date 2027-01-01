import {
  useEdgingModels,
  usePillarModels,
  useRoadDressing,
  useRoadDressingLayout,
  useStreetlightModels,
  cmdRemovePillar,
  cmdResetPillar,
  cmdSetEdgingModel,
  cmdSetEdgingPick,
  cmdSetEdgingSides,
  cmdSetHiddenWires,
  cmdSetPillarAcross,
  cmdSetPillarAlong,
  cmdSetPillarModel,
  cmdSetRoadDressingKind,
  cmdSetRoadDressingLayout,
  cmdSetRoadDressingReset,
  cmdSetStreetlightModel,
  cmdSetStreetlightSide,
  cmdSetStreetlightSpacing,
  EDGING_MODEL,
  EDGING_NONE,
  EDGING_SOUND_BARRIER,
  KIND_EDGING,
  KIND_PILLARS,
  KIND_SIGNS,
  KIND_STREETLIGHTS,
  KIND_WIRES,
  LIGHTS_BOTH,
  LIGHTS_BOTH_STAGGERED,
  LIGHTS_LEFT,
  LIGHTS_MEDIAN,
  LIGHTS_NONE,
  LIGHTS_RIGHT,
  MODEL_OF_ROAD,
  SIDES_BOTH,
  SIDES_LEFT,
  SIDES_RIGHT,
  SPACING_DEFAULT,
  SPACING_MAX,
  SPACING_MIN,
  type RoadDressingVM,
} from "../hooks/useRoadDressing";
import { ROAD_DRESSING_TOOL_KEY } from "../hooks/useToolbar";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { NumberField } from "../components/NumberField";
import { RoadTypePicker } from "../components/RoadTypePicker";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { SignOptions } from "./road-signs";
import { ToolMessage } from "./tool-message";
import { ControlRow, GroupBtn, WideLabel } from "../components/controls";
import { FitBody, Window } from "../components/Window";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetRoadDressingLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// A press of − or +, and one with Shift, in metres.
const SPACING_STEP = 1;
const SPACING_BIG_STEP = 10;
const PILLAR_STEP = 0.5;
const PILLAR_BIG_STEP = 5;

interface Choice {
  value: number;
  label: StringKey;
  tooltip: StringKey;
}

const KINDS: Choice[] = [
  { value: KIND_STREETLIGHTS, label: "roadDressing.streetlights", tooltip: "roadDressing.streetlights.tooltip" },
  { value: KIND_PILLARS, label: "roadDressing.pillars", tooltip: "roadDressing.pillars.tooltip" },
  { value: KIND_EDGING, label: "roadDressing.edging", tooltip: "roadDressing.edging.tooltip" },
  { value: KIND_WIRES, label: "roadDressing.wires", tooltip: "roadDressing.wires.tooltip" },
  { value: KIND_SIGNS, label: "roadDressing.signs", tooltip: "roadDressing.signs.tooltip" },
];

// Where the lights can stand, in two rows of buttons.
const LIGHT_SIDES: Choice[][] = [
  [
    { value: LIGHTS_LEFT, label: "roadDressing.side.left", tooltip: "roadDressing.side.left.tooltip" },
    { value: LIGHTS_RIGHT, label: "roadDressing.side.right", tooltip: "roadDressing.side.right.tooltip" },
    { value: LIGHTS_BOTH, label: "roadDressing.side.both", tooltip: "roadDressing.side.both.tooltip" },
  ],
  [
    { value: LIGHTS_BOTH_STAGGERED, label: "roadDressing.side.staggered", tooltip: "roadDressing.side.staggered.tooltip" },
    { value: LIGHTS_MEDIAN, label: "roadDressing.side.median", tooltip: "roadDressing.side.median.tooltip" },
    { value: LIGHTS_NONE, label: "roadDressing.side.none", tooltip: "roadDressing.side.none.tooltip" },
  ],
];

const EDGING_SIDES: Choice[] = [
  { value: SIDES_LEFT, label: "roadDressing.side.left", tooltip: "roadDressing.edging.left.tooltip" },
  { value: SIDES_RIGHT, label: "roadDressing.side.right", tooltip: "roadDressing.edging.right.tooltip" },
  { value: SIDES_BOTH, label: "roadDressing.side.both", tooltip: "roadDressing.edging.both.tooltip" },
];

const EDGINGS: Choice[] = [
  { value: EDGING_MODEL, label: "roadDressing.edging.model", tooltip: "roadDressing.edging.model.tooltip" },
  { value: EDGING_SOUND_BARRIER, label: "roadDressing.edging.barrier", tooltip: "roadDressing.edging.barrier.tooltip" },
  { value: EDGING_NONE, label: "roadDressing.side.none", tooltip: "roadDressing.edging.none.tooltip" },
];

const ChoiceRow = ({
  choices,
  picked,
  onPick,
}: {
  choices: Choice[];
  picked: number | undefined;
  onPick: (value: number) => void;
}) => {
  const t = useT();
  return (
    <ControlRow>
      {choices.map((choice) => (
        <Tooltip key={choice.value} content={t(choice.tooltip)}>
          <GroupBtn $active={picked === choice.value} onClick={() => onPick(choice.value)}>
            {t(choice.label)}
          </GroupBtn>
        </Tooltip>
      ))}
    </ControlRow>
  );
};

const StreetlightOptions = ({ vm }: { vm: RoadDressingVM }) => {
  const t = useT();
  const models = useStreetlightModels();
  return (
    <>
      {LIGHT_SIDES.map((row, i) => (
        <ChoiceRow key={i} choices={row} picked={vm.reset ? undefined : vm.side} onPick={cmdSetStreetlightSide} />
      ))}
      {vm.side !== LIGHTS_NONE && (
        <>
          <NumberField
            label={t("roadDressing.spacing")}
            tooltip={t("roadDressing.spacing.tooltip")}
            unit="m"
            value={vm.spacing}
            decimals={0}
            step={SPACING_STEP}
            bigStep={SPACING_BIG_STEP}
            min={SPACING_MIN}
            max={SPACING_MAX}
            resetTo={SPACING_DEFAULT}
            resetTooltip={t("roadDressing.spacing.reset")}
            onCommit={cmdSetStreetlightSpacing}
          />
          <ControlRow>
            <Tooltip content={t("roadDressing.model.tooltip")}>
              <WideLabel>{t("roadDressing.model")}</WideLabel>
            </Tooltip>
          </ControlRow>
          <RoadTypePicker
            roads={models}
            value={vm.model}
            noneLabel={t("roadDressing.model.road")}
            noneId={MODEL_OF_ROAD}
            searchPlaceholder={t("roadDressing.model.search")}
            nothingFound={t("roadDressing.model.searchNone")}
            onChange={cmdSetStreetlightModel}
          />
        </>
      )}
    </>
  );
};

// What the selected pillar can become. Each change is made at once.
const PillarOptions = ({ vm }: { vm: RoadDressingVM }) => {
  const t = useT();
  const models = usePillarModels();
  if (!vm.pillar) {
    return (
      <ControlRow>
        <WideLabel>{t("roadDressing.pillars.pick")}</WideLabel>
      </ControlRow>
    );
  }
  return (
    <>
      {vm.pillarHeld ? (
        <ControlRow>
          <Tooltip content={t("roadDressing.pillars.held.tooltip")}>
            <WideLabel>{t("roadDressing.pillars.held")}</WideLabel>
          </Tooltip>
        </ControlRow>
      ) : (
        <>
          <NumberField
            label={t("roadDressing.pillars.along")}
            tooltip={t("roadDressing.pillars.along.tooltip")}
            unit="m"
            value={vm.along}
            decimals={1}
            step={PILLAR_STEP}
            bigStep={PILLAR_BIG_STEP}
            min={vm.alongMin}
            max={vm.alongMax}
            resetTo={0}
            resetTooltip={t("roadDressing.pillars.back")}
            onCommit={cmdSetPillarAlong}
          />
          <NumberField
            label={t("roadDressing.pillars.across")}
            tooltip={t("roadDressing.pillars.across.tooltip")}
            unit="m"
            value={vm.across}
            decimals={1}
            step={PILLAR_STEP}
            bigStep={PILLAR_BIG_STEP}
            min={vm.acrossMin}
            max={vm.acrossMax}
            resetTo={0}
            resetTooltip={t("roadDressing.pillars.back")}
            onCommit={cmdSetPillarAcross}
          />
        </>
      )}
      <ControlRow>
        <Tooltip content={t("roadDressing.pillars.model.tooltip")}>
          <WideLabel>{t("roadDressing.model")}</WideLabel>
        </Tooltip>
      </ControlRow>
      <RoadTypePicker
        roads={models}
        value={vm.pillarModel}
        noneLabel={t("roadDressing.pillars.model.game")}
        noneId={MODEL_OF_ROAD}
        searchPlaceholder={t("roadDressing.model.search")}
        nothingFound={t("roadDressing.pillars.model.searchNone")}
        onChange={cmdSetPillarModel}
      />
      <ControlRow>
        <Tooltip content={t("roadDressing.pillars.remove.tooltip")}>
          <GroupBtn onClick={cmdRemovePillar}>{t("roadDressing.pillars.remove")}</GroupBtn>
        </Tooltip>
        <Tooltip content={t("roadDressing.pillars.restore.tooltip")}>
          <GroupBtn onClick={cmdResetPillar}>{t("roadDressing.pillars.restore")}</GroupBtn>
        </Tooltip>
      </ControlRow>
    </>
  );
};

const EdgingOptions = ({ vm }: { vm: RoadDressingVM }) => {
  const t = useT();
  const models = useEdgingModels();
  return (
    <>
      <ChoiceRow choices={EDGING_SIDES} picked={vm.reset ? undefined : vm.sides} onPick={cmdSetEdgingSides} />
      <ChoiceRow choices={EDGINGS} picked={vm.reset ? undefined : vm.edging} onPick={cmdSetEdgingPick} />
      {vm.edging === EDGING_MODEL && (
        <RoadTypePicker
          roads={models}
          value={vm.edgingModel}
          noneLabel={t("roadDressing.edging.choose")}
          noneId={MODEL_OF_ROAD}
          searchPlaceholder={t("roadDressing.model.search")}
          nothingFound={t("roadDressing.edging.searchNone")}
          onChange={cmdSetEdgingModel}
        />
      )}
    </>
  );
};

const WireOptions = ({ vm }: { vm: RoadDressingVM }) => {
  const t = useT();
  return (
    <ControlRow>
      <Tooltip content={t("roadDressing.wires.hideWires.tooltip")}>
        <GroupBtn $active={!vm.reset && vm.hideWires} onClick={() => cmdSetHiddenWires(!vm.hideWires, vm.hidePoles)}>
          {t("roadDressing.wires.hideWires")}
        </GroupBtn>
      </Tooltip>
      <Tooltip content={t("roadDressing.wires.hidePoles.tooltip")}>
        <GroupBtn $active={!vm.reset && vm.hidePoles} onClick={() => cmdSetHiddenWires(vm.hideWires, !vm.hidePoles)}>
          {t("roadDressing.wires.hidePoles")}
        </GroupBtn>
      </Tooltip>
    </ControlRow>
  );
};

// The button that switches to resetting, by page.
const RESETS: Record<number, StringKey> = {
  [KIND_STREETLIGHTS]: "roadDressing.reset.tooltip",
  [KIND_PILLARS]: "roadDressing.pillars.reset.tooltip",
  [KIND_EDGING]: "roadDressing.edging.reset.tooltip",
  [KIND_WIRES]: "roadDressing.wires.reset.tooltip",
  [KIND_SIGNS]: "roadDressing.signs.reset.tooltip",
};

// The Road Dressing window: shown while that tool is active, whether or not the tool box is
// open. What is picked lives in C# (RoadDressingToolSystem), because the tool's reset key
// changes it too.
export const RoadDressingPanel = () => {
  const t = useT();
  const vm = useRoadDressing();
  const { ref, style, startDrag } = useWindowPlace(useRoadDressingLayout(), DEFAULT_POS, cmdSetRoadDressingLayout);

  if (!vm.active) return null;

  return (
    <Window ref={ref} style={style} title={t("roadDressing.title")} onDrag={startDrag}>
      <FitBody>
        <ChoiceRow choices={KINDS} picked={vm.kind} onPick={cmdSetRoadDressingKind} />
        {vm.kind === KIND_STREETLIGHTS && <StreetlightOptions vm={vm} />}
        {vm.kind === KIND_PILLARS && <PillarOptions vm={vm} />}
        {vm.kind === KIND_EDGING && <EdgingOptions vm={vm} />}
        {vm.kind === KIND_WIRES && <WireOptions vm={vm} />}
        {vm.kind === KIND_SIGNS && <SignOptions />}
        <ControlRow>
          <Tooltip content={t(RESETS[vm.kind] ?? "roadDressing.reset.tooltip")}>
            <GroupBtn $active={vm.reset} onClick={() => cmdSetRoadDressingReset(!vm.reset)}>
              {t(vm.kind === KIND_SIGNS ? "roadDressing.signs.reset" : "roadDressing.reset")}
            </GroupBtn>
          </Tooltip>
        </ControlRow>
        <ToolMessage tool={ROAD_DRESSING_TOOL_KEY} />
      </FitBody>
    </Window>
  );
};
