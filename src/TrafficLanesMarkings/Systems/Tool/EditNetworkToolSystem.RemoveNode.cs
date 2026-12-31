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
    // Remove node: the second mode of Edit Network. Points at a node between two roads; the
    // preview shows the two as one, a click removes the node.
    //
    // The definitions delete both roads and make one new road between their far ends; the game
    // deletes a node that loses all its roads (GenerateNodesSystem.WillBeOrphan). The checks
    // are those the game makes before it joins two roads itself (NodeReductionSystem.CanMove),
    // but for the straight line: a node on a bend can be removed too.
    //
    // Two roads drawn in opposite directions are joined as the game does it: one of them is
    // turned (JoinedPart), and the joined road runs the way of the longer one.
    //
    // Raised roads: the game works out the height and the elevation of a new road itself, from
    // the ground and the elevation of its two ends (CourseSplitSystem.CourseHeightData,
    // CalculateElevation), so those of the ends are handed on and the preview is measured
    // against the old roads. One that would sink, rise or stop being a bridge is refused.
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintRemove = "editNetwork.remove";
        public const string kMessageRemovePoint = "editNetwork.remove.point";
        public const string kMessageRemoveCount = "editNetwork.remove.count";
        public const string kMessageRemoveOwned = "editNetwork.remove.owned";
        public const string kMessageRemoveUnsupported = "editNetwork.remove.unsupported";
        public const string kMessageRemoveDifferent = "editNetwork.remove.different";
        public const string kMessageRemoveOpposite = "editNetwork.remove.opposite";
        public const string kMessageRemoveLoop = "editNetwork.remove.loop";
        public const string kMessageRemoveTooLong = "editNetwork.remove.tooLong";
        public const string kMessageRemoveHeight = "editNetwork.remove.height";
        public const string kMessageRemoveRefused = "editNetwork.remove.refused";

        // How far the game's own join may be off the two old roads, in metres
        // (NodeReductionSystem.TryJoinCurve).
        private const float kJoinTolerance = 0.1f;
        // Without that join: how much further the joined curve's handles reach than the old
        // ones, as a share of the distance between its ends.
        private const float kHandleReach = 0.1f;
        // How far a raised road may move up or down, in metres.
        private const float kHeightTolerance = 0.5f;

        // What the game compares when it asks whether two roads are raised alike.
        private static readonly CompositionFlags s_HeightKinds = new CompositionFlags(
            CompositionFlags.General.Elevated | CompositionFlags.General.Tunnel,
            CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered,
            CompositionFlags.Side.Raised | CompositionFlags.Side.Lowered);

        private EntityQuery _previewEdgeQuery;

        /// <summary>Whether the tool removes nodes; it adds them otherwise.</summary>
        public bool RemoveMode { get; private set; }

        // The node a click would remove, or Entity.Null, and its roads as seen in the direction
        // of the joined road: the first ends there, the second starts there.
        private Entity _node;
        private JoinedPart _first;
        private JoinedPart _second;
        // The node the current preview was written for.
        private Entity _previewNode;
        // The node under the cursor whose preview showed that it cannot be removed, and why.
        private Entity _refusedNode;
        private string _refusedWhy;

        /// <summary>Picks the mode, from the tool's window.</summary>
        public void SetRemoveMode(bool remove)
        {
            if (RemoveMode == remove) return;
            RemoveMode = remove;
            _refusedNode = Entity.Null;
            ShowMessage(null);
        }

        private void UpdateNodeHover()
        {
            Entity node = ResolveHoveredJunction();
            if (node != _refusedNode) _refusedNode = Entity.Null;
            if (node == Entity.Null)
            {
                if (HitSomething) _refusal = kMessageRemovePoint;
                return;
            }
            _ringPosition = EntityManager.GetComponentData<Node>(node).m_Position;
            _ringDiameter = JunctionUtils.RingDiameter(EntityManager, node);

            _refusal = CheckRoads(node);
            if (_refusal == null && node == _refusedNode) _refusal = _refusedWhy;
            // The preview of an earlier frame: what the game made of the join.
            if (_refusal == null && node == _previewNode)
            {
                _refusal = CheckPreview();
                if (_refusal != null)
                {
                    log.Debug($"EditNetworkToolSystem: node {node.Index} cannot be removed: {_refusal}");
                    _refusedNode = node;
                    _refusedWhy = _refusal;
                }
            }
            if (_refusal == null) _node = node;
            // Says why while the cursor is on the node; a node that can go clears it.
            ShowMessage(_refusal);
        }

        /// <summary>Why the roads at the node cannot be joined (a message key), or null; then
        /// <see cref="_first"/> and <see cref="_second"/> are set.</summary>
        private string CheckRoads(Entity node)
        {
            _first = _second = default;
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> connected)) return kMessageRemoveCount;
            // Every connection counts, also a path that only touches the side of a road here.
            Entity a = Entity.Null, b = Entity.Null;
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (EntityManager.HasComponent<Deleted>(edge)) continue;
                if (b != Entity.Null || !EntityManager.HasComponent<Road>(edge)) return kMessageRemoveCount;
                if (a == Entity.Null) a = edge;
                else b = edge;
            }
            if (b == Entity.Null) return kMessageRemoveCount;

            var endsA = EntityManager.GetComponentData<Edge>(a);
            var endsB = EntityManager.GetComponentData<Edge>(b);
            if ((endsA.m_Start != node && endsA.m_End != node) || (endsB.m_Start != node && endsB.m_End != node)) return kMessageRemoveCount;
            if (HasOwner(node) || HasOwner(a) || HasOwner(b)) return kMessageRemoveOwned;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(a).m_Prefab;
            if (!CanJoin(a, prefab) || !CanJoin(b, EntityManager.GetComponentData<PrefabRef>(b).m_Prefab)
                || !EntityManager.TryGetComponent(prefab, out NetGeometryData geometry)) return kMessageRemoveUnsupported;
            if (EntityManager.GetComponentData<PrefabRef>(b).m_Prefab != prefab) return kMessageRemoveDifferent;
            bool opposite = (endsA.m_Start == node) == (endsB.m_Start == node);
            if (opposite && (geometry.m_Flags & Game.Net.GeometryFlags.Asymmetric) != 0) return kMessageRemoveOpposite;

            // The shorter of two roads that run against each other is turned.
            bool turnA = opposite && LengthOf(a) < LengthOf(b);
            var partA = new JoinedPart(a, turnA);
            var partB = new JoinedPart(b, opposite && !turnA);
            bool startsWithA = partA.EndNode(EntityManager) == node;
            JoinedPart first = startsWithA ? partA : partB;
            JoinedPart second = startsWithA ? partB : partA;
            Entity from = first.StartNode(EntityManager);
            Entity to = second.EndNode(EntityManager);
            // The game makes no second road between two nodes (GenerateEdgesSystem.ConnectionExists).
            if (from == to || AreConnected(from, to)) return kMessageRemoveLoop;

            var kind = HeightKind(first, geometry);
            if (!SameUpgrades(first, second) || kind != HeightKind(second, geometry)) return kMessageRemoveDifferent;

            var firstCurve = first.Curve(EntityManager);
            var secondCurve = second.Curve(EntityManager);
            float limit = (kind.m_General & CompositionFlags.General.Elevated) != 0 ? geometry.m_ElevatedLength : geometry.m_EdgeLengthRange.max;
            float length = math.max(MathUtils.Length(firstCurve.xz) + MathUtils.Length(secondCurve.xz), MathUtils.Length(JoinCurves(firstCurve, secondCurve).xz));
            if (limit > 0f && length > limit + kLengthMargin) return kMessageRemoveTooLong;

            _first = first;
            _second = second;
            return null;
        }

        private float LengthOf(Entity edge) => MathUtils.Length(EntityManager.GetComponentData<Curve>(edge).m_Bezier.xz);

        private bool HasOwner(Entity entity)
            => EntityManager.TryGetComponent(entity, out Owner owner) && owner.m_Owner != Entity.Null;

        /// <summary>Also false for a road with other networks built into it: they would have to
        /// be joined as well.</summary>
        private bool CanJoin(Entity edge, Entity prefab)
            => CanSplit(edge, prefab)
               && !(EntityManager.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubNet> subNets) && subNets.Length > 0);

        private bool AreConnected(Entity from, Entity to)
        {
            if (!EntityManager.TryGetBuffer(from, true, out DynamicBuffer<ConnectedEdge> connected)) return false;
            for (int i = 0; i < connected.Length; i++)
            {
                if (EntityManager.HasComponent<Deleted>(connected[i].m_Edge)) continue;
                var ends = EntityManager.GetComponentData<Edge>(connected[i].m_Edge);
                if ((ends.m_Start == from && ends.m_End == to) || (ends.m_Start == to && ends.m_End == from)) return true;
            }
            return false;
        }

        /// <summary>Same upgrades, and the same trees and other replaced parts, on the same side
        /// as seen along the joined road.</summary>
        private bool SameUpgrades(JoinedPart first, JoinedPart second)
        {
            EntityManager.TryGetComponent(first.edge, out Upgraded a);
            EntityManager.TryGetComponent(second.edge, out Upgraded b);
            if (first.Seen(a.m_Flags) != second.Seen(b.m_Flags)) return false;

            bool hasA = EntityManager.TryGetBuffer(first.edge, true, out DynamicBuffer<SubReplacement> partsA);
            bool hasB = EntityManager.TryGetBuffer(second.edge, true, out DynamicBuffer<SubReplacement> partsB);
            int count = hasA ? partsA.Length : 0;
            if (count != (hasB ? partsB.Length : 0)) return false;
            for (int i = 0; i < count; i++)
            {
                bool found = false;
                for (int j = 0; j < count && !found; j++) found = first.Seen(partsA[i]).Equals(second.Seen(partsB[j]));
                if (!found) return false;
            }
            return true;
        }

        private Elevation ElevationOf(Entity entity)
        {
            EntityManager.TryGetComponent(entity, out Elevation elevation);
            return elevation;
        }

        /// <summary>Whether the road is on the ground, raised, lowered, a bridge or a tunnel;
        /// raised and lowered for each side.</summary>
        private CompositionFlags HeightKind(JoinedPart part, NetGeometryData geometry)
        {
            var ends = EntityManager.GetComponentData<Edge>(part.edge);
            return part.Seen(NetCompositionHelpers.GetElevationFlags(ElevationOf(ends.m_Start), ElevationOf(part.edge), ElevationOf(ends.m_End), geometry)) & s_HeightKinds;
        }

        /// <summary>One curve from the start of the first road to the end of the second. It
        /// leaves and arrives in the old directions, so the two far junctions keep their shape.
        /// The game's own join where that follows the two roads, as it does after a split;
        /// otherwise an estimate, and on a bend the road shifts a little.</summary>
        private static Bezier4x3 JoinCurves(Bezier4x3 first, Bezier4x3 second)
        {
            if (TryJoinExactly(first, second, out var joined)) return joined;
            float reach = math.distance(first.a, second.d) * kHandleReach;
            return new Bezier4x3(
                first.a,
                first.b + math.normalizesafe(first.b - first.a) * reach,
                second.c + math.normalizesafe(second.c - second.d) * reach,
                second.d);
        }

        /// <summary>The game's join of two roads, and whether it follows both seen from above
        /// (NodeReductionSystem.TryJoinCurve without checkHeight). Used for raised roads too: the
        /// game lays out the heights of the new road again (CourseHeightData.SampleCourseHeight),
        /// and <see cref="CheckPreview"/> measures the result.</summary>
        private static bool TryJoinExactly(Bezier4x3 first, Bezier4x3 second, out Bezier4x3 joined)
        {
            joined = MathUtils.Join(first, second);
            // Written so that a join that is not a number, from a curve without handles, fails.
            if (!(MathUtils.Distance(joined.xz, MathUtils.Position(first, 0.5f).xz, out _) < kJoinTolerance)
                || !(MathUtils.Distance(joined.xz, first.d.xz, out _) < kJoinTolerance)
                || !(MathUtils.Distance(joined.xz, second.a.xz, out _) < kJoinTolerance)
                || !(MathUtils.Distance(joined.xz, MathUtils.Position(second, 0.5f).xz, out _) < kJoinTolerance)) return false;

            // Bends the curve up or down to the old roads' height at a third and two thirds.
            float low = HeightOffset(first, second, MathUtils.Position(joined, 1f / 3f));
            float high = HeightOffset(first, second, MathUtils.Position(joined, 2f / 3f));
            joined.b.y += low * 3f - high * 1.5f;
            joined.c.y += high * 3f - low * 1.5f;
            return true;
        }

        /// <summary>How far the nearer of the two roads is above the point.</summary>
        private static float HeightOffset(Bezier4x3 first, Bezier4x3 second, float3 point)
        {
            float toFirst = MathUtils.Distance(first.xz, point.xz, out float t);
            float toSecond = MathUtils.Distance(second.xz, point.xz, out float s);
            return (toFirst < toSecond ? MathUtils.Position(first, t).y : MathUtils.Position(second, s).y) - point.y;
        }

        /// <summary>Why the preview is not the join that was asked for (a message key), or null.
        /// The game can cut the new road in several pieces, leave it out, or give it another
        /// height, and its validation can object.</summary>
        private string CheckPreview()
        {
            Entity joined = Entity.Null;
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    var temp = EntityManager.GetComponentData<Temp>(edges[i]);
                    if (temp.m_Original != Entity.Null || (temp.m_Flags & TempFlags.Delete) != 0) continue;
                    if (joined != Entity.Null) return kMessageRemoveRefused;
                    joined = edges[i];
                }
            }
            if (joined == Entity.Null) return kMessageRemoveRefused;
            var ends = EntityManager.GetComponentData<Edge>(joined);
            if (!StandsFor(ends.m_Start, _first.StartNode(EntityManager))
                || !StandsFor(ends.m_End, _second.EndNode(EntityManager))) return kMessageRemoveRefused;

            var geometry = EntityManager.GetComponentData<NetGeometryData>(EntityManager.GetComponentData<PrefabRef>(_first.edge).m_Prefab);
            var kind = HeightKind(_first, geometry);
            if (kind != HeightKind(new JoinedPart(joined, turned: false), geometry)) return kMessageRemoveHeight;
            if (kind != default(CompositionFlags))
            {
                var curve = EntityManager.GetComponentData<Curve>(joined).m_Bezier;
                var first = _first.Curve(EntityManager);
                var second = _second.Curve(EntityManager);
                if (!KeepsHeight(curve, MathUtils.Position(first, 0.5f)) || !KeepsHeight(curve, first.d)
                    || !KeepsHeight(curve, MathUtils.Position(second, 0.5f))) return kMessageRemoveHeight;
            }
            return GetAllowApply() ? null : kMessageRemoveRefused;
        }

        private bool StandsFor(Entity previewNode, Entity node)
            => EntityManager.TryGetComponent(previewNode, out Temp temp) && temp.m_Original == node;

        private static bool KeepsHeight(Bezier4x3 curve, float3 point)
        {
            MathUtils.Distance(curve.xz, point.xz, out float t);
            return math.abs(MathUtils.Position(curve, t).y - point.y) <= kHeightTolerance;
        }

        private void RemoveNodeClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            // UpdateNodeHover has checked the preview in this update.
            if (_node == Entity.Null || _node != _previewNode) return;
            log.Debug($"EditNetworkToolSystem: node {_node.Index} removed, edges {_first.edge.Index} and {_second.edge.Index} joined");
            RequestApply();
            _previewNode = Entity.Null;
        }

        private void WriteJoin(EntityCommandBuffer commandBuffer)
        {
            WriteDelete(commandBuffer, _first.edge);
            WriteDelete(commandBuffer, _second.edge);

            // The road whose direction is kept: what the new road takes from one of the two is
            // read there, so left and right are right as they are.
            Entity kept = _first.turned ? _second.edge : _first.edge;
            // Without CreationFlags.SubElevation, which marks the road as one to pay for
            // (TempFlags.Essential, CostSystem): it is there already.
            EntityManager.TryGetComponent(kept, out PseudoRandomSeed seed);
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = EntityManager.GetComponentData<PrefabRef>(kept).m_Prefab,
                m_RandomSeed = seed.m_Seed,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            if (EntityManager.TryGetComponent(kept, out Upgraded upgraded)) commandBuffer.AddComponent(definition, upgraded);
            if (EntityManager.TryGetComponent(kept, out NetCustomColorVariation color))
                commandBuffer.AddComponent(definition, new ColorVariationDefinition { m_ColorSet = color.m_ColorSet });
            if (EntityManager.TryGetBuffer(kept, true, out DynamicBuffer<SubReplacement> parts))
            {
                var target = commandBuffer.AddBuffer<SubReplacement>(definition);
                for (int i = 0; i < parts.Length; i++) target.Add(parts[i]);
            }

            var curve = JoinCurves(_first.Curve(EntityManager), _second.Curve(EntityManager));
            var course = MakeCourse(curve, _first.StartNode(EntityManager), _second.EndNode(EntityManager));
            course.m_StartPosition.m_Elevation = _first.Seen(ElevationOf(course.m_StartPosition.m_Entity).m_Elevation);
            course.m_EndPosition.m_Elevation = _second.Seen(ElevationOf(course.m_EndPosition.m_Entity).m_Elevation);
            // DisableMerge: the road lies where roads lay, so it must not be cut or tied to
            // others on its way (CourseSplitSystem.FindOverlapsJob).
            const CoursePosFlags kSides = CoursePosFlags.IsLeft | CoursePosFlags.IsRight | CoursePosFlags.DisableMerge;
            course.m_StartPosition.m_Flags = CoursePosFlags.IsFirst | kSides;
            course.m_EndPosition.m_Flags = CoursePosFlags.IsLast | kSides;
            // Where the zoning grid starts at either end.
            if (_first.IsHalfAligned(EntityManager, atStart: true))
                course.m_StartPosition.m_Flags |= CoursePosFlags.HalfAlign;
            if (_second.IsHalfAligned(EntityManager, atStart: false))
                course.m_EndPosition.m_Flags |= CoursePosFlags.HalfAlign;
            commandBuffer.AddComponent(definition, course);
        }

        private void WriteDelete(EntityCommandBuffer commandBuffer, Entity edge)
        {
            var ends = EntityManager.GetComponentData<Edge>(edge);
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Original = edge,
                m_Flags = CreationFlags.Delete | CreationFlags.Hidden,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            commandBuffer.AddComponent(definition, MakeCourse(EntityManager.GetComponentData<Curve>(edge).m_Bezier, ends.m_Start, ends.m_End));
        }

        private static NetCourse MakeCourse(Bezier4x3 curve, Entity start, Entity end)
            => new NetCourse
            {
                m_Curve = curve,
                m_Length = MathUtils.Length(curve),
                m_FixedIndex = -1,
                m_StartPosition = new CoursePos
                {
                    m_Entity = start,
                    m_Position = curve.a,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.StartTangent(curve)),
                    m_ParentMesh = -1,
                },
                m_EndPosition = new CoursePos
                {
                    m_Entity = end,
                    m_Position = curve.d,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.EndTangent(curve)),
                    m_CourseDelta = 1f,
                    m_ParentMesh = -1,
                },
            };
    }
}
