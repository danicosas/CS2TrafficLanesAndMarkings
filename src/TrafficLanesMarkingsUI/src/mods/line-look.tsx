// Colour, width and the settings of its style for one line: of the next lines, a drawn line or
// one of the game's lines along a road. Mounted by tlm-panel.tsx.
import { ChangeEvent, KeyboardEvent as ReactKeyboardEvent, useState } from "react";
import { formatLook, LineLook, lookColour, parseLook, useStyleSettings } from "../hooks/useLineLooks";
import { ChevronRight, Cycle } from "../components/icons";
import { NumberField } from "../components/NumberField";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { styled } from "../styles/styled";
import { textSize } from "../styles/mixins";
import { tokens as T } from "../styles/tokens";
import {
  Btn,
  Chevron,
  FieldLabel,
  FieldRow,
  FoldoutHeader,
  IconBtn,
  ModeBtn,
  ModeRow,
  NumberInput,
  NumberRow,
  WideLabel,
} from "../components/controls";

// The settings by their word in a look text (C# LineLooks.kWords), in the order they are shown,
// with C#'s limits (kLimits). A line shows those its styles have.
type Setting =
  | { word: string; kind: "colour" }
  | { word: string; kind: "metres" | "degrees" | "percent"; min: number; max: number; step: number; bigStep: number }
  | { word: string; kind: "choice"; options: number };

const UNITS = { metres: "unit.metres", degrees: "unit.degrees", percent: "unit.percent" } as const;

const SETTINGS: Setting[] = [
  { word: "colour", kind: "colour" },
  { word: "colour2", kind: "colour" },
  { word: "width", kind: "metres", min: 0.05, max: 10, step: 0.01, bigStep: 0.1 },
  { word: "height", kind: "metres", min: 0, max: 1, step: 0.05, bigStep: 0.1 },
  { word: "dash", kind: "metres", min: 0.1, max: 30, step: 0.1, bigStep: 1 },
  { word: "dash2", kind: "metres", min: 0.1, max: 30, step: 0.1, bigStep: 1 },
  { word: "gap", kind: "metres", min: 0.1, max: 30, step: 0.1, bigStep: 1 },
  { word: "spacing", kind: "metres", min: 0.1, max: 10, step: 0.05, bigStep: 0.5 },
  { word: "tooth", kind: "metres", min: 0.3, max: 10, step: 0.1, bigStep: 0.5 },
  { word: "toothheight", kind: "metres", min: 0.3, max: 10, step: 0.1, bigStep: 0.5 },
  { word: "toothgap", kind: "metres", min: 0.1, max: 30, step: 0.1, bigStep: 1 },
  { word: "toothangle", kind: "degrees", min: -60, max: 60, step: 1, bigStep: 10 },
  { word: "step", kind: "metres", min: 0.3, max: 30, step: 0.1, bigStep: 1 },
  { word: "reach", kind: "metres", min: 0.1, max: 10, step: 0.1, bigStep: 0.5 },
  { word: "align", kind: "choice", options: 3 },
  { word: "right", kind: "choice", options: 2 },
  { word: "outside", kind: "choice", options: 2 },
  { word: "solidmid", kind: "choice", options: 2 },
  { word: "swap", kind: "choice", options: 2 },
  { word: "texture", kind: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "cracks", kind: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "cracksize", kind: "percent", min: 10, max: 1000, step: 10, bigStep: 100 },
  { word: "voids", kind: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "voidsize", kind: "percent", min: 10, max: 1000, step: 10, bigStep: 100 },
];

// The paint of the lines and fills: white, yellow, blue, bus lane red, bike lane green, and the
// first game's grey.
const PALETTE = ["B8B8B7", "BBA164", "38648A", "74524F", "3E5B48", "888888"];

// The last colours typed or picked, newest first, until the game closes; the palette not among
// them. Shared by all lines.
const RECENT_MAX = 10;
let recentColours: string[] = [];

const rememberColour = (colour: string) => {
  if (PALETTE.includes(colour)) return;
  recentColours = [colour, ...recentColours.filter((c) => c !== colour)].slice(0, RECENT_MAX);
};

const SwatchRow = styled.div`
  display: flex;
  flex-wrap: wrap;
  margin: 0 0 ${T.space1};
`;

const Swatch = styled.button`
  width: 20rem;
  height: 20rem;
  flex-shrink: 0;
  margin: 0 ${T.space1} ${T.space1} 0;
  padding: 0;
  border: 1rem solid ${T.colorBorderMid};
  border-radius: ${T.radiusSm};
  cursor: pointer;
  pointer-events: auto;

  &:hover {
    border-color: ${T.colorBorderStrong};
  }
`;

const HexInput = styled(NumberInput)`
  width: ${textSize(80)};
`;

