using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;
using static TrafficLanesMarkings.Geometry.PolygonUtils;

namespace TrafficLanesMarkings.Systems.Topology
{
    /// <summary>
    /// Splits each node's <see cref="MarkingLine"/>s into <see cref="MarkingSegment"/>s at
    /// their mutual crossings. When a node's lines change, it builds every line's Bezier,
    /// intersects all pairs, filters out false crossings, and rewrites the segment buffer. A new
    /// segment takes visibility and style from the old segment that contained its midpoint, so
    /// adding a line does not undo the user's per-segment edits. The node is then tagged
    /// Updated for <see cref="MarkingSegmentEmissionSystem"/>.
    ///
    /// Change detection compares a hash of the line geometry (endpoints and curvature, not
    /// style) against <see cref="MarkingTopologyState"/>. The per-node scan only runs on frames
    /// where a line buffer or a state changed, a node has no state yet (after a load, or when
    /// another mod clears it to force a rebuild), or a node is waiting for its roads.
    /// </summary>
    [UpdateAfter(typeof(MarkingPairMigrationSystem))]
    [UpdateBefore(typeof(MarkingSegmentEmissionSystem))]
    public partial class MarkingTopologySystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private EntityQuery _nodesWithLines;
        private EntityQuery _changedLines;
        private EntityQuery _changedStates;
        private EntityQuery _nodesWithoutState;
        // A node waited for its edges on the last scan (see RecomputeIfChanged), so scan again.
        private bool _retryPending;

        // Nodes split again per frame after a threshold changed.
        private const int kResplitPerFrame = 100;
        // A change counts once the thresholds have been the same for this long (about a second): a
        // slider passes through values the player does not mean, and parts that are joined at one of
        // them lose the style and visibility they had of their own.
        private const int kSettleFrames = 60;
        private int _seenThresholds;
        private int _settleFrames;
        private readonly List<Entity> _resplit = new List<Entity>();

        // Defaults of the four split-filter thresholds, which are user settings. They are read on
        // every node rebuild; WatchThresholds has every node rebuilt after a change.

        // Crossings within this distance of any line endpoint are ignored. Two lines leaving the
        // same dot overlap for the first metres and report a string of false hits there. 2 m is
        // about two thirds of a 3 m lane, small enough to keep real crossings.
        public const float kDefaultEndpointMarginM = 2.0f;

        // Minimum crossing angle for a split. Shallower contacts are near-tangent grazes (merge
        // lanes) that only produce slivers. MarkingIntersectionExtractor deliberately does not
        // apply this filter: island tips are shallow crossings and must stay clickable as area
        // anchors.
        public const int kDefaultMinCrossingAngleDeg = 8;
        // Hits of one line pair closer than this collapse to the first; a graze reports a cluster.
        public const float kDefaultHitClusterM = 1.5f;

        // Shorter segments are merged into a neighbour, catching grazes that pass the other
        // filters (two similar curves touching over half a metre, for example).
        public const float kDefaultMinSegmentLengthM = 1.0f;

