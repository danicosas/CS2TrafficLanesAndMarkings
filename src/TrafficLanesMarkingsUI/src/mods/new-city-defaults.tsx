import {
  cmdClearNewCityDefaults,
  cmdSaveNewCityDefaults,
  useCityFiles,
  useFreshCityFiles,
} from "../hooks/useCityFiles";
import { useKeyedConfirm } from "../hooks/useConfirm";
import type { StringKey } from "../i18n";
import { Note, SectionTitle } from "../components/controls";
import { Action, ActionBtn, Result, RowDescription } from "./city-window.styles";

type Translate = (key: StringKey, params?: Record<string, string | number>) => string;

// The defaults for every new city, on the Maintenance tab: saved from this city, or cleared.
// Saving over the ones there are, and clearing them, needs the second press.
export const NewCityDefaults = ({ busy, t }: { busy: boolean; t: Translate }) => {
  const files = useCityFiles();
  const confirm = useKeyedConfirm<"save" | "clear">();
  const canClear = files.defaults && !busy;
  useFreshCityFiles();

  return (
    <>
      <SectionTitle>{t("newCity.title")}</SectionTitle>
      <Note>{t(files.defaults ? "newCity.have" : "newCity.none")}</Note>
      {files.defaultsError !== "" && <Result $ok={false}>{t("newCity.error", { detail: files.defaultsError })}</Result>}
      {files.defaultsError === "" && files.defaultsAction !== "" && (
        <Result $ok>{t(files.defaultsAction === "save" ? "newCity.saved" : "newCity.cleared")}</Result>
      )}
      <Action>
        <ActionBtn
          $armed={confirm.armed === "save"}
          $disabled={busy}
          onClick={() => {
            if (busy) return;
            if (files.defaults) confirm.press("save", cmdSaveNewCityDefaults);
            else cmdSaveNewCityDefaults();
          }}
        >
          {t(confirm.armed === "save" ? "newCity.save.confirm" : "newCity.save")}
        </ActionBtn>
        <RowDescription>{t("newCity.save.description")}</RowDescription>
      </Action>
      <Action>
        <ActionBtn
          $armed={confirm.armed === "clear"}
          $disabled={!canClear}
          onClick={() => {
            if (canClear) confirm.press("clear", cmdClearNewCityDefaults);
          }}
        >
          {t(confirm.armed === "clear" ? "city.confirm" : "newCity.clear")}
        </ActionBtn>
        <RowDescription>{t("newCity.clear.description")}</RowDescription>
      </Action>
    </>
  );
};
