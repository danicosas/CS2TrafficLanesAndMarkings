import { AreaVM, cmdApplyFillTemplate } from "../hooks/useToolState";
import {
  ISLAND_SURFACES,
  cmdSetAreaIslandSurface,
  cmdSetAreaIslandHeight,
  cmdSetAreaKerbWidth,
  cmdSetAreaCornerRadius,
} from "../hooks/useIslands";
import { Dropdown, DropdownOption } from "../components/Dropdown";
import { NumberField } from "../components/NumberField";
import { Tooltip } from "../components/Tooltip";
import { useInterfaceScale } from "../styles/interfaceStyle";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { FieldLabel, FieldRow } from "../components/controls";

// The raised islands of the marking panel: their names and swatches, and the settings of a drawn
// one in its row.

// By IslandSurface: pavement, grass, gravel, bare earth, rock. Literal colours, see stylePreviews.tsx.
const SURFACE_COLOURS = ["#838179", "#4d7a3a", "#867f74", "#7a6450", "#6d6862"];
const KERB = "#c9c6bd";

export const IslandPreview = ({ surface, size: baseSize = 14 }: { surface: number; size?: number }) => {
  const size = baseSize * useInterfaceScale();
  return (
    <svg width={size} height={size} viewBox="0 0 14 14" fill="none">
      <rect x="0.5" y="0.5" width="13" height="13" rx="3" fill={KERB} />
      <rect x="3" y="3" width="8" height="8" rx="1" fill={SURFACE_COLOURS[surface] ?? SURFACE_COLOURS[0]} />
    </svg>
  );
};

export const islandLabel = (t: ReturnType<typeof useT>, surface: number): string =>
  t((ISLAND_SURFACES.includes(surface as 0 | 1 | 2 | 3 | 4) ? `island.surface.${surface}` : "island.surface.0") as StringKey);

// For the "next area fill" list, which also has the fill styles (their numbers are far lower).
export const ISLAND_OPTION = 1000;

// offset: added to the surface to give the option's value.
export const makeIslandOptions = (t: ReturnType<typeof useT>, offset = 0): DropdownOption<number>[] =>
  ISLAND_SURFACES.map((surface) => ({
    value: offset + surface,
    label: islandLabel(t, surface),
    preview: <IslandPreview surface={surface} size={12} />,
    pinnable: false,
  }));

const centimetres = (metres: number) => Math.round(metres * 100);
// The game hands 0.3 over as 0.30000001, which is not the number the field resets to.
const metres = (value: number) => centimetres(value) / 100;

// templateOptions: the fill templates, at the top of the list as in the other fills' rows.
export const IslandFields = ({ area, templateOptions }: { area: AreaVM; templateOptions: DropdownOption<string>[] }) => {
  const t = useT();
  const options: DropdownOption<number | string>[] = [...templateOptions, ...makeIslandOptions(t)];
  return (
    <>
      <FieldRow>
        <Tooltip content={t("island.surface.tooltip")}>
          <FieldLabel>{t("island.surface")}</FieldLabel>
        </Tooltip>
        <Dropdown
          value={area.islandSurface as number | string}
          options={options}
          onChange={(v) =>
            typeof v === "string" ? cmdApplyFillTemplate(area.areaIndex, v) : cmdSetAreaIslandSurface(area.areaIndex, v)
          }
        />
      </FieldRow>
      <NumberField
        label={t("island.height")}
        tooltip={t("island.height.tooltip")}
        unit={t("unit.metres")}
        value={metres(area.islandHeight)}
        decimals={2}
        step={0.05}
        bigStep={0.1}
        min={0.05}
        max={1}
        resetTo={0.3}
        resetTooltip={t("island.height.reset")}
        onCommit={(v) => cmdSetAreaIslandHeight(area.areaIndex, centimetres(v))}
      />
      <NumberField
        label={t("island.kerb")}
        tooltip={t("island.kerb.tooltip")}
        unit={t("unit.metres")}
        value={metres(area.kerbWidth)}
        decimals={1}
        step={0.1}
        bigStep={0.5}
        min={0}
        max={10}
        resetTo={0.2}
        resetTooltip={t("island.kerb.reset")}
        onCommit={(v) => cmdSetAreaKerbWidth(area.areaIndex, centimetres(v))}
      />
      <NumberField
        label={t("island.radius")}
        tooltip={t("island.radius.tooltip")}
        unit={t("unit.metres")}
        value={metres(area.cornerRadius)}
        decimals={1}
        step={0.1}
        bigStep={0.5}
        min={0}
        max={10}
        resetTo={0}
        resetTooltip={t("island.radius.reset")}
        onCommit={(v) => cmdSetAreaCornerRadius(area.areaIndex, centimetres(v))}
      />
    </>
  );
};
