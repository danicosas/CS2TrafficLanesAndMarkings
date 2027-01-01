using System.Collections.Generic;
using Colossal.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The definitions of a roundabout: every road that meets the ring is deleted and made again up
    // to it, as Intersect does with a road, what lies inside is deleted, and the ring is made of new
    // roads. All ends at one place of the ring name the same place, so the game makes one node of
    // them (GenerateNodesSystem.NodeKey), and it deletes a node that loses all its roads
    // (WillBeOrphan). Only the ring is marked as new, so it is what the city pays for.
    //
    // DisableMerge on everything: no road is cut by or tied to others on its way
    // (CourseSplitSystem.FindOverlapsJob); the game refuses a ring that runs into another road.
    //
    // Heights: a level ring lies on the line between its nodes whatever the ground does (see the
    // note on heights in EditNetworkToolSystem.Connect.cs). Where it is more than 4 m above or below
    // the ground for a part of the way the game adds a node and builds that part raised, lowered or
    // as a bridge; a ring may have such nodes, a road that is joined to it may not, it would no
    // longer be one road.
    public partial class RoundaboutToolSystem
    {
        private const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.DisableMerge;

        // The roads of the preview: one for each leg, and those of the ring in their order round it.
        private readonly List<Entity> _madeLegs = new List<Entity>();
        private readonly List<Entity> _madeRing = new List<Entity>();

        private Request Shown => _refusal == null ? _request : default;

        protected override bool PreviewChanged() => !Shown.Equals(_previewed);

        protected override void WriteDefinitions(EntityCommandBuffer commandBuffer)
        {
            _previewed = Shown;
            if (_previewed.centre == Entity.Null) return;
            for (int i = 0; i < _goneRoads.Count; i++) RoadDefinitions.WriteDelete(EntityManager, commandBuffer, _goneRoads[i]);
            for (int i = 0; i < _legs.Count; i++) WriteLeg(commandBuffer, _legs[i]);

            float raised = _previewed.followGround ? 0f : EntityManager.GetComponentData<NetGeometryData>(_previewed.road).m_ElevationLimit;
            for (int i = 0; i < _arcs.Count; i++)
            {
                var course = RoadDefinitions.Course(_arcs[i], Entity.Null, Entity.Null);
                course.m_StartPosition.m_Elevation = raised;
                course.m_EndPosition.m_Elevation = -raised;
                course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
                course.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;
                RoadDefinitions.WriteNewRoad(commandBuffer, _previewed.road, (int)math.hash(_arcs[i].a), course);
            }
        }

        private void WriteLeg(EntityCommandBuffer commandBuffer, Leg leg)
        {
            RoadDefinitions.WriteDelete(EntityManager, commandBuffer, leg.edge);
            if (leg.next != Entity.Null) RoadDefinitions.WriteDelete(EntityManager, commandBuffer, leg.next);

            var course = RoadDefinitions.Course(leg.curve, leg.endsAtRing ? leg.outer : Entity.Null, leg.endsAtRing ? Entity.Null : leg.outer);
            ref CoursePos cut = ref (leg.endsAtRing ? ref course.m_EndPosition : ref course.m_StartPosition);
            ref CoursePos kept = ref (leg.endsAtRing ? ref course.m_StartPosition : ref course.m_EndPosition);
            cut.m_Position = leg.place;
            cut.m_Elevation = leg.place.y - GroundHeight(leg.place);
            // The place of the node, which the road itself can lie beside.
            kept.m_Position = EntityManager.GetComponentData<Node>(leg.outer).m_Position;
            EntityManager.TryGetComponent(leg.outer, out Elevation elevation);
            kept.m_Elevation = elevation.m_Elevation;
            course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
            course.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;

            var geometry = EntityManager.GetComponentData<NetGeometryData>(PrefabOf(leg.edge));
            RoadDefinitions.AlignGrid(EntityManager, OuterPart(leg), movedAtStart: !leg.endsAtRing, geometry, ref course);
            // What was set for the old junction with the game's road tools does not hold at the
            // ring: a forbidden turn could keep traffic from entering it.
            var upgrades = CrosswalkUtils.WithoutEnd(EntityManager, leg.edge, isStart: !leg.endsAtRing, _cityConfigurationSystem.leftHandTraffic,
                RoadDefinitions.UpgradesOf(EntityManager, leg.edge));
            commandBuffer.AddComponent(RoadDefinitions.WriteSameRoad(EntityManager, commandBuffer, leg.edge, Entity.Null, upgrades), course);
        }

        /// <summary>The old road at the end that stays.</summary>
        private static JoinedPart OuterPart(Leg leg)
            => leg.next != Entity.Null ? new JoinedPart(leg.next, leg.nextTurned) : new JoinedPart(leg.edge, turned: false);

        /// <summary>Builds the ring that is on screen.</summary>
        private void Build()
        {
            _buildWanted = false;
            string refusal = CheckPreview();
            if (refusal != null)
            {
                log.Debug($"RoundaboutToolSystem: no ring of {_request.radius} m at node {_centre.Index}: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Info($"RoundaboutToolSystem: ring of {_request.radius} m built at node {_centre.Index}: {_madeRing.Count} road(s), {_legs.Count} joined to it, "
                + $"{_goneRoads.Count} road(s) and {_goneNodes.Count} node(s) removed");
            var cut = new RoadCut();
            for (int i = 0; i < _legs.Count; i++)
            {
                var leg = _legs[i];
                var own = new JoinedPart(leg.edge, turned: false);
                cut.pieces.Add(new RoadCut.Piece(
                    leg.next == Entity.Null ? new[] { own } : leg.endsAtRing ? new[] { OuterPart(leg), own } : new[] { own, OuterPart(leg) },
                    _madeLegs[i]));
            }
            cut.roads.AddRange(_goneRoads);
            cut.nodes.AddRange(_goneNodes);
            _segmentRules.Expect(cut);
            _setup.Expect(new List<Entity>(_madeRing));
            RequestApply();
            LetGo();
            _previewed = default;
        }

        /// <summary>Why the preview is not the roundabout that was asked for (a message key), or
        /// null: each road joined to the ring once and whole, and a ring that closes.</summary>
        private string CheckPreview()
        {
            _madeLegs.Clear();
            _madeRing.Clear();
            for (int i = 0; i < _legs.Count; i++) _madeLegs.Add(Entity.Null);
            // Roads of the ring by the node they start at.
            var ring = new Dictionary<Entity, Entity>();
            int legs = 0;
            bool others = false, inGround = false;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                    // Networks built into a road have it for an owner.
                    if (temp.m_Original != Entity.Null || (temp.m_Flags & TempFlags.Create) == 0 || RoadDefinitions.HasOwner(EntityManager, edges[i])) continue;
                    // So deep in the ground that the game makes a tunnel of it.
                    inGround |= !RoadDefinitions.CanSplit(EntityManager, edges[i], PrefabOf(edges[i]));
                    int leg = FindLeg(edges[i]);
                    if (leg >= 0)
                    {
                        _madeLegs[leg] = edges[i];
                        legs++;
                        continue;
                    }
                    Entity start = EntityManager.GetComponentData<Edge>(edges[i]).m_Start;
                    if (PrefabOf(edges[i]) != _request.road || ring.ContainsKey(start)) others = true;
                    else ring.Add(start, edges[i]);
                }
            }
            if (inGround) return kMessageGround;
            if (others) return kMessageHeight;
            if (legs != _legs.Count || ring.Count < _arcs.Count) return kMessageRefused;

            Entity first = Entity.Null;
            foreach (var road in ring)
            {
                first = road.Key;
                break;
            }
            Entity node = first;
            while (ring.TryGetValue(node, out Entity road))
            {
                _madeRing.Add(road);
                node = EntityManager.GetComponentData<Edge>(road).m_End;
                if (node == first || _madeRing.Count > ring.Count) break;
            }
            if (node != first || _madeRing.Count != ring.Count) return kMessageHeight;
            return GetAllowApply() ? null : kMessageRefused;
        }

        /// <summary>Which of the legs the road of the preview is, or -1.</summary>
        private int FindLeg(Entity previewEdge)
        {
            var ends = EntityManager.GetComponentData<Edge>(previewEdge);
            for (int i = 0; i < _legs.Count; i++)
            {
                var leg = _legs[i];
                if (_madeLegs[i] != Entity.Null || PrefabOf(previewEdge) != PrefabOf(leg.edge)) continue;
                Entity atRing = leg.endsAtRing ? ends.m_End : ends.m_Start;
                Entity outer = leg.endsAtRing ? ends.m_Start : ends.m_End;
                if (EntityManager.TryGetComponent(outer, out Temp temp) && temp.m_Original == leg.outer
                    && math.distance(EntityManager.GetComponentData<Node>(atRing).m_Position.xz, leg.place.xz) < kLengthMargin) return i;
            }
            return -1;
        }
    }
}
