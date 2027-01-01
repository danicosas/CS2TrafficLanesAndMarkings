import { ChangeEvent, KeyboardEvent as ReactKeyboardEvent, useEffect, useState } from "react";
import {
  CityFilePartVM,
  CityFilesVM,
  cmdCloseCityFile,
  cmdExportCityFile,
  cmdImportCityFile,
  cmdOpenCityFile,
  cmdSetCityFileLayout,
  useCityFileLayout,
  useCityFiles,
  useFreshCityFiles,
} from "../hooks/useCityFiles";
import { useConfirm } from "../hooks/useConfirm";
import { useWindowPlace } from "../hooks/useWindowDrag";
import { Tooltip } from "../components/Tooltip";
import { PathText } from "../components/PathText";
import { useT, STRINGS, DEFAULT_LOCALE } from "../i18n";
import type { StringKey } from "../i18n";
import { ControlRow, Name, Note, SectionTitle, TextField } from "../components/controls";
import { Window, WindowBody } from "../components/Window";
import {
  ActionBtn,
  CITY_BODY_HEIGHT,
  CITY_BODY_WIDTH,
  Result,
  Row,
  RowControl,
  RowDescription,
  RowLabel,
  RowText,
  ValueBtn,
} from "./city-window.styles";
import { EndRow, FileBtn, FileDate, FileLabel, OpenBtn } from "./city-file-window.styles";

// Where the window opens, in UI pixels: beside the City settings window's default spot. A drag
// moves it, and the place is saved in the mod settings (GetCityFileLayout).
const DEFAULT_POS = { x: 740, y: 140 };

type Translate = (key: StringKey, params?: Record<string, string | number>) => string;

const ERROR_TEXT: Record<string, StringKey> = {
  folder: "cityFile.error.folder",
  name: "cityFile.error.name",
  noFile: "cityFile.error.noFile",
  access: "cityFile.error.access",
  format: "cityFile.error.format",
  io: "cityFile.error.io",
};

// The kinds come from a C# list, so their names are looked up at run time; one without a name
// yet shows its key.
const isKey = (key: string): key is StringKey => key in STRINGS[DEFAULT_LOCALE];
const kindName = (t: Translate, key: string): string => {
  const name = `cityFile.kind.${key}`;
  return isKey(name) ? t(name) : key;
};

// What the last action did, or why it could not be done.
const LastAction = ({ files, t }: { files: CityFilesVM; t: Translate }) => {
  if (files.error !== "") {
    return (
      <Result $ok={false}>
        {t(ERROR_TEXT[files.error] ?? "cityFile.error.io")} {files.detail}
      </Result>
    );
  }
  if (files.action === "export") {
    return (
      <Result $ok>
        {t("cityFile.exported", { a: files.entries })}
        <PathText path={files.path} />
      </Result>
    );
  }
  return null;
};

const partText = (t: Translate, part: CityFilePartVM): string => {
  if (part.done) {
    const done = t("cityFile.part.done", { a: part.applied, b: part.skipped });
    if (part.closedWays + part.openWays === 0) return done;
    return `${done} ${t("city.result.islands", { a: part.closedWays, b: part.openWays })}`;
  }
  if (!part.tied) return t("cityFile.part.city", { a: part.count });
  return t("cityFile.part.places", { a: part.matching, b: part.count - part.matching });
};

// The opened file: per kind of settings how much of it has its place in this city, and which
// kinds to import; everything that can be is picked at first. After the import it says what
// became of each.
const OpenedFile = ({ files, busy, t }: { files: CityFilesVM; busy: boolean; t: Translate }) => {
  const [left, setLeft] = useState<string[]>([]);
  const confirm = useConfirm();
  const picked = files.parts.filter((part) => part.matching > 0 && !left.includes(part.key)).map((part) => part.key);
  const canImport = !busy && picked.length > 0;
  const toggle = (key: string) => {
    confirm.disarm();
    setLeft(left.includes(key) ? left.filter((other) => other !== key) : [...left, key]);
  };

  return (
    <>
      <SectionTitle>{t(files.imported ? "cityFile.imported.title" : "cityFile.opened.title")}</SectionTitle>
      <PathText path={files.opened} />
      {files.openedCity !== "" && <Note>{t("cityFile.opened.city", { city: files.openedCity })}</Note>}
      {!files.imported && <Note>{t("cityFile.opened.intro")}</Note>}
      {files.unknown > 0 && <Result $ok={false}>{t("cityFile.opened.unknown", { a: files.unknown })}</Result>}
      {files.parts.length === 0 && <Note>{t("cityFile.opened.nothing")}</Note>}
      {files.parts
        .filter((part) => !files.imported || part.done)
        .map((part) => {
          const on = picked.includes(part.key);
          return (
            <Row key={part.key}>
              <RowText>
                <RowLabel>{kindName(t, part.key)}</RowLabel>
                <RowDescription>{partText(t, part)}</RowDescription>
              </RowText>
              {!files.imported && (
                <RowControl>
                  <ValueBtn
                    $active={on}
                    $disabled={busy || part.matching === 0}
                    onClick={() => {
                      if (!busy && part.matching > 0) toggle(part.key);
                    }}
                  >
                    {t(on ? "cityFile.pick.on" : "cityFile.pick.off")}
                  </ValueBtn>
                </RowControl>
              )}
            </Row>
          );
        })}
      <EndRow>
        <ValueBtn
          $disabled={busy}
          onClick={() => {
            if (!busy) cmdCloseCityFile();
          }}
        >
          {t(files.imported ? "cityFile.done" : "cityFile.cancel")}
        </ValueBtn>
        {!files.imported && (
          <ValueBtn
            $active={canImport}
            $disabled={!canImport}
            onClick={() => {
              if (canImport) confirm.press(() => cmdImportCityFile(picked));
            }}
          >
            {t(confirm.armed ? "city.confirm" : "cityFile.import")}
          </ValueBtn>
        )}
      </EndRow>
    </>
  );
};

