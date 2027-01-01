import {
  cmdTlSetOwnLights,
  TimedLightsVM,
  VEHICLES_BUSES,
  VEHICLES_TRAMS,
} from "../hooks/useTrafficLights";
import { Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import type { StringKey } from "../i18n/strings";
import { ButtonRow, GroupBtn, Note, SectionTitle } from "../components/controls";
import { StepLabel } from "./traffic-lights-panel.styles";

interface OwnLightsProps {
  vehicles: number;
  can: number; // roads where they can have lights of their own
  own: number; // roads where they have
  text: StringKey;
  tooltip: StringKey;
}

const OwnLights = ({ vehicles, can, own, text, tooltip }: OwnLightsProps) => {
  const t = useT();
  const all = own === can;
  return (
    <ButtonRow>
      <Tooltip content={t(tooltip)}>
        <GroupBtn $active={all} onClick={() => cmdTlSetOwnLights(vehicles, !all)}>
          {t(text)}
        </GroupBtn>
      </Tooltip>
      <StepLabel>{t("timedLights.transit.count", { own, can })}</StepLabel>
    </ButtonRow>
  );
};

// Lights of their own for buses and trams, on all roads of the junction at once, and why
// there are none where a lane is shared. The signs on the map do it road by road.
export const TransitLights = ({ vm }: { vm: TimedLightsVM }) => {
  const t = useT();
  return (
    <>
      <SectionTitle>{t("timedLights.transit")}</SectionTitle>
      {(vm.busRoads > 0 || vm.tramRoads > 0) && <Note>{t("timedLights.transit.note")}</Note>}
      {vm.busRoads > 0 ? (
        <>
          <OwnLights
            vehicles={VEHICLES_BUSES}
            can={vm.busRoads}
            own={vm.busOwn}
            text="timedLights.transit.buses"
            tooltip="timedLights.transit.buses.tooltip"
          />
          <Note>{t("timedLights.transit.busesShareLane")}</Note>
        </>
      ) : (
        <Note>{t("timedLights.transit.noBusLane")}</Note>
      )}
      {vm.tramRoads > 0 && (
        <OwnLights
          vehicles={VEHICLES_TRAMS}
          can={vm.tramRoads}
          own={vm.tramOwn}
          text="timedLights.transit.trams"
          tooltip="timedLights.transit.trams.tooltip"
        />
      )}
      {vm.tramsShareLane && <Note>{t("timedLights.transit.tramsShareLane")}</Note>}
    </>
  );
};
