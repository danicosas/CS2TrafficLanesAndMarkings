import { cmdSetCityPolicy, CityWindowVM } from "../hooks/useToolbar";
import {
  cmdRunCityTool,
  ON_THE_WAY_TYPES,
  PARKED_TYPES,
  POLICY_DESPAWN,
  POLICY_PROTECTED_TYPES,
  POLICY_REMOVE_TYPES,
  policyValue,
  TrafficType,
  useStuckVehicles,
} from "../hooks/useCityTools";
import type { StringKey } from "../i18n";
import { Note, SectionTitle } from "../components/controls";
import { GLYPH, Glyph } from "../components/Glyph";
import {
  Action,
  ActionBtn,
  Result,
  Row,
  RowControl,
  RowDescription,
  RowLabel,
  RowText,
  ValueBtn,
} from "./city-window.styles";
import { TickBox, TickItem, TickList } from "./city-tools-tab.styles";

type Translate = (key: StringKey, params?: Record<string, string | number>) => string;

const Ticks = ({
  types,
  ticked,
  disabled,
  onToggle,
  t,
}: {
  types: TrafficType[];
  ticked: number;
  disabled?: boolean;
  onToggle: (bit: number) => void;
  t: Translate;
}) => (
  <TickList>
    {types.map((type) => {
      const on = (ticked & type.bit) !== 0;
      return (
        <TickItem
          key={type.bit}
          $disabled={disabled}
          onClick={() => {
            if (!disabled) onToggle(type.bit);
          }}
        >
          <TickBox>{on && <Glyph src={GLYPH.check} />}</TickBox>
          {t(type.label)}
        </TickItem>
      );
    })}
  </TickList>
);

// Toggle despawn with its list of kinds, removing kinds of traffic now, and resetting stuck
// vehicles. The switch and the ticks are saved with the city; the buttons ask first.
export const CityToolsTab = ({ city, t }: { city: CityWindowVM; t: Translate }) => {
  const stuck = useStuckVehicles();
  const despawn = policyValue(city.policies, POLICY_DESPAWN, 1) !== 0;
  // Stored are the protected kinds; a tick means the opposite.
  const kept = policyValue(city.policies, POLICY_PROTECTED_TYPES, 0);
  const remove = policyValue(city.policies, POLICY_REMOVE_TYPES, 0);
  const canRemove = remove !== 0 && !city.busy;
  const toggleRemove = (bit: number) => cmdSetCityPolicy(POLICY_REMOVE_TYPES, remove ^ bit);

  return (
    <>
      <SectionTitle>{t("cityTools.group.despawn")}</SectionTitle>
      <Row>
        <RowText>
          <RowLabel>{t("cityTools.despawn.label")}</RowLabel>
          <RowDescription>{t("cityTools.despawn.description")}</RowDescription>
        </RowText>
        <RowControl>
          <ValueBtn $active={despawn} onClick={() => cmdSetCityPolicy(POLICY_DESPAWN, despawn ? 0 : 1)}>
            {t(despawn ? "city.on" : "city.off")}
          </ValueBtn>
        </RowControl>
      </Row>
      <Note>{t("cityTools.mayDespawn")}</Note>
      <Ticks
        types={ON_THE_WAY_TYPES}
        ticked={~kept}
        disabled={!despawn}
        onToggle={(bit) => cmdSetCityPolicy(POLICY_PROTECTED_TYPES, kept ^ bit)}
        t={t}
      />

      <SectionTitle>{t("cityTools.group.remove")}</SectionTitle>
      <Note>{t("cityTools.remove.onTheWay")}</Note>
      <Ticks types={ON_THE_WAY_TYPES} ticked={remove} onToggle={toggleRemove} t={t} />
      <Note>{t("cityTools.remove.parked")}</Note>
      <Ticks types={PARKED_TYPES} ticked={remove} onToggle={toggleRemove} t={t} />
      <Action>
        <ActionBtn
          $disabled={!canRemove}
          onClick={() => {
            if (canRemove) cmdRunCityTool("removeTypes");
          }}
        >
          {t("cityTools.remove.button")}
        </ActionBtn>
        <RowDescription>{t("cityTools.remove.description")}</RowDescription>
      </Action>
      {city.result.action === "removeTypes" && (
        <Result $ok>{t("cityTools.remove.result", { a: city.result.a })}</Result>
      )}

      <SectionTitle>{t("cityTools.group.stuck")}</SectionTitle>
      <Action>
        <ActionBtn
          $disabled={stuck.busy}
          onClick={() => {
            if (!stuck.busy) cmdRunCityTool("resetStuck");
          }}
        >
          {t("cityTools.stuck.button")}
        </ActionBtn>
        <RowDescription>{t("cityTools.stuck.description")}</RowDescription>
      </Action>
      {stuck.busy && <Result $ok>{t("cityTools.stuck.busy")}</Result>}
      {!stuck.busy && stuck.finished && (
        <Result $ok>
          {stuck.rerouted + stuck.removed === 0
            ? t("cityTools.stuck.none")
            : t("cityTools.stuck.result", { a: stuck.rerouted, b: stuck.removed })}
        </Result>
      )}
    </>
  );
};
