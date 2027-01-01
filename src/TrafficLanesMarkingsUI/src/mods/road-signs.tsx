import { useState, type ChangeEvent, type KeyboardEvent as ReactKeyboardEvent } from "react";
import {
  useRoadSign,
  cmdResetRoadSign,
  cmdSetRoadSignHidden,
  cmdSetRoadSignText,
  SIGN_ADVANCE,
  SIGN_EXIT,
  SIGN_GUIDE,
  SIGN_NONE,
  SIGN_STREET,
  SIGN_TEXT_MAX,
  type RoadSignTextVM,
} from "../hooks/useRoadSigns";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { ControlRow, FieldLabel, GroupBtn, TextField, WideLabel } from "../components/controls";

const KIND_NAMES: Record<number, StringKey> = {
  [SIGN_GUIDE]: "roadDressing.signs.kind.guide",
  [SIGN_ADVANCE]: "roadDressing.signs.kind.advance",
  [SIGN_EXIT]: "roadDressing.signs.kind.exit",
  [SIGN_STREET]: "roadDressing.signs.kind.street",
};

// One text of the sign, committed on Enter or when the field is left.
const SignText = ({ line }: { line: RoadSignTextVM }) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  const finish = () => {
    if (draft !== null && draft.trim() !== line.text) cmdSetRoadSignText(line.part, draft.trim());
    setDraft(null);
  };
  return (
    <ControlRow>
      <Tooltip content={t("roadDressing.signs.text.tooltip")}>
        <FieldLabel>{t("roadDressing.signs.text")}</FieldLabel>
      </Tooltip>
      <TextField
        type="text"
        value={draft ?? line.text}
        placeholder={line.automatic}
        onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value.slice(0, SIGN_TEXT_MAX))}
        onBlur={finish}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") finish();
        }}
      />
    </ControlRow>
  );
};

// The signs page of the Road Dressing window: the texts of the selected sign, and whether it is
// hidden. Each change is made at once.
export const SignOptions = () => {
  const t = useT();
  const sign = useRoadSign();
  if (sign.kind === SIGN_NONE) {
    return (
      <ControlRow>
        <WideLabel>{t(sign.on ? "roadDressing.signs.pick" : "roadDressing.signs.off")}</WideLabel>
      </ControlRow>
    );
  }
  const kind = KIND_NAMES[sign.kind];
  return (
    <>
      {kind && (
        <ControlRow>
          <WideLabel>{t(kind)}</WideLabel>
        </ControlRow>
      )}
      {sign.texts.map((line) => (
        // The name is part of the key: another sign has another field.
        <SignText key={`${line.part}:${line.automatic}`} line={line} />
      ))}
      <ControlRow>
        <Tooltip content={t("roadDressing.signs.hide.tooltip")}>
          <GroupBtn $active={sign.hidden} onClick={() => cmdSetRoadSignHidden(!sign.hidden)}>
            {t("roadDressing.signs.hide")}
          </GroupBtn>
        </Tooltip>
        {sign.edited && (
          <Tooltip content={t("roadDressing.signs.restore.tooltip")}>
            <GroupBtn onClick={cmdResetRoadSign}>{t("roadDressing.signs.restore")}</GroupBtn>
          </Tooltip>
        )}
      </ControlRow>
    </>
  );
};
