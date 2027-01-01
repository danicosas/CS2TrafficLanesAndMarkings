import { useState } from "react";
import {
  cmdSetCityFeature,
  cmdSetCityPolicy,
  cmdRunCityMaintenance,
  CityWindowVM,
  CityPolicyVM,
  CityResultVM,
  LockReason,
  MaintenanceAction,
  MAINTENANCE_ACTIONS,
  POLICY_SWITCH,
  POLICY_CHOICE,
  useCityTypeDefaults,
  useCityWindowLayout,
  cmdSetCityWindowLayout,
} from "../hooks/useToolbar";
import { POLICY_GROUP_CITY_TOOLS } from "../hooks/useCityTools";
import { useKeyedConfirm } from "../hooks/useConfirm";
import { clamp, useWindowPlace } from "../hooks/useWindowDrag";
import { PathText } from "../components/PathText";
import { useT, STRINGS, DEFAULT_LOCALE } from "../i18n";
import type { StringKey } from "../i18n";
import { CityFileWindow } from "./city-file-window";
import { CityToolsTab } from "./city-tools-tab";
import { NewCityDefaults } from "./new-city-defaults";
import { Note, SectionTitle, TabBtn, TabRow } from "../components/controls";
import { Window, WindowBody } from "../components/Window";
import {
  Action,
  ActionBtn,
  CITY_BODY_HEIGHT,
  CITY_BODY_WIDTH,
  NumberValue,
  Result,
  Row,
  RowControl,
  RowDescription,
  RowLabel,
  RowText,
  ValueBtn,
} from "./city-window.styles";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetCityWindowLayout).
const DEFAULT_POS = { x: 300, y: 140 };

type Translate = (key: StringKey, params?: Record<string, string | number>) => string;

// Policies come from a C# list, so their text keys are built at run time. A key that has no
// entry in strings.ts yet shows the fallback, so a new policy is visible before it is named.
const isKey = (key: string): key is StringKey => key in STRINGS[DEFAULT_LOCALE];
const dynamic = (t: Translate, key: string, fallback: string) => (isKey(key) ? t(key) : fallback);

type Tab = "policies" | "features" | "cityTools" | "maintenance";
const TABS: { id: Tab; label: StringKey }[] = [
  { id: "policies", label: "city.tab.policies" },
  { id: "features", label: "city.tab.features" },
  { id: "cityTools", label: "city.tab.cityTools" },
  { id: "maintenance", label: "city.tab.maintenance" },
];

// What a locked policy or feature shows in place of its description.
const lockedText = (t: Translate, city: CityWindowVM, reason: LockReason) => {
  if (reason === "lanes") return city.lanesBy ? t("city.locked.lanes.mod", { mod: city.lanesBy }) : t("city.locked.lanes.game");
  if (reason === "routes") return city.routesBy ? t("city.locked.routes.mod", { mod: city.routesBy }) : t("city.locked.routes.game");
  return t("city.features.locked");
};

const PolicyControl = ({ policy, t }: { policy: CityPolicyVM; t: Translate }) => {
  const { locked } = policy;
  const change = (value: number) => {
    if (!locked) cmdSetCityPolicy(policy.key, value);
  };
  if (policy.kind === POLICY_SWITCH) {
    const on = policy.value !== 0;
    return (
      <ValueBtn $active={on && !locked} $disabled={locked} onClick={() => change(on ? 0 : 1)}>
        {t(on ? "city.on" : "city.off")}
      </ValueBtn>
    );
  }
  if (policy.kind === POLICY_CHOICE) {
    return (
      <>
        {policy.choices.map((name, index) => (
          <ValueBtn key={name} $active={policy.value === index && !locked} $disabled={locked} onClick={() => change(index)}>
            {dynamic(t, `policy.${policy.key}.choice.${name}`, name)}
          </ValueBtn>
        ))}
      </>
    );
  }
  const step = Math.max(1, policy.step);
  const set = (value: number) => change(clamp(value, policy.min, policy.max));
  return (
    <>
      <ValueBtn $disabled={locked || policy.value <= policy.min} onClick={() => set(policy.value - step)}>
        -
      </ValueBtn>
      <NumberValue>{policy.value}</NumberValue>
      <ValueBtn $disabled={locked || policy.value >= policy.max} onClick={() => set(policy.value + step)}>
        +
      </ValueBtn>
    </>
  );
};

