// Which object a line of props, trees, decals or a network has, and how its objects stand: for the
// next lines or a drawn line. Part of the line's look, like the settings in line-look.tsx. Mounted
// by tlm-panel.tsx.
import { useEffect, useState } from "react";
import { formatLook, LineLook, parseLook, useStyleSettings } from "../hooks/useLineLooks";
import { cmdLoadLineObjects, isObjectStyle, LineObjectVM, STYLE_DECALS, STYLE_NETWORK, useLineObjects } from "../hooks/useLineObjects";
import { ChevronRight, Cycle } from "../components/icons";
import { NumberField } from "../components/NumberField";
import { RoadTypePicker } from "../components/RoadTypePicker";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { ColourField, LineLookEditor } from "./line-look";
import { Btn, Chevron, FieldLabel, FieldRow, FoldoutHeader, ModeBtn, ModeRow } from "../components/controls";
import { PanelHint } from "./panel.styles";

// The row of the list that stands for no object; no RoadTypeVM.id is negative.
const NO_OBJECT = -1;
// Rows of the list that are drawn at once: there can be thousands.
const LIST_LIMIT = 150;

const SAME = "same";
const COLOUR_OF_MODEL = 0;
const COLOUR_OWN = -1;

type Unit = "metres" | "degrees" | "percent" | "count" | "times";

const UNITS: Record<Unit, StringKey | null> = {
  metres: "unit.metres",
  degrees: "unit.degrees",
  percent: "unit.percent",
  count: null,
  times: null,
};

// The settings that are one number, by their word in a look text (C# LineLooks.kWords), with C#'s
// limits (kLimits).
interface NumberSetting {
  word: string;
  unit: Unit;
  min: number;
  max: number;
  step: number;
  bigStep: number;
}

const GAPS: NumberSetting[] = [
  { word: "startgap", unit: "metres", min: 0, max: 300, step: 0.1, bigStep: 1 },
  { word: "endgap", unit: "metres", min: 0, max: 300, step: 0.1, bigStep: 1 },
];
const EVERY: NumberSetting = { word: "every", unit: "metres", min: 0.1, max: 300, step: 0.1, bigStep: 1 };
const CHANCE: NumberSetting = { word: "chance", unit: "percent", min: 0, max: 100, step: 1, bigStep: 10 };
const COUNTS: NumberSetting[] = [
  { word: "least", unit: "count", min: 0, max: 1000, step: 1, bigStep: 10 },
  { word: "most", unit: "count", min: 0, max: 1000, step: 1, bigStep: 10 },
];
const NETWORK: NumberSetting[] = [
  { word: "netwidth", unit: "percent", min: 1, max: 1000, step: 10, bigStep: 50 },
  { word: "repeat", unit: "metres", min: 1, max: 100, step: 1, bigStep: 10 },
];

// A range: from, to (word + "to") and, where values can be picked by chance, the order
// (word + "order").
const SHIFT: NumberSetting = { word: "shift", unit: "metres", min: -100, max: 100, step: 0.1, bigStep: 1 };
const RAISE: NumberSetting = { word: "raise", unit: "metres", min: -100, max: 100, step: 0.1, bigStep: 1 };
const TURN: NumberSetting = { word: "turn", unit: "degrees", min: -360, max: 360, step: 1, bigStep: 15 };
const LEAN: NumberSetting = { word: "lean", unit: "degrees", min: -90, max: 90, step: 1, bigStep: 10 };
const PITCH: NumberSetting = { word: "pitch", unit: "degrees", min: -90, max: 90, step: 1, bigStep: 10 };
const SIZE: NumberSetting = { word: "size", unit: "percent", min: 1, max: 500, step: 1, bigStep: 10 };

