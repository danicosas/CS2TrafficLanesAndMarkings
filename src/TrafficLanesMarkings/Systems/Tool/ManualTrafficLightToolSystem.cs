using System.Collections.Generic;
using Game.City;
using Game.Input;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Manual Traffic Lights: select a junction with lights and switch each of its lights by
    /// clicking it. Every road shows a light per way through the junction that exists and
    /// one for its crossing. Buses in a bus lane and trams on their own track can be given lights
    /// of their own with the sign behind the car lights (SignalItems). Selecting a junction
    /// puts it under manual control with the vehicle lights it shows at that moment; its
    /// crossings follow them until the player takes one by hand. It stays as set when the tool closes, until the
    /// player gives it back to the game (the AUTO icon in its middle, or the reset key).
    ///
    /// Internally a <see cref="TrafficLightProgram"/> of kind Manual: one step that never
    /// advances (TrafficLightProgramUtils, TrafficLightProgramSystem). A junction with a
    /// timed program is left to Timed Traffic Lights.
    ///
    /// Right-click or Esc deselects, then closes the tool.
    /// </summary>
    public partial class ManualTrafficLightToolSystem : TLMToolSystemBase
    {
        public const string kToolKey = "manualTrafficLights";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "manualTrafficLights";
        public const string kHintSelected = "manualTrafficLights.selected";
        public const string kMessageNoLights = "trafficLightPrograms.noLights";
        public const string kMessageBridge = "trafficLightPrograms.bridge";
        public const string kMessageTimed = "manualTrafficLights.timed";

        private const float kRefreshSeconds = 0.5f;
        private const float kRefreshCameraMove = 25f;
        private const int kFastRefreshFrames = 45;

        public override string toolID => nameof(TrafficLanesMarkings) + ".ManualTrafficLightTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleManualTrafficLightTool;
        public override string HintKey => _selected != Entity.Null ? kHintSelected : kHint;

        private CityConfigurationSystem _cityConfigurationSystem;
        private EntityQuery _programQuery;
        private ProxyAction _resetAction;

        private Entity _selected;
        private readonly List<SignalApproach> _approaches = new List<SignalApproach>();
        private readonly List<SignalItem> _items = new List<SignalItem>();
        private readonly List<float3> _positions = new List<float3>();
        // Index into _items, or _items.Count for the AUTO icon; -1 for none.
        private int _hoveredItem = -1;
        private Entity _hoveredJunction;
        private JunctionLightState _hoveredState;

        private readonly List<SignalMarker> _markers = new List<SignalMarker>();
        private float3 _markersCenter;
        private float _nextRefreshTime;
        private int _fastRefreshFrames;

        private bool LeftHandTraffic => _cityConfigurationSystem.leftHandTraffic;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _programQuery = GetEntityQuery(SignalItems.ProgramQueryDesc());
            if (Mod.Settings != null)
                _resetAction = Mod.Settings.GetAction(TLMSetting.ResetSelection);
        }

        protected override void OnToolActivated()
        {
            Deselect();
            _hoveredJunction = Entity.Null;
            _nextRefreshTime = 0f;
        }

        protected override void OnToolDeactivated()
        {
            Deselect();
            _hoveredJunction = Entity.Null;
            if (_resetAction != null) _resetAction.shouldBeEnabled = false;
        }

        protected override void OnViewSwitched() => _nextRefreshTime = 0f;

        private void Deselect()
        {
            _selected = Entity.Null;
            _approaches.Clear();
            _items.Clear();
            _positions.Clear();
            _hoveredItem = -1;
        }

        private bool IsManual(Entity node)
            => TrafficLightProgramUtils.HasProgram(EntityManager, node)
               && TrafficLightProgramUtils.Get(EntityManager, node).kind == TrafficLightProgramKind.Manual;

        protected override void OnToolUpdate()
        {
            // Every frame: see the note on shared actions in todo.md 2.3.
            if (_resetAction != null) _resetAction.shouldBeEnabled = true;

            // The selected junction can lose its lights or its program under the tool.
            _items.Clear();
            _positions.Clear();
            if (_selected != Entity.Null)
            {
                if (IsManual(_selected) && TrafficLightProgramUtils.CollectApproaches(EntityManager, _selected, _approaches))
                {
                    SignalItems.Build(EntityManager, _selected, _approaches, 0, LeftHandTraffic, _items);
                    for (int i = 0; i < _items.Count; i++) _positions.Add(_items[i].position);
                    _positions.Add(EntityManager.GetComponentData<Node>(_selected).m_Position);
                }
                else Deselect();
            }
            _hoveredItem = SignalItems.HitTest(_positions);

            _hoveredJunction = Entity.Null;
            _hoveredState = JunctionLightState.NotEligible;
            if (_hoveredItem < 0)
            {
                Entity junction = ResolveHoveredJunction();
                var state = TrafficLightUtils.GetState(EntityManager, junction);
                if (junction != _selected && state != JunctionLightState.NotEligible && state != JunctionLightState.Roundabout)
                {
                    _hoveredJunction = junction;
                    _hoveredState = state;
                }
            }

            if (_selected != Entity.Null && _resetAction != null && _resetAction.WasPerformedThisFrame())
            {
                TrafficLightProgramUtils.Remove(EntityManager, _selected);
                Deselect();
                _fastRefreshFrames = kFastRefreshFrames;
            }

            if (RightClicked)
            {
                if (_selected != Entity.Null) Deselect();
                else CloseTool();
            }
        }

        protected override void OnClick()
        {
            if (_hoveredItem >= 0 && _selected != Entity.Null)
            {
                if (_hoveredItem >= _items.Count)
                {
                    TrafficLightProgramUtils.Remove(EntityManager, _selected);
                    Deselect();
                }
                else
                {
                    string refusal = SignalItems.Click(EntityManager, _selected, 0, _items[_hoveredItem], LeftHandTraffic);
                    if (refusal != null) ShowMessage(refusal);
                }
                _fastRefreshFrames = kFastRefreshFrames;
                return;
            }
            if (_hoveredJunction == Entity.Null) return;
            if (!TrafficLightProgramUtils.CanHaveProgram(EntityManager, _hoveredJunction))
            {
                // A crossing of a road and a train or metro track can have a program.
                ShowMessage(_hoveredState == JunctionLightState.LevelCrossing ? kMessageBridge : kMessageNoLights);
                return;
            }
            if (TrafficLightProgramUtils.HasProgram(EntityManager, _hoveredJunction) && !IsManual(_hoveredJunction))
            {
                ShowMessage(kMessageTimed);
                return;
            }
            if (!IsManual(_hoveredJunction) && !TrafficLightProgramUtils.CreateManual(EntityManager, _hoveredJunction)) return;
            _selected = _hoveredJunction;
            _hoveredJunction = Entity.Null;
            _fastRefreshFrames = kFastRefreshFrames;
            log.Debug($"ManualTrafficLightToolSystem: selected node {_selected.Index}");
        }

        protected override bool StepBack()
        {
            if (_selected == Entity.Null) return false;
            Deselect();
            return true;
        }

        // Right-click is handled in OnToolUpdate through RightClicked, which tells a click
        // from a camera drag.
        protected override bool OnSecondaryClick() => false;

        public override void CollectRings(List<HoverRing> rings)
        {
            if (_selected != Entity.Null && EntityManager.HasComponent<Node>(_selected))
            {
                rings.Add(new HoverRing
                {
                    position = EntityManager.GetComponentData<Node>(_selected).m_Position,
                    diameter = JunctionUtils.RingDiameter(EntityManager, _selected),
                    style = HoverRingStyle.Selected,
                });
            }
            if (_hoveredJunction != Entity.Null && EntityManager.HasComponent<Node>(_hoveredJunction))
            {
                bool usable = TrafficLightProgramUtils.CanHaveProgram(EntityManager, _hoveredJunction);
                rings.Add(new HoverRing
                {
                    position = EntityManager.GetComponentData<Node>(_hoveredJunction).m_Position,
                    diameter = JunctionUtils.RingDiameter(EntityManager, _hoveredJunction),
                    style = !usable ? HoverRingStyle.Locked : (applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal),
                });
            }
        }

        public override void CollectIcons(OverlayLevel level, float3 cameraPosition, List<WorldIcon> icons)
        {
            // Persistent: the markers of the junctions under manual control. While Timed Traffic
            // Lights is open it shows them itself, with its own.
            if (level == OverlayLevel.Persistent && (!PersistentOverlays.IsOn(kToolKey) || m_ToolSystem.activeTool is TimedTrafficLightToolSystem)) return;
            for (int i = 0; i < _items.Count; i++)
            {
                icons.Add(new WorldIcon { id = _items[i].id, position = _items[i].position, kind = _items[i].icon, highlight = i == _hoveredItem });
            }
            if (_selected != Entity.Null && _positions.Count > _items.Count)
            {
                icons.Add(new WorldIcon
                {
                    id = SignalItems.IconId(_selected, SignalItems.kAutoSlot),
                    position = _positions[_items.Count],
                    kind = WorldIconKind.SignalAuto,
                    highlight = _hoveredItem == _items.Count,
                });
            }

            RefreshMarkers(cameraPosition);
            for (int i = 0; i < _markers.Count; i++)
            {
                if (_markers[i].node == _selected) continue;
                if (level == OverlayLevel.Persistent && _markers[i].icon != WorldIconKind.SignalProgramManual) continue;
                icons.Add(new WorldIcon { id = SignalItems.IconId(_markers[i].node, SignalItems.kMarkerSlot), position = _markers[i].position, kind = _markers[i].icon });
            }
        }

        private void RefreshMarkers(float3 cameraPosition)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool fast = _fastRefreshFrames > 0;
            if (fast) _fastRefreshFrames--;
            bool moved = math.distancesq(cameraPosition, _markersCenter) > kRefreshCameraMove * kRefreshCameraMove;
            if (!fast && !moved && now < _nextRefreshTime) return;
            _nextRefreshTime = now + kRefreshSeconds;
            _markersCenter = cameraPosition;
            SignalItems.CollectMarkers(EntityManager, _programQuery, cameraPosition, _markers);
        }
    }
}