// Every registered policy, under its group's heading, in the order C# lists them.
const PoliciesTab = ({ city, t }: { city: CityWindowVM; t: Translate }) => {
  const policies = city.policies.filter((policy) => policy.group !== POLICY_GROUP_CITY_TOOLS);
  if (policies.length === 0) return <Note>{t("city.policies.none")}</Note>;
  const groups: number[] = [];
  for (const policy of policies) {
    if (!groups.includes(policy.group)) groups.push(policy.group);
  }
  return (
    <>
      <Note>{t("city.policies.intro")}</Note>
      {groups.map((group) => (
        <div key={group}>
          <SectionTitle>{dynamic(t, `policy.group.${group}`, String(group))}</SectionTitle>
          {policies
            .filter((policy) => policy.group === group)
            .map((policy) => (
              <Row key={policy.key}>
                <RowText>
                  <RowLabel>{dynamic(t, `policy.${policy.key}.label`, policy.key)}</RowLabel>
                  <RowDescription>
                    {policy.locked ? lockedText(t, city, policy.reason) : dynamic(t, `policy.${policy.key}.description`, "")}
                  </RowDescription>
                </RowText>
                <RowControl>
                  <PolicyControl policy={policy} t={t} />
                </RowControl>
              </Row>
            ))}
        </div>
      ))}
    </>
  );
};

const FeaturesTab = ({ city, t }: { city: CityWindowVM; t: Translate }) => (
  <>
    <Note>{t("city.features.intro")}</Note>
    {city.features.map((feature) => (
      <Row key={feature.key}>
        <RowText>
          <RowLabel>{dynamic(t, `toolbar.tool.${feature.key}.name`, feature.key)}</RowLabel>
          <RowDescription>
            {feature.locked ? lockedText(t, city, feature.reason) : dynamic(t, `city.feature.${feature.key}.note`, "")}
          </RowDescription>
        </RowText>
        <RowControl>
          <ValueBtn
            $active={feature.on && !feature.locked}
            $disabled={feature.locked}
            onClick={() => {
              if (!feature.locked) cmdSetCityFeature(feature.key, !feature.on);
            }}
          >
            {t(feature.on ? "city.on" : "city.off")}
          </ValueBtn>
        </RowControl>
      </Row>
    ))}
  </>
);

const ACTION_TEXT: Record<MaintenanceAction, { label: StringKey; description: StringKey; result: StringKey }> = {
  clearTraffic: {
    label: "city.action.clearTraffic",
    description: "city.action.clearTraffic.description",
    result: "city.result.clearTraffic",
  },
  removeParked: {
    label: "city.action.removeParked",
    description: "city.action.removeParked.description",
    result: "city.result.removeParked",
  },
  resetRules: {
    label: "city.action.resetRules",
    description: "city.action.resetRules.description",
    result: "city.result.resetRules",
  },
  resetMarkings: {
    label: "city.action.resetMarkings",
    description: "city.action.resetMarkings.description",
    result: "city.result.resetMarkings",
  },
  export: {
    label: "city.action.export",
    description: "city.action.export.description",
    result: "city.result.export",
  },
  import: {
    label: "city.action.import",
    description: "city.action.import.description",
    result: "city.result.import",
  },
  exportMarkings: {
    label: "city.action.exportMarkings",
    description: "city.action.exportMarkings.description",
    result: "city.result.exportMarkings",
  },
  importMarkings: {
    label: "city.action.importMarkings",
    description: "city.action.importMarkings.description",
    result: "city.result.importMarkings",
  },
};

// Added to the result of an action that also carried or cleared defaults per road type.
const TYPES_TEXT: Partial<Record<MaintenanceAction, StringKey>> = {
  resetMarkings: "city.result.resetMarkings.types",
  exportMarkings: "city.result.exportMarkings.types",
  importMarkings: "city.result.importMarkings.types",
};

const ERROR_TEXT: Record<string, StringKey> = {
  noFile: "city.error.noFile",
  io: "city.error.io",
  format: "city.error.format",
  markingsFormat: "city.error.markingsFormat",
};

const isAction = (key: string): key is MaintenanceAction =>
  (MAINTENANCE_ACTIONS as readonly string[]).includes(key);