// The size of a decal: its word, and where its own size is in the list.
const DECAL_SIZES: { setting: NumberSetting; own: (object: LineObjectVM) => number }[] = [
  { setting: { word: "decalwidth", unit: "metres", min: 0.1, max: 100, step: 0.1, bigStep: 1 }, own: (object) => object.width },
  { setting: { word: "decallength", unit: "metres", min: 0.1, max: 100, step: 0.1, bigStep: 1 }, own: (object) => object.length },
  { setting: { word: "decalheight", unit: "metres", min: 0.1, max: 100, step: 0.1, bigStep: 1 }, own: (object) => object.height },
];

// How often a decal shows its picture.
const TILES: NumberSetting[] = [
  { word: "tilesacross", unit: "times", min: 0.1, max: 20, step: 1, bigStep: 5 },
  { word: "tilesalong", unit: "times", min: 0.1, max: 20, step: 1, bigStep: 5 },
];

// The wear of a decal: the settings of paint (line-look.tsx), with their texts.
const WEAR: NumberSetting[] = [
  { word: "texture", unit: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "cracks", unit: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "cracksize", unit: "percent", min: 10, max: 1000, step: 10, bigStep: 100 },
  { word: "voids", unit: "percent", min: 0, max: 100, step: 10, bigStep: 50 },
  { word: "voidsize", unit: "percent", min: 10, max: 1000, step: 10, bigStep: 100 },
];

const MODE_ROW_STYLE = { margin: 0 };

