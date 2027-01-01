using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // Arranging nodes that are there already: Even slope, Line and Circle, after the modes of the
    // same kind in the first game's Network Multitool (SlopeNodeMode, ArrangeLineMode,
    // ArrangeCircleMode). For the first two the player picks the first and the last node of a
    // stretch, as in Parallel; Circle has its own way to pick a ring
    // (EditNetworkToolSystem.Circle.cs). What moves where: ArrangeCurves; what comes along with
    // it: RoadArrangement.
    //
    // The preview goes through definitions like that of every other mode, one that makes each road
    // again on its new curve, as Network Tools' road shape tool does (ShapeTransformJob,
    // OutputPreview). The click does not build that preview, since the game would make new nodes
    // of it: it throws the preview away and moves the nodes and roads themselves.
    //
    // Refused before that: roads that cannot be moved, and what the game's own validation of a
    // built road forbids (ValidationHelpers.ValidateEdge): too steep, too short or too long, too
    // close to the ground for a bridge. A road that was past such a limit before may stay there,
    // but not get worse. Also refused is a road that would change between bridge, raised, lowered
    // and ground road (CheckLimits).
    //
    // The click is refused for what shows once the game has built the preview
    // (CheckArrangedPreview): what the game finds itself, such as another road in the way; a zoned
    // building in the way, which the game only warns of because its own tools demolish it; and
    // water, tiles the city does not own and the edge of the map, which the game does not look at
    // in such a preview (RoadPlaceCheck), nor at a road of the city on the lot of a building whose
    // node it ends at (PreviewOwnerOf).
    public partial class EditNetworkToolSystem
    {
        // Hint and message keys; each needs an entry in the UI's mods/toolbar.tsx.
        public const string kHintSlope = "editNetwork.slope";
        public const string kHintLine = "editNetwork.line";
        public const string kHintArrangeLast = "editNetwork.arrange.last";
        public const string kHintSlopeApply = "editNetwork.slope.apply";
        public const string kHintLineApply = "editNetwork.line.apply";
        public const string kMessageArrangeBetween = "editNetwork.arrange.between";
        public const string kMessageArrangeOwned = "editNetwork.arrange.owned";
        public const string kMessageArrangeUnsupported = "editNetwork.arrange.unsupported";
        public const string kMessageArrangeSteep = "editNetwork.arrange.steep";
        public const string kMessageArrangeTooShort = "editNetwork.arrange.tooShort";
        public const string kMessageArrangeTooLong = "editNetwork.arrange.tooLong";
        public const string kMessageArrangeGround = "editNetwork.arrange.ground";
        public const string kMessageArrangeLow = "editNetwork.arrange.low";
        public const string kMessageArrangeKind = "editNetwork.arrange.kind";
        public const string kMessageArrangeOutside = "editNetwork.arrange.outside";
        public const string kMessageArrangeWater = "editNetwork.arrange.water";
        public const string kMessageArrangeLot = "editNetwork.arrange.lot";
        public const string kMessageArrangeRefused = "editNetwork.arrange.refused";
        public const string kMessageArrangeUndoGone = "editNetwork.arrange.undoGone";

        // Slack the game allows on the slope of a road (ValidationHelpers.ValidateEdge).
        private const float kSlopeMargin = 0.0005f;

        /// <summary>There is an arrangement the window's button can take back.</summary>
        public bool CanUndoArrange => _arrangeUndo != null;

        // The arrangement worked out last with what came of it, a message key or null. None while
        // the nodes are still being picked.
        private RoadArrangement _arrangement;
        private string _arrangeRefusal;
        // Counts the arrangements. The one a click would make, and the one the current preview
        // was written for; 0 for none.
        private int _arrangeCount;
        private int _arranged;
        private int _previewArranged;
        // The nodes are picked and the message on screen says why they cannot be arranged.
        private bool _arrangeRefused;
        private ArrangementUndo _arrangeUndo;
        private bool _arrangeUndoRequested;
        private readonly List<Bezier4x3> _arrangeBefore = new List<Bezier4x3>();
        private readonly List<Bezier4x3> _arrangeAfter = new List<Bezier4x3>();
        // The roads of the preview, by the road each stands for.
        private readonly Dictionary<Entity, Entity> _previewedRoads = new Dictionary<Entity, Entity>();
        // What the game's own tools would demolish for the preview on screen (ToolApplySystem).
        private EntityQuery _warningQuery;
        private RoadPlaceCheck _placeCheck;

        private bool IsArranging => Mode == EditNetworkMode.EvenSlope || Mode == EditNetworkMode.Line || Mode == EditNetworkMode.Circle;

        private string StretchArrangeHintKey(string first, string apply)
            => _stretchStart == Entity.Null ? first : _stretch.IsEmpty ? kHintArrangeLast : apply;

        /// <summary>Takes the last arrangement back, from the tool's window. Done in the tool's
        /// next update: a UI trigger runs outside the phases where a road can be tagged for a
        /// rebuild.</summary>
        public void RequestUndoArrange() => _arrangeUndoRequested = true;

        // The roads and nodes to take back are those of the city that goes.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ClearArrangement();
            _arrangeUndo = null;
            _arrangeUndoRequested = false;
        }

        private void ClearArrangement()
        {
            ClearRing();
            _arrangement = null;
            _arrangeRefusal = null;
            _arranged = 0;
            _arrangeRefused = false;
        }

        private void UndoArrangement()
        {
            _arrangeUndoRequested = false;
            if (_arrangeUndo == null) return;
            // What is picked was worked out from the roads as they are.
            ClearStretch();
            ClearArrangement();
            bool done = _arrangeUndo.TryRestore(EntityManager);
            _arrangeUndo = null;
            ShowMessage(done ? null : kMessageArrangeUndoGone);
            log.Debug($"EditNetworkToolSystem: last arrangement {(done ? "taken back" : "not taken back, its roads have changed")}");
        }

        private void UpdateArrange()
        {
            bool picked = Mode == EditNetworkMode.Circle ? RingIsPicked() : StretchIsPicked();
            if (!picked)
            {
                _arrangement = null;
                _arrangeRefused = false;
                return;
            }
            // A side road can go while the stretch or ring itself is still whole.
            if (_arrangement == null || !_arrangement.HasAllRoads(EntityManager)) PlanArrangement();
            _refusal = _arrangeRefusal;
            if (_refusal == null) _arranged = _arrangeCount;
            // As in Connect: says why nothing can be arranged for as long as that is so.
            if (_refusal != null) ShowMessage(_refusal);
            else if (_arrangeRefused) ShowMessage(null);
            _arrangeRefused = _refusal != null;
        }

        private void PlanArrangement()
        {
            Route route = Mode == EditNetworkMode.Circle ? _ring : _stretch;
            _arrangeBefore.Clear();
            for (int i = 0; i < route.edges.Count; i++) _arrangeBefore.Add(RoadAlong(route, i));
            string note = null;
            if (Mode == EditNetworkMode.Circle) note = PlanCircle(route);
            else if (Mode == EditNetworkMode.Line) ArrangeCurves.Line(_arrangeBefore, _arrangeAfter);
            else ArrangeCurves.EvenSlope(_arrangeBefore, _arrangeAfter);

            _arrangement = RoadArrangement.Plan(EntityManager, route, _arrangeBefore, _arrangeAfter);
            _arrangeCount++;
            _arrangeRefusal = CheckArrangement();
            if (_arrangeRefusal == null && note != null) ShowMessage(note);
        }

        /// <summary>Why the arrangement cannot be made (a message key), or null.</summary>
        private string CheckArrangement()
        {
            if (_arrangement.nodes.Count == 0) return kMessageArrangeBetween;
            for (int i = 0; i < _arrangement.nodes.Count; i++)
                if (BuildingRoads.IsLocked(EntityManager, _arrangement.nodes[i])) return kMessageArrangeOwned;
            for (int i = 0; i < _arrangement.roads.Count; i++)
            {
                Entity edge = _arrangement.roads[i].edge;
                string owned = CheckOwner(edge, kMessageArrangeOwned);
                if (owned != null) return owned;
                if (JunctionShapeUtils.GetLock(EntityManager, edge) != RoadEndLock.None || !CanSplit(edge, PrefabOf(edge))
                    || !EntityManager.HasComponent<NetGeometryData>(PrefabOf(edge))) return kMessageArrangeUnsupported;
            }
            for (int i = 0; i < _arrangement.roads.Count; i++)
            {
                string refusal = CheckLimits(_arrangement.roads[i]);
                if (refusal != null) return refusal;
            }
            return null;
        }

        /// <summary>Which limit of the road's type its new curve would break (a message key), or
        /// null.</summary>
        private string CheckLimits(RoadArrangement.MovedRoad road)
        {
            var geometry = EntityManager.GetComponentData<NetGeometryData>(PrefabOf(road.edge));
            var ends = EntityManager.GetComponentData<Edge>(road.edge);
            var start = _arrangement.ElevationOf(EntityManager, ends.m_Start);
            var middle = _arrangement.ElevationOf(EntityManager, road.edge);
            var end = _arrangement.ElevationOf(EntityManager, ends.m_End);
            var kind = NetCompositionHelpers.GetElevationFlags(start, middle, end, geometry).m_General;
            if ((kind & CompositionFlags.General.Tunnel) != 0) return kMessageArrangeGround;
            if ((geometry.m_Flags & Game.Net.GeometryFlags.RequireElevated) != 0)
            {
                float2 height = math.max(math.max(math.cmin(start.m_Elevation), math.cmin(end.m_Elevation)), middle.m_Elevation);
                if (!math.all(height >= geometry.m_ElevationLimit * 2f)) return kMessageArrangeLow;
            }
            // The preview would not show that change, nor would the game check it: a road made
            // again keeps the height above the ground it has stored, whatever its course says
            // (GenerateEdgesSystem).
            if (NetCompositionHelpers.GetElevationFlags(start, middle, end, geometry)
                != NetCompositionHelpers.GetElevationFlags(start, ElevationOf(road.edge), end, geometry)) return kMessageArrangeKind;

            return CheckCurve(geometry, (kind & CompositionFlags.General.Elevated) != 0, EntityManager.GetComponentData<Curve>(road.edge).m_Bezier, road.curve) switch
            {
                CurveLimit.TooShort => kMessageArrangeTooShort,
                CurveLimit.TooLong => kMessageArrangeTooLong,
                CurveLimit.TooSteep => kMessageArrangeSteep,
                _ => null,
            };
        }

        /// <summary>What the curve of a road can be too much of for its type.</summary>
        internal enum CurveLimit
        {
            None,
            TooShort,
            TooLong,
            TooSteep,
        }

        /// <summary>Which limit of its type a road breaks with a new curve. One that was past it
        /// before may stay there, but not get worse. Shared with Join nodes, Split node and the
        /// Roundabout builder.</summary>
        internal static CurveLimit CheckCurve(NetGeometryData geometry, bool elevated, Bezier4x3 before, Bezier4x3 after)
        {
            float lengthBefore = MathUtils.Length(before.xz);
            float length = MathUtils.Length(after.xz);
            float shortest = math.max(geometry.m_DefaultWidth * 0.5f, geometry.m_EdgeLengthRange.min);
            if (length < shortest && length < lengthBefore - kLengthMargin) return CurveLimit.TooShort;
            float longest = elevated ? geometry.m_ElevatedLength : geometry.m_EdgeLengthRange.max;
            if (longest > 0f && length > math.max(longest, lengthBefore) + kLengthMargin) return CurveLimit.TooLong;
            if (geometry.m_MaxSlopeSteepness != 0f
                && SlopeOf(after, length) >= math.max(geometry.m_MaxSlopeSteepness, SlopeOf(before, lengthBefore)) + kSlopeMargin) return CurveLimit.TooSteep;
            return CurveLimit.None;
        }

        private static float SlopeOf(Bezier4x3 curve, float length) => math.abs(curve.d.y - curve.a.y) / math.max(0.1f, length);

        private void WriteArrangement(EntityCommandBuffer commandBuffer)
        {
            // FreeHeight: the heights are those of the curve. Grid roads: no ring of the zoning
            // guide around every node.
            const CoursePosFlags kFlags = CoursePosFlags.FreeHeight | CoursePosFlags.IsGrid | CoursePosFlags.IsLeft | CoursePosFlags.IsRight;
            for (int i = 0; i < _arrangement.roads.Count; i++)
            {
                var road = _arrangement.roads[i];
                var ends = EntityManager.GetComponentData<Edge>(road.edge);
                EntityManager.TryGetComponent(road.edge, out PseudoRandomSeed seed);
                Entity prefab = PrefabOf(road.edge);
                Entity owner = PreviewOwnerOf(road.edge);
                Entity definition = commandBuffer.CreateEntity();
                commandBuffer.AddComponent(definition, new CreationDefinition
                {
                    m_Original = road.edge,
                    m_Prefab = prefab,
                    m_Owner = owner,
                    m_RandomSeed = seed.m_Seed,
                    // Parent gives the arranged roads another colour than their side roads.
                    m_Flags = CreationFlags.Recreate | (road.arranged ? CreationFlags.Parent : 0),
                });
                commandBuffer.AddComponent(definition, default(Updated));

                // The game keeps the place of a node a course names, so a node that moves is left
                // out, and the roads that end at the same new place share a new one.
                bool startMoves = _arrangement.TryGetPlace(EntityManager, ends.m_Start, out float3 start);
                bool endMoves = _arrangement.TryGetPlace(EntityManager, ends.m_End, out float3 end);
                var course = MakeCourse(road.curve, startMoves ? Entity.Null : ends.m_Start, endMoves ? Entity.Null : ends.m_End);
                course.m_StartPosition.m_Position = start;
                course.m_EndPosition.m_Position = end;
                course.m_StartPosition.m_Elevation = _arrangement.ElevationOf(EntityManager, ends.m_Start).m_Elevation;
                course.m_EndPosition.m_Elevation = _arrangement.ElevationOf(EntityManager, ends.m_End).m_Elevation;
                course.m_StartPosition.m_Flags = kFlags;
                course.m_EndPosition.m_Flags = kFlags;
                if (startMoves != endMoves)
                {
                    course.m_StartPosition.m_Flags |= startMoves ? CoursePosFlags.IsLast : CoursePosFlags.IsFirst;
                    course.m_EndPosition.m_Flags |= endMoves ? CoursePosFlags.IsLast : CoursePosFlags.IsFirst;
                }
                // The game would lay a road with an owner on the ground in the preview; one without
                // follows the ground there only if its type does.
                bool followsGround = (EntityManager.GetComponentData<NetGeometryData>(prefab).m_Flags & Game.Net.GeometryFlags.FlattenTerrain) == 0;
                if (HasOwner(road.edge) || (owner != Entity.Null && !followsGround)) HoldLevel(ref course);
                commandBuffer.AddComponent(definition, course);
            }
        }

        private void ArrangeClicked()
        {
            if (_refusal != null)
            {
                ShowMessage(_refusal);
                return;
            }
            if (_arrangement == null)
            {
                if (Mode == EditNetworkMode.Circle) PickRingNode();
                else PickStretchEnd();
                return;
            }
            // Only what is on screen can be made.
            if (_arranged == 0 || _arranged != _previewArranged) return;
            string refusal = CheckArrangedPreview();
            if (refusal != null)
            {
                log.Debug($"EditNetworkToolSystem: {Mode} of {_arrangement.nodes.Count} node(s) refused: {refusal}");
                ShowMessage(refusal);
                return;
            }
            log.Debug($"EditNetworkToolSystem: {Mode}, {_arrangement.nodes.Count} node(s) moved, {_arrangement.roads.Count} road(s) changed");
            _arrangeUndo = _arrangement.Apply(EntityManager);
            // The preview goes away in this update (PreviewChanged).
            ClearStretch();
            ClearArrangement();
        }

        /// <summary>Why the arrangement cannot be made as the preview shows it (a message key), or
        /// null.</summary>
        private string CheckArrangedPreview()
        {
            _previewedRoads.Clear();
            using (var edges = _previewEdgeQuery.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < edges.Length; i++)
                {
                    Entity original = EntityManager.GetComponentData<Temp>(edges[i]).m_Original;
                    if (original != Entity.Null) _previewedRoads[original] = edges[i];
                }
            }
            for (int i = 0; i < _arrangement.roads.Count; i++)
            {
                var road = _arrangement.roads[i];
                // The game leaves a road out that has no length.
                if (!_previewedRoads.TryGetValue(road.edge, out Entity preview)) return kMessageArrangeRefused;
                // As with the game's own tools, a road that is changed has to be in a place where
                // it may be built. A side road may stay where it may not, like one that leaves
                // the city.
                if (_placeCheck.LeavesCity(EntityManager, preview)
                    && (road.arranged || !_placeCheck.LeavesCity(EntityManager, road.edge))) return kMessageArrangeOutside;
                if (_placeCheck.IsInWater(EntityManager, preview)
                    && (road.arranged || !_placeCheck.IsInWater(EntityManager, road.edge))) return kMessageArrangeWater;
                if (LiesOnLot(road.edge, preview)) return kMessageArrangeLot;
            }
            return _warningQuery.IsEmptyIgnoreFilter && GetAllowApply() ? null : kMessageArrangeRefused;
        }
    }
}
