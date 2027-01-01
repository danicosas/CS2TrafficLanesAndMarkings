// Design tokens shared by the React components and the styled templates: the look of the game's
// own panels and controls.
//
// Whatever the game has a CSS variable for points at that variable (they are defined in
// Cities2_Data/Content/Game/UI/index.css), so TLM's windows follow the player's interface
// style, its colours, the interface transparency and the text scale. cohtml ignores
// var(--x, fallback) fallbacks, so every variable used here must exist in the game's sheet, for
// every interface style (":root" there).
//
// cohtml rejects var() inside shorthand declarations (background, border, border-color,
// border-radius; Player.log says "Custom CSS expressions are not supported in shorthand
// declaration"): tokens with a variable go into longhands only, through the helpers in
// mixins.ts where one value has four of them.
//
// The literals are what the game has no variable for, and the colours that carry a meaning: those
// also feed SVG attributes (Icon stroke), where var() does not resolve.

export const tokens = {
  // Panels: the header and the content of the game's default panel
  // (game-ui/common/panel/themes/default.module.scss), with its blur and corners.
  colorPanelHeader:    "var(--panelColorDark)",
  colorPanelBody:      "var(--panelColorNormal)",
  panelGradient:       "linear-gradient(var(--panelGradientStart), var(--panelGradientEnd))",
  panelBlur:           "var(--panelBlur)",
  panelRadius:         "var(--panelRadius)",
  colorPanelTitle:     "var(--accentColorNormal)",

  // Groups and rows inside a panel.
  colorRowBg:          "var(--sectionBackgroundColor)",
  colorRowBgHover:     "var(--hoverColorBright)",
  colorDivider:        "var(--dividerColor)",

  // Buttons: those of the game's tool options (tool-button-new.module.scss).
  colorBtnBg:          "var(--toolbarButtonColor)",
  colorBtnBgHover:     "var(--toolbarButtonColor-hover)",
  colorBtnBgPressed:   "var(--toolbarButtonColor-pressed)",
  // What is active or picked. In the game's default style this is its colour for selected
  // buttons (--selectedColor); unlike that one it follows the player's interface style.
  colorActive:         "var(--accentColorDark)",
  colorActiveHover:    "var(--accentColorDark-hover)",
  // Text and icons on colorActive.
  colorTextOnActive:   "#F0FBFF",
  colorAccent:         "var(--accentColorNormal)",
  colorAccentLight:    "var(--accentColorLight)",

  // Fields, dropdowns and their menus: those of the game's options
  // (game-ui/menu/themes/dropdown.module.scss). Their text colour belongs to their ground: in the
  // bright style both change.
  colorFieldBg:        "var(--menuControl1)",
  colorFieldBgHover:   "var(--menuControl1--hover)",
  colorFieldBorder:    "var(--menuControlBorder)",
  colorFieldText:      "var(--menuText1Normal)",
  colorMenuBg:         "var(--menuControl2)",
  colorMenuHover:      "var(--menuHoverColor)",
  colorMenuText:       "rgba(255, 255, 255, 0.9)",
  // Behind the small pictures of styles, which are drawn for a dark ground.
  colorSwatchBg:       "var(--commonBlack)",

  // Tooltips (tooltip-renderer.module.scss).
  colorTooltipBg:      "var(--tooltipColor)",
  tooltipFilter:       "var(--tooltipFilter)",

  // Text. Muted and dim are the game's text colour (#F0FBFF) with less opacity: its own
  // variables for lesser text are either as bright as the main one or too dark for a panel of the
  // bright style.
  colorTextPrimary:    "var(--normalTextColor)",
  colorTextMuted:      "rgba(240, 251, 255, 0.72)",
  colorTextDim:        "rgba(240, 251, 255, 0.5)",

  colorBorderMid:      "rgba(255, 255, 255, 0.3)",
  colorBorderStrong:   "rgba(255, 255, 255, 0.5)",

  // Meanings: the values of the game's --negativeColor, --positiveColor and --warningColor, which
  // are the same in every interface style.
  colorDanger:         "#e95f4a",
  colorDangerSoft:     "rgba(233, 95, 74, 0.3)",
  colorSuccess:        "#8bdb46",
  colorWarning:        "#ffa42d",
  colorStatusBg:       "rgba(20, 27, 34, 0.6)",

  // Spacing.
  // In cohtml 1rem is one game-coordinate pixel, not 1/16 of the root font size. The
  // game scales rem with display DPI and the UI scale setting, so rem everywhere keeps
  // the panel in step with that setting; px stays fixed and is wrong on 4K.
  space1:  "4rem",
  space2:  "8rem",
  space3:  "12rem",

  // Corners of controls, as the game's tool buttons and fields have them. Those of a panel are
  // panelRadius.
  radiusSm: "3rem",
  radiusMd: "4rem",

  // Typography.
  // The game's own sizes, which follow the player's text scale. Never set font-family: cohtml
  // has no Arial, sans-serif, monospace or Roboto, and any family override, even the generic
  // "monospace", renders as empty squares. For aligned digit columns use
  // `font-variant-numeric: tabular-nums` instead of monospace.
  fontSizeSm:  "var(--fontSizeXS)", // 12rem: notes, headings of groups, buttons
  fontSizeMd:  "var(--fontSizeS)",  // 14rem: text
  fontSizeLg:  "var(--fontSizeM)",  // 16rem: titles
  fontWeightBold:  "bold",
  lineHeightTight: "1.2",
  lineHeightBase:  "1.35",

  // Motion. cohtml does not support every easing curve, so only ease and ease-out are used.
  transitionFast:   "0.1s ease",
  transitionNormal: "0.18s ease-out",

  // The highest body of a window: with its title bar it leaves the game's bottom toolbar visible
  // on most screens. What does not fit scrolls.
  bodyMaxHeight: "756rem",
} as const;

export type Token = keyof typeof tokens;
