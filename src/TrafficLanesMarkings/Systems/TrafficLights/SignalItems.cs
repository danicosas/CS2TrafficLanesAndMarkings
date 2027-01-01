using System.Collections.Generic;
using Game.Common;
using Game.Input;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>One clickable light of the selected junction, or a switch: with the movement
    /// PedestrianAuto that of a crossing between following the vehicle lights and by hand, with
    /// the movement None that of buses or trams between lights of their own and the car
    /// lights.</summary>
    public struct SignalItem
    {
        public Entity edge;
        /// <summary>Whose light it is; Cars also for a crossing.</summary>
        public SignalVehicles vehicles;
        public SignalMovements movement;
        public float3 position;
        public WorldIconKind icon;
        public int id;
    }

    /// <summary>A junction with a program, for the summary icons.</summary>
    public struct SignalMarker
    {
        public Entity node;
        public float3 position;
        public WorldIconKind icon;
        public float distanceSq;
    }

    /// <summary>
    /// What Manual and Timed Traffic Lights both put on the map: a light per way through the
    /// junction on each road (in a row across the road where its lanes enter, ordered as a
    /// driver sees them), behind it a row for buses and one for trams where they have or can have
    /// lights of their own, one per crossing with its automatic or by-hand switch beside it, and
    /// a marker on every junction with a program. The rows behind each other with the vehicle's
    /// sign are as in Traffic Manager: President Edition (ManualTrafficLightsTool).
    /// </summary>
    public static class SignalItems
    {
        // Lights of one road sit this far apart across it, and this far out from where its
        // lanes enter the junction, in metres.
        private const float kSpacingM = 3.8f;
        private const float kSetbackM = 6f;
        // From one row of lights to the next, in metres.
        private const float kRowM = 4.4f;
        public const float kMarkerMaxDistance = 500f;
        public const int kMaxMarkers = 150;
        // Needs an entry in the UI's mods/toolbar.tsx, like the messages of the two tools.
        public const string kMessageTramsShareLane = "trafficLightPrograms.tramsShareLane";

        public static void Build(EntityManager em, Entity node, List<SignalApproach> approaches, byte step, bool leftHandTraffic, List<SignalItem> items)
        {
            items.Clear();
            // Left to right as the driver sees them; the U-turn is on the side away from
            // the kerb.
            var order = leftHandTraffic
                ? new[] { SignalMovements.Left, SignalMovements.Ahead, SignalMovements.Right, SignalMovements.UTurn }
                : new[] { SignalMovements.UTurn, SignalMovements.Left, SignalMovements.Ahead, SignalMovements.Right };
            var shown = TrafficLightProgramUtils.ShownLights(em, node, approaches, leftHandTraffic)[step];
            for (int a = 0; a < approaches.Count; a++)
            {
                var approach = approaches[a];
                RoadLights lights = shown[a];
                float2 inward = -approach.outward;
                float3 right = new float3(inward.y, 0f, -inward.x);
                float3 outward = new float3(approach.outward.x, 0f, approach.outward.y);
                float3 rowCentre = approach.vehicleAnchor + outward * kSetbackM;
                float3 nextRow = outward * (kRowM * WorldIconMetrics.SizeFactor);
                if (AddRow(items, approach, SignalVehicles.Cars, approach.ways.Of(lights.OnCarLights), lights.green.cars, order, WorldIconKind.None, rowCentre, right))
                    rowCentre += nextRow;
                for (int kind = (int)SignalVehicles.Buses; kind <= (int)SignalVehicles.Trams; kind <<= 1)
                {
                    var vehicles = (SignalVehicles)kind;
                    bool owns = lights.Owns(vehicles);
                    WorldIconKind sign = WorldIconKind.None;
                    if (owns) sign = vehicles == SignalVehicles.Buses ? WorldIconKind.SignalBusOwn : WorldIconKind.SignalTramOwn;
                    else if ((approach.CanOwn & vehicles) != 0) sign = vehicles == SignalVehicles.Buses ? WorldIconKind.SignalBusFollows : WorldIconKind.SignalTramFollows;
                    else if (vehicles == SignalVehicles.Trams && approach.tramsShareLane) sign = WorldIconKind.SignalTramShared;
                    if (sign == WorldIconKind.None) continue;
                    var movements = owns ? approach.ways.Of(vehicles) : SignalMovements.None;
                    if (AddRow(items, approach, vehicles, movements, lights.green.Of(vehicles), order, sign, rowCentre, right)) rowCentre += nextRow;
                }
                if ((approach.movements & SignalMovements.Pedestrian) != 0)
                {
                    items.Add(new SignalItem
                    {
                        edge = approach.edge,
                        vehicles = SignalVehicles.Cars,
                        movement = SignalMovements.Pedestrian,
                        position = approach.crossingAnchor,
                        icon = IconFor(SignalMovements.Pedestrian, (lights.green.cars & SignalMovements.Pedestrian) != 0),
                        id = IconId(approach.edge, Slot(SignalMovements.Pedestrian)),
                    });
                    items.Add(new SignalItem
                    {
                        edge = approach.edge,
                        vehicles = SignalVehicles.Cars,
                        movement = SignalMovements.PedestrianAuto,
                        position = approach.crossingAnchor + right * (kSpacingM * WorldIconMetrics.SizeFactor),
                        icon = (lights.green.cars & SignalMovements.PedestrianAuto) != 0 ? WorldIconKind.SignalCrossingAuto : WorldIconKind.SignalCrossingByHand,
                        id = IconId(approach.edge, Slot(SignalMovements.PedestrianAuto)),
                    });
                }
            }
        }

        /// <summary>One row across the road: the vehicle's sign, if it has one, and then a light
        /// per way in <paramref name="movements"/>. False when that is nothing.</summary>
        private static bool AddRow(List<SignalItem> items, in SignalApproach approach, SignalVehicles vehicles, SignalMovements movements, SignalMovements green,
            SignalMovements[] order, WorldIconKind sign, float3 centre, float3 right)
        {
            int count = sign != WorldIconKind.None ? 1 : 0;
            for (int k = 0; k < order.Length; k++)
            {
                if ((movements & order[k]) != 0) count++;
            }
            if (count == 0) return false;
            // Slots 0 to 5 and the markers' two come first; then six for the buses and six for
            // the trams.
            int slots = vehicles == SignalVehicles.Cars ? 0 : (vehicles == SignalVehicles.Buses ? 8 : 14);
            int place = 0;
            for (int k = -1; k < order.Length; k++)
            {
                bool isSign = k < 0;
                if (isSign ? sign == WorldIconKind.None : (movements & order[k]) == 0) continue;
                float offset = (place - (count - 1) * 0.5f) * kSpacingM * WorldIconMetrics.SizeFactor;
                place++;
                var movement = isSign ? SignalMovements.None : order[k];
                items.Add(new SignalItem
                {
                    edge = approach.edge,
                    vehicles = vehicles,
                    movement = movement,
                    position = centre + right * offset,
                    icon = isSign ? sign : IconFor(movement, (green & movement) != 0),
                    id = IconId(approach.edge, slots + (isSign ? 5 : Slot(movement))),
                });
            }
            return true;
        }

        /// <summary>What a click on an item does in this step. Returns the message to show when
        /// it is refused, otherwise null.</summary>
        public static string Click(EntityManager em, Entity node, byte step, in SignalItem item, bool leftHandTraffic)
        {
            if (item.movement != SignalMovements.None)
            {
                TrafficLightProgramUtils.ToggleLight(em, node, step, item.edge, item.vehicles, item.movement, leftHandTraffic);
                return null;
            }
            if (item.icon == WorldIconKind.SignalTramShared) return kMessageTramsShareLane;
            bool follows = item.icon == WorldIconKind.SignalBusFollows || item.icon == WorldIconKind.SignalTramFollows;
            TrafficLightProgramUtils.SetOwnLights(em, node, item.edge, item.vehicles, follows);
            return null;
        }

        // Slots of the junction's own two icons.
        public const int kMarkerSlot = 6;
        public const int kAutoSlot = 7;

        /// <summary>A number for one of up to 32 icons of a junction or road, the same from frame
        /// to frame.</summary>
        public static int IconId(Entity entity, int slot) => entity.Index * 32 + slot;

        private static int Slot(SignalMovements movement)
        {
            switch (movement)
            {
                case SignalMovements.Left: return 0;
                case SignalMovements.Ahead: return 1;
                case SignalMovements.Right: return 2;
                case SignalMovements.UTurn: return 3;
                case SignalMovements.PedestrianAuto: return 5;
                default: return 4;
            }
        }

        public static WorldIconKind IconFor(SignalMovements movement, bool green)
        {
            switch (movement)
            {
                case SignalMovements.Left: return green ? WorldIconKind.SignalLeftGreen : WorldIconKind.SignalLeftRed;
                case SignalMovements.Ahead: return green ? WorldIconKind.SignalAheadGreen : WorldIconKind.SignalAheadRed;
                case SignalMovements.Right: return green ? WorldIconKind.SignalRightGreen : WorldIconKind.SignalRightRed;
                case SignalMovements.UTurn: return green ? WorldIconKind.SignalUTurnGreen : WorldIconKind.SignalUTurnRed;
                default: return green ? WorldIconKind.SignalPedestrianGreen : WorldIconKind.SignalPedestrianRed;
            }
        }

        /// <summary>Index of the position under the mouse among <paramref name="positions"/>,
        /// compared on screen because the icons keep their size whatever the zoom; -1 for
        /// none.</summary>
        public static int HitTest(List<float3> positions)
        {
            if (positions.Count == 0) return -1;
            var cam = Camera.main;
            if (cam == null || InputManager.instance.mouseOverUI) return -1;
            Vector3 mouse = InputManager.instance.mousePosition;
            int best = -1;
            float bestDistanceSq = float.MaxValue;
            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 screen = cam.WorldToScreenPoint(positions[i]);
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

        /// <summary>The marker of a junction with a program.</summary>
        public static WorldIconKind ProgramIcon(EntityManager em, Entity node)
        {
            if (em.GetComponentData<TrafficLightProgram>(node).kind == TrafficLightProgramKind.Manual) return WorldIconKind.SignalProgramManual;
            var timeline = em.GetComponentData<TrafficLightProgram>(TrafficLightProgramUtils.LeaderOf(em, node));
            return (timeline.flags & TrafficLightProgramFlags.Running) != 0 ? WorldIconKind.SignalProgramRunning : WorldIconKind.SignalProgramTimed;
        }

        /// <summary>Every junction with a program near the camera, nearest first; in the underground
        /// view only those in tunnels.</summary>
        public static void CollectMarkers(EntityManager em, EntityQuery programQuery, float3 cameraPosition, List<SignalMarker> markers)
        {
            markers.Clear();
            float maxDistanceSq = kMarkerMaxDistance * kMarkerMaxDistance;
            using var nodes = programQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                Entity node = nodes[i];
                if (!em.HasComponent<Node>(node)) continue;
                float3 position = em.GetComponentData<Node>(node).m_Position;
                float distanceSq = math.distancesq(position, cameraPosition);
                if (distanceSq > maxDistanceSq || !TLMToolSystemBase.IsInView(em, node)) continue;
                markers.Add(new SignalMarker { node = node, position = position, icon = ProgramIcon(em, node), distanceSq = distanceSq });
            }
            if (markers.Count > kMaxMarkers)
            {
                markers.Sort((x, y) => x.distanceSq.CompareTo(y.distanceSq));
                markers.RemoveRange(kMaxMarkers, markers.Count - kMaxMarkers);
            }
        }

        public static EntityQueryDesc ProgramQueryDesc() => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<TrafficLightProgram>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        };
    }
}
