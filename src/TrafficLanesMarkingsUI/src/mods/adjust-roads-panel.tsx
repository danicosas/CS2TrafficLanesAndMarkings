import { useState, type ChangeEvent, type KeyboardEvent as ReactKeyboardEvent } from "react";
import {
  useAdjustRoads,
  useAdjustRoadsLayout,
  cmdAdjustRoadsRun,
  cmdSetAdjustRoadsLayout,
  cmdRenameAdjustRoadsStreet,
  cmdPinAdjustRoadsRoute,
  cmdPickPinnedRoute,
  cmdRenamePinnedRoute,
  cmdRemovePinnedRoute,
  AdjustRoadsVM,
  AdjustStreetVM,
  AdjustSkipVM,
  LeftOutVM,
  BUNDLE_PRIORITY_YIELD,
  BUNDLE_PRIORITY_STOP,
  BUNDLE_HIGH_PRIORITY,
  BUNDLE_ROUNDABOUT,
  BUNDLE_RING_SPEED,
  BUNDLE_CLEAR,
  BUNDLE_CLEAR_LIGHTS,
} from "../hooks/useAdjustRoads";
import { useKeyedConfirm, KeyedConfirm } from "../hooks/useConfirm";
import { ADJUST_ROADS_TOOL_KEY } from "../hooks/useToolbar";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { Tooltip } from "../components/Tooltip";
import { Trash } from "../components/icons";
import { tokens as T } from "../styles/tokens";
import { useT } from "../i18n";
import type { StringKey } from "../i18n";
import { PresetRenameInput } from "./tlm-panel";
import { ToolMessage } from "./tool-message";
import { Btn, ButtonRow, GroupBtn, Name, NameRow, Note, SectionTitle, TextField } from "../components/controls";
import { Window, WindowBody } from "../components/Window";
import { ReportBox, ReportLine, RouteName } from "./adjust-roads-panel.styles";

type Translate = ReturnType<typeof useT>;

// Where the panel opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetAdjustRoadsLayout).
const DEFAULT_POS = { x: 290, y: 110 };

// What is first in a row fills its tooltip wrapper, which fills the row.
const FILL_STYLE = { flex: 1, minWidth: 0 };

// As long as the field a pinned route is renamed in (PRESET_NAME_MAX in tlm-panel.tsx).
const PIN_NAME_MAX = 48;

// Name and tooltip per bundle, indexed by BUNDLE_*.
const BUNDLES: { name: StringKey; tooltip: StringKey }[] = [
  { name: "adjustRoads.bundle.priorityYield", tooltip: "adjustRoads.bundle.priorityYield.tooltip" },
  { name: "adjustRoads.bundle.priorityStop", tooltip: "adjustRoads.bundle.priorityStop.tooltip" },
  { name: "adjustRoads.bundle.highPriority", tooltip: "adjustRoads.bundle.highPriority.tooltip" },
  { name: "adjustRoads.bundle.roundabout", tooltip: "adjustRoads.bundle.roundabout.tooltip" },
  { name: "adjustRoads.bundle.ringSpeed", tooltip: "adjustRoads.bundle.ringSpeed.tooltip" },
  { name: "adjustRoads.bundle.clear", tooltip: "adjustRoads.bundle.clear.tooltip" },
  { name: "adjustRoads.bundle.clearLights", tooltip: "adjustRoads.bundle.clearLights.tooltip" },
];

