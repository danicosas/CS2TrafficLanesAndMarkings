import {
  ChangeEvent,
  Fragment,
  KeyboardEvent as ReactKeyboardEvent,
  MouseEvent as ReactMouseEvent,
  useState,
} from "react";
import {
  useTimedLights,
  useTimedLightsLayout,
  cmdTlCreate,
  cmdTlConvert,
  cmdTlSelectStep,
  cmdTlSetFollow,
  cmdTlAddStep,
  cmdTlRemoveStep,
  cmdTlMoveStep,
  cmdTlRenameStep,
  cmdTlSetStepTimes,
  cmdTlSetCrossingsAuto,
  cmdTlSetRunning,
  cmdTlSetTest,
  cmdTlSkip,
  cmdTlSetGroupMode,
  cmdTlLeaveGroup,
  cmdTlCopy,
  cmdTlPaste,
  cmdTlRotate,
  cmdTlRemove,
  cmdSetTimedLightsLayout,
  TimedLightsVM,
  TimedStepVM,
  PHASE_AMBER,
  PHASE_ALL_RED,
  PHASE_STARTING,
  PRESET_EMPTY,
  PRESET_SPLIT,
  PRESET_OPPOSITE,
} from "../hooks/useTrafficLights";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { TIMED_TRAFFIC_LIGHTS_TOOL_KEY } from "../hooks/useToolbar";
import { useKeyedConfirm } from "../hooks/useConfirm";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import { ToolMessage } from "./tool-message";
import { StepChange, changeText } from "./traffic-light-step-change";
import { TransitLights } from "./traffic-light-transit";
import { ButtonRow, ConfirmLine, GroupBtn, IconBtn, Note, SectionTitle } from "../components/controls";
import { Window, WindowBody } from "../components/Window";
import { Measure, Status, StepLabel, StepName, StepRow, StepSpacer, StepTime } from "./traffic-lights-panel.styles";

type Translate = ReturnType<typeof useT>;

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetTimedLightsLayout).
const DEFAULT_POS = { x: 290, y: 110 };
// Steps a program can have (TrafficLightProgram.kMaxSteps).
const MAX_STEPS = 16;

const stepTitle = (t: Translate, step: TimedStepVM | undefined, index: number) =>
  step && step.name ? step.name : t("timedLights.step", { n: index + 1 });

// A number field that sends its value when it loses focus or Enter is pressed.
const SecondsInput = ({ value, onCommit }: { value: number; onCommit: (v: number) => void }) => {
  const [draft, setDraft] = useState<string | null>(null);
  const commit = () => {
    if (draft === null) return;
    const parsed = parseInt(draft, 10);
    setDraft(null);
    if (!isNaN(parsed) && parsed !== value) onCommit(parsed);
  };
  return (
    <StepTime
      type="text"
      value={draft ?? String(value)}
      onClick={(e: ReactMouseEvent<HTMLInputElement>) => e.stopPropagation()}
      onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value.replace(/[^0-9]/g, "").slice(0, 3))}
      onBlur={commit}
      onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
        if (e.key === "Enter") commit();
      }}
    />
  );
};

const NameInput = ({ value, placeholder, onCommit }: { value: string; placeholder: string; onCommit: (v: string) => void }) => {
  const [draft, setDraft] = useState<string | null>(null);
  const commit = () => {
    if (draft === null) return;
    const next = draft.trim();
    setDraft(null);
    if (next !== value) onCommit(next);
  };
  return (
    <StepName
      type="text"
      value={draft ?? value}
      placeholder={placeholder}
      onClick={(e: ReactMouseEvent<HTMLInputElement>) => e.stopPropagation()}
      onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value.slice(0, 24))}
      onBlur={commit}
      onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
        if (e.key === "Enter") commit();
      }}
    />
  );
};

