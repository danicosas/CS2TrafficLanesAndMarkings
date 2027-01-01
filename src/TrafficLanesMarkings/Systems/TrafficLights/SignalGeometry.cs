using Colossal.Mathematics;
using Game.Net;
using Unity.Collections;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using PathNode = Game.Pathfind.PathNode;

// Not named after the folder: a namespace TrafficLanesMarkings.Systems.TrafficLights would
// hide the game's TrafficLights component from every other TLM system namespace.
namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// How a junction's signalled lanes are matched to the roads and directions a program is
    /// stored against. Plain functions on game data, used by TrafficLightProgramSystem in its
    /// job and by the tools on the main thread, so both see the same matching.
    ///
    ///   - A junction car lane starts at a path node owned by the road it comes from
    ///     (Lane.m_StartNode, as TurnOnRedSystem reads it); its direction is in its CarLane
    ///     flags, the ones TrafficLightInitializationSystem reads to tell straight lanes from
    ///     turns.
    ///   - Whether it is a bus lane is read off the road lane it continues: the junction lane
    ///     itself loses CarLaneFlags.PublicOnly where it leads into an ordinary lane
    ///     (LaneSystem.CreateNodeLane, LaneSystem.cs:7189). A lane is one entity with one
    ///     LaneSignal, whoever drives in it, so buses or trams that share a lane with cars can
    ///     only go by the light of that lane.
    ///   - A crossing's path nodes belong to the node (LaneSystem.CreateNodePedestrianLanes),
    ///     so its road is found by geometry: the road whose direction away from the junction
    ///     best matches the direction from the junction to the middle of the crossing.
    /// </summary>
    public static class SignalGeometry
    {
        public const CarLaneFlags kUTurn = CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
        public const CarLaneFlags kLeft = CarLaneFlags.TurnLeft | CarLaneFlags.GentleTurnLeft;
        public const CarLaneFlags kRight = CarLaneFlags.TurnRight | CarLaneFlags.GentleTurnRight;

        public static SignalMovements MovementOf(CarLaneFlags flags)
        {
            if ((flags & kUTurn) != 0) return SignalMovements.UTurn;
            if ((flags & kLeft) != 0) return SignalMovements.Left;
            if ((flags & kRight) != 0) return SignalMovements.Right;
            return SignalMovements.Ahead;
        }

        /// <summary>A lane without car flags (a tram track through the junction), by the
        /// angle between its start and end directions.</summary>
        public static SignalMovements MovementOf(Bezier4x3 curve)
        {
            float2 start = math.normalizesafe(MathUtils.StartTangent(curve).xz);
            float2 end = math.normalizesafe(MathUtils.EndTangent(curve).xz);
            float dot = math.dot(start, end);
            if (dot < -0.7f) return SignalMovements.UTurn;
            if (dot > 0.7f) return SignalMovements.Ahead;
            // Left of the direction of travel is a positive cross product (x east, z north).
            float cross = start.x * end.y - start.y * end.x;
            return cross > 0f ? SignalMovements.Left : SignalMovements.Right;
        }

        /// <summary>Whose light a vehicle lane through the junction goes by. Trams: a lane that is
        /// track only. Buses: a road lane that starts where one of the bus lanes into the junction
        /// ends (<paramref name="busLanes"/>), also when trams use it. Cars: every other
        /// one.</summary>
        public static SignalVehicles VehiclesOf(bool roadLane, PathNode start, in FixedList512Bytes<PathNode> busLanes)
        {
            if (!roadLane) return SignalVehicles.Trams;
            for (int i = 0; i < busLanes.Length; i++)
            {
                if (busLanes[i].EqualsIgnoreCurvePos(start)) return SignalVehicles.Buses;
            }
            return SignalVehicles.Cars;
        }

        /// <summary>The roads whose crossings a movement drives over, as bits, for the crossings
        /// that follow the vehicle lights. As in Traffic Manager: President Edition
        /// (CustomSegmentLights.CalculateAutoPedestrianLightState): the crossing of the road
        /// the vehicles come from, whichever way they go, and that of the roads they go to
        /// (<paramref name="targets"/>), except by the turn to the kerb side, where vehicles
        /// give way to pedestrians.</summary>
        public static int Crossed(SignalMovements movement, int approach, int targets, bool leftHandTraffic)
        {
            int crossed = 1 << approach;
            if (movement != (leftHandTraffic ? SignalMovements.Left : SignalMovements.Right)) crossed |= targets;
            return crossed;
        }

        /// <summary>A road's lights with the crossing worked out where it follows the vehicle
        /// lights: Pedestrian is set while no vehicles with green drive over it.</summary>
        public static SignalMovements Resolve(SignalMovements stored, bool crossed)
        {
            if ((stored & SignalMovements.PedestrianAuto) == 0) return stored;
            return crossed ? stored & ~SignalMovements.Pedestrian : stored | SignalMovements.Pedestrian;
        }

        /// <summary>The point from which the game looks for the traffic light nearest to a lane
        /// into the junction, 1.25 m to the driving side of its start, and the direction its
        /// vehicles go there (SecondaryObjectSystem.cs:2075-2081).</summary>
        public static float3 LightSide(Bezier4x3 lane, bool leftHandTraffic, out float2 direction)
        {
            direction = math.normalizesafe(MathUtils.StartTangent(lane).xz);
            float3 from = lane.a;
            from.xz += MathUtils.Right(direction) * math.select(1.25f, -1.25f, leftHandTraffic);
            return from;
        }

        /// <summary>Whether a traffic light faces the vehicles that go in
        /// <paramref name="direction"/>, by the game's measure (SecondaryObjectSystem.cs:2090).
        /// <paramref name="forward"/>: where the light looks, on the ground.</summary>
        public static bool FacesTraffic(float2 forward, float2 direction) => math.dot(direction, forward) < -0.70710677f;

        /// <summary>Unit direction in which the edge leaves the node, on the ground.</summary>
        public static float2 Outward(Bezier4x3 edgeCurve, bool nodeIsStart)
        {
            float2 tangent = nodeIsStart
                ? MathUtils.StartTangent(edgeCurve).xz
                : -MathUtils.EndTangent(edgeCurve).xz;
            return math.normalizesafe(tangent, new float2(0f, 1f));
        }

        /// <summary>Index into <paramref name="outward"/> of the road a crossing lies across,
        /// or -1. Only the roads in <paramref name="among"/> (bits) count.</summary>
        public static int CrossingRoad(float3 nodePosition, Bezier4x3 crossing, in FixedList128Bytes<float2> outward, int among = -1)
        {
            float2 toMiddle = math.normalizesafe(MathUtils.Position(crossing, 0.5f).xz - nodePosition.xz);
            int best = -1;
            float bestDot = 0.2f;
            for (int i = 0; i < outward.Length; i++)
            {
                if ((among & (1 << i)) == 0) continue;
                float dot = math.dot(toMiddle, outward[i]);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = i;
                }
            }
            return best;
        }
    }
}
