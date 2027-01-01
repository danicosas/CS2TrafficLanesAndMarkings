using System.Collections.Generic;
using Game.City;
using Game.Input;
using Game.Net;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>The buttons of the Junction Shape window that set the values of several road ends
    /// at once; the numbers are part of the UI contract (hooks/useJunctionShape.ts).</summary>
    public enum JunctionShapeAction
    {
        MakeFlat = 0,
        /// <summary>The junction follows the slope of the two selected roads, or of its two
        /// largest.</summary>
        MakeSloped = 1,
        /// <summary>The first selected road is lined up with the second, or with its own other
        /// end when it is the only one.</summary>
        LineUpLeft = 2,
        LineUpRight = 3,
        /// <summary>The selected roads, or all, are cut straight across.</summary>
        Square = 4,
        /// <summary>The next three: JunctionAlignUtils.ShiftAlong.</summary>
        ShiftFromNearby = 5,
        ShiftFromJunctions = 6,
        ShiftSame = 7,
    }

    /// <summary>
    /// Junction Shape: select a junction, then set per road end how far it sits back from the
    /// junction, how far it is moved sideways, how far it is turned, how it meets the junction in
    /// height, how wide it is and how far it tilts, in the tool's window
    /// (mods/junction-shape-panel.tsx). The values and what they do:
    /// <see cref="Components.RoadEndShape"/>, <see cref="Geometry.RoadEndCurve"/>,
    /// <see cref="Geometry.JunctionHeights"/>, <see cref="Geometry.RoadEndSection"/>. The node type
    /// chosen at the top of the window decides which of them the player can set and what the
    /// junction is for (<see cref="JunctionTypeUtils"/>). Road ends can be selected in the window
    /// for the buttons that line roads up (<see cref="JunctionAlignUtils"/>).
    ///
    /// The window's buttons are carried out in the tool's next update: a UI trigger runs outside
    /// the phases where a road can be tagged for a rebuild.
    ///
    /// Works with either lane system, only a U-turn node needs TLM's own. Right-click or Esc
    /// deselects, then closes the tool. The reset key takes the type and all values of the selected
    /// junction back.
    /// </summary>
    public partial class JunctionShapeToolSystem : TLMToolSystemBase
    {
        public const string kToolKey = "junctionShape";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "junctionShape";
        public const string kHintSelected = "junctionShape.selected";
        public const string kMessageRoundabout = "junctionShape.roundabout";
        public const string kMessageLevelCrossing = "junctionShape.levelCrossing";
        public const string kMessageFixedSize = "junctionShape.fixedSize";
        public const string kMessageOwned = "junctionShape.owned";
        public const string kMessagePreview = "junctionShape.preview";
        public const string kMessageOutside = "junctionShape.outside";
        public const string kMessageAtClosest = "junctionShape.atClosest";
        public const string kMessageTooShort = "junctionShape.tooShort";
        public const string kMessageShiftLimit = "junctionShape.shiftLimit";
        public const string kMessageLocked = "junctionShape.locked";
        public const string kMessageNothing = "junctionShape.nothingToChange";
        public const string kMessageByType = "junctionShape.byType";
        public const string kMessageNoUTurn = "junctionShape.noUTurn";
        public const string kMessageMedianClosed = "junctionShape.medianClosed";

        private const float kEndRingMargin = 2f;
        private const int kMaxPicked = 2;

        /// <summary>A value the window asked for.</summary>
        private struct ValueRequest
        {
            public Entity edge;
            public RoadEndValue kind;
            public float value;
        }

        public override string toolID => nameof(TrafficLanesMarkings) + ".JunctionShapeTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleJunctionShapeTool;
        public override string HintKey => _selected != Entity.Null ? kHintSelected : kHint;

        /// <summary>The selected junction, or Entity.Null.</summary>
        public Entity Selected => _selected;
        /// <summary>The road ends of the selected junction, as of this frame.</summary>
        public IReadOnlyList<JunctionRoadEnd> Ends => _ends;
        /// <summary>The roads selected in the window, at most two, in the order they were
        /// picked.</summary>
        public IReadOnlyList<Entity> Picked => _picked;
        /// <summary>The node type of the selected junction, the types it can have and what the
        /// player can set under its own, as of this frame.</summary>
        public JunctionTypeKind NodeType => _type;
        public IReadOnlyList<JunctionTypeKind> NodeTypes => _types;
        public JunctionTypeRights Rights => _rights;
        /// <summary>The type is the player's choice.</summary>
        public bool NodeTypeChosen => _selected != Entity.Null && JunctionTypeUtils.IsChosen(EntityManager, _selected);

        private CityConfigurationSystem _cityConfigurationSystem;
        private ProxyAction _resetAction;
        private Entity _selected;
        private readonly List<JunctionRoadEnd> _ends = new List<JunctionRoadEnd>();
        private Entity _hoveredJunction;
        // Why a click on the hovered junction would be refused: a message key, or null.
        private string _refusal;
        // The road whose row the cursor is on in the window, as Entity.Index; -1 for none.
        private int _hoveredRow = -1;
        private readonly List<ValueRequest> _requests = new List<ValueRequest>();
        private readonly List<Entity> _picked = new List<Entity>();
        private readonly List<JunctionShapeAction> _actions = new List<JunctionShapeAction>();
        // Roads whose end is being cut straight; see JunctionAlignUtils.Square.
        private readonly List<Entity> _square = new List<Entity>();
        private bool _squareChanged;
        private bool _resetRequested;
        private JunctionTypeKind _type;
        private readonly List<JunctionTypeKind> _types = new List<JunctionTypeKind>();
        private JunctionTypeRights _rights;
        // The type a button of the window asked for; None for none.
        private JunctionTypeKind _requestedType;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            // Stays disabled until the tool is active, so its key is not intercepted elsewhere.
            if (Mod.Settings != null)
                _resetAction = Mod.Settings.GetAction(TLMSetting.ResetSelection);
        }

        protected override void OnToolActivated()
        {
            Deselect();
            _hoveredJunction = Entity.Null;
        }

        protected override void OnToolDeactivated()
        {
            Deselect();
            _hoveredJunction = Entity.Null;
            if (_resetAction != null) _resetAction.shouldBeEnabled = false;
        }

        private void Deselect()
        {
            _selected = Entity.Null;
            _ends.Clear();
            _requests.Clear();
            _picked.Clear();
            _actions.Clear();
            _square.Clear();
            _resetRequested = false;
            _requestedType = JunctionTypeKind.None;
            _type = JunctionTypeKind.None;
            _types.Clear();
            _rights = default;
            _hoveredRow = -1;
        }

        /// <summary>One of the node types in the window.</summary>
        public void RequestType(JunctionTypeKind kind)
        {
            if (_selected != Entity.Null) _requestedType = kind;
        }

        /// <summary>A value typed or stepped in the window, for the road with this
        /// Entity.Index.</summary>
        public void SetValue(int edgeIndex, RoadEndValue kind, float value)
        {
            for (int i = 0; i < _ends.Count; i++)
            {
                if (_ends[i].edge.Index == edgeIndex) _requests.Add(new ValueRequest { edge = _ends[i].edge, kind = kind, value = value });
            }
        }

        /// <summary>Selects the road with this Entity.Index in the window, or deselects it. A
        /// third one takes the place of the second.</summary>
        public void TogglePick(int edgeIndex)
        {
            for (int i = 0; i < _ends.Count; i++)
            {
                if (_ends[i].edge.Index != edgeIndex || _picked.Remove(_ends[i].edge)) continue;
                if (_picked.Count == kMaxPicked) _picked.RemoveAt(kMaxPicked - 1);
                _picked.Add(_ends[i].edge);
            }
        }

        /// <summary>One of the window's buttons for several road ends.</summary>
        public void Request(JunctionShapeAction action)
        {
            if (_selected != Entity.Null) _actions.Add(action);
        }

        /// <summary>The window's reset button.</summary>
        public void RequestReset() => _resetRequested = _selected != Entity.Null;

        public void SetHoveredRow(int edgeIndex) => _hoveredRow = edgeIndex;

        protected override void OnToolUpdate()
        {
            // Every frame: another tool that shares the action can switch it off after this one
            // was activated.
            if (_resetAction != null) _resetAction.shouldBeEnabled = true;

            // The selected junction can disappear or change under the tool.
            if (_selected != Entity.Null && JunctionShapeUtils.GetChangeRefusal(EntityManager, _selected) != JunctionShapeRefusal.None)
                Deselect();
            if (_selected != Entity.Null)
            {
                CarryOut();
                Describe();
                _picked.RemoveAll(road => !_ends.Exists(end => end.edge == road));
            }

            _hoveredJunction = Entity.Null;
            _refusal = null;
            Entity junction = ResolveHoveredJunction();
            if (junction != Entity.Null && junction != _selected)
            {
                var refusal = JunctionShapeUtils.GetChangeRefusal(EntityManager, junction);
                if (refusal != JunctionShapeRefusal.NotJunction)
                {
                    _hoveredJunction = junction;
                    _refusal = MessageOf(refusal);
                }
            }

            if (RightClicked)
            {
                if (_selected != Entity.Null) Deselect();
                else CloseTool();
            }
        }

        private void Describe()
        {
            JunctionShapeUtils.CollectEnds(EntityManager, _selected, _ends);
            _type = JunctionTypeUtils.Get(EntityManager, _selected, _types, out _rights);
        }

        private void CarryOut()
        {
            if (_requestedType != JunctionTypeKind.None) CarryOut(_requestedType);
            _requestedType = JunctionTypeKind.None;

            for (int i = 0; i < _requests.Count; i++)
            {
                var request = _requests[i];
                var change = JunctionShapeUtils.SetValue(EntityManager, _selected, request.edge, request.kind, request.value);
                log.Debug($"JunctionShapeToolSystem: node {_selected.Index} edge {request.edge.Index} {request.kind} {request.value:0.0}: {change}");
                Tell(change);
            }
            _requests.Clear();

            for (int i = 0; i < _actions.Count; i++) CarryOut(_actions[i]);
            _actions.Clear();
            bool square = _square.Count > 0;
            for (int i = _square.Count - 1; i >= 0; i--)
            {
                var change = JunctionAlignUtils.Square(EntityManager, _selected, _square[i], _ends.Count > 1, out bool again);
                Tell(change);
                _squareChanged |= change != RoadEndChange.Unchanged;
                if (!again) _square.RemoveAt(i);
            }
            if (square && _square.Count == 0 && !_squareChanged) ShowMessage(kMessageNothing);

            if (_resetRequested || (_resetAction != null && _resetAction.WasPerformedThisFrame()))
            {
                JunctionTypeUtils.Reset(EntityManager, _selected, _cityConfigurationSystem.leftHandTraffic);
                int changed = JunctionShapeUtils.ResetJunction(EntityManager, _selected);
                log.Debug($"JunctionShapeToolSystem: reset node {_selected.Index}, {changed} road ends changed");
            }
            _resetRequested = false;
        }

        private void CarryOut(JunctionTypeKind type)
        {
            if (type == JunctionTypeKind.UTurn && !JunctionTypeUtils.CanTurnRound)
            {
                ShowMessage(kMessageNoUTurn);
                return;
            }
            if (type == JunctionTypeKind.UTurn && JunctionTypeUtils.IsMedianClosed(EntityManager, _selected))
            {
                ShowMessage(kMessageMedianClosed);
                return;
            }
            bool changed = JunctionTypeUtils.Set(EntityManager, _selected, type, _cityConfigurationSystem.leftHandTraffic);
            log.Debug($"JunctionShapeToolSystem: node {_selected.Index} type {type}: {(changed ? "set" : "not set")}");
        }

        private void CarryOut(JunctionShapeAction action)
        {
            int changed = 0;
            switch (action)
            {
                case JunctionShapeAction.MakeFlat:
                    changed = JunctionShapeUtils.MakeFlat(EntityManager, _selected);
                    break;
                case JunctionShapeAction.MakeSloped:
                    bool pair = _picked.Count == kMaxPicked;
                    changed = JunctionShapeUtils.MakeSloped(EntityManager, _selected, pair ? _picked[0] : Entity.Null, pair ? _picked[1] : Entity.Null);
                    break;
                case JunctionShapeAction.LineUpLeft:
                case JunctionShapeAction.LineUpRight:
                    if (_picked.Count == 0) return;
                    var change = JunctionAlignUtils.LineUp(EntityManager, _selected, _picked[0], _picked.Count > 1 ? _picked[1] : Entity.Null, action == JunctionShapeAction.LineUpLeft);
                    Tell(change);
                    // Any other outcome has a message of its own.
                    changed = change == RoadEndChange.Unchanged ? 0 : 1;
                    break;
                case JunctionShapeAction.Square:
                    _square.Clear();
                    _squareChanged = false;
                    for (int i = 0; i < _ends.Count; i++)
                    {
                        // Among all roads, one that cannot be changed is no reason for a message.
                        if (_picked.Count > 0 ? _picked.Contains(_ends[i].edge) : _ends[i].locked == RoadEndLock.None) _square.Add(_ends[i].edge);
                    }
                    changed = _square.Count;
                    break;
                default:
                    changed = JunctionAlignUtils.ShiftAlong(EntityManager, _selected,
                        action == JunctionShapeAction.ShiftFromNearby, action == JunctionShapeAction.ShiftSame, _picked.Count > 0 ? _picked[0] : Entity.Null);
                    break;
            }
            if (changed == 0) ShowMessage(kMessageNothing);
            log.Debug($"JunctionShapeToolSystem: node {_selected.Index} {action}: {changed} road ends");
        }

        private void Tell(RoadEndChange change)
        {
            switch (change)
            {
                case RoadEndChange.AtClosest:
                    ShowMessage(kMessageAtClosest);
                    break;
                case RoadEndChange.TooShort:
                    ShowMessage(kMessageTooShort);
                    break;
                case RoadEndChange.AtShiftLimit:
                    ShowMessage(kMessageShiftLimit);
                    break;
                case RoadEndChange.Locked:
                    ShowMessage(kMessageLocked);
                    break;
                case RoadEndChange.ByType:
                    ShowMessage(kMessageByType);
                    break;
            }
        }

        private static string MessageOf(JunctionShapeRefusal refusal)
        {
            switch (refusal)
            {
                case JunctionShapeRefusal.Roundabout: return kMessageRoundabout;
                case JunctionShapeRefusal.LevelCrossing: return kMessageLevelCrossing;
                case JunctionShapeRefusal.FixedSize: return kMessageFixedSize;
                case JunctionShapeRefusal.Owned: return kMessageOwned;
                case JunctionShapeRefusal.Preview: return kMessagePreview;
                case JunctionShapeRefusal.OutsideConnection: return kMessageOutside;
                default: return null;
            }
        }

        protected override void OnClick()
        {
            if (_hoveredJunction == Entity.Null) return;
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            Deselect();
            _selected = _hoveredJunction;
            _hoveredJunction = Entity.Null;
            Describe();
            log.Debug($"JunctionShapeToolSystem: selected node {_selected.Index}, {_ends.Count} road ends");
        }

        /// <summary>Esc deselects; with nothing selected the base class closes the tool.</summary>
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
                for (int i = 0; i < _ends.Count; i++)
                {
                    bool hovered = _ends[i].edge.Index == _hoveredRow;
                    if (!hovered && !_picked.Contains(_ends[i].edge)) continue;
                    rings.Add(new HoverRing
                    {
                        position = _ends[i].position,
                        diameter = _ends[i].width + kEndRingMargin,
                        style = hovered ? HoverRingStyle.Normal : HoverRingStyle.Selected,
                    });
                }
            }
            if (_hoveredJunction != Entity.Null && EntityManager.HasComponent<Node>(_hoveredJunction))
            {
                rings.Add(new HoverRing
                {
                    position = EntityManager.GetComponentData<Node>(_hoveredJunction).m_Position,
                    diameter = JunctionUtils.RingDiameter(EntityManager, _hoveredJunction),
                    style = _refusal != null ? HoverRingStyle.Locked : (applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal),
                });
            }
        }
    }
}