const StatusLines = ({ vm, t }: { vm: TimedLightsVM; t: Translate }) => {
  const seconds = Math.floor(vm.elapsed);
  let status: string;
  if (vm.currentStep < 0 || vm.phase !== 0) {
    const what =
      vm.phase === PHASE_AMBER ? t("timedLights.phase.amber")
      : vm.phase === PHASE_ALL_RED ? t("timedLights.phase.allRed")
      : vm.phase === PHASE_STARTING ? t("timedLights.phase.starting")
      : "";
    status = t("timedLights.status.changing", { step: stepTitle(t, vm.steps[vm.nextStep], vm.nextStep), what });
  } else {
    status = t("timedLights.status.step", { step: stepTitle(t, vm.steps[vm.currentStep], vm.currentStep), s: seconds });
  }
  const mode = vm.running ? t("timedLights.running") : vm.test ? t("timedLights.testing") : t("timedLights.stopped");
  const step = vm.currentStep >= 0 ? vm.steps[vm.currentStep] : undefined;
  const adaptive = step !== undefined && step.max > step.min;
  return (
    <>
      <Status $running={vm.running || vm.test}>
        {mode} · {status}
      </Status>
      {(vm.running || vm.test) && (
        <Measure $ending={vm.ending}>
          {adaptive
            ? t("timedLights.measure", {
                wait: Math.round(vm.wait),
                flow: Math.round(vm.flow),
                change: t(changeText(step?.change ?? 0)),
              })
            : t("timedLights.measure.fixed", { wait: Math.round(vm.wait), flow: Math.round(vm.flow) })}
        </Measure>
      )}
    </>
  );
};

