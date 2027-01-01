using System.Collections.Generic;
using Game.Input;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Train Signals: select a junction of train or metro tracks, or the point before a station,
    /// and click a signal there to have its trains wait at it; click it again to give it back to the
    /// traffic. It works as Manual Traffic Lights does. It is a tool of its own because metro tracks
    /// need the underground view, because another mod that runs the road lights can take the light
    /// tools away (ModConflicts.StandDownLights), and because the city's feature switches go by
    /// tool.
    ///
    /// The signals are there without the tool (<see cref="TrainSignalSystem"/>).
    ///
    /// Right-click or Esc deselects, then closes the tool.
    /// </summary>
    public partial class TrainSignalToolSystem : TLMToolSystemBase
    {
        public const string kToolKey = "trainSignals";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "trainSignals";
        public const string kHintSelected = "trainSignals.selected";
        public const string kMessageNoSignals = "trainSignals.noSignals";

        // The icon is above the lamps, in metres over the foot of the post.
        private const float kIconHeightM = 4.5f;
        private const float kMarkerMaxDistance = 500f;

        public override string toolID => nameof(TrafficLanesMarkings) + ".TrainSignalTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleTrainSignalTool;
        public override string HintKey => _selected != Entity.Null ? kHintSelected : kHint;

        private TrainSignalSystem _signals;
        private ProxyAction _resetAction;

        private Entity _selected;
        // The signals of the selected junction and where their icons are.
        private readonly List<TrainSignalView> _items = new List<TrainSignalView>();
        private readonly List<float3> _positions = new List<float3>();
        // Index into _items; -1 for none.
        private int _hoveredItem = -1;
        private Entity _hoveredJunction;
        private bool _hoveredHasSignals;
        private readonly List<TrainSignalView> _held = new List<TrainSignalView>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _signals = World.GetOrCreateSystemManaged<TrainSignalSystem>();
            if (Mod.Settings != null) _resetAction = Mod.Settings.GetAction(TLMSetting.ResetSelection);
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
            _items.Clear();
            _positions.Clear();
            _hoveredItem = -1;
        }

        protected override void OnToolUpdate()
        {
            // Every frame: see LaneConnectorToolSystem on shared actions.
            if (_resetAction != null) _resetAction.shouldBeEnabled = true;

            _positions.Clear();
            if (_selected != Entity.Null)
            {
                // The junction can lose its signals under the tool.
                _signals.Collect(_selected, _items);
                if (_items.Count == 0) Deselect();
                for (int i = 0; i < _items.Count; i++) _positions.Add(IconPosition(_items[i]));
            }
            _hoveredItem = SignalItems.HitTest(_positions);

            _hoveredJunction = Entity.Null;
            if (_hoveredItem < 0)
            {
                Entity junction = ResolveHoveredJunction();
                if (junction != _selected)
                {
                    _hoveredHasSignals = _signals.HasSignals(junction);
                    if (_hoveredHasSignals || HasRails(junction)) _hoveredJunction = junction;
                }
            }

            if (_selected != Entity.Null && _resetAction != null && _resetAction.WasPerformedThisFrame())
                TrainSignalUtils.Reset(EntityManager, _selected);

            if (RightClicked)
            {
                if (_selected != Entity.Null) Deselect();
                else CloseTool();
            }
        }

        private bool HasRails(Entity node)
        {
            if (node == Entity.Null || !EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
            var edges = EntityManager.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
                if (EntityManager.HasComponent<TrainTrack>(edges[i].m_Edge) || EntityManager.HasComponent<SubwayTrack>(edges[i].m_Edge)) return true;
            return false;
        }

        protected override void OnClick()
        {
            if (_hoveredItem >= 0 && _hoveredItem < _items.Count)
            {
                TrainSignalSite site = _items[_hoveredItem].site;
                TrainSignalUtils.SetHeld(EntityManager, site.node, site.edge, site.lane, !_items[_hoveredItem].held);
                return;
            }
            if (_hoveredJunction == Entity.Null) return;
            if (!_hoveredHasSignals)
            {
                ShowMessage(kMessageNoSignals);
                return;
            }
            _selected = _hoveredJunction;
            _hoveredJunction = Entity.Null;
            log.Debug($"TrainSignalToolSystem: selected node {_selected.Index}");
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
            if (_selected != Entity.Null) AddRing(rings, _selected, HoverRingStyle.Selected);
            if (_hoveredJunction != Entity.Null)
                AddRing(rings, _hoveredJunction, !_hoveredHasSignals ? HoverRingStyle.Locked : (applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal));
        }

        private void AddRing(List<HoverRing> rings, Entity node, HoverRingStyle style)
        {
            if (!EntityManager.HasComponent<Node>(node)) return;
            rings.Add(new HoverRing
            {
                position = EntityManager.GetComponentData<Node>(node).m_Position,
                diameter = JunctionUtils.RingDiameter(EntityManager, node),
                style = style,
            });
        }

        public override void CollectIcons(OverlayLevel level, float3 cameraPosition, List<WorldIcon> icons)
        {
            // Persistent: the held signals alone.
            if (level == OverlayLevel.Persistent && !PersistentOverlays.IsOn(kToolKey)) return;
            for (int i = 0; i < _items.Count; i++)
            {
                WorldIconKind kind = _items[i].held ? WorldIconKind.TrainSignalHeld : _items[i].stop ? WorldIconKind.TrainSignalStop : WorldIconKind.TrainSignalGo;
                icons.Add(new WorldIcon { id = IconId(_items[i]), position = IconPosition(_items[i]), kind = kind, highlight = i == _hoveredItem });
            }
            // The held signals of the other junctions, so that none is forgotten.
            _signals.CollectHeld(cameraPosition, kMarkerMaxDistance, _held);
            for (int i = 0; i < _held.Count; i++)
            {
                if (_held[i].site.node == _selected || !IsInView(EntityManager, _held[i].site.node)) continue;
                icons.Add(new WorldIcon { id = IconId(_held[i]), position = IconPosition(_held[i]), kind = WorldIconKind.TrainSignalHeld });
            }
        }

        private static float3 IconPosition(in TrainSignalView view) => view.site.position + new float3(0f, kIconHeightM, 0f);

        // A track has two ends, and one that is driven both ways a signal at each.
        private static int IconId(in TrainSignalView view) => SignalItems.IconId(view.site.edge, (view.site.lane & 15) + (view.site.approach.forward ? 16 : 0));
    }
}
