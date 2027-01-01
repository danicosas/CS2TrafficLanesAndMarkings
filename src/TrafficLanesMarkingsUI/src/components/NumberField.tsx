import { ChangeEvent, KeyboardEvent as ReactKeyboardEvent, MouseEvent as ReactMouseEvent, useState } from "react";
import { Cycle } from "./icons";
import { Tooltip } from "./Tooltip";
import { useT } from "../i18n";
import { IconBtn, NumberInput, NumberRow, SmallLabel, WideLabel } from "./controls";

// A number with −/+ steppers and a text field, committed on Enter or blur and clamped; the
// pattern of the marking panel's curvature field, for any unit. Shift+click steps by bigStep.
export const NumberField = ({
  label,
  tooltip,
  unit,
  value,
  decimals,
  step,
  bigStep,
  min,
  max,
  resetTo,
  resetTooltip,
  onCommit,
}: {
  label: string;
  tooltip: string;
  unit: string;
  value: number;
  decimals: number;
  step: number;
  bigStep: number;
  min: number;
  max: number;
  resetTo?: number;
  resetTooltip?: string;
  onCommit: (value: number) => void;
}) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  const clamp = (v: number) => Math.max(min, Math.min(max, v));
  const round = (v: number) => Number(v.toFixed(decimals));

  const commit = () => {
    if (draft === null) return;
    const v = parseFloat(draft.replace(",", "."));
    if (!isNaN(v)) onCommit(round(clamp(v)));
    setDraft(null);
  };

  const stepBy = (dir: 1 | -1, e: ReactMouseEvent<HTMLButtonElement>) => {
    const parsed = draft !== null ? parseFloat(draft.replace(",", ".")) : NaN;
    const base = !isNaN(parsed) ? parsed : value;
    setDraft(null);
    onCommit(round(clamp(base + dir * (e.shiftKey ? bigStep : step))));
  };

  return (
    <NumberRow>
      <Tooltip content={tooltip}>
        <WideLabel>{label}</WideLabel>
      </Tooltip>
      <Tooltip content={t("number.step")}>
        <IconBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => stepBy(-1, e)}>−</IconBtn>
      </Tooltip>
      <NumberInput
        type="text"
        value={draft ?? value.toFixed(decimals)}
        onChange={(e: ChangeEvent<HTMLInputElement>) =>
          setDraft(e.target.value.replace(/[^0-9.,-]/g, "").slice(0, 6))
        }
        onBlur={commit}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") commit();
        }}
      />
      <Tooltip content={t("number.step")}>
        <IconBtn onClick={(e: ReactMouseEvent<HTMLButtonElement>) => stepBy(1, e)}>+</IconBtn>
      </Tooltip>
      <SmallLabel>{unit}</SmallLabel>
      {resetTo !== undefined && value !== resetTo && (
        <Tooltip content={resetTooltip ?? ""}>
          <IconBtn onClick={() => onCommit(resetTo)}>
            <Cycle size={12} />
          </IconBtn>
        </Tooltip>
      )}
    </NumberRow>
  );
};
