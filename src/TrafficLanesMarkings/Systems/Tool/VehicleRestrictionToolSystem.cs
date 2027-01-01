using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Tool
{
    /// <summary>
    /// Vehicle Restrictions: the road under the cursor shows, for each of its lane groups, a
    /// row of vehicle icons; a click on an icon bans that kind of vehicle from the group or
    /// allows it again. Cars and trucks have a state between the two, discouraged. Shift+click
    /// does the same along the stretch between two junctions.
    /// The restrictions are saved on the edge (<see cref="VehicleRestriction"/>) and reach the
    /// game's route planner through CustomLanesModifiedSystem.
    ///
    /// A lane group is the unit the game plans routes on: lanes of one direction that lie
    /// side by side and are alike. Its row has the kinds of vehicle that can drive on it: the
    /// bicycle only where bicycles may ride, and alone on a bicycle lane that has a row of its
    /// own. Roads with a restriction elsewhere carry one marker icon.
    ///
    /// Past the end of the rows stands one more icon, about the whole road: a click makes it a
    /// private street, without through traffic, or an ordinary one again; Shift+click does so
    /// along the stretch and Shift+Alt+click along the whole named street. Private streets
    /// elsewhere carry the same icon.
    /// </summary>
    public partial class VehicleRestrictionToolSystem : TLMToolSystemBase
    {
        public const string kToolKey = "vehicleRestrictions";

        // Hint keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHint = "vehicleRestrictions";
        public const string kHintRoad = "vehicleRestrictions.road";
        public const string kHintPrivate = "vehicleRestrictions.private";
        public const string kMsgRouteLanes = "vehicleRestrictions.routeLanes";
        public const string kMsgPrivateLanes = "vehicleRestrictions.privateLanes";

        private const float kIconMaxDistance = 500f;
        private const int kSummaryMaxEdges = 150;
        private const float kRefreshSeconds = 0.5f;
        private const float kRefreshCameraMove = 25f;
        private const int kFastRefreshFrames = 45;
        // Icons of one lane group stand in a row along the road; rows lie side by side.
        private const float kIconSlot = 4.2f;
        private const int kRouteMaxRings = 60;
        // The last of the numbers an edge's icons have; its rows never get that far.
        private const int kPrivateMarkerId = 127;

        public override string toolID => nameof(TrafficLanesMarkings) + ".VehicleRestrictionTool";
        public override string ToolKey => kToolKey;
        public override string ToggleActionName => TLMSetting.ToggleVehicleRestrictionTool;
        public override string HintKey => _focus == Entity.Null ? kHint
            : _hovered >= 0 && _hovered < _items.Count && _items[_hovered].isPrivateStreet ? kHintPrivate : kHintRoad;

        private struct Item
        {
            /// <summary>The icon about the whole road; <see cref="isOn"/>: it is a private street.
            /// The lane, the kind and the access are the other icons'.</summary>
            public bool isPrivateStreet;
            public bool isOn;
            public int lane;
            public VehicleKinds kind;
            public VehicleAccess access;
            public float3 position;
            public float3 lanePosition;
        }

        private struct Marker
        {
            public Entity edge;
            public float3 position;
            public bool isPrivateStreet;
        }

        private EntityQuery _restrictedQuery;
        private bool _shift;
        private bool _alt;

        // The road whose lane groups are shown, and one item per group and vehicle kind.
        // Rebuilt every frame.
        private Entity _focus;
        private readonly List<Item> _items = new List<Item>();
        private int _hovered = -1;
        private readonly List<LaneGroup> _groups = new List<LaneGroup>();
        private readonly List<RouteEdge> _route = new List<RouteEdge>();

        // Roads with restrictions near the camera, for the active and persistent overlays.
        private readonly List<Marker> _summary = new List<Marker>();
        private readonly List<(float distanceSq, Entity edge)> _near = new List<(float, Entity)>();
        private float3 _summaryCenter;
        private float _nextSummaryTime;
        private int _fastRefreshFrames;

        protected override void OnCreate()
        {
            base.OnCreate();
            _restrictedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<VehicleRestriction>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnToolActivated()
        {
            ClearFocus();
            _nextSummaryTime = 0f;
        }

        protected override void OnToolDeactivated()
        {
            ClearFocus();
            _shift = false;
            _alt = false;
        }

        protected override void OnViewSwitched() => _nextSummaryTime = 0f;

        private void ClearFocus()
        {
            _focus = Entity.Null;
            _items.Clear();
            _hovered = -1;
        }

        protected override void OnToolUpdate()
        {
            var keyboard = Keyboard.current;
            _shift = keyboard != null && keyboard.shiftKey.isPressed;
            _alt = keyboard != null && keyboard.altKey.isPressed;

            bool overUI = InputManager.instance.mouseOverUI;
            BuildItems(_focus);
            _hovered = overUI ? -1 : FindIconUnderCursor();
            if (_hovered < 0 && !overUI && HitSomething && HitEntity != _focus && EntityManager.HasComponent<Edge>(HitEntity))
            {
                // Another road under the cursor takes the focus; with the cursor on an icon
                // the focus stays, because the icons reach over neighbouring roads.
                BuildItems(HitEntity);
                _hovered = FindIconUnderCursor();
            }

            if (RightClicked && !StepBack())
                CloseTool();
        }

        private void BuildItems(Entity edge)
        {
            _items.Clear();
            _focus = Entity.Null;
            if (edge == Entity.Null || !VehicleRestrictionUtils.CollectGroups(EntityManager, edge, _groups)) return;
            _focus = edge;

            var bezier = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            float3 middle = MathUtils.Position(bezier, 0.5f);
            float3 along = Along(bezier);
            float3 right = new float3(along.z, 0f, -along.x);
            // Slot pitch follows the player's icon size, so bigger icons do not overlap.
            float slot = kIconSlot * WorldIconMetrics.SizeFactor;
            var kinds = VehicleRestrictionUtils.Kinds;
            int longest = 0;
            for (int g = 0; g < _groups.Count; g++)
            {
                float3 row = middle + right * ((g - (_groups.Count - 1) * 0.5f) * slot);
                int place = 0;
                int count = math.countbits((uint)_groups[g].kinds);
                longest = math.max(longest, count);
                for (int k = 0; k < kinds.Length; k++)
                {
                    if ((_groups[g].kinds & kinds[k]) == 0) continue;
                    _items.Add(new Item
                    {
                        lane = _groups[g].index,
                        kind = kinds[k],
                        access = _groups[g].Access(kinds[k]),
                        position = row + along * ((place - (count - 1) * 0.5f) * slot),
                        lanePosition = _groups[g].position,
                    });
                    place++;
                }
            }

            if (!VehicleRestrictionUtils.CanBePrivate(EntityManager, edge)) return;
            _items.Add(new Item
            {
                isPrivateStreet = true,
                isOn = VehicleRestrictionUtils.IsPrivate(EntityManager, edge),
                // The next place after the longest row: across a wider gap the cursor would reach
                // the road underneath, which takes the focus.
                position = middle + along * ((longest + 1) * 0.5f * slot),
                lanePosition = middle,
            });
        }

        /// <summary>The direction along the road at its middle, level.</summary>
        private static float3 Along(Bezier4x3 bezier)
        {
            float3 tangent = MathUtils.Tangent(bezier, 0.5f);
            return math.normalizesafe(new float3(tangent.x, 0f, tangent.z));
        }

        /// <summary>The icon under the mouse, compared in screen space because the icons keep
        /// their size on screen whatever the zoom.</summary>
        private int FindIconUnderCursor()
        {
            if (_items.Count == 0) return -1;
            var cam = Camera.main;
            if (cam == null) return -1;

            Vector3 mouse = InputManager.instance.mousePosition;
            int best = -1;
            float bestDistanceSq = float.MaxValue;
            for (int i = 0; i < _items.Count; i++)
            {
                Vector3 screen = cam.WorldToScreenPoint(_items[i].position);
                if (screen.z <= 0f) continue;
                float radius = WorldIconMetrics.HitRadiusPixels(WorldIconMetrics.Scale(screen.z));
                float dx = screen.x - mouse.x;
                float dy = screen.y - mouse.y;
                float distanceSq = dx * dx + dy * dy;
                if (distanceSq <= radius * radius && distanceSq < bestDistanceSq)
                {
                    best = i;
                    bestDistanceSq = distanceSq;
                }
            }
            return best;
        }

        protected override void OnClick()
        {
            if (_focus == Entity.Null || _hovered < 0 || _hovered >= _items.Count) return;
            var item = _items[_hovered];
            if (item.isPrivateStreet)
            {
                SetPrivateStreet(!item.isOn);
                return;
            }
            VehicleAccess access = VehicleRestrictionUtils.Next(item.kind, item.access);
            int changed = 0, skipped = 0;
            if (_shift)
            {
                SpeedLimitUtils.CollectRoute(EntityManager, _focus, _route);
                for (int i = 0; i < _route.Count; i++)
                {
                    int mapped = VehicleRestrictionUtils.MapGroup(EntityManager, _focus, item.lane, _route[i].edge, _route[i].flipped);
                    if (mapped < 0 || (access != VehicleAccess.Allowed && !VehicleRestrictionUtils.CanUse(EntityManager, _route[i].edge, mapped, item.kind)))
                    {
                        skipped++;
                        continue;
                    }
                    if (VehicleRestrictionUtils.Set(EntityManager, _route[i].edge, mapped, item.kind, access)) changed++;
                }
                if (skipped > 0) ShowMessage(kMsgRouteLanes);
            }
            else if (VehicleRestrictionUtils.Set(EntityManager, _focus, item.lane, item.kind, access))
            {
                changed++;
            }
            log.Debug($"VehicleRestrictionToolSystem: edge {_focus.Index} lane {item.lane} {item.kind}: {access}, {changed} changed, {skipped} skipped");
            _fastRefreshFrames = kFastRefreshFrames;
        }

        /// <summary>Makes the road, with Shift the stretch and with Shift+Alt the whole named
        /// street, private or ordinary.</summary>
        private void SetPrivateStreet(bool on)
        {
            CollectPrivateRoute();
            int changed = 0, skipped = 0;
            for (int i = 0; i < _route.Count; i++)
            {
                if (!VehicleRestrictionUtils.CanBePrivate(EntityManager, _route[i].edge)) skipped++;
                else if (VehicleRestrictionUtils.SetPrivate(EntityManager, _route[i].edge, on)) changed++;
            }
            if (skipped > 0) ShowMessage(kMsgPrivateLanes);
            log.Debug($"VehicleRestrictionToolSystem: edge {_focus.Index} private street: {on}, {changed} changed, {skipped} skipped");
            _fastRefreshFrames = kFastRefreshFrames;
        }

        /// <summary>The roads a click on the private street icon changes, the one shown
        /// first.</summary>
        private void CollectPrivateRoute()
        {
            if (_shift && _alt)
            {
                SpeedLimitUtils.CollectNamedRoad(EntityManager, _focus, _route);
            }
            else if (_shift)
            {
                SpeedLimitUtils.CollectRoute(EntityManager, _focus, _route);
            }
            else
            {
                _route.Clear();
                _route.Add(new RouteEdge { edge = _focus });
            }
        }

        protected override bool StepBack()
        {
            if (_focus == Entity.Null) return false;
            ClearFocus();
            return true;
        }

        // Right-click is handled in OnToolUpdate through RightClicked.
        protected override bool OnSecondaryClick() => false;

        public override void CollectRings(List<HoverRing> rings)
        {
            if (_focus == Entity.Null || !SpeedLimitUtils.IsEligible(EntityManager, _focus)) return;
            rings.Add(new HoverRing
            {
                position = SpeedLimitUtils.Midpoint(EntityManager, _focus),
                diameter = math.clamp(SpeedLimitUtils.Width(EntityManager, _focus) + 2f, 8f, 60f),
                style = HoverRingStyle.Selected,
            });
            if (_hovered < 0 || _hovered >= _items.Count) return;

            // The lane group the hovered icon belongs to, or the middle of the road.
            rings.Add(new HoverRing
            {
                position = _items[_hovered].lanePosition,
                diameter = 4f,
                style = applyAction.IsPressed() ? HoverRingStyle.Pressed : HoverRingStyle.Normal,
            });

            // With Shift held, the rest of the stretch or street a click would cover.
            if (!_shift) return;
            if (_items[_hovered].isPrivateStreet) CollectPrivateRoute();
            else SpeedLimitUtils.CollectRoute(EntityManager, _focus, _route);
            for (int i = 1; i < _route.Count && i <= kRouteMaxRings; i++)
            {
                rings.Add(new HoverRing
                {
                    position = SpeedLimitUtils.Midpoint(EntityManager, _route[i].edge),
                    diameter = 6f,
                    style = HoverRingStyle.Normal,
                });
            }
        }

        public override void CollectIcons(OverlayLevel level, float3 cameraPosition, List<WorldIcon> icons)
        {
            if (level == OverlayLevel.Persistent && (Mod.Settings == null || !Mod.Settings.PersistentVehicleRestrictions || !CitySettingsSystem.IsOn(Feature.VehicleRestrictions)))
                return;

            if (level == OverlayLevel.Active)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    icons.Add(new WorldIcon
                    {
                        id = (_focus.Index << 7) | (i + 1),
                        position = _items[i].position,
                        kind = _items[i].isPrivateStreet
                            ? _items[i].isOn ? WorldIconKind.VehiclePrivateStreet : WorldIconKind.VehicleThroughStreet
                            : IconFor(_items[i].kind, _items[i].access),
                        highlight = i == _hovered,
                    });
                }
            }

            RefreshSummary(cameraPosition);
            for (int i = 0; i < _summary.Count; i++)
            {
                if (level == OverlayLevel.Active && _summary[i].edge == _focus) continue;
                icons.Add(new WorldIcon
                {
                    id = (_summary[i].edge.Index << 7) | (_summary[i].isPrivateStreet ? kPrivateMarkerId : 0),
                    position = _summary[i].position,
                    kind = _summary[i].isPrivateStreet ? WorldIconKind.VehiclePrivateStreet : WorldIconKind.VehicleRestricted,
                });
            }
        }

        private static WorldIconKind IconFor(VehicleKinds kind, VehicleAccess access)
        {
            bool banned = access == VehicleAccess.Banned;
            bool discouraged = access == VehicleAccess.Discouraged;
            switch (kind)
            {
                case VehicleKinds.Cars: return banned ? WorldIconKind.VehicleCarBanned : discouraged ? WorldIconKind.VehicleCarDiscouraged : WorldIconKind.VehicleCar;
                case VehicleKinds.Taxis: return banned ? WorldIconKind.VehicleTaxiBanned : WorldIconKind.VehicleTaxi;
                case VehicleKinds.Buses: return banned ? WorldIconKind.VehicleBusBanned : WorldIconKind.VehicleBus;
                case VehicleKinds.Trucks: return banned ? WorldIconKind.VehicleTruckBanned : discouraged ? WorldIconKind.VehicleTruckDiscouraged : WorldIconKind.VehicleTruck;
                case VehicleKinds.Services: return banned ? WorldIconKind.VehicleServiceBanned : WorldIconKind.VehicleService;
                case VehicleKinds.Emergency: return banned ? WorldIconKind.VehicleEmergencyBanned : WorldIconKind.VehicleEmergency;
                case VehicleKinds.Bicycles: return banned ? WorldIconKind.VehicleBicycleBanned : WorldIconKind.VehicleBicycle;
                default: return WorldIconKind.None;
            }
        }

        /// <summary>Rebuilds the list of roads with restrictions near the camera.</summary>
        private void RefreshSummary(float3 cameraPosition)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            bool fast = _fastRefreshFrames > 0;
            if (fast) _fastRefreshFrames--;
            bool moved = math.distancesq(cameraPosition, _summaryCenter) > kRefreshCameraMove * kRefreshCameraMove;
            if (!fast && !moved && now < _nextSummaryTime) return;

            _nextSummaryTime = now + kRefreshSeconds;
            _summaryCenter = cameraPosition;
            _summary.Clear();
            _near.Clear();

            float maxDistanceSq = kIconMaxDistance * kIconMaxDistance;
            using (var edges = _restrictedQuery.ToEntityArray(Allocator.Temp))
            using (var curves = _restrictedQuery.ToComponentDataArray<Curve>(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    float3 middle = (curves[i].m_Bezier.a + curves[i].m_Bezier.d) * 0.5f;
                    float distanceSq = math.distancesq(middle, cameraPosition);
                    if (distanceSq <= maxDistanceSq && IsInView(EntityManager, edges[i])) _near.Add((distanceSq, edges[i]));
                }
            }
            _near.Sort((a, b) => a.distanceSq.CompareTo(b.distanceSq));
            for (int n = 0; n < _near.Count && n < kSummaryMaxEdges; n++)
            {
                Entity edge = _near[n].edge;
                float3 position = SpeedLimitUtils.Midpoint(EntityManager, edge);
                bool restricted = VehicleRestrictionUtils.HasRestrictions(EntityManager, edge);
                if (restricted) _summary.Add(new Marker { edge = edge, position = position });
                if (!VehicleRestrictionUtils.IsPrivate(EntityManager, edge)) continue;
                // Beside the other marker where the road has both.
                if (restricted) position += Along(EntityManager.GetComponentData<Curve>(edge).m_Bezier) * (kIconSlot * WorldIconMetrics.SizeFactor);
                _summary.Add(new Marker { edge = edge, position = position, isPrivateStreet = true });
            }
        }
    }
}
