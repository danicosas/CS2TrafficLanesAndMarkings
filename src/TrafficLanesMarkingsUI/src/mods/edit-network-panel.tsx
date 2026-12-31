import { CSSProperties, MouseEvent as ReactMouseEvent, useEffect, useState } from "react";
import { createPortal } from "react-dom";
import {
  useEditNetwork,
  useEditNetworkLayout,
  cmdSetEditNetworkRemoveMode,
  cmdSetEditNetworkLayout,
} from "../hooks/useEditNetwork";
import { TooltipProvider, Tooltip } from "../components/Tooltip";
import { useT } from "../i18n";
import { Box, BoxHeader, BoxTitle } from "./toolbox.styles";
import { PaletteBody, PaletteRow, TextBtn } from "./speed-palette.styles";

// Where the window opens, in UI pixels: right of the tool box's default spot. A drag moves
// it, and the place is saved in the mod settings (GetEditNetworkLayout).
const DEFAULT_POS = { x: 290, y: 110 };
const KEEP_ON_SCREEN = 40;

const clamp = (v: number, lo: number, hi: number) => Math.min(Math.max(v, lo), Math.max(lo, hi));

// The Edit Network window: shown while that tool is active, whether or not the tool box is
// open. Add node or remove node; the mode lives in C# (EditNetworkToolSystem).
export const EditNetworkPanel = () => {
  const t = useT();
  const vm = useEditNetwork();
  const saved = useEditNetworkLayout();
  const [live, setLive] = useState<{ x: number; y: number } | null>(null);
  const [drag, setDrag] = useState<{ startX: number; startY: number; x: number; y: number } | null>(null);
  const pos = live ?? (saved.x >= 0 && saved.y >= 0 ? { x: saved.x, y: saved.y } : DEFAULT_POS);

  useEffect(() => {
    if (!drag) return;
    let last: { x: number; y: number } | null = null;
    const onMove = (e: MouseEvent) => {
      e.preventDefault();
      last = {
        x: clamp(drag.x + e.clientX - drag.startX, 0, window.innerWidth - KEEP_ON_SCREEN),
        y: clamp(drag.y + e.clientY - drag.startY, 0, window.innerHeight - KEEP_ON_SCREEN),
      };
      setLive(last);
    };
    const onUp = (e: MouseEvent) => {
      e.preventDefault();
      setDrag(null);
      if (last) cmdSetEditNetworkLayout(last.x, last.y);
    };
    document.addEventListener("mousemove", onMove);
    document.addEventListener("mouseup", onUp);
    return () => {
      document.removeEventListener("mousemove", onMove);
      document.removeEventListener("mouseup", onUp);
    };
  }, [drag]);

  if (!vm.active) return null;

  const startDrag = (e: ReactMouseEvent<HTMLDivElement>) => {
    e.preventDefault();
    e.stopPropagation();
    setDrag({ startX: e.clientX, startY: e.clientY, x: pos.x, y: pos.y });
  };

  const style: CSSProperties = {
    left: clamp(pos.x, 0, window.innerWidth - KEEP_ON_SCREEN),
    top: clamp(pos.y, 0, window.innerHeight - KEEP_ON_SCREEN),
    minWidth: 0,
    minHeight: 0,
  };

  return createPortal(
    <TooltipProvider>
      <Box style={style}>
        <BoxHeader onMouseDown={startDrag}>
          <BoxTitle>{t("editNetwork.title")}</BoxTitle>
        </BoxHeader>
        <PaletteBody>
          <PaletteRow>
            <Tooltip content={t("editNetwork.mode.add.tooltip")}>
              <TextBtn $active={!vm.removeMode} onClick={() => cmdSetEditNetworkRemoveMode(false)}>
                {t("editNetwork.mode.add")}
              </TextBtn>
            </Tooltip>
            <Tooltip content={t("editNetwork.mode.remove.tooltip")}>
              <TextBtn $active={vm.removeMode} onClick={() => cmdSetEditNetworkRemoveMode(true)}>
                {t("editNetwork.mode.remove")}
              </TextBtn>
            </Tooltip>
          </PaletteRow>
        </PaletteBody>
      </Box>
    </TooltipProvider>,
    document.body,
  );
};
