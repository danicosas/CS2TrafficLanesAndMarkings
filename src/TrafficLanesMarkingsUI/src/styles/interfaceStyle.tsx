// The player's two choices for the look of all of TLM's windows (options, Interface): the scale
// and the transparency. This is the one place that applies them.
//
// Every part of the UI that is registered with the game is wrapped in withInterfaceStyle
// (index.tsx). React context reaches through portals, so the windows, menus and tooltips that
// are put into document.body get it too. What a window has to do itself:
//   - sizes in rem go into styled-components, not into an inline style: the scale is applied
//     to the finished CSS (scalePlugin), and an inline style is not part of it;
//   - pictures with a size in pixels multiply it by useInterfaceScale();
//   - the surface of a window takes in windowFade and is made with asWindow.
// Window.tsx does both for all windows.
//
// A plugin for the CSS instead of `transform: scale`: the windows then have their real size, for
// the layout, for scrolling and for everything that measures them.

import {
  ComponentProps,
  ComponentType,
  createContext,
  CSSProperties,
  forwardRef,
  HTMLAttributes,
  ReactNode,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
} from "react";
import { StyleSheetManager, ThemeProvider, css } from "styled-components";
import { useUiOptions } from "../hooks/useToolbar";
import { tokens as T } from "./tokens";

declare module "styled-components" {
  export interface DefaultTheme {
    // Opacity of TLM's windows while the pointer is not over them, in (0, 1].
    windowOpacity?: number;
  }
}

const ScaleContext = createContext(1);

// The interface scale of TLM's windows: 1 as the game's own.
export const useInterfaceScale = (): number => useContext(ScaleContext);

const REM = /(-?\d*\.?\d+)rem\b/g;

// `atMost`: nothing grows past it, in rem, but what is larger to begin with grows in full.
const scaleRem = (value: string, scale: number, atMost = Infinity): string =>
  value.replace(REM, (_, digits: string) => {
    const size = parseFloat(digits);
    // A hairline is not made thinner: it would go altogether.
    if (scale < 1 && Math.abs(size) <= 1) return `${size}rem`;
    return `${Number((size > atMost ? size * scale : Math.min(size * scale, atMost)).toFixed(3))}rem`;
  });

// The game's sizes that TLM uses through their variables (tokens.ts). None of TLM's styles has one
// inside a calc() of its own.
const GAME_SIZE = /var\(--(?:fontSize|panelRadius)\w*\)/g;
const scaleGameSizes = (value: string, scale: number): string =>
  value.replace(GAME_SIZE, (size) => `calc(${size} * ${scale})`);

// Places on the screen (the spot of the tool box below the game's buttons) are not sizes.
const PLACES = ["top", "right", "bottom", "left"];
// A window's highest height keeps it on the screen, which does not grow with the scale. Larger
// limits are not meant for the screen: they only leave room for content (LineBody).
const HIGHEST = parseFloat(T.bodyMaxHeight);

type Plugin = NonNullable<ComponentProps<typeof StyleSheetManager>["stylisPlugins"]>[number];
// What a plugin gets of stylis, which comes without types: for a declaration `props` is the
// property and `value` all of it, "width:40rem;".
interface CssElement {
  type: string;
  props: string | string[];
  value: string;
}

const makeScalePlugin = (scale: number): Plugin => {
  const plugin: Plugin = (element: CssElement) => {
    if (element.type !== "decl" || PLACES.includes(String(element.props))) return;
    const value = scaleRem(element.value, scale, element.props === "max-height" ? HIGHEST : Infinity);
    element.value = scaleGameSizes(value, scale);
  };
  // Part of the class names styled-components makes, so each scale gets its own.
  return Object.defineProperty(plugin, "name", { value: `tlm-scale-${Math.round(scale * 100)}` });
};

// One list per scale for good: a new one would have all styles made again.
const plugins = new Map<number, Plugin[]>();
const pluginsFor = (scale: number): Plugin[] | undefined => {
  if (scale === 1) return undefined;
  let list = plugins.get(scale);
  if (!list) plugins.set(scale, (list = [makeScalePlugin(scale)]));
  return list;
};

const InterfaceStyle = ({ children }: { children: ReactNode }) => {
  const { interfaceScale, windowOpacity } = useUiOptions();
  const scale = interfaceScale > 0 ? interfaceScale : 1;
  const theme = useMemo(() => ({ windowOpacity }), [windowOpacity]);
  return (
    <ScaleContext.Provider value={scale}>
      <StyleSheetManager stylisPlugins={pluginsFor(scale)}>
        <ThemeProvider theme={theme}>{children}</ThemeProvider>
      </StyleSheetManager>
    </ScaleContext.Provider>
  );
};

export const withInterfaceStyle = (Part: ComponentType): ComponentType => () => (
  <InterfaceStyle>
    <Part />
  </InterfaceStyle>
);

// For the surface of a window: see-through as far as the player wants, solid under the pointer and
// while one of its menus is open ($solid). The opacity goes on the parts of the window, as the
// game fades its panels: on the surface it would take the blur from the parts.
export const windowFade = css<{ $solid?: boolean }>`
  ${({ theme, $solid }) => {
    const opacity = theme.windowOpacity ?? 1;
    return opacity < 1
      ? `> * { opacity: ${$solid ? 1 : opacity}; transition: opacity ${T.transitionNormal}; } &:hover > * { opacity: 1; }`
      : "";
  }}
`;

// Tells the window around a menu that the menu opened (1) or closed (-1).
const MenuContext = createContext<(by: number) => void>(() => {});

// A menu is put into document.body, so the pointer in it is not over its window for the CSS. A
// menu component calls this with whether it is open, and its window stays solid as long.
export const useOpenMenu = (isOpen: boolean) => {
  const count = useContext(MenuContext);
  useEffect(() => {
    if (!isOpen) return;
    count(1);
    return () => count(-1);
  }, [isOpen, count]);
};

type SurfaceProps = HTMLAttributes<HTMLDivElement> & { style?: CSSProperties; children?: ReactNode };

// Makes the styled surface of a window the window its menus belong to.
export const asWindow = (Surface: ComponentType<any>) =>
  forwardRef<HTMLElement, SurfaceProps>(({ children, ...rest }, ref) => {
    const [openMenus, setOpenMenus] = useState(0);
    const count = useCallback((by: number) => setOpenMenus((n) => n + by), []);
    return (
      <MenuContext.Provider value={count}>
        <Surface {...rest} ref={ref} $solid={openMenus > 0}>
          {children}
        </Surface>
      </MenuContext.Provider>
    );
  });
