using System;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Intersect: the fifth mode of Edit Network, after Network Multitool's Intersect segments.
    // Points at the place where two roads run across each other without a junction; the preview
    // shows the junction, a click makes it.
    //
    // The game makes no junction from a split of each road at the same point. It knows a node by
    // the thing it stands on: two splits become one node only when they name the same road
    // (GenerateNodesSystem.NodeKey.Equals, CollectUpdatesJob), and a node cuts only the road it
    // names (GenerateEdgesSystem.SplitEdge). So one road is split, as in Add node, and the other
    // is deleted and made again in two halves that end on that split. All three then name the
    // same road at the same place, and the game makes one node of them with four roads. That is
    // also how the game's own road tool joins a road it draws to one it crosses: the new road is
    // cut into courses that name the old one (CourseSplitSystem.UpdateCourses).
    //
    // The halves follow the old road's curve, so SegmentRuleSystem takes them for the pieces of a
    // split and hands the settings over, as it does for the other road.
    //
    // Heights: the node goes halfway between the two roads. A raised or lowered road that is made
    // again is laid on the straight line between its ends, whatever the ground does (see the
    // note on heights in EditNetworkToolSystem.Connect.cs), and the preview is measured against
    // the old road. Of two such roads the one that is closest to those lines is made again.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintIntersect = "editNetwork.intersect";
        public const string kMessageIntersectNone = "editNetwork.intersect.none";
        public const string kMessageIntersectOwned = "editNetwork.intersect.owned";
        public const string kMessageIntersectUnsupported = "editNetwork.intersect.unsupported";
        public const string kMessageIntersectShared = "editNetwork.intersect.shared";
        public const string kMessageIntersectHeight = "editNetwork.intersect.height";
        public const string kMessageIntersectTooClose = "editNetwork.intersect.tooClose";
        public const string kMessageIntersectRaised = "editNetwork.intersect.raised";
        public const string kMessageIntersectRefused = "editNetwork.intersect.refused";

        // Two roads further apart than this in height, in metres, pass over each other. The game
        // itself joins roads as soon as the spaces above and below them overlap
        // (CourseSplitSystem.IsUnder, IsOver), which is several metres; SegmentRuleSystem knows
        // the halves of a road again when they are within two metres of it (kOnCurveHeight).
        private const float kCrossingHeight = 2f;
        // In how many parts a half of a road is cut to compare its heights.
        private const int kHeightSamples = 4;

        /// <summary>A junction to make. The default is none.</summary>
        private struct Crossing : IEquatable<Crossing>
        {
            /// <summary>The road the game splits, and where on its curve.</summary>
            public Entity split;
            public float splitPosition;
            /// <summary>The road that is made again in two halves, and where they meet.</summary>
            public Entity remade;
            public float remadePosition;
            public float3 point;

            public bool Equals(Crossing other)
                => split == other.split && splitPosition == other.splitPosition
                   && remade == other.remade && remadePosition == other.remadePosition && point.Equals(other.point);
        }

        private Game.Net.SearchSystem _netSearchSystem;

        // The junction a click would make, and the one the current preview was written for.
        private Crossing _crossing;
        private Crossing _previewCrossing;

        private void UpdateCrossingHover()
        {
            if (!HitSomething) return;
            if (!RoadCrossings.TryFind(EntityManager, _netSearchSystem, CursorWorldPos, Underground, out RoadCrossing found))
            {
                _refusal = kMessageIntersectNone;
                return;
            }
            _ringPosition = found.point;
            _ringDiameter = math.max(found.width, kRingMinDiameter);
            _refusal = PlanCrossing(found, out _crossing);
        }

        /// <summary>Why there can be no junction (a message key), or null.</summary>
        private string PlanCrossing(RoadCrossing found, out Crossing crossing)
        {
            crossing = default;
            string refusal = CheckCrossedRoad(found.first) ?? CheckCrossedRoad(found.second);
            if (refusal != null) return refusal;
            if (HasOwner(found.first) && HasOwner(found.second) && OwnerOf(found.first) != OwnerOf(found.second)) return kMessageBuildingMixed;
            // The game makes no second road between two nodes (GenerateEdgesSystem.ConnectionExists).
            if (RoadCrossings.SharedNode(EntityManager, found.first, found.second) != Entity.Null) return kMessageIntersectShared;
            float3 onFirst = PointOn(found.first, found.firstPosition);
            float3 onSecond = PointOn(found.second, found.secondPosition);
            if (math.abs(onFirst.y - onSecond.y) > kCrossingHeight) return kMessageIntersectHeight;
            if (!IsClearOfEnds(found.first, found.firstPosition) || !IsClearOfEnds(found.second, found.secondPosition)) return kMessageIntersectTooClose;

            // A road with other networks built into it can only be split. Of two that will do,
            // the one further from the ground is made again: the node takes its height kind from
            // the road that is split, and a ramp's would lift a road on the ground. With both off
            // the ground it is the one that keeps its heights best.
            bool canFirst = CanJoin(found.first, PrefabOf(found.first)) && CanRemakeAcross(found.first, found.second);
            bool canSecond = CanJoin(found.second, PrefabOf(found.second)) && CanRemakeAcross(found.second, found.first);
            // Where one of the two is a building's, that one: the game lets a road split a
            // building's only when it is of the same building (CourseSplitSystem.CanConnect).
            if (HasOwner(found.first) != HasOwner(found.second))
            {
                canFirst &= HasOwner(found.first);
                canSecond &= HasOwner(found.second);
            }
            if (!canFirst && !canSecond)
                return IsBoughtUpgrade(found.first) || IsBoughtUpgrade(found.second) ? kMessageBuildingUpgrade : kMessageIntersectUnsupported;
            bool remakeFirst = canFirst;
            if (canFirst && canSecond)
            {
                remakeFirst = IsOffGround(found.first) && IsOffGround(found.second)
                    ? OffStraightLines(found.first, found.firstPosition) <= OffStraightLines(found.second, found.secondPosition)
                    : HeightOffGround(found.first) >= HeightOffGround(found.second);
            }
            float3 point = remakeFirst ? onFirst : onSecond;
            point.y = (onFirst.y + onSecond.y) * 0.5f;
            crossing = new Crossing
            {
                split = remakeFirst ? found.second : found.first,
                splitPosition = remakeFirst ? found.secondPosition : found.firstPosition,
                remade = remakeFirst ? found.first : found.second,
                remadePosition = remakeFirst ? found.firstPosition : found.secondPosition,
                point = point,
            };
            return null;
        }

        /// <summary>False for a road bought as an upgrade where the game would not tie its halves
        /// to the road that is split: that one has to be bought like it.</summary>
        private bool CanRemakeAcross(Entity road, Entity split)
            => !IsBoughtUpgrade(road) || (IsBoughtUpgrade(split) && CanTieBought(road, split) && CanRemakeBought(road));

        /// <summary>The refusals of Add node, as message keys of this mode.</summary>
        private string CheckCrossedRoad(Entity edge)
        {
            string owned = CheckOwner(edge, kMessageIntersectOwned);
            if (owned != null) return owned;
            Entity prefab = PrefabOf(edge);
            return EntityManager.HasComponent<NetGeometryData>(prefab) && CanSplit(edge, prefab) ? null : kMessageIntersectUnsupported;
        }

        private bool IsClearOfEnds(Entity edge, float curvePosition)
            => IsClearOfEnds(EntityManager.GetComponentData<Edge>(edge), EntityManager.GetComponentData<Curve>(edge).m_Length,
                EntityManager.GetComponentData<NetGeometryData>(PrefabOf(edge)), curvePosition);

        private Entity PrefabOf(Entity edge) => EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab;

        private float3 PointOn(Entity edge, float curvePosition)
            => MathUtils.Position(EntityManager.GetComponentData<Curve>(edge).m_Bezier, curvePosition);

        private float HeightOffGround(Entity edge) => math.cmax(math.abs(ElevationOf(edge).m_Elevation));

        /// <summary>Raised or lowered, as opposed to a road that follows the ground.</summary>
        private bool IsOffGround(Entity edge)
            => HeightKind(new JoinedPart(edge, turned: false), EntityManager.GetComponentData<NetGeometryData>(PrefabOf(edge))) != default(CompositionFlags);

        /// <summary>How far the road is above or below the straight lines from its ends to a
        /// place on it, at most, in metres: what a raised or lowered road would move by when it
        /// is made again in two halves.</summary>
        private float OffStraightLines(Entity edge, float curvePosition)
        {
            var curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            return math.max(OffStraightLine(MathUtils.Cut(curve, new float2(0f, curvePosition))),
                OffStraightLine(MathUtils.Cut(curve, new float2(curvePosition, 1f))));
        }

        private static float OffStraightLine(Bezier4x3 half)
        {
            float length = MathUtils.Length(half.xz);
            float most = 0f;
            for (int i = 1; i < kHeightSamples; i++)
            {
                float t = (float)i / kHeightSamples;
                float line = math.lerp(half.a.y, half.d.y, MathUtils.Length(half.xz, new Bounds1(0f, t)) / length);
                most = math.max(most, math.abs(MathUtils.Position(half, t).y - line));
            }
            return most;
        }

        private void WriteCrossing(EntityCommandBuffer commandBuffer)
        {
            Entity road = _crossing.remade;
            var ends = EntityManager.GetComponentData<Edge>(road);
            var curve = EntityManager.GetComponentData<Curve>(road).m_Bezier;
            var geometry = EntityManager.GetComponentData<NetGeometryData>(PrefabOf(road));
            var first = MathUtils.Cut(curve, new float2(0f, _crossing.remadePosition));
            var second = MathUtils.Cut(curve, new float2(_crossing.remadePosition, 1f));
            first.d = _crossing.point;
            second.a = _crossing.point;

            WriteDelete(commandBuffer, road);
            var firstCourse = MakeCourse(first, ends.m_Start, _crossing.split);
            var secondCourse = MakeCourse(second, _crossing.split, ends.m_End);
            firstCourse.m_EndPosition.m_SplitPosition = _crossing.splitPosition;
            secondCourse.m_StartPosition.m_SplitPosition = _crossing.splitPosition;
            if (IsOffGround(road))
            {
                firstCourse.m_StartPosition.m_Elevation = geometry.m_ElevationLimit;
                firstCourse.m_EndPosition.m_Elevation = -geometry.m_ElevationLimit;
                secondCourse.m_StartPosition.m_Elevation = geometry.m_ElevationLimit;
                secondCourse.m_EndPosition.m_Elevation = -geometry.m_ElevationLimit;
            }

            // DisableMerge: the halves lie where the road lay, so they must not be cut or tied to
            // others on their way (CourseSplitSystem.FindOverlapsJob).
            const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.DisableMerge;
            firstCourse.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
            firstCourse.m_EndPosition.m_Flags = kSides;
            secondCourse.m_StartPosition.m_Flags = kSides;
            secondCourse.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;

            // Where the zoning grid starts at the ends, and at the new node as after a split
            // (GenerateEdgesSystem.SplitEdge).
            var whole = new JoinedPart(road, turned: false);
            bool startAligned = whole.IsHalfAligned(EntityManager, atStart: true);
            if (startAligned) firstCourse.m_StartPosition.m_Flags |= CoursePosFlags.HalfAlign;
            if (whole.IsHalfAligned(EntityManager, atStart: false)) secondCourse.m_EndPosition.m_Flags |= CoursePosFlags.HalfAlign;
            bool oddCells = ((int)math.round(firstCourse.m_Length / 4f) & 1) != 0;
            if ((geometry.m_Flags & Game.Net.GeometryFlags.SnapCellSize) != 0 && oddCells != startAligned)
            {
                firstCourse.m_EndPosition.m_Flags |= CoursePosFlags.HalfAlign;
                secondCourse.m_StartPosition.m_Flags |= CoursePosFlags.HalfAlign;
            }
            KeepLevel(ref firstCourse, road);
            KeepLevel(ref secondCourse, road);
            commandBuffer.AddComponent(WriteSameRoad(commandBuffer, road), firstCourse);
            commandBuffer.AddComponent(WriteSameRoad(commandBuffer, road), secondCourse);
        }

        private void IntersectClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            // Only what is on screen can be built; without a preview there is nothing yet.
            if (_crossing.split == Entity.Null || !_crossing.Equals(_previewCrossing)) return;
            string refusal = CheckCrossingPreview();
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: edges {_crossing.split.Index} and {_crossing.remade.Index} not joined: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: junction made, edge {_crossing.split.Index} split and {_crossing.remade.Index} made again in two");
            RequestApply();
            _previewCrossing = default;
        }

        /// <summary>Why the preview is not the junction that was asked for (a message key), or
        /// null: one node on the split road, where its two halves and those of the road made
        /// again meet.</summary>
        private string CheckCrossingPreview()
        {
            Entity node = FindCrossingNode();
            if (node == Entity.Null) return kMessageIntersectRefused;
            var ends = EntityManager.GetComponentData<Edge>(_crossing.remade);
            bool offGround = IsOffGround(_crossing.remade);
            int splitHalves = 0;
            bool hasFirst = false, hasSecond = false;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var preview = EntityManager.GetComponentData<Edge>(edges[i]);
                    if (!IsNewRoad(edges[i]))
                    {
                        var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                        if (temp.m_Original == Entity.Null && (preview.m_Start == node || preview.m_End == node) && !IsBuiltIn(edges[i])) splitHalves++;
                        continue;
                    }
                    bool isFirst = !hasFirst && preview.m_End == node && StandsFor(preview.m_Start, ends.m_Start);
                    bool isSecond = !hasSecond && preview.m_Start == node && StandsFor(preview.m_End, ends.m_End);
                    if (!isFirst && !isSecond) return kMessageIntersectRefused;
                    hasFirst |= isFirst;
                    hasSecond |= isSecond;
                    if (!CanSplit(edges[i], PrefabOf(edges[i])) || (offGround && !KeepsHeight(edges[i], isFirst))) return kMessageIntersectRaised;
                }
            }
            return splitHalves == 2 && hasFirst && hasSecond && IsAllowed() ? null : kMessageIntersectRefused;
        }

        private Entity FindCrossingNode()
        {
            using (var nodes = _previewNodeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(nodes[i]);
                    if (temp.m_Original == _crossing.split && (temp.m_Flags & TempFlags.Replace) != 0) return nodes[i];
                }
            }
            return Entity.Null;
        }

        /// <summary>Whether a half of the raised or lowered road is as high as the old road was
        /// there, but for what the node was moved by, which wears off towards the far
        /// end.</summary>
        private bool KeepsHeight(Entity half, bool isFirst)
        {
            var curve = EntityManager.GetComponentData<Curve>(half).m_Bezier;
            var old = EntityManager.GetComponentData<Curve>(_crossing.remade).m_Bezier;
            float moved = _crossing.point.y - MathUtils.Position(old, _crossing.remadePosition).y;
            for (int i = 1; i < kHeightSamples; i++)
            {
                float share = (float)i / kHeightSamples;
                float3 expected = MathUtils.Position(old, math.lerp(isFirst ? 0f : 1f, _crossing.remadePosition, share));
                expected.y += moved * share;
                if (!KeepsHeight(curve, expected)) return false;
            }
            return true;
        }
    }
}