// Text of a skip reason (SkipReason in C#, camelCase) and of a part left out (a tool key).
const SKIP_REASONS: Record<string, StringKey> = {
  lights: "adjustRoads.skip.lights",
  levelCrossing: "adjustRoads.skip.levelCrossing",
  roundabout: "adjustRoads.skip.roundabout",
  notEligible: "adjustRoads.skip.notEligible",
  oneWay: "adjustRoads.skip.oneWay",
  routeTurns: "adjustRoads.skip.routeTurns",
  connectors: "adjustRoads.skip.connectors",
  noLaneLeft: "adjustRoads.skip.noLaneLeft",
  laneCounts: "adjustRoads.skip.laneCounts",
  oneLane: "adjustRoads.skip.oneLane",
  programKept: "adjustRoads.skip.programKept",
};
const PART_NAMES: Record<string, StringKey> = {
  prioritySigns: "toolbar.tool.prioritySigns.name",
  junctionRestrictions: "toolbar.tool.junctionRestrictions.name",
  laneArrows: "toolbar.tool.laneArrows.name",
  laneConnectors: "toolbar.tool.laneConnectors.name",
  speedLimits: "toolbar.tool.speedLimits.name",
  parkingRestrictions: "toolbar.tool.parkingRestrictions.name",
  vehicleRestrictions: "toolbar.tool.vehicleRestrictions.name",
  timedTrafficLights: "toolbar.tool.timedTrafficLights.name",
  // Only the Roundabout builder reports these two.
  trafficLights: "toolbar.tool.trafficLights.name",
  markings: "toolbar.tool.markings.name",
  // A rule of Junction restrictions that is left out without the others (kLaneChangePart in C#).
  laneChange: "adjustRoads.part.laneChange",
};
const partNames = (t: Translate, parts: string[]) => parts.map((key) => (PART_NAMES[key] ? t(PART_NAMES[key]) : key)).join(", ");

const bundleName = (t: Translate, vm: AdjustRoadsVM, bundle: number) =>
  bundle === BUNDLE_RING_SPEED
    ? t(BUNDLES[bundle].name, { n: vm.ringSpeed, unit: t(vm.ringSpeedMph ? "adjustRoads.unit.mph" : "adjustRoads.unit.kmh") })
    : t(BUNDLES[bundle].name);

// A bundle that can be applied and removed: lit while every rule it writes is there.
const BundleButton = ({ vm, bundle, t }: { vm: AdjustRoadsVM; bundle: number; t: Translate }) => {
  const state = vm.bundles[bundle];
  const offered = !!state && state.offered;
  const on = offered && state.on;
  const tooltip = !offered
    ? t("adjustRoads.nothing")
    : `${t(BUNDLES[bundle].tooltip)} ${t(on ? "adjustRoads.press.remove" : "adjustRoads.press.apply")}`;
  return (
    <Tooltip content={tooltip}>
      <GroupBtn $active={on} $disabled={!offered} onClick={() => offered && cmdAdjustRoadsRun(bundle, on)}>
        {on ? t("adjustRoads.remove", { name: bundleName(t, vm, bundle) }) : bundleName(t, vm, bundle)}
      </GroupBtn>
    </Tooltip>
  );
};

// A one-way action that needs a second press to confirm.
const ClearButton = ({ vm, bundle, t, confirm }: { vm: AdjustRoadsVM; bundle: number; t: Translate; confirm: KeyedConfirm<number> }) => {
  const state = vm.bundles[bundle];
  const offered = !!state && state.offered;
  const armed = confirm.armed === bundle;
  return (
    <Tooltip content={!offered ? t("adjustRoads.nothingToClear") : armed ? t("adjustRoads.confirm") : t(BUNDLES[bundle].tooltip)}>
      <GroupBtn
        $armed={armed}
        $disabled={!offered}
        onClick={() => offered && confirm.press(bundle, () => cmdAdjustRoadsRun(bundle, false))}
      >
        {t(BUNDLES[bundle].name)}
      </GroupBtn>
    </Tooltip>
  );
};

// What was not done: the rules skipped at some junctions, with the reason, the parts whose tool is
// switched off, and those that need this mod to build the lanes. Also in the Roundabout builder
// window.
export const SkippedLines = ({
  skipped,
  off,
  noLanes,
  t,
}: {
  skipped: AdjustSkipVM[];
  off: string[];
  noLanes: LeftOutVM;
  t: Translate;
}) => (
  <>
    {skipped.map((skip) => (
      <ReportLine key={skip.reason} $muted>
        {t("adjustRoads.report.skipped", {
          n: skip.count,
          reason: SKIP_REASONS[skip.reason] ? t(SKIP_REASONS[skip.reason]) : skip.reason,
        })}
      </ReportLine>
    ))}
    {off.length > 0 && <ReportLine $muted>{t("adjustRoads.report.off", { parts: partNames(t, off) })}</ReportLine>}
    {noLanes.parts.length > 0 && (
      <ReportLine $muted>
        {noLanes.builder
          ? t("adjustRoads.report.noLanes.mod", { mod: noLanes.builder, parts: partNames(t, noLanes.parts) })
          : t("adjustRoads.report.noLanes.game", { parts: partNames(t, noLanes.parts) })}
      </ReportLine>
    )}
  </>
);

