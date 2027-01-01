using System;
using System.Collections.Generic;
using Game.City;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Roundabout builder, after the first game's mod of that name: makes a roundabout out of a
    /// junction. Press on the junction and drag outward for the radius; the preview shows the ring
    /// and the roads joined to it, letting go builds it. Or click the junction, type the radius in
    /// the window and click again. The ring is made of the one-way road picked in the window, or of
    /// the one that suits the roads at the junction (<see cref="RingRoadTypes"/>), and runs the way
    /// round the traffic of the city does.
    ///
    /// What becomes of the junction and its roads is in RoundaboutToolSystem.Plan.cs, the
    /// definitions and the check of the preview in RoundaboutToolSystem.Build.cs. Lights, signs,
    /// lane connectors, crossings, parking and the apron follow once the game has built the roads
    /// (<see cref="RoundaboutSetupSystem"/>), also when the tool is closed by then.
    ///
    /// Works with either lane system. Right-click or Esc lets go of the junction, then closes the
    /// tool.
    /// </summary>
    public partial class RoundaboutToolSystem : NetworkToolSystemBase
    {
        public const string kToolKey = "roundabout";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "roundabout";
        public const string kHintPicked = "roundabout.picked";
        public const string kMessagePoint = "roundabout.point";
        public const string kMessageOwned = "roundabout.owned";
        public const string kMessageFixed = "roundabout.fixed";
        public const string kMessageUnsupported = "roundabout.unsupported";
        public const string kMessageTrack = "roundabout.track";
        public const string kMessageNoRoad = "roundabout.noRoad";
        public const string kMessageTooSmall = "roundabout.tooSmall";
        public const string kMessageTooClose = "roundabout.tooClose";
        public const string kMessageRoadEnds = "roundabout.roadEnds";
        public const string kMessageTooLarge = "roundabout.tooLarge";
        public const string kMessageTooLong = "roundabout.tooLong";
        public const string kMessageSteep = "roundabout.steep";
        public const string kMessageHeight = "roundabout.height";
        public const string kMessageGround = "roundabout.ground";
        public const string kMessageRefused = "roundabout.refused";

        /// <summary>Radius of the ring to the middle of its road, in metres.</summary>
        public const int kRadiusMin = 12;
        public const int kRadiusMax = 80;
        // As in the first game (NumericTextField).
        private const int kRadiusDefault = 40;

        public override string toolID => nameof(TrafficLanesMarkings) + ".RoundaboutTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleRoundaboutTool;
        public override string HintKey => _centre == Entity.Null ? kHint : kHintPicked;

        /// <summary>What the player asks for. The default is nothing.</summary>
        private struct Request : IEquatable<Request>
        {
            public Entity centre;
            public int radius;
            public Entity road;
            public bool followGround;

            public bool Equals(Request other)
                => centre == other.centre && radius == other.radius && road == other.road && followGround == other.followGround;
        }

        public int Radius { get; private set; } = kRadiusDefault;
        /// <summary>The road type the player picked, or Entity.Null for the suggested one.</summary>
        public Entity PickedRoad { get; private set; }
        /// <summary>The ring lies on the ground instead of level at the height of the junction, as
        /// the first game's "follow terrain".</summary>
        public bool FollowGround { get; private set; }
        /// <summary>The type suggested for the junction picked or under the cursor, or
        /// Entity.Null.</summary>
        public Entity SuggestedRoad { get; private set; }
        /// <summary>The road types to pick from.</summary>
        public List<RoadTypeChoice> RoadChoices => _roadTypes.Choices;
        /// <summary>Goes up when <see cref="RoadChoices"/> was read anew.</summary>
        public int RoadsRevision { get; private set; }

        private CityConfigurationSystem _cityConfigurationSystem;
        private TerrainSystem _terrainSystem;
        private SegmentRuleSystem _segmentRules;
        private RoundaboutSetupSystem _setup;
        private RingRoadTypes _roadTypes;
        private EntityQuery _previewEdgeQuery;

        // The junction picked, or Entity.Null, and the one under the cursor a click would pick.
        private Entity _centre;
        private Entity _hovered;
        // Which junction SuggestedRoad is for.
        private Entity _suggestedFor;
        // The mouse button is still down since the last press on the map; it has moved since; and
        // letting go builds the ring also when it has not, because the junction was picked before.
        private bool _pressed;
        private bool _dragged;
        private bool _clickBuilds;
        private UnityEngine.Vector3 _pressPosition;
        // To be built as soon as the preview shows it.
        private bool _buildWanted;
        // Why a click would do nothing: a message key, or null.
        private string _refusal;
        // The message on screen says why there is no ring.
        private bool _refusalShown;
        private float3 _hoverPosition;
        private float _hoverDiameter;

        // What the plan is for, and what the current preview was written for.
        private Request _request;
        private Request _previewed;

        protected override void OnCreate()
        {
            base.OnCreate();
            _cityConfigurationSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _segmentRules = World.GetOrCreateSystemManaged<SegmentRuleSystem>();
            _setup = World.GetOrCreateSystemManaged<RoundaboutSetupSystem>();
            _previewEdgeQuery = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(), ComponentType.Exclude<Deleted>());
            _roadTypes = new RingRoadTypes(this, World.GetOrCreateSystemManaged<PrefabSystem>(), GetEntityQuery(RoadTypeList.Roads), new RoadTypeLayoutData
            {
                subSections = GetBufferLookup<NetSubSection>(isReadOnly: true),
                sectionPieces = GetBufferLookup<NetSectionPiece>(isReadOnly: true),
                pieceLanes = GetBufferLookup<NetPieceLane>(isReadOnly: true),
                laneMarkings = GetBufferLookup<SecondaryNetLane>(isReadOnly: true),
                pieces = GetComponentLookup<NetPieceData>(isReadOnly: true),
                vertexMatch = GetComponentLookup<NetVertexMatchData>(isReadOnly: true),
                lanes = GetComponentLookup<NetLaneData>(isReadOnly: true),
            });
        }

        protected override void OnToolActivated()
        {
            _roadTypes.Refresh();
            RoadsRevision++;
            // One that is still locked in the city loaded now.
            if (!RoadChoices.Exists(road => road.prefab == PickedRoad)) PickedRoad = Entity.Null;
            _suggestedFor = Entity.Null;
            SuggestedRoad = Entity.Null;
            LetGo();
            _previewed = default;
        }

        protected override void OnToolDeactivated()
        {
            LetGo();
            _previewed = default;
        }

        private Entity RingRoad => RoadTypeList.CanBuild(EntityManager, PickedRoad) ? PickedRoad : SuggestedRoad;

        // From the tool's window.
        public void SetRadius(int metres) => Radius = math.clamp(metres, kRadiusMin, kRadiusMax);
        public void SetRoad(Entity prefab) => PickedRoad = prefab;
        public void SetFollowGround(bool follow) => FollowGround = follow;

        private void LetGo()
        {
            _centre = Entity.Null;
            _hovered = Entity.Null;
            _pressed = false;
            _dragged = false;
            _clickBuilds = false;
            _buildWanted = false;
            _refusal = null;
            _refusalShown = false;
            _request = default;
            _hoverDiameter = 0f;
        }

        protected override bool StepBack()
        {
            if (_centre == Entity.Null) return false;
            LetGo();
            ShowMessage(null);
            return true;
        }

        // Right-click is handled in OnToolUpdate through RightClicked, which tells a click from a
        // camera drag.
        protected override bool OnSecondaryClick() => false;

        protected override void OnToolUpdate()
        {
            _hovered = Entity.Null;
            _hoverDiameter = 0f;
            if (RightClicked)
            {
                if (!StepBack()) CloseTool();
                return;
            }
            if (_centre != Entity.Null && IsGone(_centre)) LetGo();
            if (_centre == Entity.Null)
            {
                UpdateHover();
                return;
            }

            if (_pressed) UpdateDrag();
            UpdatePlan();
            if (!_buildWanted) return;
            if (_refusal != null) _buildWanted = false;
            else if (_request.Equals(_previewed)) Build();
        }

        private bool IsGone(Entity entity) => !EntityManager.Exists(entity) || EntityManager.HasComponent<Deleted>(entity);

        private void UpdateHover()
        {
            _refusal = null;
            Entity node = ResolveHoveredJunction();
            if (node == Entity.Null || !EntityManager.HasComponent<Road>(node))
            {
                if (HitSomething) _refusal = kMessagePoint;
                return;
            }
            _hoverPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _hoverDiameter = JunctionUtils.RingDiameter(EntityManager, node);
            _refusal = CheckNode(node);
            if (_refusal != null) return;
            _hovered = node;
            Suggest(node);
        }

        private void Suggest(Entity node)
        {
            if (node == _suggestedFor) return;
            _suggestedFor = node;
            SuggestedRoad = _roadTypes.Suggest(node);
        }

        /// <summary>While the button is down: the cursor sets the radius once it has moved, and
        /// letting go then builds the ring. The click that picks the junction builds nothing, one
        /// after it builds the ring on screen.</summary>
        private void UpdateDrag()
        {
            if (!_dragged)
            {
                UnityEngine.Vector3 moved = InputManager.instance.mousePosition - _pressPosition;
                _dragged = moved.sqrMagnitude > kClickMaxPixels * kClickMaxPixels;
            }
            if (_dragged && HitSomething)
                SetRadius((int)math.round(math.distance(CursorWorldPos.xz, EntityManager.GetComponentData<Node>(_centre).m_Position.xz)));
            if (applyAction.IsPressed()) return;
            _pressed = false;
            _buildWanted = _dragged || _clickBuilds;
        }

        /// <summary>Works the ring out when what it is made from has changed, and says why there is
        /// none for as long as that is so.</summary>
        private void UpdatePlan()
        {
            Suggest(_centre);
            var request = new Request
            {
                centre = _centre,
                radius = Radius,
                road = RingRoad,
                followGround = FollowGround,
            };
            if (!request.Equals(_request) || !IsPlanCurrent())
            {
                _request = request;
                _refusal = PlanRing(request);
            }
            if (_refusal != null) ShowMessage(_refusal);
            else if (_refusalShown) ShowMessage(null);
            _refusalShown = _refusal != null;
        }

        protected override void OnClick()
        {
            if (_centre != Entity.Null)
            {
                // Nothing is built or refused before the button is let go: it may be a drag.
                Press(clickBuilds: true);
                return;
            }
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_hovered == Entity.Null) return;
            _centre = _hovered;
            Press(clickBuilds: false);
            ShowMessage(null);
        }

        private void Press(bool clickBuilds)
        {
            _pressed = true;
            _dragged = false;
            _clickBuilds = clickBuilds;
            _pressPosition = InputManager.instance.mousePosition;
        }

        public override void CollectRings(List<HoverRing> rings)
        {
            if (_centre != Entity.Null && !IsGone(_centre))
            {
                float3 position = EntityManager.GetComponentData<Node>(_centre).m_Position;
                rings.Add(new HoverRing { position = position, diameter = JunctionUtils.RingDiameter(EntityManager, _centre), style = HoverRingStyle.Selected });
                AddRadius(rings, position, _refusal != null ? HoverRingStyle.Locked : HoverRingStyle.Normal);
                return;
            }
            if (_hoverDiameter <= 0f) return;
            rings.Add(new HoverRing
            {
                position = _hoverPosition,
                diameter = _hoverDiameter,
                style = _refusal != null ? HoverRingStyle.Locked : (applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal),
            });
            if (_hovered != Entity.Null) AddRadius(rings, _hoverPosition, HoverRingStyle.Selected);
        }

        /// <summary>The outer edge of the ring.</summary>
        private void AddRadius(List<HoverRing> rings, float3 position, HoverRingStyle style)
        {
            float width = RoadTypeList.CanBuild(EntityManager, RingRoad) ? EntityManager.GetComponentData<NetGeometryData>(RingRoad).m_DefaultWidth : 0f;
            rings.Add(new HoverRing { position = position, diameter = Radius * 2f + width, style = style });
        }
    }
}