const ResultLine = ({ result, t }: { result: CityResultVM; t: Translate }) => {
  const defaults = useCityTypeDefaults();
  if (!isAction(result.action)) return null;
  const label = t(ACTION_TEXT[result.action].label);
  if (!result.ok) {
    // For a missing file the detail is the path looked for; otherwise the system's message.
    const missing = result.error === "noFile";
    return (
      <Result $ok={false}>
        {label}: {t(ERROR_TEXT[result.error] ?? "city.error.io", { detail: missing ? "" : result.detail })}
        {missing && <PathText path={result.detail} />}
      </Result>
    );
  }
  const typesText = defaults.types + defaults.skipped > 0 ? TYPES_TEXT[result.action] : undefined;
  return (
    <Result $ok>
      {label}. {t(ACTION_TEXT[result.action].result, { a: result.a, b: result.b })}
      {typesText && ` ${t(typesText, { a: defaults.types, b: defaults.skipped })}`}
      {result.closedWays + result.openWays > 0 && ` ${t("city.result.islands", { a: result.closedWays, b: result.openWays })}`}
    </Result>
  );
};

// Each action needs two presses: the first arms the button, the second within a few seconds
// runs it. Nothing can be started while another action is still working.
const MaintenanceTab = ({ city, onOpenFiles, t }: { city: CityWindowVM; onOpenFiles: () => void; t: Translate }) => {
  const confirm = useKeyedConfirm<MaintenanceAction>();
  return (
    <>
      {city.busy ? <Result $ok>{t("city.busy")}</Result> : <ResultLine result={city.result} t={t} />}
      {MAINTENANCE_ACTIONS.map((action) => {
        const armed = confirm.armed === action;
        return (
          <Action key={action}>
            <ActionBtn
              $armed={armed}
              $disabled={city.busy}
              onClick={() => {
                if (!city.busy) confirm.press(action, () => cmdRunCityMaintenance(action));
              }}
            >
              {t(armed ? "city.confirm" : ACTION_TEXT[action].label)}
            </ActionBtn>
            <RowDescription>{t(ACTION_TEXT[action].description)}</RowDescription>
          </Action>
        );
      })}
      <Note>{t("city.file")}</Note>
      <PathText path={city.filePath} />
      <Note>{t("city.file.markings")}</Note>
      <PathText path={city.markingsFilePath ?? ""} />
      <SectionTitle>{t("cityFile.title")}</SectionTitle>
      <Action>
        <ActionBtn onClick={onOpenFiles}>{t("cityFile.show")}</ActionBtn>
        <RowDescription>{t("cityFile.show.description")}</RowDescription>
      </Action>
      <NewCityDefaults busy={city.busy} t={t} />
    </>
  );
};

// The city window: settings and actions that belong to the loaded city, not to the game as
// a whole (those are on the options page). Opened from the tool box; dragged by its title
// bar like the Speed Limits window.
export const CityWindow = ({ city, onClose }: { city: CityWindowVM; onClose: () => void }) => {
  const t = useT();
  const [tab, setTab] = useState<Tab>("policies");
  const [filesOpen, setFilesOpen] = useState(false);
  const { ref, style, startDrag } = useWindowPlace(useCityWindowLayout(), DEFAULT_POS, cmdSetCityWindowLayout);

  const box = (
    <Window ref={ref} style={style} title={t("city.title")} onDrag={startDrag} onClose={onClose} closeTooltip={t("city.close.tooltip")}>
      <TabRow>
        {TABS.map((entry) => (
          <TabBtn key={entry.id} $active={tab === entry.id} onClick={() => setTab(entry.id)}>
            {t(entry.label)}
          </TabBtn>
        ))}
      </TabRow>
      <WindowBody width={CITY_BODY_WIDTH} maxHeight={CITY_BODY_HEIGHT}>
        {tab === "policies" && <PoliciesTab city={city} t={t} />}
        {tab === "features" && <FeaturesTab city={city} t={t} />}
        {tab === "cityTools" && <CityToolsTab city={city} t={t} />}
        {tab === "maintenance" && <MaintenanceTab city={city} onOpenFiles={() => setFilesOpen(true)} t={t} />}
      </WindowBody>
    </Window>
  );
  return (
    <>
      {box}
      {filesOpen && <CityFileWindow busy={city.busy} onClose={() => setFilesOpen(false)} />}
    </>
  );
};