const Report = ({ vm, t }: { vm: AdjustRoadsVM; t: Translate }) => {
  const report = vm.report;
  if (report.serial === 0) return null;
  const name = bundleName(t, vm, report.bundle);
  const head =
    report.bundle === BUNDLE_CLEAR || report.bundle === BUNDLE_CLEAR_LIGHTS
      ? t("adjustRoads.report.cleared", { name, j: report.junctions, r: report.roads })
      : t(report.removed ? "adjustRoads.report.removed" : "adjustRoads.report.applied", { name, j: report.junctions, r: report.roads });
  return (
    <ReportBox>
      <ReportLine>{head}</ReportLine>
      <SkippedLines skipped={report.skipped} off={report.off} noLanes={report.noLanes} t={t} />
    </ReportBox>
  );
};

// The name of a street the route runs along: kept on Enter or when the field is left.
const StreetName = ({ street, t }: { street: AdjustStreetVM; t: Translate }) => {
  const [draft, setDraft] = useState<string | null>(null);
  const finish = () => {
    if (draft !== null && draft.trim() !== street.name) cmdRenameAdjustRoadsStreet(street.id, draft.trim());
    setDraft(null);
  };
  return (
    <NameRow>
      <Tooltip content={t("adjustRoads.street.tooltip")}>
        <TextField
          type="text"
          style={FILL_STYLE}
          value={draft ?? street.name}
          onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value)}
          onBlur={finish}
          onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
            if (e.key === "Enter") finish();
          }}
        />
      </Tooltip>
    </NameRow>
  );
};

const StreetSection = ({ vm, t }: { vm: AdjustRoadsVM; t: Translate }) => {
  if (vm.streetNames.length === 0) return null;
  return (
    <>
      <SectionTitle>{t("adjustRoads.section.street")}</SectionTitle>
      {vm.streetNames.map((street) => (
        <StreetName key={street.id} street={street} t={t} />
      ))}
      {vm.streetNames.some((street) => street.reachesPast) && <Note>{t("adjustRoads.street.whole")}</Note>}
    </>
  );
};

// Pins the route under the name typed, or that of its street. A route that is pinned already only
// gets a name that was typed.
const PinRow = ({ vm, t }: { vm: AdjustRoadsVM; t: Translate }) => {
  const [draft, setDraft] = useState<string | null>(null);
  const streetName = vm.name || t("adjustRoads.unnamed");
  const pin = () => {
    cmdPinAdjustRoadsRoute((draft ?? "").trim(), streetName);
    setDraft(null);
  };
  return (
    <NameRow>
      <TextField
        type="text"
        value={draft ?? streetName}
        onChange={(e: ChangeEvent<HTMLInputElement>) => setDraft(e.target.value.slice(0, PIN_NAME_MAX))}
        onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
          if (e.key === "Enter") pin();
        }}
      />
      <Tooltip content={t("adjustRoads.pin.tooltip")}>
        <Btn onClick={pin}>
          <span>{t("adjustRoads.pin")}</span>
        </Btn>
      </Tooltip>
    </NameRow>
  );
};

