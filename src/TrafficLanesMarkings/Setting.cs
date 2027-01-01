using System;
using Colossal.Core;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game;
using Game.Modding;
using Game.SceneFlow;
using Game.Settings;
using Game.UI;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Systems.Topology;

namespace TrafficLanesMarkings
{
    /// <summary>
    /// Mod settings: an on/off switch and a mesh style (vanilla or one of TLM's own) per
    /// automatic feature, segment-splitting thresholds for the marking editor, and keybinds. The
    /// options of the automatic lines apply at once (Systems/Emission/AutoLineSystem.cs).
    /// </summary>
    [FileLocation(nameof(TrafficLanesMarkings))]
    [SettingsUIGroupOrder(kEdgeGroup, kParkingGroup, kAutoMarkingsGroup, kRoadsGroup, kTrafficLightsGroup, kSignsGroup, kSegmentGroup, kSegmentDevGroup, kInterfaceGroup, kOverlayGroup, kOtherModsGroup, kMaintenanceGroup, kKeybindGroup)]
    [SettingsUIShowGroupName(kEdgeGroup, kParkingGroup, kAutoMarkingsGroup, kRoadsGroup, kTrafficLightsGroup, kSignsGroup, kSegmentGroup, kSegmentDevGroup, kInterfaceGroup, kOverlayGroup, kOtherModsGroup, kMaintenanceGroup, kKeybindGroup)]
    [SettingsUIKeyboardAction(ToggleToolbox, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleMarkingTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleTrafficLightTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleJunctionRestrictionTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleLaneConnectorTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleLaneArrowTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(TogglePrioritySignTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleSpeedLimitTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleParkingRestrictionTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleVehicleRestrictionTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleManualTrafficLightTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleTimedTrafficLightTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleAdjustRoadsTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleEditNetworkTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleJunctionShapeTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleRoadDressingTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleRoundaboutTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleTrainSignalTool, Usages.kDefaultUsage, Usages.kEditorUsage, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(SpeedLimitUp, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(SpeedLimitDown, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(SpeedLimitUnlimited, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ResetSelection, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(DedicatedTurningLanes, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(StayInLane, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(CycleMarkingStyle, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(EnterAreaMode, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(CycleAreaStyle, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(CopyMarkings, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(PasteMarkings, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(EnterSymbolMode, Usages.kToolUsage)]
    [SettingsUIKeyboardAction(ToggleUndergroundView, Usages.kToolUsage)]
    // The class name must be unique among all installed mods: ApplyAndSave() calls
    // AssetDatabase.SaveSpecificSetting(GetType().Name), which matches settings by bare type name
    // across every mod and takes the first hit. With the template name "Setting" and another
    // template-based mod installed, changes are written to the other mod's file and ours never
    // persist.
    public class TLMSetting : ModSetting
    {
        public const string kSection = "Main";
        public const string kEdgeGroup = "EdgeLine";
        public const string kParkingGroup = "ParkingMarkings";
        public const string kAutoMarkingsGroup = "AutoMarkings";
        public const string kRoadsGroup = "Roads";
        public const string kTrafficLightsGroup = "TrafficLights";
        public const string kSignsGroup = "Signs";
        public const string kSegmentGroup = "SegmentSplit";
        public const string kSegmentDevGroup = "SegmentSplitDev";
        public const string kInterfaceGroup = "Interface";
        public const string kOverlayGroup = "Overlays";
        public const string kOtherModsGroup = "OtherMods";
        public const string kMaintenanceGroup = "Maintenance";
        public const string kKeybindGroup = "Keybinds";

        // Action names. Each must match its SettingsUIKeyboardAction attribute on this class and
        // its binding property below.
        // Opens and closes the tool box, like the TLM button in the top-left row. Polled by
        // TLMToolHotkeySystem, which counts the presses for the UI.
        public const string ToggleToolbox = "ToggleToolbox";
        public const string ToggleMarkingTool = "ToggleMarkingTool";
        public const string ToggleTrafficLightTool = "ToggleTrafficLightTool";
        public const string ToggleJunctionRestrictionTool = "ToggleJunctionRestrictionTool";
        public const string ToggleLaneConnectorTool = "ToggleLaneConnectorTool";
        public const string ToggleLaneArrowTool = "ToggleLaneArrowTool";
        public const string TogglePrioritySignTool = "TogglePrioritySignTool";
        public const string ToggleSpeedLimitTool = "ToggleSpeedLimitTool";
        public const string ToggleParkingRestrictionTool = "ToggleParkingRestrictionTool";
        public const string ToggleVehicleRestrictionTool = "ToggleVehicleRestrictionTool";
        public const string ToggleManualTrafficLightTool = "ToggleManualTrafficLightTool";
        public const string ToggleTimedTrafficLightTool = "ToggleTimedTrafficLightTool";
        public const string ToggleAdjustRoadsTool = "ToggleAdjustRoadsTool";
        public const string ToggleEditNetworkTool = "ToggleEditNetworkTool";
        public const string ToggleJunctionShapeTool = "ToggleJunctionShapeTool";
        public const string ToggleRoadDressingTool = "ToggleRoadDressingTool";
        public const string ToggleRoundaboutTool = "ToggleRoundaboutTool";
        public const string ToggleTrainSignalTool = "ToggleTrainSignalTool";

        // Speed Limits: step the picked speed up or down, or pick "no limit".
        // Usages.kToolUsage; the tool enables them only while it is active.
        public const string SpeedLimitUp = "SpeedLimitUp";
        public const string SpeedLimitDown = "SpeedLimitDown";
        public const string SpeedLimitUnlimited = "SpeedLimitUnlimited";

        // Puts the selected junction (later: segment, lane) back to its defaults. Usages.kToolUsage,
        // and each tool enables it only while it is active.
        public const string ResetSelection = "ResetSelection";

        // Lane Connectors: applies the next "stay in lane" preset to the selected junction.
        // Usages.kToolUsage; the tool enables it only while it is active.
        public const string StayInLane = "StayInLane";

        // Lane Arrows: applies the next turning lane layout to the selected junction.
        // Usages.kToolUsage; the tool enables it only while it is active.
        public const string DedicatedTurningLanes = "DedicatedTurningLanes";

        // Cycles the line style for the next drawn line. This and the two actions below use
        // Usages.kToolUsage, so their keys only listen while the marking tool is active and don't
        // clash with vanilla shortcuts.
        public const string CycleMarkingStyle = "CycleMarkingStyle";

        // Starts polygon-area selection from a selected node.
        public const string EnterAreaMode = "EnterAreaMode";

        // Cycles the fill style for the next closed area.
        public const string CycleAreaStyle = "CycleAreaStyle";

        // Marking tool: copies the selected junction's markings, and pastes them on the
        // selected junction. Usages.kToolUsage; the tool enables them only while it is active.
        public const string CopyMarkings = "CopyMarkings";
        public const string PasteMarkings = "PasteMarkings";

        // Marking tool: starts or ends placing symbols and texts on lanes. Usages.kToolUsage; the
        // tool enables it only while it is active.
        public const string EnterSymbolMode = "EnterSymbolMode";

        // Every tool: switches between the surface and the underground view (UndergroundViewKey).
        // Usages.kToolUsage; a tool enables it only while it is active.
        public const string ToggleUndergroundView = "ToggleUndergroundView";

        public TLMSetting(IMod mod) : base(mod) { }

        // Vanilla ApplyAndSave() is async void: every checkbox click or pin toggle starts its own
        // read-modify-write of the settings file, and two quick changes race, so the slower task
        // can overwrite the faster one's write. ApplyAndSave isn't virtual, so instead Apply()
        // marks the state dirty and one extra save writes the final in-memory state once the UI
        // has been quiet for a couple of seconds.
        private const int kQuietFramesBeforeSave = 120; // ~2 s at 60 fps

        private bool _saveDirty;
        private int _quietFrames;
        private bool _saverRegistered;

        public override void Apply()
        {
            base.Apply();
            _saveDirty = true;
            _quietFrames = 0;
            if (_saverRegistered) return;
            _saverRegistered = true;
            MainThreadDispatcher.RegisterUpdater(SaveWhenQuiet);
        }

        // Never unregisters (returns false), so later Apply() calls reuse it. Idle cost is one
        // bool check per frame.
        private bool SaveWhenQuiet()
        {
            if (!_saveDirty) return false;
            if (++_quietFrames < kQuietFramesBeforeSave) return false;
            _saveDirty = false;
            SaveNow();
            return false;
        }

        private async void SaveNow()
        {
            try
            {
                await AssetDatabase.global.SaveSpecificSetting(GetType().Name);
                Mod.log.Debug($"settings: coalesced save landed (edge={EdgeLineEnabled}/{EdgeLineStyle}, parking={ParkingMarkingsEnabled}/{ParkingLineStyle}/{ParkingEndStyle})");
            }
            catch (Exception e)
            {
                Mod.log.Warn($"settings: coalesced save failed: {e.Message}");
            }
        }

        // Edge line: curb-side line on city roads with 3 m lanes.

        [SettingsUISection(kSection, kEdgeGroup)]
        public bool EdgeLineEnabled { get; set; } = true;

        [SettingsUISection(kSection, kEdgeGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(IsEdgeDisabled))]
        public EdgeLineStyleEnum EdgeLineStyle { get; set; } = EdgeLineStyleEnum.WhiteSolid;

        // US convention: NA-theme cities get a yellow line on the left (median) edge of one-way
        // and divided carriageways, while the white edge line stays curb-side. No explicit theme
        // check is needed: the yellow clone is based on the NA prefab and inherits its
        // ThemeObject, so EU-theme cities never spawn it.
        [SettingsUISection(kSection, kEdgeGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(IsEdgeDisabled))]
        public bool YellowLeftLineEnabled { get; set; } = true;

        // Parallel street-parking markings.

        [SettingsUISection(kSection, kParkingGroup)]
        public bool ParkingMarkingsEnabled { get; set; } = true;

        [SettingsUISection(kSection, kParkingGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(IsParkingDisabled))]
        public ParkingLineStyleEnum ParkingLineStyle { get; set; } = ParkingLineStyleEnum.WhiteDashed_G87;

        [SettingsUISection(kSection, kParkingGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(IsParkingDisabled))]
        public ParkingEndStyleEnum ParkingEndStyle { get; set; } = ParkingEndStyleEnum.WhiteSolid;

        // Markings from traffic rules (AutoMarkingSystem): stop lines and shark teeth the game
        // leaves out, solid lines before junctions where lane changing is banned, no parallel
        // parking lines where parking is banned. Applies at once: nothing here touches prefabs.
        [SettingsUISection(kSection, kAutoMarkingsGroup)]
        public bool AutoMarkingsEnabled { get; set; } = true;

        // The road types with a center turn lane in the game's road menu (TurnLaneRoadSystem).
        // They exist either way, because a city that has such roads cannot do without them. Applies
        // at once.
        [SettingsUISection(kSection, kRoadsGroup)]
        public bool TurnLaneRoadsEnabled { get; set; } = true;

        // Arrows in front of the lamps of the traffic lights whose lanes all turn the same way
        // (SignalArrowSystem, SignalArrowRenderSystem). Applies at once.
        [SettingsUISection(kSection, kTrafficLightsGroup)]
        public bool SignalArrowsEnabled { get; set; } = true;

        // The signs that stand by themselves (RoadSignSystem), by kind, how many of them, how they look
        // and how far they are drawn. All apply at once. The view distance is that of Smart Road Signs.
        [SettingsUISection(kSection, kSignsGroup)]
        public bool GuideSignsEnabled { get; set; } = true;

        [SettingsUISection(kSection, kSignsGroup)]
        public bool ExitSignsEnabled { get; set; } = true;

        [SettingsUISection(kSection, kSignsGroup)]
        public bool StreetNameSignsEnabled { get; set; } = true;

        [SettingsUISection(kSection, kSignsGroup)]
        public SignDensityEnum SignDensity { get; set; } = SignDensityEnum.Normal;

        [SettingsUISection(kSection, kSignsGroup)]
        public SignStyleEnum SignStyle { get; set; } = SignStyleEnum.CityTheme;

        [SettingsUISlider(min = 100, max = 3000, step = 100, unit = Unit.kLength)]
        [SettingsUISection(kSection, kSignsGroup)]
        public int SignViewDistance { get; set; } = 1400;

        // Segment-splitting thresholds for MarkingTopologySystem, which splits every drawn line
        // again a moment after one of them changed.
        [SettingsUISlider(min = 0.2f, max = 3f, step = 0.1f, unit = Unit.kFloatSingleFraction)]
        [SettingsUISection(kSection, kSegmentGroup)]
        public float SegmentMinLengthM { get; set; } = MarkingTopologySystem.kDefaultMinSegmentLengthM;

        [SettingsUISlider(min = 0f, max = 4f, step = 0.1f, unit = Unit.kFloatSingleFraction)]
        [SettingsUISection(kSection, kSegmentGroup)]
        public float SegmentAnchorDeadZoneM { get; set; } = MarkingTopologySystem.kDefaultEndpointMarginM;

        [SettingsUISlider(min = 0, max = 20, step = 1, unit = Unit.kInteger)]
        [SettingsUISection(kSection, kSegmentDevGroup)]
        public int SegmentMinCrossingAngleDeg { get; set; } = MarkingTopologySystem.kDefaultMinCrossingAngleDeg;

        [SettingsUISlider(min = 0.25f, max = 3f, step = 0.25f, unit = Unit.kFloatSingleFraction)]
        [SettingsUISection(kSection, kSegmentDevGroup)]
        public float SegmentHitClusterM { get; set; } = MarkingTopologySystem.kDefaultHitClusterM;

        // Interface.

        // Opacity of the icons the tools draw over the map (traffic light states and, later,
        // signs and restrictions), in percent.
        [SettingsUISlider(min = 20, max = 100, step = 5, unit = Unit.kPercentage)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public int OverlayOpacity { get; set; } = 90;

        // Size of the icons the tools draw over the map, in percent of the built-in size.
        // Applied once, in WorldIconMetrics.Scale, so the drawn size and the clickable
        // area always agree.
        [SettingsUISlider(min = 50, max = 150, step = 10, unit = Unit.kPercentage)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public int IconSize { get; set; } = 100;

        // How far TLM's windows and the tool box are see-through while the pointer is not over them,
        // in percent (windowFade in the UI's styles/interfaceStyle.tsx). At most 90, as in the first
        // game's Traffic Manager.
        [SettingsUISlider(min = 0, max = 90, step = 5, unit = Unit.kPercentage)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public int WindowTransparency { get; set; } = 0;

        public const int kMinInterfaceScale = 50;
        public const int kMaxInterfaceScale = 200;

        // Size of the tool box and of TLM's windows with their text, in percent of what the game's
        // own interface scale gives (styles/interfaceStyle.tsx). The range is that of the first
        // game's Traffic Manager.
        [SettingsUISlider(min = kMinInterfaceScale, max = kMaxInterfaceScale, step = 5, unit = Unit.kPercentage)]
        [SettingsUISection(kSection, kInterfaceGroup)]
        public int InterfaceScale { get; set; } = 100;

        // The guide of a tool, shown the first time it is opened (TLMUISystem.Guide.cs).
        [SettingsUISection(kSection, kInterfaceGroup)]
        public bool ToolGuidesEnabled { get; set; } = true;

        [SettingsUIButton]
        [SettingsUISection(kSection, kInterfaceGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(AreGuidesOff))]
        public bool ShowToolGuidesAgain
        {
            set
            {
                Mod.log.Info("settings button: show the tool guides again");
                SeenToolGuides = "";
                Apply();
            }
        }

        // Speed Limits shows and picks speeds in mph instead of km/h. Display only: limits
        // are stored in metres per second.
        [SettingsUISection(kSection, kInterfaceGroup)]
        public bool SpeedUnitMph { get; set; } = false;

        // Overlays: which tools keep showing what the player changed while the tool box is open,
        // whichever tool is active. Off by default, as in TM:PE. The eye on the tool's
        // button in the tool box flips the same switch; which belongs to which tool is in
        // PersistentOverlays.cs.

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentMarkings { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentTrafficLights { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentJunctionRestrictions { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentLaneConnectors { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentPrioritySigns { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentSpeedLimits { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentParkingRestrictions { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentVehicleRestrictions { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentManualTrafficLights { get; set; } = false;

        // The timed ones.
        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentTrafficLightPrograms { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentTrainSignals { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentLaneArrows { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentPinnedRoutes { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentEditNetwork { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentJunctionShapes { get; set; } = false;

        [SettingsUISection(kSection, kOverlayGroup)]
        public bool PersistentRoadDressing { get; set; } = false;

        // PersistentTrafficLightPrograms stood for the manual lights too until they got a switch of
        // their own; true once this settings file has been through TakeOverOldValues. Not in
        // SetDefaults, which may run before the file is read.
        [SettingsUIHidden]
        public bool ManualLightsSwitchSplit { get; set; } = false;

        /// <summary>Once, after the settings were read: what an older version saved keeps its
        /// meaning.</summary>
        public void TakeOverOldValues()
        {
            if (ManualLightsSwitchSplit) return;
            ManualLightsSwitchSplit = true;
            PersistentManualTrafficLights = PersistentTrafficLightPrograms;
        }

        // Other mods.

        // Who builds the lanes when another mod does it too (Systems/City/ModConflicts.cs). Also
        // set by the buttons of the dialog that asks. Which lane system runs is settled when the
        // game starts, so a change counts from the next start.
        [SettingsUISection(kSection, kOtherModsGroup)]
        public OtherModLanesEnum OtherModLanes { get; set; } = OtherModLanesEnum.AskMe;

        // Who runs the traffic lights when another mod does it too (ModConflicts.Lights.cs). Also
        // set by the buttons of the dialog that asks. Followed at any time, without a restart.
        [SettingsUISection(kSection, kOtherModsGroup)]
        public OtherModLightsEnum OtherModLights { get; set; } = OtherModLightsEnum.AskMe;

        // Who shapes junctions when Node Controller is installed too (ModConflicts.Shapes.cs).
        // Also set by the buttons of the dialog that asks. Followed at any time, but for giving
        // the job back: that counts from the next start.
        [SettingsUISection(kSection, kOtherModsGroup)]
        public OtherModShapesEnum OtherModShapes { get; set; } = OtherModShapesEnum.AskMe;

        // Maintenance: one-off actions on the loaded city.

        // Queued, then carried out by TrafficLightMaintenanceSystem. Level crossings keep
        // their signals. Only meaningful with a city loaded.
        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(kSection, kMaintenanceGroup)]
        [SettingsUIDisableByCondition(typeof(TLMSetting), nameof(IsNotInGame))]
        public bool RemoveAllTrafficLights
        {
            set
            {
                Mod.log.Info("settings button: remove all traffic lights");
                TrafficLightMaintenanceSystem.RequestRemoveAll();
            }
        }

        // Tools: the settings button always works, the keybind may be taken by another mod.

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateMarkingTool
        {
            set
            {
                Mod.log.Debug("settings button: activate marking tool");
                TLMToolHotkeySystem.RequestToggle(MarkingNodeToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateTrafficLightTool
        {
            set
            {
                Mod.log.Debug("settings button: activate traffic light tool");
                TLMToolHotkeySystem.RequestToggle(TrafficLightToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateJunctionRestrictionTool
        {
            set
            {
                Mod.log.Debug("settings button: activate junction restriction tool");
                TLMToolHotkeySystem.RequestToggle(JunctionRestrictionToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateLaneConnectorTool
        {
            set
            {
                Mod.log.Debug("settings button: activate lane connector tool");
                TLMToolHotkeySystem.RequestToggle(LaneConnectorToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateLaneArrowTool
        {
            set
            {
                Mod.log.Debug("settings button: activate lane arrow tool");
                TLMToolHotkeySystem.RequestToggle(LaneArrowToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivatePrioritySignTool
        {
            set
            {
                Mod.log.Debug("settings button: activate priority sign tool");
                TLMToolHotkeySystem.RequestToggle(PrioritySignToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateSpeedLimitTool
        {
            set
            {
                Mod.log.Debug("settings button: activate speed limit tool");
                TLMToolHotkeySystem.RequestToggle(SpeedLimitToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateParkingRestrictionTool
        {
            set
            {
                Mod.log.Debug("settings button: activate parking restriction tool");
                TLMToolHotkeySystem.RequestToggle(ParkingRestrictionToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateVehicleRestrictionTool
        {
            set
            {
                Mod.log.Debug("settings button: activate vehicle restriction tool");
                TLMToolHotkeySystem.RequestToggle(VehicleRestrictionToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateManualTrafficLightTool
        {
            set
            {
                Mod.log.Debug("settings button: activate manual traffic light tool");
                TLMToolHotkeySystem.RequestToggle(ManualTrafficLightToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateTimedTrafficLightTool
        {
            set
            {
                Mod.log.Debug("settings button: activate timed traffic light tool");
                TLMToolHotkeySystem.RequestToggle(TimedTrafficLightToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateAdjustRoadsTool
        {
            set
            {
                Mod.log.Debug("settings button: activate adjust roads tool");
                TLMToolHotkeySystem.RequestToggle(AdjustRoadsToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateEditNetworkTool
        {
            set
            {
                Mod.log.Debug("settings button: activate edit network tool");
                TLMToolHotkeySystem.RequestToggle(EditNetworkToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateJunctionShapeTool
        {
            set
            {
                Mod.log.Debug("settings button: activate junction shape tool");
                TLMToolHotkeySystem.RequestToggle(JunctionShapeToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateRoadDressingTool
        {
            set
            {
                Mod.log.Debug("settings button: activate road dressing tool");
                TLMToolHotkeySystem.RequestToggle(RoadDressingToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateRoundaboutTool
        {
            set
            {
                Mod.log.Debug("settings button: activate roundabout builder");
                TLMToolHotkeySystem.RequestToggle(RoundaboutToolSystem.kToolKey);
            }
        }

        [SettingsUIButton]
        [SettingsUISection(kSection, kKeybindGroup)]
        public bool ActivateTrainSignalTool
        {
            set
            {
                Mod.log.Debug("settings button: activate train signal tool");
                TLMToolHotkeySystem.RequestToggle(TrainSignalToolSystem.kToolKey);
            }
        }

        // The tool box itself, first of the key rows.
        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.B, ToggleToolbox, ctrl: true, shift: true)]
        public ProxyBinding ToggleToolboxBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.M, ToggleMarkingTool, ctrl: true)]
        public ProxyBinding ToggleMarkingToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.T, ToggleTrafficLightTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleTrafficLightToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.J, ToggleJunctionRestrictionTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleJunctionRestrictionToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.C, ToggleLaneConnectorTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleLaneConnectorToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.A, ToggleLaneArrowTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleLaneArrowToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.P, TogglePrioritySignTool, ctrl: true, shift: true)]
        public ProxyBinding TogglePrioritySignToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.L, ToggleSpeedLimitTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleSpeedLimitToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.K, ToggleParkingRestrictionTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleParkingRestrictionToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.V, ToggleVehicleRestrictionTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleVehicleRestrictionToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.N, ToggleManualTrafficLightTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleManualTrafficLightToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.G, ToggleTimedTrafficLightTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleTimedTrafficLightToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.R, ToggleAdjustRoadsTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleAdjustRoadsToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.E, ToggleEditNetworkTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleEditNetworkToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.H, ToggleJunctionShapeTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleJunctionShapeToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.D, ToggleRoadDressingTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleRoadDressingToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.O, ToggleRoundaboutTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleRoundaboutToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.I, ToggleTrainSignalTool, ctrl: true, shift: true)]
        public ProxyBinding ToggleTrainSignalToolBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Equals, SpeedLimitUp)]
        public ProxyBinding SpeedLimitUpBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Minus, SpeedLimitDown)]
        public ProxyBinding SpeedLimitDownBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Slash, SpeedLimitUnlimited)]
        public ProxyBinding SpeedLimitUnlimitedBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.D, DedicatedTurningLanes, ctrl: true)]
        public ProxyBinding DedicatedTurningLanesBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Delete, ResetSelection)]
        public ProxyBinding ResetSelectionBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.S, StayInLane, ctrl: true)]
        public ProxyBinding StayInLaneBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.Y, CycleMarkingStyle)]
        public ProxyBinding CycleMarkingStyleBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.A, EnterAreaMode)]
        public ProxyBinding EnterAreaModeBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.U, CycleAreaStyle)]
        public ProxyBinding CycleAreaStyleBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.C, CopyMarkings, ctrl: true)]
        public ProxyBinding CopyMarkingsBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.V, PasteMarkings, ctrl: true)]
        public ProxyBinding PasteMarkingsBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.T, EnterSymbolMode)]
        public ProxyBinding EnterSymbolModeBinding { get; set; }

        [SettingsUISection(kSection, kKeybindGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.PageDown, ToggleUndergroundView)]
        public ProxyBinding ToggleUndergroundViewBinding { get; set; }

        public bool IsEdgeDisabled() => !EdgeLineEnabled;
        public bool IsParkingDisabled() => !ParkingMarkingsEnabled;
        public bool AreGuidesOff() => !ToolGuidesEnabled;
        // True on the main menu and in the editors: city-wide actions have nothing to act on.
        public bool IsNotInGame() => !GameManager.instance.gameMode.IsGame();

        // Pinned styles for the in-game style dropdowns: CSV of numeric style ids, e.g. "2,6".
        // Set by the pin buttons (TogglePin* triggers in TLMUISystem) and hidden from
        // the options screen; they live here only to be persisted with the other settings.
        [SettingsUIHidden]
        public string PinnedLineStylesCsv { get; set; } = "";

        [SettingsUIHidden]
        public string PinnedAreaStylesCsv { get; set; } = "";

        // ToolKeys of the tools whose guide was shown, separated by commas (TLMUISystem.Guide.cs).
        [SettingsUIHidden]
        public string SeenToolGuides { get; set; } = "";

        // Each place below also has, as its last number, the interface scale it was set at; without
        // one that was 100 (TLMUISystem.Toolbar.cs, PlaceText).

        // Position and size of the floating tool box as "x,y,w,h" in UI pixels; empty until
        // the player first drags or resizes it. Written by the SetToolboxLayout trigger in
        // TLMUISystem.Toolbar.cs.
        [SettingsUIHidden]
        public string ToolboxLayout { get; set; } = "";

        // Position of the Speed Limits window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetSpeedPaletteLayout trigger in TLMUISystem.Speed.cs.
        [SettingsUIHidden]
        public string SpeedPaletteLayout { get; set; } = "";

        // Position of the Timed Traffic Lights window as "x,y" in UI pixels; empty until the
        // player first drags it. Written by the SetTimedLightsLayout trigger in
        // TLMUISystem.TrafficLights.cs.
        [SettingsUIHidden]
        public string TimedLightsLayout { get; set; } = "";

        // Position of the Adjust Roads panel as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetAdjustRoadsLayout trigger in
        // TLMUISystem.AdjustRoads.cs.
        [SettingsUIHidden]
        public string AdjustRoadsLayout { get; set; } = "";

        // Position of the Edit Network window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetEditNetworkLayout trigger in
        // TLMUISystem.EditNetwork.cs.
        [SettingsUIHidden]
        public string EditNetworkLayout { get; set; } = "";

        // Position of the Junction Shape window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetJunctionShapeLayout trigger in
        // TLMUISystem.JunctionShape.cs.
        [SettingsUIHidden]
        public string JunctionShapeLayout { get; set; } = "";

        // Position of the Road Dressing window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetRoadDressingLayout trigger in
        // TLMUISystem.RoadDressing.cs.
        [SettingsUIHidden]
        public string RoadDressingLayout { get; set; } = "";

        // Position of the Roundabout builder window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetRoundaboutLayout trigger in
        // TLMUISystem.Roundabout.cs.
        [SettingsUIHidden]
        public string RoundaboutLayout { get; set; } = "";

        // Position of the City settings window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetCityWindowLayout trigger in TLMUISystem.City.cs.
        [SettingsUIHidden]
        public string CityWindowLayout { get; set; } = "";

        // Position of the Export and import window as "x,y" in UI pixels; empty until the player
        // first drags it. Written by the SetCityFileLayout trigger in TLMUISystem.CityFile.cs.
        [SettingsUIHidden]
        public string CityFileLayout { get; set; } = "";

        // The folder that window last wrote to or read from; empty for TLM's own. Written in
        // TLMUISystem.CityFile.cs.
        [SettingsUIHidden]
        public string CityFileFolder { get; set; } = "";

        // Whether the tool box shows the hints panel; toggled by the "?" button on the box
        // (SetHintsVisible trigger in TLMUISystem.Overlay.cs).
        [SettingsUIHidden]
        public bool HintsVisible { get; set; } = true;

        // Whether the tool box is locked in place: no dragging or resizing. Toggled by the lock
        // button on the box (SetToolboxLocked trigger in TLMUISystem.Overlay.cs).
        [SettingsUIHidden]
        public bool ToolboxLocked { get; set; } = false;

        // Way back from TLM's copy of the game's LaneSystem (Systems/Lanes/CustomLaneSystem.cs):
        // true leaves the vanilla system running and switches TLM's lane tools off. Hidden from
        // the options screen; to enable, set "UseVanillaLaneSystem": true in
        // TrafficLanesMarkings.coc and restart the game.
        [SettingsUIHidden]
        public bool UseVanillaLaneSystem { get; set; } = false;

        // The same for TLM's copy of the game's LanesModifiedSystem
        // (Systems/Lanes/CustomLanesModifiedSystem.cs): true leaves the vanilla system running
        // and switches Vehicle Restrictions off. Set "UseVanillaLanesModifiedSystem": true in
        // TrafficLanesMarkings.coc and restart the game.
        [SettingsUIHidden]
        public bool UseVanillaLanesModifiedSystem { get; set; } = false;

        // Per-action tool, panel and rebuild messages at Debug level, for bug reports. Hidden from
        // the options screen; to enable, set "VerboseLogging": true in TrafficLanesMarkings.coc and
        // restart the game.
        [SettingsUIHidden]
        public bool VerboseLogging { get; set; } = false;

#if DEBUG
        // Developer prefab dumps at boot (RoadPrefabDumpSystem, AreasPrototypeSystem): tens of
        // thousands of log lines per start, enough for Skyve to flag the mod for extreme logging.
        // Debug builds only and hidden from the options screen; to enable, set
        // "DiagnosticDumps": true in TrafficLanesMarkings.coc and restart the game.
        [SettingsUIHidden]
        public bool DiagnosticDumps { get; set; } = false;
#endif

        public override void SetDefaults()
        {
            EdgeLineEnabled = true;
            EdgeLineStyle = EdgeLineStyleEnum.WhiteSolid;
            YellowLeftLineEnabled = true;
            ParkingMarkingsEnabled = true;
            ParkingLineStyle = ParkingLineStyleEnum.WhiteDashed_G87;
            ParkingEndStyle = ParkingEndStyleEnum.WhiteSolid;
            AutoMarkingsEnabled = true;
            TurnLaneRoadsEnabled = true;
            SignalArrowsEnabled = true;
            GuideSignsEnabled = true;
            ExitSignsEnabled = true;
            StreetNameSignsEnabled = true;
            SignDensity = SignDensityEnum.Normal;
            SignStyle = SignStyleEnum.CityTheme;
            SignViewDistance = 1400;
            SegmentMinLengthM = MarkingTopologySystem.kDefaultMinSegmentLengthM;
            SegmentAnchorDeadZoneM = MarkingTopologySystem.kDefaultEndpointMarginM;
            SegmentMinCrossingAngleDeg = MarkingTopologySystem.kDefaultMinCrossingAngleDeg;
            SegmentHitClusterM = MarkingTopologySystem.kDefaultHitClusterM;
            PinnedLineStylesCsv = "";
            PinnedAreaStylesCsv = "";
            ToolboxLayout = "";
            SpeedPaletteLayout = "";
            TimedLightsLayout = "";
            AdjustRoadsLayout = "";
            CityWindowLayout = "";
            CityFileLayout = "";
            CityFileFolder = "";
            EditNetworkLayout = "";
            JunctionShapeLayout = "";
            RoadDressingLayout = "";
            RoundaboutLayout = "";
            HintsVisible = true;
            ToolboxLocked = false;
            OverlayOpacity = 90;
            IconSize = 100;
            WindowTransparency = 0;
            InterfaceScale = 100;
            ToolGuidesEnabled = true;
            SeenToolGuides = "";
            PersistentMarkings = false;
            PersistentTrafficLights = false;
            PersistentManualTrafficLights = false;
            PersistentTrainSignals = false;
            PersistentLaneArrows = false;
            PersistentPinnedRoutes = false;
            PersistentEditNetwork = false;
            PersistentJunctionShapes = false;
            PersistentRoadDressing = false;
            PersistentJunctionRestrictions = false;
            PersistentLaneConnectors = false;
            PersistentPrioritySigns = false;
            PersistentSpeedLimits = false;
            PersistentParkingRestrictions = false;
            PersistentVehicleRestrictions = false;
            PersistentTrafficLightPrograms = false;
            OtherModLanes = OtherModLanesEnum.AskMe;
            OtherModLights = OtherModLightsEnum.AskMe;
            OtherModShapes = OtherModShapesEnum.AskMe;
            UseVanillaLanesModifiedSystem = false;
            SpeedUnitMph = false;
            UseVanillaLaneSystem = false;
            VerboseLogging = false;
#if DEBUG
            DiagnosticDumps = false;
#endif
        }

        // The styles whose names end in _G87 are TLM's own looks (Systems/Prefabs/LineMeshSystem.cs).
        // The settings file holds these names, so they stay as they are.

        /// <summary>Resolves an edge-line style to a render-prefab name (vanilla or TLM's own).</summary>
        public static string MeshName(EdgeLineStyleEnum style) => style switch
        {
            EdgeLineStyleEnum.WhiteSolid => "White Solid Line Mesh",
            EdgeLineStyleEnum.WhiteSolidThick => "White Solid Line Mesh - Thick",
            EdgeLineStyleEnum.WhiteDashed => "White Dashed Line Mesh",
            EdgeLineStyleEnum.YellowSolid => "Yellow Solid Line Mesh",
            EdgeLineStyleEnum.WhiteSolid_G87 => LineMeshSystem.kWhiteSolid,
            EdgeLineStyleEnum.WhiteDashed_G87 => LineMeshSystem.kWhiteDashed,
            EdgeLineStyleEnum.YellowSolid_G87 => LineMeshSystem.kYellowSolid,
            _ => "White Solid Line Mesh",
        };

        /// <summary>Resolves a longitudinal parking-line style to a render-prefab name (vanilla or TLM's own).</summary>
        public static string MeshName(ParkingLineStyleEnum style) => style switch
        {
            ParkingLineStyleEnum.WhiteDashedDense => "White Dashed Line Mesh - Dense",
            ParkingLineStyleEnum.WhiteDashed => "White Dashed Line Mesh",
            ParkingLineStyleEnum.WhiteSolid => "White Solid Line Mesh",
            ParkingLineStyleEnum.YellowDashed => "Yellow Dashed Line Mesh - Long",
            ParkingLineStyleEnum.YellowSolid => "Yellow Solid Line Mesh",
            ParkingLineStyleEnum.WhiteSolid_G87 => LineMeshSystem.kWhiteSolid,
            ParkingLineStyleEnum.WhiteDashed_G87 => LineMeshSystem.kWhiteDashed,
            ParkingLineStyleEnum.YellowSolid_G87 => LineMeshSystem.kYellowSolid,
            ParkingLineStyleEnum.YellowDashed_G87 => LineMeshSystem.kYellowDashed,
            ParkingLineStyleEnum.BlueSolid_G87 => LineMeshSystem.kBlueSolid,
            ParkingLineStyleEnum.BlueDashed_G87 => LineMeshSystem.kBlueDashed,
            _ => "White Dashed Line Mesh - Dense",
        };

        /// <summary>Resolves an end-tick style to a render-prefab name (vanilla or TLM's own); null means no end ticks.</summary>
        public static string MeshName(ParkingEndStyleEnum style) => style switch
        {
            ParkingEndStyleEnum.None => null,
            ParkingEndStyleEnum.WhiteSolid => "White Solid Line Mesh",
            ParkingEndStyleEnum.WhiteSolidThick => "White Solid Line Mesh - Thick",
            ParkingEndStyleEnum.WhiteTerminal_G87 => LineMeshSystem.kWhiteTick,
            ParkingEndStyleEnum.YellowTerminal_G87 => LineMeshSystem.kYellowTick,
            ParkingEndStyleEnum.BlueSolid_G87 => LineMeshSystem.kBlueSolid,
            _ => "White Solid Line Mesh",
        };

        // Saved in the settings file: only add at the end.
        public enum OtherModLanesEnum
        {
            /// <summary>The other mod builds them this session, and a dialog asks.</summary>
            AskMe,
            /// <summary>The other mod builds them; TLM does markings only.</summary>
            OtherMod,
            /// <summary>TLM builds them; the other mod's lane builder is switched off.</summary>
            TLM,
        }

        // Saved in the settings file: only add at the end.
        public enum OtherModLightsEnum
        {
            /// <summary>Both run, and a dialog asks.</summary>
            AskMe,
            /// <summary>The other mod runs them; TLM's manual and timed lights are off.</summary>
            OtherMod,
            /// <summary>TLM and the game run them; the other mod's light systems are switched off.</summary>
            TLM,
            /// <summary>Both run, and nothing is asked.</summary>
            Both,
        }

        // Saved in the settings file: only add at the end.
        public enum OtherModShapesEnum
        {
            /// <summary>Both run, and a dialog asks.</summary>
            AskMe,
            /// <summary>The other mod shapes junctions; TLM's Junction Shape tool is off.</summary>
            OtherMod,
            /// <summary>TLM shapes them; the other mod's systems that change roads are switched off
            /// and the game's own is on again.</summary>
            TLM,
        }

        // Saved in the settings file: only add at the end.
        public enum SignDensityEnum
        {
            /// <summary>No signs further ahead of an exit, and street names at one corner.</summary>
            Few,
            Normal,
            /// <summary>Two signs further ahead of an exit, and street names at every corner where the
            /// game has a street sign.</summary>
            Many,
        }

        // Saved in the settings file: only add at the end.
        public enum SignStyleEnum
        {
            /// <summary>American signs in a North American city, European ones in any other.</summary>
            CityTheme,
            American,
            European,
        }

        // The names of the three style lists below are part of the names of the lines painted with
        // them (EdgeLineCloneSystem, ParkingLineCloneSystem), which cities save: only add at the end.

        public enum EdgeLineStyleEnum
        {
            WhiteSolid,
            WhiteSolidThick,
            WhiteDashed,
            YellowSolid,
            WhiteSolid_G87,
            WhiteDashed_G87,
            YellowSolid_G87,
        }

        public enum ParkingLineStyleEnum
        {
            WhiteDashedDense,
            WhiteDashed,
            WhiteSolid,
            YellowDashed,
            YellowSolid,
            WhiteSolid_G87,
            WhiteDashed_G87,
            YellowSolid_G87,
            YellowDashed_G87,
            BlueSolid_G87,
            BlueDashed_G87,
        }

        public enum ParkingEndStyleEnum
        {
            None,
            WhiteSolid,
            WhiteSolidThick,
            WhiteTerminal_G87,
            YellowTerminal_G87,
            BlueSolid_G87,
        }
    }
}
