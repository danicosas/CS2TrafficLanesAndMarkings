import { ChangeEvent, KeyboardEvent as ReactKeyboardEvent, useState } from "react";
import {
  cmdTlSetStepChange,
  cmdTlSetStepSensitivity,
  TimedStepVM,
  CHANGE_MORE_WAITING,
  CHANGE_NO_FLOW,
  CHANGE_FIRST_WAIT,
  CHANGE_FIRST_FLOW,
  CHANGE_NO_WAIT,
  MIN_SENSITIVITY,
  MAX_SENSITIVITY,
} from "../hooks/useTrafficLights";
import { Dropdown } from "../components/Dropdown";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n/strings";
import { ButtonRow, IconBtn, Note } from "../components/controls";
import { StepLabel, StepOptions, StepTime } from "./traffic-lights-panel.styles";

// What ends a step between its minimum and its maximum, in the order the list shows them.
const CHANGES: { value: number; text: StringKey }[] = [
  { value: CHANGE_MORE_WAITING, text: "timedLights.change.moreWaiting" },
  { value: CHANGE_NO_FLOW, text: "timedLights.change.noFlow" },
  { value: CHANGE_FIRST_WAIT, text: "timedLights.change.firstWait" },
  { value: CHANGE_FIRST_FLOW, text: "timedLights.change.firstFlow" },
  { value: CHANGE_NO_WAIT, text: "timedLights.change.noWait" },
];

export const changeText = (change: number): StringKey =>
  (CHANGES.find((c) => c.value === change) ?? CHANGES[0]).text;

const sensitivityText = (value: number): StringKey =>
  value < 0.1 ? "timedLights.sensitivity.extremelyLong"
  : value < 0.5 ? "timedLights.sensitivity.veryLong"
  : value < 0.75 ? "timedLights.sensitivity.long"
  : value < 1.25 ? "timedLights.sensitivity.medium"
  : value < 1.5 ? "timedLights.sensitivity.short"
  : value < 2.5 ? "timedLights.sensitivity.veryShort"
  : "timedLights.sensitivity.extremelyShort";

// Finer steps for smaller numbers, as C# rounds them (StepChange.SnapSensitivity).
const decimalsOf = (value: number) => (value < 0.01 ? 3 : value < 0.1 ? 2 : 1);
const stepDown = (value: number) => (value <= 0.01 ? 0.001 : value <= 0.1 ? 0.01 : 0.1);
const stepUp = (value: number) => (value < 0.01 ? 0.001 : value < 0.1 ? 0.01 : 0.1);

const Sensitivity = ({ value, onCommit }: { value: number; onCommit: (v: number) => void }) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  // A float from C#: 0.1 arrives as 0.10000000149.
  const current = Number(value.toFixed(3));
  const send = (v: number) => onCommit(Math.max(MIN_SENSITIVITY, Math.min(MAX_SENSITIVITY, v)));
  const commit = () => {
    if (draft === null) return;
    const parsed = parseFloat(draft.replace(",", "."));
    setDraft(null);
    if (!isNaN(parsed) && parsed !== current) send(parsed);
  };
  return (
    <ButtonRow>
      <Tooltip content={t("timedLights.sensitivity.tooltip")}>
        <StepLabel>{t("timedLights.sensitivity")}</StepLabel>
      </Tooltip>
      <IconBtn onClick={() => send(current - stepDown(current))}>−</IconBtn>
      <StepTime
        type="text"
        value={draft ?? current.toFixed(decimalsOf(current))}
        onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value.replace(/[^0-9.,]/g, "").slice(0, 5))}
        onBlur={commit}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") commit();
        }}
      />
      <IconBtn onClick={() => send(current + stepUp(current))}>+</IconBtn>
      <StepLabel>{t(sensitivityText(current))}</StepLabel>
    </ButtonRow>
  );
};

// Under the row of the step being edited: when it ends early, and how eagerly.
export const StepChange = ({ step, index }: { step: TimedStepVM; index: number }) => {
  const t = useT();
  return (
    <StepOptions>
      <Note>{t("timedLights.change")}</Note>
      <Dropdown<number>
        value={step.change}
        options={CHANGES.map((c) => ({ value: c.value, label: t(c.text) }))}
        onChange={(change) => cmdTlSetStepChange(index, change)}
      />
      {step.change === CHANGE_MORE_WAITING && (
        <Sensitivity value={step.sensitivity} onCommit={(v) => cmdTlSetStepSensitivity(index, v)} />
      )}
      {step.max <= step.min && <Note>{t("timedLights.change.fixed")}</Note>}
    </StepOptions>
  );
};