const Steps = ({ vm, t }: { vm: TimedLightsVM; t: Translate }) => {
  const confirm = useKeyedConfirm<number>();
  const shown = vm.phase === 0 && vm.currentStep >= 0 ? vm.currentStep : -1;
  const full = vm.steps.length >= MAX_STEPS;
  return (
    <>
      <SectionTitle>{t("timedLights.steps")}</SectionTitle>
      {vm.steps.map((step, index) => (
        <Fragment key={index}>
        <StepRow
          $active={index === vm.editStep}
          $shown={index === shown && (vm.running || vm.test)}
          onClick={() => cmdTlSelectStep(index)}
        >
          <NameInput
            value={step.name}
            placeholder={t("timedLights.step", { n: index + 1 })}
            onCommit={(name) => cmdTlRenameStep(index, name)}
          />
          <Tooltip content={t("timedLights.min.tooltip")}>
            <StepLabel>{t("timedLights.min")}</StepLabel>
          </Tooltip>
          <SecondsInput value={step.min} onCommit={(v) => cmdTlSetStepTimes(index, v, Math.max(v, step.max))} />
          <Tooltip content={t("timedLights.max.tooltip")}>
            <StepLabel>{t("timedLights.max")}</StepLabel>
          </Tooltip>
          <SecondsInput value={step.max} onCommit={(v) => cmdTlSetStepTimes(index, Math.min(step.min, v), v)} />
          <StepSpacer />
          <Tooltip content={t("timedLights.moveUp")}>
            <IconBtn
              onClick={(e: ReactMouseEvent<HTMLButtonElement>) => {
                e.stopPropagation();
                // The rows change places: a remove that waits would name another step.
                confirm.disarm();
                cmdTlMoveStep(index, -1);
              }}
            >
              ▲
            </IconBtn>
          </Tooltip>
          <Tooltip content={t("timedLights.moveDown")}>
            <IconBtn
              onClick={(e: ReactMouseEvent<HTMLButtonElement>) => {
                e.stopPropagation();
                confirm.disarm();
                cmdTlMoveStep(index, 1);
              }}
            >
              ▼
            </IconBtn>
          </Tooltip>
          {vm.steps.length > 1 && (
            <Tooltip content={t(confirm.armed === index ? "timedLights.removeStep.confirm" : "timedLights.removeStep")}>
              <IconBtn
                $armed={confirm.armed === index}
                onClick={(e: ReactMouseEvent<HTMLButtonElement>) => {
                  e.stopPropagation();
                  confirm.press(index, () => cmdTlRemoveStep(index));
                }}
              >
                ×
              </IconBtn>
            </Tooltip>
          )}
        </StepRow>
        {/* Under its row, so the button stays where the second click will land. */}
        {confirm.armed === index && (
          <ConfirmLine>{t("timedLights.removeStep.confirmLine", { step: stepTitle(t, step, index) })}</ConfirmLine>
        )}
        {index === vm.editStep && <StepChange step={step} index={index} />}
        </Fragment>
      ))}
      <ButtonRow>
        <Tooltip content={t("timedLights.addStep.tooltip")}>
          <GroupBtn
            $disabled={full}
            onClick={() => {
              if (full) return;
              confirm.disarm();
              cmdTlAddStep(false);
            }}
          >
            {t("timedLights.addStep")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.addScramble.tooltip")}>
          <GroupBtn
            $disabled={full}
            onClick={() => {
              if (full) return;
              confirm.disarm();
              cmdTlAddStep(true);
            }}
          >
            {t("timedLights.addScramble")}
          </GroupBtn>
        </Tooltip>
      </ButtonRow>
      <Note>
        {t(vm.follow ? "timedLights.followHint" : "timedLights.editHint", {
          step: stepTitle(t, vm.steps[vm.editStep], vm.editStep),
        })}
      </Note>
    </>
  );
};

const Presets = ({ vm, t }: { vm: TimedLightsVM; t: Translate }) => (
  <ButtonRow>
    <Tooltip content={t("timedLights.preset.opposite.tooltip")}>
      <GroupBtn $disabled={vm.inGroup} onClick={() => cmdTlCreate(PRESET_OPPOSITE)}>
        {t("timedLights.preset.opposite")}
      </GroupBtn>
    </Tooltip>
    <Tooltip content={t("timedLights.preset.split.tooltip")}>
      <GroupBtn $disabled={vm.inGroup} onClick={() => cmdTlCreate(PRESET_SPLIT)}>
        {t("timedLights.preset.split")}
      </GroupBtn>
    </Tooltip>
    <Tooltip content={t("timedLights.preset.empty.tooltip")}>
      <GroupBtn $disabled={vm.inGroup} onClick={() => cmdTlCreate(PRESET_EMPTY)}>
        {t("timedLights.preset.empty")}
      </GroupBtn>
    </Tooltip>
  </ButtonRow>
);

const Program = ({ vm, t }: { vm: TimedLightsVM; t: Translate }) => {
  return (
    <>
      <StatusLines vm={vm} t={t} />
      <ButtonRow>
        <GroupBtn $active={vm.running} onClick={() => cmdTlSetRunning(!vm.running)}>
          {t(vm.running ? "timedLights.stop" : "timedLights.start")}
        </GroupBtn>
        <Tooltip content={t("timedLights.test.tooltip")}>
          <GroupBtn $active={vm.test} $disabled={vm.running} onClick={() => !vm.running && cmdTlSetTest(!vm.test)}>
            {t("timedLights.test")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.skip.tooltip")}>
          <GroupBtn $disabled={!vm.running && !vm.test} onClick={() => cmdTlSkip()}>
            {t("timedLights.skip")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.follow.tooltip")}>
          <GroupBtn
            $active={vm.follow}
            $disabled={!vm.running && !vm.test}
            onClick={() => (vm.running || vm.test) && cmdTlSetFollow(!vm.follow)}
          >
            {t("timedLights.follow")}
          </GroupBtn>
        </Tooltip>
      </ButtonRow>
      <Steps vm={vm} t={t} />

      {vm.crossings && (
        <>
          <SectionTitle>{t("timedLights.crossings")}</SectionTitle>
          <Note>{t("timedLights.crossings.note")}</Note>
          <ButtonRow>
            <Tooltip content={t("timedLights.crossings.auto.tooltip")}>
              <GroupBtn
                $active={vm.crossingsAuto}
                $disabled={vm.crossingsAuto}
                onClick={() => !vm.crossingsAuto && cmdTlSetCrossingsAuto()}
              >
                {t("timedLights.crossings.auto")}
              </GroupBtn>
            </Tooltip>
          </ButtonRow>
        </>
      )}

      <TransitLights vm={vm} />

      <SectionTitle>{t("timedLights.posts")}</SectionTitle>
      <Note>
        {vm.turnRoads > 0
          ? t("timedLights.posts.turns", { n: vm.turnRoads, added: vm.addedLights })
          : t("timedLights.posts.same")}
      </Note>
      {vm.turnRoads > 0 && vm.turnsShare && <Note>{t("timedLights.posts.share")}</Note>}

      <SectionTitle>{t("timedLights.group")}</SectionTitle>
      <Note>
        {vm.inGroup ? t("timedLights.group.size", { n: vm.groupSize }) : t("timedLights.group.none")}
      </Note>
      <ButtonRow>
        <Tooltip content={t("timedLights.group.add.tooltip")}>
          <GroupBtn $active={vm.groupMode} onClick={() => cmdTlSetGroupMode(!vm.groupMode)}>
            {t("timedLights.group.add")}
          </GroupBtn>
        </Tooltip>
        {vm.inGroup && (
          <Tooltip content={t("timedLights.group.leave.tooltip")}>
            <GroupBtn onClick={() => cmdTlLeaveGroup()}>{t("timedLights.group.leave")}</GroupBtn>
          </Tooltip>
        )}
      </ButtonRow>

      <SectionTitle>{t("timedLights.program")}</SectionTitle>
      <ButtonRow>
        <Tooltip content={t("timedLights.copy.tooltip")}>
          <GroupBtn onClick={() => cmdTlCopy()}>{t("timedLights.copy")}</GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.paste.tooltip")}>
          <GroupBtn $disabled={!vm.canPaste} onClick={() => vm.canPaste && cmdTlPaste()}>
            {t("timedLights.paste")}
          </GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.rotate.tooltip")}>
          <GroupBtn onClick={() => cmdTlRotate(-1)}>⟲</GroupBtn>
        </Tooltip>
        <Tooltip content={t("timedLights.rotate.tooltip")}>
          <GroupBtn onClick={() => cmdTlRotate(1)}>⟳</GroupBtn>
        </Tooltip>
        {/* The two presses are counted in C# (TimedTrafficLightToolSystem.RemoveProgram), so
            the reset key and this button share them. */}
        <Tooltip content={t(vm.removeArmed ? "timedLights.remove.confirm" : "timedLights.remove.tooltip")}>
          <GroupBtn $armed={vm.removeArmed} onClick={() => cmdTlRemove()}>
            {t("timedLights.remove")}
          </GroupBtn>
        </Tooltip>
      </ButtonRow>
      {vm.removeArmed && <ConfirmLine>{t("timedLights.remove.confirmLine")}</ConfirmLine>}
      {!vm.inGroup && (
        <>
          <Note>{t("timedLights.preset.replace")}</Note>
          <Presets vm={vm} t={t} />
        </>
      )}
    </>
  );
};

// The Timed Traffic Lights window: shown while that tool is active, whether or not the
// tool box is open. What it shows lives in C# (TimedTrafficLightToolSystem and the
// junction's program); every button is a trigger.
export const TrafficLightsPanel = () => {
  const t = useT();
  const vm = useTimedLights();
  const { ref, style, startDrag } = useWindowPlace(useTimedLightsLayout(), DEFAULT_POS, cmdSetTimedLightsLayout);

  if (!vm.active) return null;

  let body;
  if (!vm.selected) {
    body = <Note>{t("timedLights.select")}</Note>;
  } else if (vm.state === "manual") {
    body = (
      <>
        <Note>{t("timedLights.manual")}</Note>
        <ButtonRow>
          <GroupBtn onClick={() => cmdTlConvert()}>{t("timedLights.convert")}</GroupBtn>
        </ButtonRow>
      </>
    );
  } else if (vm.state === "none") {
    body = (
      <>
        <Note>{t("timedLights.none")}</Note>
        <Presets vm={vm} t={t} />
        {vm.hasClipboard && (
          <ButtonRow>
            <Tooltip content={t("timedLights.paste.tooltip")}>
              <GroupBtn $disabled={!vm.canPaste} onClick={() => vm.canPaste && cmdTlPaste()}>
                {t("timedLights.paste")}
              </GroupBtn>
            </Tooltip>
          </ButtonRow>
        )}
      </>
    );
  } else {
    body = <Program vm={vm} t={t} />;
  }

  return (
    <Window ref={ref} style={style} title={t("timedLights.title")} onDrag={startDrag}>
      <WindowBody width={420} maxHeight="620rem">
        {vm.selected && vm.trains && <Note>{t("timedLights.trains")}</Note>}
        {vm.selected && vm.trainsUnlit && <Note>{t("timedLights.trainsUnlit")}</Note>}
        {body}
        <ToolMessage tool={TIMED_TRAFFIC_LIGHTS_TOOL_KEY} />
      </WindowBody>
    </Window>
  );
};
