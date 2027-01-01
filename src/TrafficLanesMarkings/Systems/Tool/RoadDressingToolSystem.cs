using System.Collections.Generic;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Dressing;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Road Dressing: choose what goes along a road in the tool's window
    /// (mods/road-dressing-panel.tsx), then click a road to put it there. The window has five pages
    /// (<see cref="Kind"/>), each for one <see cref="RoadDressingKind"/>:
    ///
    ///   - streetlights: their model, the side they stand on and the distance between two of them;
    ///     this file, with what the pages share;
    ///   - bridge pillars, which are changed one at a time: RoadDressingToolSystem.Pillars.cs;
    ///   - guardrails, fences and sound barriers for each side: RoadDressingToolSystem.Edging.cs;
    ///   - overhead wires and their poles, hidden or not: RoadDressingToolSystem.Wires.cs;
    ///   - the signs that stand by themselves, which are changed one at a time:
    ///     RoadDressingToolSystem.Signs.cs.
    ///
    /// On all pages but those for pillars and signs Shift+click does the whole stretch between two junctions,
    /// Shift+Alt+click the whole named street, as in Speed Limits. The choice is saved on the edge
    /// (<see cref="RoadDressing"/>) and a system for each kind carries it out (Systems/Dressing).
    ///
    /// Of a road there is nothing to select. The roads near the camera that the player has changed on
    /// the page that is open are ringed; under the cursor small rings show where the next click puts
    /// something.
    /// </summary>
    public partial class RoadDressingToolSystem : TLMToolSystemBase
    {
        public const string kToolKey = "roadDressing";

        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "roadDressing";
        public const string kHintReset = "roadDressing.reset";
        public const string kMsgNotRoad = "roadDressing.notRoad";
        public const string kMsgOwned = "roadDressing.owned";
        public const string kMsgTunnel = "roadDressing.tunnel";
        public const string kMsgNoMedian = "roadDressing.noMedian";
        public const string kMsgNoModel = "roadDressing.noModel";
        public const string kMsgRoutePart = "roadDressing.routePart";
        public const string kMsgNothingToReset = "roadDressing.nothingToReset";

        private const float kRingMaxDistance = 350f;
        private const int kMaxDressedRings = 120;
        private const float kRefreshSeconds = 0.5f;
        private const float kRefreshCameraMove = 25f;
        private const float kPlaceRingDiameter = 3f;
        private const int kRouteMaxRings = 60;

        public override string toolID => nameof(TrafficLanesMarkings) + ".RoadDressingTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleRoadDressingTool;

        public override string HintKey
        {
            get
            {
                switch (Kind)
                {
                    case RoadDressingKind.Pillar: return ResetPicked ? kHintPillarsReset : HasPillar ? kHintPillarSelected : kHintPillars;
                    case RoadDressingKind.Edging: return ResetPicked ? kHintEdgingReset : kHintEdging;
                    case RoadDressingKind.Wires: return ResetPicked ? kHintWiresReset : kHintWires;
                    case RoadDressingKind.Signs: return ResetPicked ? kHintSignsReset : HasSign ? kHintSignSelected : kHintSigns;
                    default: return ResetPicked ? kHintReset : kHint;
                }
            }
        }

        private EntityQuery _dressedQuery;
        // Roads with an upgrade of the game's, such as a sound barrier, and nothing of TLM's.
        private EntityQuery _upgradedQuery;
        private ProxyAction _resetAction;
        private DressedLightSystem _lights;
        private TerrainSystem _terrainSystem;
        private bool _shift;
        private bool _alt;

        // The road a click would change; Entity.Null for none. And why it would refuse.
        private Entity _hovered;
        private string _refusal;
        private readonly List<RouteEdge> _route = new List<RouteEdge>();

        // The dressed roads near the camera.
        private readonly List<Entity> _dressed = new List<Entity>();
        private readonly List<(float distanceSq, Entity edge)> _near = new List<(float, Entity)>();
        private float3 _dressedCenter;
        private float _nextRefresh;

        /// <summary>The page of the window that is open: what a click is about.</summary>
        public RoadDressingKind Kind { get; private set; } = RoadDressingKind.Streetlights;

        /// <summary>Where the lights go.</summary>
        public StreetlightSide Side { get; private set; } = StreetlightSide.Both;

        /// <summary>Metres between two lights on one side of the road.</summary>
        public int Spacing { get; private set; } = RoadDressingUtils.kDefaultSpacing;

        /// <summary>The model; Entity.Null for that of the road type.</summary>
        public Entity Model { get; private set; }

        /// <summary>A click gives the road back what its type has, of what the open page is
        /// about.</summary>
        public bool ResetPicked { get; private set; }

        /// <summary>The installed streetlights.</summary>
        public StreetlightModels Models => _lights.Models;

        protected override void OnCreate()
        {
            base.OnCreate();
            _lights = World.GetOrCreateSystemManaged<DressedLightSystem>();
            _terrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            _dressedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<RoadDressing>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _upgradedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Upgraded>() },
                None = new[] { ComponentType.ReadOnly<RoadDressing>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            CreatePillars();
            CreateEdging();
            CreateWires();
            CreateSigns();
            if (Mod.Settings != null) _resetAction = Mod.Settings.GetAction(TLMSetting.ResetSelection);
        }

        protected override void OnToolActivated()
        {
            _hovered = Entity.Null;
            _refusal = null;
            _nextRefresh = 0f;
            DeselectPillar();
            DeselectSign();
        }

        protected override void OnViewSwitched() => _nextRefresh = 0f;

        protected override void OnToolDeactivated()
        {
            _hovered = Entity.Null;
            _refusal = null;
            _shift = false;
            _alt = false;
            ResetPicked = false;
            DeselectPillar();
            DeselectSign();
            if (_resetAction != null) _resetAction.shouldBeEnabled = false;
        }

        // ----- what the window sets ---------------------------------------------------

        public void SetKind(int kind)
        {
            if (kind < (int)RoadDressingKind.Streetlights || kind > (int)RoadDressingKind.Signs) return;
            Kind = (RoadDressingKind)kind;
            ResetPicked = false;
            DeselectPillar();
            DeselectSign();
            _nextRefresh = 0f;
        }

        public void SetSide(int side)
        {
            if (side < 0 || side > (int)StreetlightSide.Median) return;
            Side = (StreetlightSide)side;
            ResetPicked = false;
        }

        public void SetSpacing(int metres)
        {
            Spacing = (int)math.clamp(metres, RoadDressingUtils.kMinSpacing, RoadDressingUtils.kMaxSpacing);
            ResetPicked = false;
        }

        public void SetModel(Entity model)
        {
            Model = model;
            ResetPicked = false;
        }

        public void SetReset(bool reset)
        {
            ResetPicked = reset;
            if (!reset) return;
            DeselectPillar();
            DeselectSign();
        }

        // ----- per frame ------------------------------------------------------------

        protected override void OnToolUpdate()
        {
            // Every frame, as in the other tools that share this key.
            if (_resetAction != null) _resetAction.shouldBeEnabled = true;
            if (_resetAction != null && _resetAction.WasPerformedThisFrame())
            {
                if (HasPillar) RequestPillar(PillarAction.Remove);
                else if (HasSign) SetSignHidden(!_selectedSign.hidden);
                else SetReset(!ResetPicked);
            }

            var keyboard = Keyboard.current;
            _shift = keyboard != null && keyboard.shiftKey.isPressed;
            _alt = keyboard != null && keyboard.altKey.isPressed;

            _hovered = Entity.Null;
            _refusal = null;
            bool onMap = HitSomething && !InputManager.instance.mouseOverUI;
            if (Kind == RoadDressingKind.Pillar) UpdatePillars(onMap);
            else if (Kind == RoadDressingKind.Signs) UpdateSigns();
            else if (onMap && EntityManager.HasComponent<Edge>(HitEntity))
            {
                _hovered = HitEntity;
                _refusal = GetRefusal(HitEntity);
            }

            if (!RightClicked) return;
            if (HasPillar) DeselectPillar();
            else if (HasSign) DeselectSign();
            else CloseTool();
        }

        /// <summary>Paths too, so that a click on one gets an answer.</summary>
        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            m_ToolRaycastSystem.netLayerMask |= Layer.Pathway;
        }

        /// <summary>The message for a road that cannot get what is picked, or null.</summary>
        private string GetRefusal(Entity edge)
        {
            // What was set on a road can always be taken off again.
            if (ResetPicked && HasSetting(edge)) return null;
            if (Kind == RoadDressingKind.Wires) return GetWiresRefusal(edge);
            RoadDressingRefusal refusal = RoadDressingUtils.GetChangeRefusal(EntityManager, edge);
            if (refusal == RoadDressingRefusal.NotRoad) return kMsgNotRoad;
            if (refusal == RoadDressingRefusal.Owned) return kMsgOwned;
            if (Kind == RoadDressingKind.Edging) return GetEdgingRefusal(edge, refusal);
            if (ResetPicked) return kMsgNothingToReset;
            if (refusal == RoadDressingRefusal.Tunnel) return kMsgTunnel;
            return GetLightsRefusal(edge);
        }

        private string GetLightsRefusal(Entity edge)
        {
            if (Side == StreetlightSide.None) return null;
            Entity composition = EntityManager.GetComponentData<Composition>(edge).m_Edge;
            for (int side = StreetlightPlaces.kLeft; side <= StreetlightPlaces.kRight; side++)
            {
                if (!Uses(side)) continue;
                if (!StreetlightPlaces.TryGetPlace(EntityManager, composition, side, out _, out Entity light))
                {
                    if (side == StreetlightPlaces.kMedian) return kMsgNoMedian;
                    continue;
                }
                if (Model == Entity.Null && StreetlightModels.OfRoadType(EntityManager, composition, light, null) == Entity.Null) return kMsgNoModel;
            }
            return null;
        }

        /// <summary>Whether the picked side has lights at that place across the road.</summary>
        private bool Uses(int side)
        {
            if (Side == StreetlightSide.Median) return side == StreetlightPlaces.kMedian;
            if (Side == StreetlightSide.Both || Side == StreetlightSide.BothStaggered) return side != StreetlightPlaces.kMedian;
            return side == (Side == StreetlightSide.Left ? StreetlightPlaces.kLeft : StreetlightPlaces.kRight);
        }

        /// <summary>Whether the road has something of the open page's kind to take off. A sound
        /// barrier may be the game's or a building's own, so on a road that belongs to something it
        /// does not count.</summary>
        private bool HasSetting(Entity edge)
            => RoadDressingUtils.TryGet(EntityManager, edge, Kind, out _)
               || (Kind == RoadDressingKind.Edging && SoundBarriers.Get(EntityManager, edge) != RoadSides.None && !BuildingRoads.IsLocked(EntityManager, edge));

        /// <summary>Whether a click does nothing but answer. With Shift, a stretch can be reset from
        /// a road on it that has nothing to reset.</summary>
        private bool Refuses => _refusal != null && !(_shift && _refusal == NothingToReset);

        /// <summary>The answer to a reset of a road that was not changed.</summary>
        private string NothingToReset => Kind == RoadDressingKind.Streetlights ? kMsgNothingToReset : kMsgNothingChanged;

        /// <summary>The roads a click covers besides the one under the cursor: with Shift and
        /// Alt the whole named street, with Shift the stretch between two junctions, else
        /// the road alone.</summary>
        private void CollectTargets(Entity edge)
        {
            if (_shift && _alt) SpeedLimitUtils.CollectNamedRoad(EntityManager, edge, _route);
            else if (_shift) SpeedLimitUtils.CollectRoute(EntityManager, edge, _route);
            else
            {
                _route.Clear();
                _route.Add(new RouteEdge { edge = edge });
            }
        }

        protected override void OnClick()
        {
            if (Kind == RoadDressingKind.Pillar)
            {
                ClickPillar();
                return;
            }
            if (Kind == RoadDressingKind.Signs)
            {
                ClickSign();
                return;
            }
            if (_hovered == Entity.Null) return;
            if (Refuses)
            {
                ShowMessage(_refusal);
                return;
            }

            CollectTargets(_hovered);
            int changed = 0, skipped = 0;
            for (int i = 0; i < _route.Count; i++)
            {
                Entity edge = _route[i].edge;
                if (ResetPicked)
                {
                    if (ResetRoad(edge)) changed++;
                }
                else if (GetRefusal(edge) != null) skipped++;
                else if (Dress(edge, _route[i].flipped)) changed++;
            }
            if (skipped > 0) ShowMessage(Kind == RoadDressingKind.Edging ? kMsgEdgingRoutePart : Kind == RoadDressingKind.Wires ? kMsgWiresRoutePart : kMsgRoutePart);
            else if (ResetPicked && changed == 0) ShowMessage(NothingToReset);
            log.Debug($"RoadDressingToolSystem: edge {_hovered.Index}: {Kind}{(ResetPicked ? " reset" : "")}, {changed} changed, {skipped} skipped");
            _nextRefresh = 0f;
        }

        /// <summary>Puts what is picked on a road. <paramref name="flipped"/>: it runs the other way
        /// than the one that was clicked, so left and right change places.</summary>
        private bool Dress(Entity edge, bool flipped)
        {
            if (Kind == RoadDressingKind.Edging) return DressEdging(edge, flipped);
            if (Kind == RoadDressingKind.Wires) return DressWires(edge);
            var dressing = new RoadDressing { kind = RoadDressingKind.Streetlights, side = (byte)Side, spacing = Spacing };
            Models.Name(ref dressing, Model);
            return RoadDressingUtils.Set(EntityManager, edge, flipped ? RoadDressingUtils.Turned(dressing) : dressing);
        }

        private bool ResetRoad(Entity edge)
            => Kind == RoadDressingKind.Edging ? HasSetting(edge) && RoadEdging.Clear(EntityManager, edge, RoadSides.Both) : RoadDressingUtils.Remove(EntityManager, edge, Kind);

        // Without a pillar or sign selected there is nothing to step back from: Esc and right-click
        // close the tool.
        protected override bool StepBack()
        {
            if (!HasPillar && !HasSign) return false;
            DeselectPillar();
            DeselectSign();
            return true;
        }

        // Right-click is handled in OnToolUpdate through RightClicked.
        protected override bool OnSecondaryClick() => false;

        // ----- overlays ---------------------------------------------------------------

        public override void CollectRings(List<HoverRing> rings)
        {
            if (Kind == RoadDressingKind.Pillar)
            {
                CollectPillarRings(rings);
                return;
            }
            if (Kind == RoadDressingKind.Signs)
            {
                CollectSignRings(rings);
                return;
            }
            RefreshDressed();
            for (int i = 0; i < _dressed.Count; i++)
                if (_dressed[i] != _hovered && SpeedLimitUtils.IsEligible(EntityManager, _dressed[i])) AddRoadRing(rings, _dressed[i], HoverRingStyle.Selected);

            if (_hovered == Entity.Null || !EntityManager.HasComponent<Curve>(_hovered)) return;
            AddRoadRing(rings, _hovered, _refusal != null ? HoverRingStyle.Locked : PointedStyle);
            if (_refusal == null && !ResetPicked) AddPlaceRings(rings, _hovered);

            // With Shift held, the rest of the stretch (with Alt: the named street) a click
            // would cover.
            if (!_shift || Refuses) return;
            CollectTargets(_hovered);
            for (int i = 1; i < _route.Count && i <= kRouteMaxRings; i++)
                AddRoadRing(rings, _route[i].edge, HoverRingStyle.Normal);
        }

        private HoverRingStyle PointedStyle => applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal;

        private void AddRoadRing(List<HoverRing> rings, Entity edge, HoverRingStyle style)
        {
            rings.Add(new HoverRing
            {
                position = SpeedLimitUtils.Midpoint(EntityManager, edge),
                diameter = math.clamp(SpeedLimitUtils.Width(EntityManager, edge) + 2f, 8f, 60f),
                style = style,
            });
        }

        /// <summary>Which side is left and which right cannot be seen on the road, so the places
        /// across it are shown.</summary>
        private void AddPlaceRings(List<HoverRing> rings, Entity edge)
        {
            if (Kind == RoadDressingKind.Edging) AddEdgingRings(rings, edge);
            if (Kind != RoadDressingKind.Streetlights || Side == StreetlightSide.None) return;
            Entity composition = EntityManager.GetComponentData<Composition>(edge).m_Edge;
            for (int side = StreetlightPlaces.kLeft; side <= StreetlightPlaces.kRight; side++)
                if (Uses(side) && StreetlightPlaces.TryGetPlace(EntityManager, composition, side, out float2 place, out _)) AddPlaceRing(rings, edge, place);
        }

        /// <summary>A small ring halfway along the road.</summary>
        /// <param name="place">Metres from its middle, to the right, and above it.</param>
        private void AddPlaceRing(List<HoverRing> rings, Entity edge, float2 place)
        {
            var geometry = EntityManager.GetComponentData<EdgeGeometry>(edge);
            float width = EntityManager.GetComponentData<NetCompositionData>(EntityManager.GetComponentData<Composition>(edge).m_Edge).m_Width;
            float3 position = StreetlightPlaces.Point(geometry, width, StreetlightPlaces.Length(geometry) * 0.5f, place.x, out _);
            position.y += place.y;
            rings.Add(new HoverRing { position = position, diameter = kPlaceRingDiameter, style = HoverRingStyle.Normal });
        }

        /// <summary>Rebuilds the list of dressed roads near the camera.</summary>
        private void RefreshDressed()
        {
            if (!IsRefreshDue(out float3 center)) return;
            _dressed.Clear();
            _near.Clear();
            CollectNear(_dressedQuery, center);
            // A sound barrier is stored in the road's upgrades only.
            if (Kind == RoadDressingKind.Edging) CollectNear(_upgradedQuery, center);
            _near.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            for (int i = 0; i < _near.Count && i < kMaxDressedRings; i++) _dressed.Add(_near[i].edge);
        }

        /// <summary>Adds the roads near the camera that have something of the open page's
        /// kind.</summary>
        private void CollectNear(EntityQuery query, float3 center)
        {
            using var edges = query.ToEntityArray(Allocator.Temp);
            using var curves = query.ToComponentDataArray<Curve>(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                float distanceSq = math.distancesq((curves[i].m_Bezier.a + curves[i].m_Bezier.d) * 0.5f, center);
                if (distanceSq <= kRingMaxDistance * kRingMaxDistance && IsInView(EntityManager, edges[i]) && HasSetting(edges[i])) _near.Add((distanceSq, edges[i]));
            }
        }

        /// <summary>Whether what is ringed near the camera has to be collected again: now and then,
        /// and when the camera moved.</summary>
        private bool IsRefreshDue(out float3 center)
        {
            center = default;
            var camera = UnityEngine.Camera.main;
            if (camera == null) return false;
            center = camera.transform.position;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now < _nextRefresh && math.distancesq(center, _dressedCenter) <= kRefreshCameraMove * kRefreshCameraMove) return false;
            _nextRefresh = now + kRefreshSeconds;
            _dressedCenter = center;
            return true;
        }
    }
}
