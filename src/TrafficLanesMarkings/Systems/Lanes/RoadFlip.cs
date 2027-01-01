using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// A road the game turned round in place (Edit Network, Flip). It is the same entity before and
    /// after, so its settings stay on it but name its lanes, dots and sides as seen the old way.
    /// The tool reads what is what now (<see cref="Read"/>) while the road still runs the old way
    /// and its preview the new way; <see cref="SegmentRuleSystem"/> changes the settings
    /// (<see cref="Apply"/>) in the frame the game has turned the road, after it has worked out its
    /// new lanes.
    ///
    /// Everything stays where it is on the ground, as after a join of two roads that ran against
    /// each other. What names a lane at a junction needs a lane there with the same traffic, which
    /// a road with as many lanes one way as the other has. On a one-way road the lanes lie in the
    /// same places but carry the traffic the other way: speed limits and vehicle restrictions of
    /// single lanes stay on the lane in that place, lane connectors and arrows go. What has no
    /// counterpart is counted (<see cref="DroppedSettings"/>). So is what is stored for the traffic the
    /// road brings into a junction at the end where it brings none any more
    /// (JunctionCarryOver.FitEntry). The values of Junction Shape turn by
    /// themselves (JunctionShapeUtils.Read).
    /// </summary>
    public sealed class RoadFlip
    {
        private readonly Entity _edge;
        private readonly Edge _endsBefore;
        private readonly LaneLayout _layoutBefore;
        // The kinds of vehicles that drove into the junctions at its start and its end.
        private readonly SignalVehicles _intoStart;
        private readonly SignalVehicles _intoEnd;
        // Lanes and dots by number, before to after: the lanes with the same traffic, the lanes in
        // the same place, the dots at the junctions and those along the road.
        private readonly Dictionary<int, int> _lanes = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _places = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _endDots = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _roadDots = new Dictionary<int, int>();

        private RoadFlip(EntityManager em, Entity edge)
        {
            _edge = edge;
            _endsBefore = em.GetComponentData<Edge>(edge);
            _layoutBefore = new LaneLayout(em, edge);
            RouteUtils.TryGetVehiclesTo(em, edge, _endsBefore.m_Start, out _intoStart);
            RouteUtils.TryGetVehiclesTo(em, edge, _endsBefore.m_End, out _intoEnd);
        }

        /// <summary><paramref name="turned"/>: the road of the preview that shows
        /// <paramref name="edge"/> turned round.</summary>
        public static RoadFlip Read(EntityManager em, Entity edge, Entity turned)
        {
            var flip = new RoadFlip(em, edge);
            LaneConnectorUtils.TryMirrorLanes(em, edge, turned, flip._lanes);
            if (flip._lanes.Count > 0 || !LaneConnectorUtils.TryMirrorLanes(em, edge, turned, flip._places, reversed: true))
            {
                foreach (var lane in flip._lanes) flip._places[lane.Key] = lane.Value;
            }
            MarkingRoadDrawing.MapForTurnedEnd(em, edge, turned, flip._endDots);
            MarkingRoadDrawing.MapForStretch(em, edge, turned, sameWay: false, flip._roadDots);
            return flip;
        }

        /// <summary>Whether the game has turned the road round.</summary>
        public bool IsDone(EntityManager em)
        {
            if (!em.Exists(_edge) || em.HasComponent<Deleted>(_edge)) return false;
            var ends = em.GetComponentData<Edge>(_edge);
            return ends.m_Start == _endsBefore.m_End && ends.m_End == _endsBefore.m_Start;
        }

        public void Apply(EntityManager em)
        {
            var layoutAfter = new LaneLayout(em, _edge);
            uint layout = layoutAfter.road;
            TurnLaneRules<SpeedLimit>(em, DroppedKind.LaneSpeedLimit, (ref SpeedLimit rule)
                => rule.lane == SpeedLimit.kWholeRoad || TurnLane(ref rule.lane, ref rule.signature, layout));
            TurnLaneRules<VehicleRestriction>(em, DroppedKind.VehicleRestriction, (ref VehicleRestriction rule)
                => rule.lane == VehicleRestriction.kWholeRoad || TurnLane(ref rule.lane, ref rule.signature, layout));
            TurnLaneRules<MarkingEdgeLine>(em, DroppedKind.RoadLine, (ref MarkingEdgeLine line) =>
            {
                if (line.signature != _layoutBefore.road || !MarkingEdgeLines.HasBoundary(em, _edge, -line.lateralM)) return false;
                line.lateralM = -line.lateralM;
                line.signature = layout;
                return true;
            });
            if (em.HasComponent<ParkingBan>(_edge))
                em.SetComponentData(_edge, new ParkingBan { sides = ParkingRestrictionUtils.Flip(em.GetComponentData<ParkingBan>(_edge).sides) });
            TurnLaneRules<RoadDressing>(em, DroppedKind.RoadDressing, (ref RoadDressing dressing) =>
            {
                dressing = RoadDressingUtils.Turned(dressing);
                return true;
            });

            JunctionCarryOver.TurnRoad(em, _edge, _roadDots, layout);
            JunctionCarryOver.TurnEnd(em, _endsBefore.m_Start, _edge, _lanes, _endDots, _layoutBefore, layoutAfter);
            JunctionCarryOver.TurnEnd(em, _endsBefore.m_End, _edge, _lanes, _endDots, _layoutBefore, layoutAfter);
            JunctionCarryOver.FitEntry(em, _endsBefore.m_Start, _edge, _intoStart);
            JunctionCarryOver.FitEntry(em, _endsBefore.m_End, _edge, _intoEnd);
        }

        /// <summary>Changes a rule to what it is on the turned road; false when it has no
        /// counterpart there.</summary>
        private delegate bool Turn<T>(ref T rule);

        private void TurnLaneRules<T>(EntityManager em, DroppedKind kind, Turn<T> turn) where T : unmanaged, IBufferElementData
        {
            if (!em.HasBuffer<T>(_edge)) return;
            var kept = new List<T>();
            var rules = em.GetBuffer<T>(_edge, isReadOnly: true);
            int count = rules.Length;
            for (int i = 0; i < count; i++)
            {
                T rule = rules[i];
                if (turn(ref rule)) kept.Add(rule);
            }
            DroppedSettings.Add(kind, count - kept.Count);
            if (kept.Count == 0)
            {
                em.RemoveComponent<T>(_edge);
                return;
            }
            var target = em.GetBuffer<T>(_edge);
            target.Clear();
            for (int i = 0; i < kept.Count; i++) target.Add(kept[i]);
        }

        private bool TurnLane(ref int lane, ref uint signature, uint layout)
        {
            if (signature != _layoutBefore.road || !_places.TryGetValue(lane, out int turned)) return false;
            lane = turned;
            signature = layout;
            return true;
        }
    }
}