        protected override void OnCreate()
        {
            base.OnCreate();
            // Temp nodes are the road tool's preview copies, buffers included. Writing to them or
            // tagging them Updated while the tool applies crashes the game in native code.
            // Owners are junction nodes and, for markings along a road, edges.
            _nodesWithLines = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingLine>() },
                Any = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Edge>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // GetEntityQuery returns the cached query for an identical component set, so a
            // change-filtered query must differ from the unfiltered ones or the filter lands on both.
            _changedLines = GetEntityQuery(
                ComponentType.ReadOnly<MarkingLine>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            _changedLines.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingLine>());
            _changedStates = GetEntityQuery(
                ComponentType.ReadOnly<MarkingLine>(),
                ComponentType.ReadOnly<MarkingTopologyState>(),
                ComponentType.Exclude<Temp>(),
                ComponentType.Exclude<Deleted>());
            _changedStates.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingTopologyState>());
            _nodesWithoutState = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingLine>() },
                Any = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Edge>() },
                None = new[] { ComponentType.ReadOnly<MarkingTopologyState>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            RequireForUpdate(_nodesWithLines);
        }

        protected override void OnUpdate()
        {
            // Change filters work per chunk and include writes by other systems since this one
            // last ran; its own writes don't count.
            if (!WatchThresholds() && !_retryPending && _changedLines.IsEmpty && _changedStates.IsEmpty && _nodesWithoutState.IsEmpty)
                return;

            _retryPending = false;
            using var nodes = _nodesWithLines.ToEntityArray(Allocator.Temp);
            int rewritten = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                switch (RecomputeIfChanged(nodes[i]))
                {
                    case RebuildResult.Rebuilt: rewritten++; break;
                    case RebuildResult.Deferred: _retryPending = true; break;
                }
            }
            if (rewritten > 0) log.Debug($"MarkingTopologySystem: recomputed segments on {rewritten} node(s)");
        }

        /// <summary>After a change of the thresholds, has the nodes split again, a batch per
        /// frame. True when there are some to split in this frame.</summary>
        private bool WatchThresholds()
        {
            TLMSetting settings = Mod.Settings;
            if (settings == null) return false;
            var h = Fnv1a.Create();
            h.Add(settings.SegmentMinLengthM);
            h.Add(settings.SegmentAnchorDeadZoneM);
            h.Add(settings.SegmentMinCrossingAngleDeg);
            h.Add(settings.SegmentHitClusterM);
            int thresholds = h.Value32;
            if (thresholds != _seenThresholds)
            {
                // The first time there is nothing that was split with others.
                if (_seenThresholds != 0) _settleFrames = kSettleFrames;
                _seenThresholds = thresholds;
            }
            else if (_settleFrames > 0 && --_settleFrames == 0)
            {
                _resplit.Clear();
                using var nodes = _nodesWithLines.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) _resplit.Add(nodes[i]);
                log.Info($"marking topology: thresholds changed, {_resplit.Count} junctions and roads to split again");
            }
            if (_resplit.Count == 0) return false;
            int first = math.max(0, _resplit.Count - kResplitPerFrame);
            for (int i = first; i < _resplit.Count; i++)
                if (EntityManager.HasComponent<MarkingTopologyState>(_resplit[i])) EntityManager.SetComponentData(_resplit[i], new MarkingTopologyState { linesHash = 0 });
            _resplit.RemoveRange(first, _resplit.Count - first);
            return true;
        }

        private enum RebuildResult { Unchanged, Rebuilt, Deferred }

        private RebuildResult RecomputeIfChanged(Entity node)
        {
            if (!EntityManager.HasBuffer<MarkingLine>(node)) return RebuildResult.Unchanged;
            var lines = EntityManager.GetBuffer<MarkingLine>(node, isReadOnly: true);

            if (lines.Length == 0 && !EntityManager.HasBuffer<MarkingSegment>(node))
                return RebuildResult.Unchanged;

            int newHash = HashLines(lines);
            int oldHash = EntityManager.HasComponent<MarkingTopologyState>(node)
                ? EntityManager.GetComponentData<MarkingTopologyState>(node).linesHash
                : 0;
            if (newHash == oldHash && EntityManager.HasBuffer<MarkingSegment>(node))
                return RebuildResult.Unchanged;

            // Copy the lines first: structural changes below (AddBuffer, AddComponent) invalidate
            // the buffer handle.
            int lineCount = lines.Length;
            var linesSnapshot = new NativeArray<MarkingLine>(lineCount, Allocator.Temp);
            for (int i = 0; i < lineCount; i++) linesSnapshot[i] = lines[i];

            // Old segments per line, for inheriting visibility and style.
            var oldSegmentsByLine = new List<List<MarkingSegment>>(lineCount);
            for (int i = 0; i < lineCount; i++) oldSegmentsByLine.Add(new List<MarkingSegment>());
            if (EntityManager.HasBuffer<MarkingSegment>(node))
            {
                var oldSegs = EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true);
                for (int i = 0; i < oldSegs.Length; i++)
                {
                    var s = oldSegs[i];
                    if (s.lineIndex >= 0 && s.lineIndex < lineCount)
                        oldSegmentsByLine[s.lineIndex].Add(s);
                }
            }

            var endpoints = MarkingEndpointExtractor.Extract(EntityManager, node);
            var beziers = new NativeArray<Bezier4x3>(lineCount, Allocator.Temp);
            var bezierValid = new NativeArray<bool>(lineCount, Allocator.Temp);
            for (int i = 0; i < lineCount; i++)
            {
                if (MarkingCurveBuilder.TryBuild(endpoints, linesSnapshot[i], out var bez))
                {
                    beziers[i] = bez;
                    bezierValid[i] = true;
                }
            }

            // On the first tick after a load, Composition and EdgeGeometry are still zeroed (they
            // are IEmptySerializable and get refilled in Modification3/4, after this
            // Modification1 system). Every TryBuild then fails, and rewriting now would collapse
            // each line to one [0, 1] segment and lose the saved per-segment style and
            // visibility. If a failed line references an edge that exists but isn't ready, skip
            // the node without writing anything and retry next tick.
            for (int i = 0; i < lineCount; i++)
            {
                if (bezierValid[i]) continue;
                if (MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, linesSnapshot[i].sourceEdge)
                    || MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, linesSnapshot[i].targetEdge))
                {
                    linesSnapshot.Dispose();
                    beziers.Dispose();
                    bezierValid.Dispose();
                    return RebuildResult.Deferred;
                }
            }

            // Split parameters per line, starting with the ends 0 and 1.
            var boundaries = new List<List<float>>(lineCount);
            for (int i = 0; i < lineCount; i++)
            {
                var b = new List<float>(4);
                b.Add(0f); b.Add(1f);
                boundaries.Add(b);
            }
            // Settings is null only during early startup, before any node can have lines.
            var st = Mod.Settings;
            float endpointMarginM = st?.SegmentAnchorDeadZoneM ?? kDefaultEndpointMarginM;
            float minCrossingSin = math.sin(math.radians((float)(st?.SegmentMinCrossingAngleDeg ?? kDefaultMinCrossingAngleDeg)));
            float hitClusterM = st?.SegmentHitClusterM ?? kDefaultHitClusterM;
            float minSegmentLengthM = st?.SegmentMinLengthM ?? kDefaultMinSegmentLengthM;

            // All pairs; a node rarely has more than about 20 lines.
            for (int i = 0; i < lineCount; i++)
            {
                if (!bezierValid[i]) continue;
                for (int j = i + 1; j < lineCount; j++)
                {
                    if (!bezierValid[j]) continue;
                    var hits = BezierIntersection.Intersect(beziers[i], beziers[j]);

                    // Drop hits near an endpoint and shallow grazes, then keep only the first hit
                    // of each cluster along line i.
                    var kept = new List<BezierIntersection.Hit>(hits.Count);
                    for (int h = 0; h < hits.Count; h++)
                    {
                        var hit = hits[h];
                        if (IsNearAnyEndpoint(hit.point, beziers[i], beziers[j], endpointMarginM)) continue;
                        var ta = MathUtils.Tangent(beziers[i], hit.tA).xz;
                        var tb = MathUtils.Tangent(beziers[j], hit.tB).xz;
                        float denom = math.max(math.length(ta) * math.length(tb), 1e-6f);
                        float sinAngle = math.abs(ta.x * tb.y - ta.y * tb.x) / denom;
                        if (sinAngle < minCrossingSin) continue;
                        kept.Add(hit);
                    }
                    kept.Sort((x, y) => x.tA.CompareTo(y.tA));
                    float3 lastPoint = default;
                    bool haveLast = false;
                    for (int h = 0; h < kept.Count; h++)
                    {
                        var hit = kept[h];
                        if (haveLast && math.distancesq(hit.point.xz, lastPoint.xz) < hitClusterM * hitClusterM)
                            continue;
                        lastPoint = hit.point;
                        haveLast = true;
                        if (hit.tA > 0.01f && hit.tA < 0.99f) boundaries[i].Add(hit.tA);
                        if (hit.tB > 0.01f && hit.tB < 0.99f) boundaries[j].Add(hit.tB);
                    }
                }
            }

            // Several lines can cross one line at the same t.
            for (int i = 0; i < lineCount; i++)
            {
                boundaries[i].Sort();
                DedupeSortedInPlace(boundaries[i], epsilon: 0.005f);
            }

            for (int i = 0; i < lineCount; i++)
            {
                if (!bezierValid[i]) continue;
                EnforceMinSegmentLength(boundaries[i], beziers[i], minSegmentLengthM);
            }

            var newSegments = new List<MarkingSegment>(lineCount * 2);
            for (int i = 0; i < lineCount; i++)
            {
                // The line can't be resolved, so nothing renders: its setback dot is left out
                // while the road is too short for that row, or its road's asset is missing. Keep
                // its old segments as they are, so the user's edits survive when the line becomes
                // valid again. A line whose road or dot is gone does not get here:
                // MarkingValidationSystem removed it when the road changed.
                if (!bezierValid[i])
                {
                    var carried = oldSegmentsByLine[i];
                    for (int c = 0; c < carried.Count; c++) newSegments.Add(carried[c]);
                    continue;
                }
                var bs = boundaries[i];
                var oldSegs = oldSegmentsByLine[i];
                int lineDefaultStyle = linesSnapshot[i].style;
                for (int s = 0; s < bs.Count - 1; s++)
                {
                    float tStart = bs[s];
                    float tEnd = bs[s + 1];
                    float tMid = (tStart + tEnd) * 0.5f;
                    bool visible = LookupInheritedVisibility(oldSegs, tMid, defaultVisible: true);
                    int style = LookupInheritedStyle(oldSegs, tMid, defaultStyle: lineDefaultStyle);
                    newSegments.Add(new MarkingSegment
                    {
                        lineIndex = i,
                        tStart = tStart,
                        tEnd = tEnd,
                        visible = visible,
                        style = style,
                    });
                }
            }

            var segBuf = EntityManager.HasBuffer<MarkingSegment>(node)
                ? EntityManager.GetBuffer<MarkingSegment>(node)
                : EntityManager.AddBuffer<MarkingSegment>(node);
            segBuf.Clear();
            for (int i = 0; i < newSegments.Count; i++) segBuf.Add(newSegments[i]);

            if (EntityManager.HasComponent<MarkingTopologyState>(node))
                EntityManager.SetComponentData(node, new MarkingTopologyState { linesHash = newHash });
            else
                EntityManager.AddComponentData(node, new MarkingTopologyState { linesHash = newHash });

            EntityManager.MarkUpdated(node);

            linesSnapshot.Dispose();
            beziers.Dispose();
            bezierValid.Dispose();

            log.Debug($"topology node#{node.Index}: {lineCount} line(s) → {newSegments.Count} segment(s)");
            return RebuildResult.Rebuilt;
        }

        /// <summary>Visibility of the old segment containing <paramref name="t"/>, or
        /// <paramref name="defaultVisible"/> if none does.</summary>
        private static bool LookupInheritedVisibility(List<MarkingSegment> oldSegs, float t, bool defaultVisible)
        {
            for (int i = 0; i < oldSegs.Count; i++)
            {
                if (t >= oldSegs[i].tStart && t <= oldSegs[i].tEnd) return oldSegs[i].visible;
            }
            return defaultVisible;
        }

        /// <summary>Style of the old segment containing <paramref name="t"/>, or
        /// <paramref name="defaultStyle"/> (the line's style) if none does.</summary>
        private static int LookupInheritedStyle(List<MarkingSegment> oldSegs, float t, int defaultStyle)
        {
            for (int i = 0; i < oldSegs.Count; i++)
            {
                if (t >= oldSegs[i].tStart && t <= oldSegs[i].tEnd) return oldSegs[i].style;
            }
            return defaultStyle;
        }

        private static void DedupeSortedInPlace(List<float> values, float epsilon)
        {
            for (int i = values.Count - 1; i >= 1; i--)
            {
                if (math.abs(values[i] - values[i - 1]) < epsilon) values.RemoveAt(i);
            }
        }

        /// <summary>Call after removing entry <paramref name="lineIndex"/> from a node's
        /// MarkingLine buffer. Drops that line's segments and shifts the lineIndex of the rest,
        /// so the other lines keep their per-segment edits. Also reindexes area vertices anchored
        /// on line crossings (they store line indices) and resets both topology hashes so the
        /// next tick rebuilds. Vertices on the removed line get a reference that never resolves
        /// (MarkingIntersectionExtractor.kNoCrossing): the area stays and keeps its cached
        /// pieces.</summary>
        public static void OnLineRemoved(EntityManager em, Entity node, int lineIndex)
        {
            if (em.HasBuffer<MarkingSegment>(node))
            {
                var segs = em.GetBuffer<MarkingSegment>(node);
                for (int s = segs.Length - 1; s >= 0; s--)
                {
                    var seg = segs[s];
                    if (seg.lineIndex == lineIndex) { segs.RemoveAt(s); continue; }
                    if (seg.lineIndex > lineIndex)
                    {
                        seg.lineIndex--;
                        segs[s] = seg;
                    }
                }
            }

            if (em.HasBuffer<MarkingAreaVertex>(node))
            {
                var averts = em.GetBuffer<MarkingAreaVertex>(node);
                for (int v = 0; v < averts.Length; v++)
                {
                    var av = averts[v];
                    if (av.kind != AreaAnchorKind.LineIntersection) continue;
                    av.refIndex = MarkingIntersectionExtractor.AfterLineRemoved(av.refIndex, lineIndex);
                    averts[v] = av;
                }
                if (em.HasComponent<MarkingAreaTopologyState>(node))
                    em.SetComponentData(node, new MarkingAreaTopologyState { combinedHash = 0 });
            }

            if (em.HasComponent<MarkingTopologyState>(node))
                em.SetComponentData(node, new MarkingTopologyState { linesHash = 0 });
        }

        /// <summary>Removes lines and fills of a junction by index, with the parts of those lines.
        /// A fill with a corner where one of the lines crosses another goes too. What stays keeps
        /// its parts and corners: they are renumbered (<see cref="OnLineRemoved"/>,
        /// <see cref="RemoveArea"/>). The caller marks the junction Updated, or leaves that to
        /// the rebuild of the next frame. Returns how many lines and fills went.</summary>
        public static int RemoveDrawings(EntityManager em, Entity node, HashSet<int> lines, HashSet<int> areas)
        {
            int removed = 0;
            // Fills before the lines go: their corners on crossings name the lines by index.
            if (em.HasBuffer<MarkingArea>(node))
            {
                for (int a = em.GetBuffer<MarkingArea>(node, isReadOnly: true).Length - 1; a >= 0; a--)
                {
                    if (!areas.Contains(a) && !HasCornerOnLine(em, node, a, lines)) continue;
                    RemoveArea(em, node, a);
                    removed++;
                }
            }
            if (lines.Count == 0) return removed;
            for (int i = em.GetBuffer<MarkingLine>(node, isReadOnly: true).Length - 1; i >= 0; i--)
            {
                if (!lines.Contains(i)) continue;
                em.GetBuffer<MarkingLine>(node).RemoveAt(i);
                OnLineRemoved(em, node, i);
                removed++;
            }
            return removed;
        }

        private static bool HasCornerOnLine(EntityManager em, Entity node, int areaIndex, HashSet<int> lines)
        {
            if (lines.Count == 0 || !em.HasBuffer<MarkingAreaVertex>(node)) return false;
            int lineCount = em.GetBuffer<MarkingLine>(node, isReadOnly: true).Length;
            var area = em.GetBuffer<MarkingArea>(node, isReadOnly: true)[areaIndex];
            var vertices = em.GetBuffer<MarkingAreaVertex>(node, isReadOnly: true);
            area.GetVertexRange(vertices.Length, out int first, out int end);
            for (int v = first; v < end; v++)
            {
                if (vertices[v].kind != AreaAnchorKind.LineIntersection) continue;
                // A corner whose crossing went earlier is on none of the lines.
                if (!MarkingIntersectionExtractor.TryUnpack(vertices[v].refIndex, lineCount, out int lineA, out int lineB, out _)) continue;
                if (lines.Contains(lineA) || lines.Contains(lineB)) return true;
            }
            return false;
        }

        /// <summary>Removes an area of a node or road with its vertex slice, shifts the
        /// firstVertex offsets of the areas after it, and forces a piece recompute. The caller
        /// marks the owner Updated.</summary>
        public static void RemoveArea(EntityManager em, Entity owner, int areaIndex)
        {
            var areas = em.GetBuffer<MarkingArea>(owner);
            var removed = areas[areaIndex];
            if (em.HasBuffer<MarkingAreaVertex>(owner) && removed.vertexCount > 0)
            {
                var verts = em.GetBuffer<MarkingAreaVertex>(owner);
                if (removed.firstVertex >= 0 && removed.firstVertex + removed.vertexCount <= verts.Length)
                    verts.RemoveRange(removed.firstVertex, removed.vertexCount);
            }
            areas.RemoveAt(areaIndex);
            for (int a = 0; a < areas.Length; a++)
            {
                var other = areas[a];
                if (other.firstVertex > removed.firstVertex)
                {
                    other.firstVertex -= removed.vertexCount;
                    areas[a] = other;
                }
            }

            // Pieces refer to areas by index. An area that stays keeps its own piece: the rebuild
            // takes the visibility from it, and the outline when a corner can't be found.
            if (em.HasBuffer<MarkingAreaPiece>(owner))
            {
                var pieces = em.GetBuffer<MarkingAreaPiece>(owner);
                for (int p = pieces.Length - 1; p >= 0; p--)
                {
                    var piece = pieces[p];
                    if (piece.areaIndex == areaIndex) { pieces.RemoveAt(p); continue; }
                    if (piece.areaIndex < areaIndex) continue;
                    piece.areaIndex--;
                    pieces[p] = piece;
                }
            }
            if (em.HasComponent<MarkingAreaTopologyState>(owner))
                em.SetComponentData(owner, new MarkingAreaTopologyState { combinedHash = 0 });
        }

        /// <summary>Removes everything drawn on <paramref name="owner"/> (lines, their parts,
        /// fills, dot offsets, symbols) and has it rebuilt, so emission despawns the mod's lanes and fill
        /// entities there. Buffers are cleared, not removed, for the same reason.</summary>
        public static void ClearDrawn(EntityManager em, Entity owner)
        {
            if (em.HasBuffer<MarkingLine>(owner)) em.GetBuffer<MarkingLine>(owner).Clear();
            if (em.HasBuffer<MarkingSegment>(owner)) em.GetBuffer<MarkingSegment>(owner).Clear();
            if (em.HasBuffer<MarkingArea>(owner)) em.GetBuffer<MarkingArea>(owner).Clear();
            if (em.HasBuffer<MarkingAreaVertex>(owner)) em.GetBuffer<MarkingAreaVertex>(owner).Clear();
            if (em.HasBuffer<MarkingAreaPiece>(owner)) em.GetBuffer<MarkingAreaPiece>(owner).Clear();
            if (em.HasBuffer<MarkingAreaPieceVertex>(owner)) em.GetBuffer<MarkingAreaPieceVertex>(owner).Clear();
            if (em.HasBuffer<MarkingPointOffset>(owner)) em.RemoveComponent<MarkingPointOffset>(owner);
            if (em.HasBuffer<MarkingSymbol>(owner)) em.GetBuffer<MarkingSymbol>(owner).Clear();
            Invalidate(em, owner);
            em.MarkUpdated(owner);
        }

        /// <summary>Has both topology systems work the lines and fills of
        /// <paramref name="owner"/> out again, for a change their hashes do not cover. The caller
        /// marks the owner Updated, or leaves that to the rebuild of the next frame.</summary>
        public static void Invalidate(EntityManager em, Entity owner)
        {
            if (em.HasComponent<MarkingTopologyState>(owner)) em.SetComponentData(owner, new MarkingTopologyState { linesHash = 0 });
            if (em.HasComponent<MarkingAreaTopologyState>(owner)) em.SetComponentData(owner, new MarkingAreaTopologyState { combinedHash = 0 });
        }

        /// <summary>True if <paramref name="p"/> is within <paramref name="marginM"/> (in XZ) of
        /// an endpoint of either curve.</summary>
        private static bool IsNearAnyEndpoint(float3 p, Bezier4x3 a, Bezier4x3 b, float marginM)
        {
            float rSq = marginM * marginM;
            return DistSqXZ(p, a.a) < rSq || DistSqXZ(p, a.d) < rSq
                || DistSqXZ(p, b.a) < rSq || DistSqXZ(p, b.d) < rSq;
        }

        /// <summary>Removes inner boundaries that would leave a segment shorter than
        /// <paramref name="minLengthM"/>. Walking from the start, the later boundary of a short
        /// segment is dropped; the outer 0 and 1 always stay. Length is the chord between the
        /// boundary points, which is close enough to arc length at this scale.</summary>
        private static void EnforceMinSegmentLength(List<float> boundaries, Bezier4x3 curve, float minLengthM)
        {
            if (boundaries.Count <= 2) return;
            float minSq = minLengthM * minLengthM;
            int i = 1;
            while (i < boundaries.Count - 1)
            {
                float3 pPrev = MathUtils.Position(curve, boundaries[i - 1]);
                float3 pCur = MathUtils.Position(curve, boundaries[i]);
                if (DistSqXZ(pPrev, pCur) < minSq)
                {
                    boundaries.RemoveAt(i);
                    // Recheck the boundary that moved into slot i.
                    continue;
                }
                i++;
            }
            // If the last segment is too short, drop the last inner boundary.
            if (boundaries.Count >= 3)
            {
                int lastIdx = boundaries.Count - 1;
                float3 pPrev = MathUtils.Position(curve, boundaries[lastIdx - 1]);
                float3 pEnd = MathUtils.Position(curve, boundaries[lastIdx]);
                if (DistSqXZ(pPrev, pEnd) < minSq) boundaries.RemoveAt(lastIdx - 1);
            }
        }

        /// <summary>Endpoints and curvature of every line, in order: reordering lines changes the
        /// lineIndex that segments refer to.</summary>
        internal static void AddLines(ref Fnv1a h, DynamicBuffer<MarkingLine> lines)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                h.Add(l.sourceEdge);
                h.Add(l.sourceGapIndex);
                h.Add(l.targetEdge);
                h.Add(l.targetGapIndex);
                h.Add(l.curvature);
            }
        }

        private static int HashLines(DynamicBuffer<MarkingLine> lines)
        {
            var h = Fnv1a.Create();
            AddLines(ref h, lines);
            return h.Value32;
        }
    }

    /// <summary>Hash of the node's MarkingLine buffer at the last segment rebuild, so
    /// <see cref="MarkingTopologySystem"/> can skip the intersection work when nothing changed.
    /// Deliberately not saved: every node rebuilds once after a load.</summary>
    public struct MarkingTopologyState : IComponentData
    {
        public int linesHash;
    }
}