const LineObjectEditor = ({ style, look, onChange }: { style: number; look: string; onChange: (look: string) => void }) => {
  const t = useT();
  const [open, setOpen] = useState(false);
  const { loaded, objects, isInstalled } = useLineObjects(style);
  const [own] = useStyleSettings([style]);
  useEffect(cmdLoadLineObjects, []);

  const values = parseLook(look);
  const object = objects.find((o) => o.key === values.model);
  // An object of another kind, from before the line got this style, is none for this one.
  const missing = loaded && values.model !== undefined && !object && !isInstalled(values.model);
  const missingName = missing ? decodeURIComponent(values.model.slice(values.model.indexOf("/") + 1)) : "";

  const change = (changes: Record<string, string | null>) => {
    const next: LineLook = { ...values };
    for (const word of Object.keys(changes)) {
      const value = changes[word];
      if (value === null) delete next[word];
      else next[word] = value;
    }
    onChange(formatLook(next));
  };
  const valueOf = (word: string): string => values[word] ?? own[word] ?? "0";
  const has = (word: string): boolean => own[word] !== undefined;

  const number = (setting: NumberSetting, value: number, resetTo: number, commit: (v: number) => void, label: StringKey, tooltip: StringKey) => {
    const unit = UNITS[setting.unit];
    return (
      <NumberField
        key={`${setting.word}-${label}`}
        label={t(label)}
        tooltip={t(tooltip)}
        unit={unit ? t(unit) : ""}
        value={value}
        decimals={setting.unit === "metres" || setting.unit === "times" ? 2 : 0}
        step={setting.step}
        bigStep={setting.bigStep}
        min={setting.min}
        max={setting.max}
        resetTo={resetTo}
        resetTooltip={t("object.reset.one")}
        onCommit={commit}
      />
    );
  };

  const plain = (setting: NumberSetting, texts: "object" | "look" = "object") =>
    has(setting.word) &&
    number(
      setting,
      parseFloat(valueOf(setting.word)),
      parseFloat(own[setting.word]),
      (v) => change({ [setting.word]: String(v) }),
      `${texts}.${setting.word}` as StringKey,
      `${texts}.${setting.word}.tooltip` as StringKey,
    );

  const choice = (word: string, options: string[], value: string, pick: (value: string) => void) => (
    <FieldRow key={word}>
      <Tooltip content={t(`object.${word}.tooltip` as StringKey)}>
        <FieldLabel>{t(`object.${word}` as StringKey)}</FieldLabel>
      </Tooltip>
      <ModeRow style={MODE_ROW_STYLE}>
        {options.map((option) => (
          <ModeBtn key={option} $active={value === option} onClick={() => pick(option)}>
            {t(`object.${word}.${option}` as StringKey)}
          </ModeBtn>
        ))}
      </ModeRow>
    </FieldRow>
  );
  const plainChoice = (word: string, options: string[]) =>
    has(word) && choice(word, options, valueOf(word), (value) => change({ [word]: value }));

  const range = (setting: NumberSetting) => {
    const { word } = setting;
    if (!has(word)) return null;
    const from = parseFloat(valueOf(word));
    const toText = valueOf(`${word}to`);
    const to = toText === SAME ? from : parseFloat(toText);
    const ordered = has(`${word}order`);
    return (
      <div key={word}>
        {number(setting, from, parseFloat(own[word]), (v) => change({ [word]: String(v) }), `object.${word}` as StringKey, `object.${word}.tooltip` as StringKey)}
        {number(
          setting,
          to,
          from,
          (v) => change({ [`${word}to`]: v === from ? null : String(v) }),
          ordered ? "object.to" : "object.atEnd",
          ordered ? "object.to.tooltip" : "object.atEnd.tooltip",
        )}
        {ordered && to !== from &&
          choice("order", ["0", "1"], valueOf(`${word}order`), (value) => change({ [`${word}order`]: value }))}
      </div>
    );
  };

  const distance = () => {
    if (!has("every")) return null;
    const every = parseFloat(valueOf("every"));
    return (
      <div key="every">
        {choice("everymode", ["fixed", "length"], every > 0 ? "fixed" : "length", (value) => change({ every: value === "length" ? "0" : null }))}
        {every > 0 && number(EVERY, every, parseFloat(own.every), (v) => change({ every: String(v) }), "object.every", "object.every.tooltip")}
      </div>
    );
  };

  const colour = (picked: LineObjectVM) => {
    const several = style !== STYLE_NETWORK && picked.colours > 1;
    if (!has("paint") || (!several && !picked.ownColour)) return null;
    const paint = parseFloat(valueOf("paint"));
    const mode = paint === COLOUR_OWN ? "own" : paint > COLOUR_OF_MODEL && several ? "one" : "model";
    const options = ["model", ...(several ? ["one"] : []), ...(picked.ownColour ? ["own"] : [])];
    return (
      <div key="paint">
        {choice("paint", options, mode, (value) => change({ paint: value === "own" ? String(COLOUR_OWN) : value === "one" ? "1" : null }))}
        {mode === "one" &&
          number(
            { word: "paint", unit: "count", min: 1, max: picked.colours, step: 1, bigStep: 5 },
            Math.min(paint, picked.colours),
            1,
            (v) => change({ paint: String(v) }),
            "object.paintnumber",
            "object.paintnumber.tooltip",
          )}
        {mode === "own" && (
          <ColourField
            word="objectcolour"
            value={values.colour}
            own={own.colour}
            opaque
            onPick={(value) => change({ colour: value })}
            onReset={() => change({ colour: null })}
          />
        )}
      </div>
    );
  };

  const spread = parseFloat(valueOf("spread"));
  const changed = Object.keys(values).some((word) => word !== "model" && has(word));

  return (
    <>
      <FieldRow>
        <Tooltip content={t(`object.model.tooltip.${style}` as StringKey)}>
          <FieldLabel>{t(`object.model.${style}` as StringKey)}</FieldLabel>
        </Tooltip>
      </FieldRow>
      <RoadTypePicker
        roads={objects}
        value={object ? object.id : NO_OBJECT}
        noneLabel={missing ? t("object.missing", { name: missingName }) : t("object.choose")}
        noneId={NO_OBJECT}
        searchPlaceholder={t("object.search")}
        nothingFound={t("object.searchNone")}
        limit={LIST_LIMIT}
        limitLabel={t("object.searchMore")}
        onChange={(id) => change({ model: objects.find((o) => o.id === id)?.key ?? null })}
      />
      {missing && <PanelHint>{t("object.missing.hint", { name: missingName })}</PanelHint>}
      {loaded && !missing && !object && <PanelHint>{t("object.choose.hint")}</PanelHint>}
      {object && (
        <>
          <Tooltip content={t("object.settings.tooltip")}>
            <FoldoutHeader onClick={() => setOpen(!open)}>
              <Chevron $open={open}>
                <ChevronRight size={10} />
              </Chevron>
              <span>{changed ? `${t("object.settings")} · ${t("look.changed")}` : t("object.settings")}</span>
            </FoldoutHeader>
          </Tooltip>
          {open && (
            <>
              {distance()}
              {plainChoice("spread", ["0", "1", "2", "3"])}
              {(spread === 1 || spread === 3) && plainChoice("ends", ["0", "1", "2"])}
              {range(SHIFT)}
              {GAPS.map((setting) => plain(setting))}
              {range(TURN)}
              {has("turn") && (
                <Tooltip content={t("object.anyTurn.tooltip")}>
                  <Btn $full onClick={() => change({ turn: "-180", turnto: "180", turnorder: null })}>
                    <span>{t("object.anyTurn")}</span>
                  </Btn>
                </Tooltip>
              )}
              {plainChoice("follow", ["1", "0"])}
              {range(RAISE)}
              {range(SIZE)}
              {style === STYLE_DECALS &&
                DECAL_SIZES.map(({ setting, own: ownSize }) => {
                  const size = Number(ownSize(object).toFixed(2));
                  const set = parseFloat(valueOf(setting.word));
                  return number(
                    setting,
                    set > 0 ? set : size,
                    size,
                    (v) => change({ [setting.word]: v === size ? null : String(v) }),
                    `object.${setting.word}` as StringKey,
                    `object.${setting.word}.tooltip` as StringKey,
                  );
                })}
              {TILES.map((setting) => plain(setting))}
              {range(LEAN)}
              {plainChoice("pitchline", ["0", "1"])}
              {valueOf("pitchline") === "0" && range(PITCH)}
              {NETWORK.map((setting) => plain(setting))}
              {plainChoice("flip", ["0", "1"])}
              {plain(CHANCE)}
              {COUNTS.map((setting) => plain(setting))}
              {colour(object)}
              {WEAR.map((setting) => plain(setting, "look"))}
              {changed && (
                <Btn $full onClick={() => onChange(formatLook({ model: object.key }))}>
                  <Cycle size={12} />
                  <span>{t("object.reset")}</span>
                </Btn>
              )}
            </>
          )}
        </>
      )}
    </>
  );
};