// The city's pinned routes, with or without a route picked. Rename and remove work as in the list
// of marking presets.
const PinnedSection = ({ vm, t }: { vm: AdjustRoadsVM; t: Translate }) => {
  const [renaming, setRenaming] = useState<number | null>(null);
  const confirm = useKeyedConfirm<number>();
  return (
    <>
      <SectionTitle>{t("adjustRoads.section.pinned")}</SectionTitle>
      {vm.hasRoute && <PinRow key={vm.name} vm={vm} t={t} />}
      {vm.pinned.length === 0 && <Note>{t("adjustRoads.pinned.none")}</Note>}
      {vm.pinned.map((route) => (
        <NameRow key={route.id}>
          {renaming === route.id ? (
            <PresetRenameInput
              name={route.name}
              onDone={(next) => {
                setRenaming(null);
                // C# leaves the name as it is for an empty one.
                if (next !== null && next.trim() !== route.name) cmdRenamePinnedRoute(route.id, next);
              }}
            />
          ) : (
            <Tooltip content={t("adjustRoads.pinned.pick")}>
              <Btn style={FILL_STYLE} onClick={() => cmdPickPinnedRoute(route.id)}>
                <Name>{route.name}</Name>
              </Btn>
            </Tooltip>
          )}
          <Tooltip content={t("adjustRoads.pinned.rename.tooltip")}>
            <Btn onClick={() => setRenaming(route.id)}>
              <span>{t("adjustRoads.pinned.rename")}</span>
            </Btn>
          </Tooltip>
          <Tooltip content={t(confirm.armed === route.id ? "adjustRoads.pinned.remove.confirm" : "adjustRoads.pinned.remove")}>
            <Btn
              $armed={confirm.armed === route.id}
              onClick={() => confirm.press(route.id, () => cmdRemovePinnedRoute(route.id))}
            >
              <Trash size={12} color={T.colorDanger} />
            </Btn>
          </Tooltip>
        </NameRow>
      ))}
    </>
  );
};

const RouteBody = ({ vm, t }: { vm: AdjustRoadsVM; t: Translate }) => {
  const confirm = useKeyedConfirm<number>();
  const name = vm.name || t("adjustRoads.unnamed");
  return (
    <>
      <RouteName>{vm.streets > 1 ? t("adjustRoads.name.more", { name, n: vm.streets - 1 }) : name}</RouteName>
      <Note>
        {t(vm.closed ? "adjustRoads.summary.ring" : "adjustRoads.summary", { m: vm.lengthM, r: vm.roads, j: vm.junctions })}
      </Note>

      <StreetSection vm={vm} t={t} />

      <SectionTitle>{t("adjustRoads.section.priority")}</SectionTitle>
      <ButtonRow>
        <BundleButton vm={vm} bundle={BUNDLE_PRIORITY_YIELD} t={t} />
        <BundleButton vm={vm} bundle={BUNDLE_PRIORITY_STOP} t={t} />
      </ButtonRow>
      <ButtonRow>
        <BundleButton vm={vm} bundle={BUNDLE_HIGH_PRIORITY} t={t} />
      </ButtonRow>

      <SectionTitle>{t("adjustRoads.section.roundabout")}</SectionTitle>
      {vm.ring ? (
        <ButtonRow>
          <BundleButton vm={vm} bundle={BUNDLE_ROUNDABOUT} t={t} />
          {vm.ringSpeed > 0 && <BundleButton vm={vm} bundle={BUNDLE_RING_SPEED} t={t} />}
        </ButtonRow>
      ) : (
        <Note>{t("adjustRoads.roundabout.notRing")}</Note>
      )}

      <SectionTitle>{t("adjustRoads.section.clear")}</SectionTitle>
      <ButtonRow>
        <ClearButton vm={vm} bundle={BUNDLE_CLEAR} t={t} confirm={confirm} />
        <ClearButton vm={vm} bundle={BUNDLE_CLEAR_LIGHTS} t={t} confirm={confirm} />
      </ButtonRow>

      <Note>{t("adjustRoads.removeNote")}</Note>
      <Report vm={vm} t={t} />
    </>
  );
};

// The Adjust Roads panel: shown while that tool is active, whether or not the tool box is
// open. The route and every state live in C# (AdjustRoadsToolSystem); each button is a
// trigger.
export const AdjustRoadsPanel = () => {
  const t = useT();
  const vm = useAdjustRoads();
  const { ref, style, startDrag } = useWindowPlace(useAdjustRoadsLayout(), DEFAULT_POS, cmdSetAdjustRoadsLayout);

  if (!vm.active) return null;

  return (
    <Window ref={ref} style={style} title={t("adjustRoads.title")} onDrag={startDrag}>
      <WindowBody width={390} maxHeight="640rem">
        {/* First, so that it is in view when the rest is taller than the window. */}
        <ToolMessage tool={ADJUST_ROADS_TOOL_KEY} />
        {vm.hasRoute ? <RouteBody vm={vm} t={t} /> : <Note>{t("adjustRoads.select")}</Note>}
        <PinnedSection vm={vm} t={t} />
      </WindowBody>
    </Window>
  );
};