// Export and import: a folder and a file name, the files in TLM's own folder to pick from, and
// the file that is open. Opened from the Maintenance tab of the city window; dragged by its
// title bar like the other windows.
export const CityFileWindow = ({ busy, onClose }: { busy: boolean; onClose: () => void }) => {
  const t = useT();
  const files = useCityFiles();
  const { ref, style, startDrag } = useWindowPlace(useCityFileLayout(), DEFAULT_POS, cmdSetCityFileLayout);
  // Null until the player types or picks: the field then follows what C# suggests.
  const [folderDraft, setFolder] = useState<string | null>(null);
  const [nameDraft, setName] = useState<string | null>(null);
  const folder = folderDraft ?? files.folder;
  const name = nameDraft ?? files.name;
  const canRun = !busy && folder.trim() !== "" && name.trim() !== "";
  const open = () => {
    if (canRun) cmdOpenCityFile(folder, name);
  };

  useFreshCityFiles();
  // The file that was open, and what was done last, go with the window.
  useEffect(() => () => cmdCloseCityFile(), []);

  return (
    <Window ref={ref} style={style} title={t("cityFile.title")} onDrag={startDrag} onClose={onClose} closeTooltip={t("city.close.tooltip")}>
      <WindowBody width={CITY_BODY_WIDTH} maxHeight={CITY_BODY_HEIGHT}>
        <Note>{t("cityFile.intro")}</Note>
        <ControlRow>
          <FileLabel>{t("cityFile.folder")}</FileLabel>
          <TextField
            type="text"
            value={folder}
            placeholder={t("cityFile.folder.placeholder")}
            onChange={(e: ChangeEvent<HTMLInputElement>) => setFolder(e.target.value)}
          />
          <Tooltip content={t("cityFile.ownFolder.tooltip")}>
            <ValueBtn $active={folder === files.ownFolder} onClick={() => setFolder(files.ownFolder)}>
              {t("cityFile.ownFolder")}
            </ValueBtn>
          </Tooltip>
        </ControlRow>
        <ControlRow>
          <FileLabel>{t("cityFile.name")}</FileLabel>
          <TextField
            type="text"
            value={name}
            placeholder={t("cityFile.name.placeholder")}
            onChange={(e: ChangeEvent<HTMLInputElement>) => setName(e.target.value)}
            onKeyDown={(e: ReactKeyboardEvent<HTMLInputElement>) => {
              if (e.key === "Enter") open();
            }}
          />
        </ControlRow>
        <EndRow>
          <Tooltip content={t("cityFile.export.tooltip")}>
            <ActionBtn
              $disabled={!canRun}
              onClick={() => {
                if (canRun) cmdExportCityFile(folder, name);
              }}
            >
              {t("cityFile.export")}
            </ActionBtn>
          </Tooltip>
          <Tooltip content={t("cityFile.open.tooltip")}>
            <OpenBtn $disabled={!canRun} onClick={open}>
              {t("cityFile.open")}
            </OpenBtn>
          </Tooltip>
        </EndRow>
        {busy ? <Result $ok>{t("city.busy")}</Result> : <LastAction files={files} t={t} />}

        {files.opened !== "" && <OpenedFile key={files.opened} files={files} busy={busy} t={t} />}

        <SectionTitle>{t("cityFile.list")}</SectionTitle>
        {files.files.length === 0 && <Note>{t("cityFile.list.none")}</Note>}
        {files.files.map((file) => (
          <FileBtn
            key={`${file.folder}|${file.name}`}
            $active={file.folder === folder && file.name === name}
            onClick={() => {
              setFolder(file.folder);
              setName(file.name);
            }}
          >
            <Name>{file.name}</Name>
            <FileDate>{file.written}</FileDate>
          </FileBtn>
        ))}
      </WindowBody>
    </Window>
  );
};