// `own` is the colour without a choice of the player's: the style's, or for the second colour the
// first one. `opaque`: nothing of the line can be see-through, so two more digits mean nothing.
export const ColourField = ({
  word,
  value,
  own,
  opaque,
  onPick,
  onReset,
}: {
  word: string;
  value: string | undefined;
  own: string;
  opaque: boolean;
  onPick: (colour: string) => void;
  onReset: () => void;
}) => {
  const t = useT();
  const [draft, setDraft] = useState<string | null>(null);
  const digits = opaque ? 6 : 8;
  const shown = (value ?? own).slice(0, digits);

  const pick = (colour: string) => {
    setDraft(null);
    rememberColour(colour);
    onPick(colour);
  };
  // Anything but six or, for paint, eight digits is no colour, and the field goes back.
  const commit = () => {
    if (draft === null) return;
    if ((draft.length === 6 || draft.length === digits) && draft !== shown) pick(draft);
    else setDraft(null);
  };

  return (
    <>
      <NumberRow>
        <Tooltip content={t(`look.${word}.tooltip` as StringKey)}>
          <WideLabel>{t(`look.${word}` as StringKey)}</WideLabel>
        </Tooltip>
        <Tooltip content={t(opaque ? "look.hex.solid.tooltip" : "look.hex.tooltip")}>
          <HexInput
            type="text"
            value={draft ?? shown}
            onChange={(e: ChangeEvent<HTMLInputElement>) =>
              setDraft(e.target.value.toUpperCase().replace(/[^0-9A-F]/g, "").slice(0, digits))
            }
            onBlur={commit}
            onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
              if (e.key === "Enter") commit();
            }}
          />
        </Tooltip>
        {value !== undefined && (
          <Tooltip content={t(word === "colour2" ? "look.colour2.reset" : "look.reset.one")}>
            <IconBtn onClick={onReset}>
              <Cycle size={12} />
            </IconBtn>
          </Tooltip>
        )}
      </NumberRow>
      <SwatchRow>
        {[...PALETTE, ...recentColours].map((colour) => (
          <Swatch key={colour} style={{ backgroundColor: lookColour(colour) }} onClick={() => pick(colour)} />
        ))}
      </SwatchRow>
    </>
  );
};

// `styles`: the line's style, and for a drawn line those of its parts too, which can have their own.
// A value the player did not change is shown as the first of them that has the setting draws it.
export const LineLookEditor = ({ styles, look, onChange }: { styles: number[]; look: string; onChange: (look: string) => void }) => {
  const t = useT();
  const [open, setOpen] = useState(false);
  const ownOfEach = useStyleSettings(styles);
  const own: LineLook = Object.assign({}, ...ownOfEach.slice().reverse());
  // Only the raised strip has a height, and only it is no paint.
  const opaque = ownOfEach.every((settings) => settings.height !== undefined);
  const values = parseLook(look);
  const changed = SETTINGS.some(({ word }) => own[word] !== undefined && values[word] !== undefined);

  const set = (word: string, value: string) => onChange(formatLook({ ...values, [word]: value }));
  const clear = (word: string) => {
    const rest: LineLook = { ...values };
    delete rest[word];
    onChange(formatLook(rest));
  };

  const field = (setting: Setting) => {
    const { word } = setting;
    if (own[word] === undefined) return null;
    if (setting.kind === "colour") {
      return (
        <ColourField
          key={word}
          word={word}
          value={values[word]}
          own={word === "colour2" ? values.colour ?? own.colour : own[word]}
          opaque={opaque}
          onPick={(colour) => set(word, colour)}
          onReset={() => clear(word)}
        />
      );
    }
    if (setting.kind === "choice") {
      const value = values[word] ?? own[word];
      return (
        <FieldRow key={word}>
          <Tooltip content={t(`look.${word}.tooltip` as StringKey)}>
            <FieldLabel>{t(`look.${word}` as StringKey)}</FieldLabel>
          </Tooltip>
          <ModeRow style={{ margin: 0 }}>
            {Array.from({ length: setting.options }, (_, i) => (
              <ModeBtn key={i} $active={value === String(i)} onClick={() => set(word, String(i))}>
                {t(`look.${word}.${i}` as StringKey)}
              </ModeBtn>
            ))}
          </ModeRow>
        </FieldRow>
      );
    }
    const decimals = setting.kind === "metres" ? 2 : 0;
    return (
      <NumberField
        key={word}
        label={t(`look.${word}` as StringKey)}
        tooltip={t(`look.${word}.tooltip` as StringKey)}
        unit={t(UNITS[setting.kind])}
        value={parseFloat(values[word] ?? own[word])}
        decimals={decimals}
        step={setting.step}
        bigStep={setting.bigStep}
        min={setting.min}
        max={setting.max}
        resetTo={parseFloat(own[word])}
        resetTooltip={t("look.reset.one")}
        onCommit={(v) => set(word, String(v))}
      />
    );
  };

  return (
    <>
      <Tooltip content={t("look.title.tooltip")}>
        <FoldoutHeader onClick={() => setOpen(!open)}>
          <Chevron $open={open}>
            <ChevronRight size={10} />
          </Chevron>
          <span>{changed ? `${t("look.title")} · ${t("look.changed")}` : t("look.title")}</span>
        </FoldoutHeader>
      </Tooltip>
      {open && SETTINGS.map(field)}
      {open && changed && (
        <Btn $full onClick={() => onChange("")}>
          <Cycle size={12} />
          <span>{t("look.reset")}</span>
        </Btn>
      )}
    </>
  );
};