// The words of a look that are not about paint: everything a line of objects has of its own.
const objectsOf = (look: string, paint: LineLook): LineLook => {
  const values = parseLook(look);
  const kept: LineLook = {};
  for (const word of Object.keys(values)) if (paint[word] === undefined) kept[word] = values[word];
  return kept;
};

// The settings of a line: those of its paint and those of its objects. `styles`: the line's style,
// and for a drawn line those of its parts too, so it can have both.
export const LineSettings = ({ styles, look, onChange }: { styles: number[]; look: string; onChange: (look: string) => void }) => {
  const painted = styles.filter((style) => !isObjectStyle(style));
  const withObjects = Array.from(new Set(styles.filter(isObjectStyle)));
  // For a line without paint the settings of plain paint, which are then not shown.
  const ownOfPaint = useStyleSettings(painted.length > 0 ? painted : [0]);
  const paint: LineLook = Object.assign({}, ...ownOfPaint);
  return (
    <>
      {painted.length > 0 && (
        <LineLookEditor
          styles={painted}
          look={look}
          // Its reset empties the whole look.
          onChange={(next) => onChange(next === "" && withObjects.length > 0 ? formatLook(objectsOf(look, paint)) : next)}
        />
      )}
      {withObjects.map((style) => (
        <LineObjectEditor key={style} style={style} look={look} onChange={onChange} />
      ))}
    </>
  );
};
