using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Why a junction cannot be shaped.</summary>
    public enum JunctionShapeRefusal
    {
        None,
        /// <summary>No junction of roads or tracks.</summary>
        NotJunction,
        /// <summary>A preview of the game's road tool.</summary>
        Preview,
        /// <summary>Where a road leaves the map.</summary>
        OutsideConnection,
        /// <summary>The junction or all of its roads belong to a building.</summary>
        Owned,
        /// <summary>The next three are the nodes the game keeps flat or gives a fixed size
        /// (GeometrySystem.InitializeNodeGeometryJob).</summary>
        Roundabout,
        LevelCrossing,
        FixedSize,
    }

    /// <summary>Why a single road end of a junction cannot be shaped.</summary>
    public enum RoadEndLock
    {
        None,
        Owned,
        /// <summary>A bridge of fixed or straight pieces, which the game rebuilds straight, or a
        /// road with other networks built into it, which would stay behind.</summary>
        Fixed,
    }

    /// <summary>The values of a road end; the numbers are part of the UI contract
    /// (hooks/useJunctionShape.ts).</summary>
    public enum RoadEndValue
    {
        Offset = 0,
        Shift = 1,
        Rotation = 2,
        /// <summary>The slope the road leaves the junction with, in degrees, up above
        /// zero.</summary>
        Slope = 3,
        /// <summary>A <see cref="RoadEndLevel"/>.</summary>
        Level = 4,
        /// <summary>The width of the road end in percent; 100 is the game's.</summary>
        Stretch = 5,
        /// <summary>In degrees, the right edge up above zero, as seen from the junction.</summary>
        Twist = 6,
    }

    public enum RoadEndChange
    {
        Unchanged,
        Changed,
        /// <summary>The game itself sets the road end back that far already.</summary>
        AtClosest,
        /// <summary>The road is too short for a larger offset.</summary>
        TooShort,
        /// <summary>The road end was moved, but only as far as a shift goes.</summary>
        AtShiftLimit,
        /// <summary>The road end cannot be changed (<see cref="RoadEndLock"/>).</summary>
        Locked,
        /// <summary>The node type sets this value (<see cref="JunctionTypeUtils"/>).</summary>
        ByType,
    }

    /// <summary>One road where it meets the junction.</summary>
    public struct JunctionRoadEnd
    {
        public Entity edge;
        public bool atStart;
        public RoadEndLock locked;
        public RoadEndValues values;
        /// <summary>How far the end sits back from the junction: the offset, or without one what
        /// the game made it. Metres.</summary>
        public float distance;
        public float minOffset;
        public float maxOffset;
        /// <summary>The slope the road leaves the junction with, and what it is without added
        /// degrees. Degrees, up above zero.</summary>
        public float slope;
        public float baseSlope;
        /// <summary>The road beside it is sloped, so <see cref="RoadEndLevel.Meet"/> means
        /// something here.</summary>
        public bool canMeet;
        /// <summary>Where the end is and how wide, for the ring around it.</summary>
        public float3 position;
        public float width;
    }

    /// <summary>
    /// Junction Shape: reading, writing and carrying over <see cref="RoadEndShape"/>. The values
    /// are worked into the road's curve (<see cref="RoadEndCurve"/>), and the game's own systems
    /// build the junction from that; the heights of a junction with a slope set are then made
    /// exact, and stretch and twist added, by <see cref="Systems.Lanes.JunctionHeightSystem"/>.
    /// Main thread only.
    /// </summary>
    public static class JunctionShapeUtils
    {
        /// <summary>Limits of the first game's Node Controller (its offset and shift sliders); it
        /// had no slider for the rotation, whose limit is that of the mod of the same name for
        /// this game.</summary>
        public const float kMaxOffset = 100f;
        public const float kMaxShift = 20f;
        public const float kMaxRotation = 80f;

        // The values are shown and typed with one decimal.
        private const float kStep = 0.1f;
        // Added degrees below this come from rounding what the window shows.
        private const float kNoSlope = 0.06f;
        // The start of a finished road edge has no slope to read when it is shorter than this.
        private const float kShortArm = 0.1f;
        private const float kFallbackWidth = 8f;

        // Junctions and roads whose shape changed this frame; see DrainReshaped.
        private static readonly HashSet<Entity> s_Reshaped = new HashSet<Entity>();
        // Junctions to be built once more in the next frame; see DrainRebuild.
        private static readonly HashSet<Entity> s_Rebuild = new HashSet<Entity>();
        private static readonly List<RoadEndHeight> s_Heights = new List<RoadEndHeight>();

        /// <summary>Whether the junction can have a type and values, and if not, why. A building's
        /// junction keeps those it got while the building's roads were open to the tools. For what
        /// may be set there now see <see cref="GetChangeRefusal"/>.</summary>
        public static JunctionShapeRefusal GetRefusal(EntityManager em, Entity node)
        {
            if (node == Entity.Null || !em.Exists(node) || !em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node)
                || em.HasComponent<Deleted>(node)) return JunctionShapeRefusal.NotJunction;
            if (em.HasComponent<Temp>(node)) return JunctionShapeRefusal.Preview;

            bool any = false, anyFree = false, kept = em.HasComponent<JunctionType>(node);
            CompositionFlags.General general = 0;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!IsRoadEnd(em, edge, node, out bool atStart)) continue;
                any = true;
                anyFree |= !BuildingRoads.IsLocked(em, edge);
                kept |= em.HasComponent<RoadEndShape>(edge);
                general |= NodeFlags(em, edge, atStart);
            }
            if (!any) return JunctionShapeRefusal.NotJunction;
            if (em.HasComponent<Game.Net.OutsideConnection>(node)) return JunctionShapeRefusal.OutsideConnection;
            if (!kept && (!anyFree || BuildingRoads.IsLocked(em, node))) return JunctionShapeRefusal.Owned;
            if ((general & CompositionFlags.General.Roundabout) != 0) return JunctionShapeRefusal.Roundabout;
            if ((general & CompositionFlags.General.LevelCrossing) != 0) return JunctionShapeRefusal.LevelCrossing;
            if ((general & CompositionFlags.General.FixedNodeSize) != 0) return JunctionShapeRefusal.FixedSize;
            return JunctionShapeRefusal.None;
        }

        /// <summary>The same for what changes the shape of a junction: one of a building is closed
        /// to it, whatever it has, unless the building's roads are open
        /// (<see cref="BuildingRoads.IsLocked"/>).</summary>
        public static JunctionShapeRefusal GetChangeRefusal(EntityManager em, Entity node)
        {
            var refusal = GetRefusal(em, node);
            if (refusal == JunctionShapeRefusal.NotJunction || refusal == JunctionShapeRefusal.Preview || refusal == JunctionShapeRefusal.OutsideConnection) return refusal;
            return IsOpen(em, node) ? refusal : JunctionShapeRefusal.Owned;
        }

        private static bool IsOpen(EntityManager em, Entity node)
        {
            if (BuildingRoads.IsLocked(em, node)) return false;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
                if (IsRoadEnd(em, edges[i].m_Edge, node, out _) && !BuildingRoads.IsLocked(em, edges[i].m_Edge)) return true;
            return false;
        }

        /// <summary>Whether the game keeps the junction flat or gives it a fixed size, so that
        /// values set on it earlier have no place there any more.</summary>
        public static bool IsForced(EntityManager em, Entity node)
        {
            var refusal = GetRefusal(em, node);
            return refusal == JunctionShapeRefusal.Roundabout || refusal == JunctionShapeRefusal.LevelCrossing || refusal == JunctionShapeRefusal.FixedSize;
        }

        /// <summary>Whether the other roads of a junction are gone and the one that is left has an
        /// offset there: where a road simply ends there is nothing to sit back from, and none can
        /// be set.</summary>
        public static bool HasLooseOffset(EntityManager em, Entity node) => FindLooseOffset(em, node) != Entity.Null;

        private static Entity FindLooseOffset(EntityManager em, Entity node)
        {
            if (!em.Exists(node) || !em.HasBuffer<ConnectedEdge>(node)) return Entity.Null;
            Entity only = Entity.Null;
            bool onlyAtStart = false;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (!IsRoadEnd(em, edges[i].m_Edge, node, out bool atStart)) continue;
                if (only != Entity.Null) return Entity.Null;
                only = edges[i].m_Edge;
                onlyAtStart = atStart;
            }
            if (only == Entity.Null || !em.TryGetComponent(only, out RoadEndShape shape)) return Entity.Null;
            return (onlyAtStart ? shape.start : shape.end).offset > 0f ? only : Entity.Null;
        }

        internal static bool IsRoadEnd(EntityManager em, Entity edge, Entity node, out bool atStart)
        {
            atStart = false;
            if (!SpeedLimitUtils.IsEligible(em, edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            atStart = ends.m_Start == node;
            return atStart || ends.m_End == node;
        }

        internal static CompositionFlags.General NodeFlags(EntityManager em, Entity edge, bool atStart)
        {
            if (!em.TryGetComponent(edge, out Composition composition)) return 0;
            Entity node = atStart ? composition.m_StartNode : composition.m_EndNode;
            return em.TryGetComponent(node, out NetCompositionData data) ? data.m_Flags.m_General : 0;
        }

        /// <summary>Whether the road can have values. A road of a building keeps those it got while
        /// the building's roads were open to the tools. For what may be set on it now see
        /// <see cref="GetChangeLock"/>.</summary>
        internal static RoadEndLock GetLock(EntityManager em, Entity edge)
        {
            if (BuildingRoads.IsLocked(em, edge) && !em.HasComponent<RoadEndShape>(edge)) return RoadEndLock.Owned;
            if (em.HasComponent<Fixed>(edge)) return RoadEndLock.Fixed;
            if (em.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubNet> subNets) && subNets.Length > 0) return RoadEndLock.Fixed;
            return em.TryGetComponent(em.GetComponentData<PrefabRef>(edge).m_Prefab, out NetGeometryData geometry)
                   && (geometry.m_Flags & Game.Net.GeometryFlags.StraightEdges) != 0
                ? RoadEndLock.Fixed
                : RoadEndLock.None;
        }

        /// <summary>The same for what changes the values: a building's road that kept some is closed
        /// to it all the same.</summary>
        internal static RoadEndLock GetChangeLock(EntityManager em, Entity edge)
            => BuildingRoads.IsLocked(em, edge) ? RoadEndLock.Owned : GetLock(em, edge);

        /// <summary>Lists the road ends of a junction.</summary>
        public static void CollectEnds(EntityManager em, Entity node, List<JunctionRoadEnd> into)
        {
            into.Clear();
            s_Heights.Clear();
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                Entity edge = edges[i].m_Edge;
                if (!IsRoadEnd(em, edge, node, out bool atStart)) continue;
                var shape = Read(em, edge);
                var end = new JunctionRoadEnd
                {
                    edge = edge,
                    atStart = atStart,
                    locked = GetChangeLock(em, edge),
                    values = atStart ? shape.start : shape.end,
                };
                float built = MeasureEnd(em, edge, atStart, shape.road, out end.position, out end.width);
                bool set = end.values.offset > 0f;
                end.distance = set ? end.values.offset : Round(built);
                end.minOffset = Round(set ? end.values.gameOffset : built);
                end.maxOffset = math.max(end.minOffset, OffsetLimit(em, edge, atStart, shape));
                into.Add(end);
                s_Heights.Add(ReadHeight(em, edge, atStart, shape.road, end.values));
            }

            JunctionHeights.Solve(s_Heights, default);
            for (int i = 0; i < into.Count; i++)
            {
                var end = into[i];
                float own = JunctionHeights.ToDegrees(s_Heights[i].baseSlope);
                end.baseSlope = Round(own);
                end.slope = Round(math.clamp(own + end.values.slope, -JunctionHeights.kMaxSlope, JunctionHeights.kMaxSlope));
                end.canMeet = JunctionHeights.CanMeet(s_Heights, i);
                into[i] = end;
            }
        }

        /// <summary>What a road end brings to the heights of its junction. Its slope is the road's
        /// own, or, where the height is left to the game, the one the game built.</summary>
        internal static RoadEndHeight ReadHeight(EntityManager em, Entity edge, bool atStart, Bezier4x3 road, in RoadEndValues values)
        {
            var height = JunctionHeights.Read(road, atStart, values);
            if (values.HasSlope || !em.TryGetComponent(edge, out EdgeGeometry geometry)) return height;
            float3 arm = atStart
                ? geometry.m_Start.m_Left.b - geometry.m_Start.m_Left.a + geometry.m_Start.m_Right.b - geometry.m_Start.m_Right.a
                : geometry.m_End.m_Left.c - geometry.m_End.m_Left.d + geometry.m_End.m_Right.c - geometry.m_End.m_Right.d;
            float length = math.length(arm.xz);
            if (length >= kShortArm) height.slope = arm.y / length;
            return height;
        }

        /// <summary>The slope a road end with <paramref name="values"/> has without their added
        /// degrees, in degrees.</summary>
        private static float BaseSlope(EntityManager em, Entity node, Entity edge, in RoadEndValues values)
        {
            s_Heights.Clear();
            int index = 0;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (!IsRoadEnd(em, edges[i].m_Edge, node, out bool atStart)) continue;
                bool own = edges[i].m_Edge == edge;
                if (own) index = s_Heights.Count;
                var shape = Read(em, edges[i].m_Edge);
                s_Heights.Add(ReadHeight(em, edges[i].m_Edge, atStart, shape.road, own ? values : atStart ? shape.start : shape.end));
            }
            JunctionHeights.Solve(s_Heights, default);
            return JunctionHeights.ToDegrees(s_Heights[index].baseSlope);
        }

        private static float Round(float value) => math.round(value / kStep) * kStep;

        /// <summary>How far the finished road end sits back along the road without values, and
        /// where it is.</summary>
        private static float MeasureEnd(EntityManager em, Entity edge, bool atStart, Bezier4x3 road, out float3 position, out float width)
        {
            if (!TryGetCorners(em, edge, atStart, out float3 left, out float3 right))
            {
                position = atStart ? road.a : road.d;
                width = kFallbackWidth;
                return 0f;
            }
            position = (left + right) * 0.5f;
            width = math.distance(left.xz, right.xz);
            return RoadEndCurve.DistanceAlong(road, position, atStart);
        }

        /// <summary>The corners of the finished road end, left and right as seen from the junction
        /// at that end.</summary>
        internal static bool TryGetCorners(EntityManager em, Entity edge, bool atStart, out float3 left, out float3 right)
        {
            bool found = em.TryGetComponent(edge, out EdgeGeometry geometry);
            CornersOf(geometry, atStart, out left, out right);
            return found;
        }

        internal static void CornersOf(in EdgeGeometry geometry, bool atStart, out float3 left, out float3 right)
        {
            left = atStart ? geometry.m_Start.m_Left.a : geometry.m_End.m_Right.d;
            right = atStart ? geometry.m_Start.m_Right.a : geometry.m_End.m_Left.d;
        }

        /// <summary>The largest offset: what is left of the road once its other end, wherever
        /// that is, has its place.</summary>
        private static float OffsetLimit(EntityManager em, Entity edge, bool atStart, in RoadEndShape shape)
        {
            float other = atStart ? shape.end.offset : shape.start.offset;
            if (other <= 0f) other = MeasureEnd(em, edge, !atStart, shape.road, out _, out _);
            float limit = RoadEndCurve.Length(shape.road) - other - RoadEndCurve.kMinLeft;
            return math.clamp(math.floor(limit / kStep) * kStep, 0f, kMaxOffset);
        }

        /// <summary>The road's values, in step with its curve; none set for a road that has no
        /// component.</summary>
        internal static RoadEndShape Read(EntityManager em, Entity edge)
        {
            var curve = em.GetComponentData<Curve>(edge).m_Bezier;
            if (!em.TryGetComponent(edge, out RoadEndShape shape)) return new RoadEndShape { road = curve, applied = curve };
            if (RoadEndCurve.IsSame(shape.applied, curve)) return shape;
            if (RoadEndCurve.IsTurned(shape.applied, curve)) shape = RoadEndCurve.Turned(shape);
            RoadEndCurve.Follow(ref shape, curve);
            return shape;
        }

        /// <summary>Sets one value of a road end and has the game build the junction again.
        /// Metres, degrees or percent; clamped to the limits. An offset up to the distance the game keeps
        /// by itself is no offset. A slope for a road end whose height was the game's so far is on
        /// top of the road's own slope. Another level drops the added degrees, as in the first
        /// game. Not for a value the junction's node type sets itself.</summary>
        public static RoadEndChange SetValue(EntityManager em, Entity node, Entity edge, RoadEndValue kind, float value)
        {
            if (BuildingRoads.IsLocked(em, edge)) return RoadEndChange.Locked;
            return JunctionTypeUtils.RightsAt(em, node).Allows(kind) ? Change(em, node, edge, kind, value) : RoadEndChange.ByType;
        }

        /// <summary>The same whatever the node type: for the type itself, and for values that come
        /// with one.</summary>
        internal static RoadEndChange Change(EntityManager em, Entity node, Entity edge, RoadEndValue kind, float value)
        {
            if (!IsRoadEnd(em, edge, node, out bool atStart) || GetLock(em, edge) != RoadEndLock.None) return RoadEndChange.Unchanged;
            var shape = Read(em, edge);
            var before = atStart ? shape.start : shape.end;
            var values = before;
            var refused = RoadEndChange.Unchanged;
            switch (kind)
            {
                case RoadEndValue.Offset:
                    if (values.offset <= 0f) values.gameOffset = MeasureEnd(em, edge, atStart, shape.road, out _, out _);
                    float limit = OffsetLimit(em, edge, atStart, shape);
                    if (value > values.gameOffset + kStep)
                    {
                        if (value >= limit && limit < kMaxOffset) refused = RoadEndChange.TooShort;
                        value = math.min(value, limit);
                    }
                    else if (value > 0f)
                    {
                        refused = RoadEndChange.AtClosest;
                    }
                    if (value <= values.gameOffset + kStep) value = values.gameOffset = 0f;
                    values.offset = value;
                    break;
                case RoadEndValue.Shift:
                    values.shift = math.clamp(value, -kMaxShift, kMaxShift);
                    break;
                case RoadEndValue.Slope:
                    if (values.level == RoadEndLevel.Game) values.level = RoadEndLevel.Own;
                    values.slope = math.clamp(value, -JunctionHeights.kMaxSlope, JunctionHeights.kMaxSlope) - BaseSlope(em, node, edge, values);
                    if (math.abs(values.slope) < kNoSlope) values.slope = 0f;
                    break;
                case RoadEndValue.Level:
                    values.level = (RoadEndLevel)math.clamp((int)math.round(value), (int)RoadEndLevel.Game, (int)RoadEndLevel.Own);
                    if (values.level != before.level) values.slope = 0f;
                    break;
                case RoadEndValue.Stretch:
                    values.stretch = math.clamp(value - 100f, RoadEndSection.kMinStretch, RoadEndSection.kMaxStretch);
                    break;
                case RoadEndValue.Twist:
                    values.twist = math.clamp(value, -RoadEndSection.kMaxTwist, RoadEndSection.kMaxTwist);
                    break;
                default:
                    values.rotation = math.clamp(value, -kMaxRotation, kMaxRotation);
                    break;
            }
            return Put(em, node, edge, atStart, shape, values) ? RoadEndChange.Changed : refused;
        }

        /// <summary>Gives a road end other values and has the game build the junction again. False
        /// when it has them already.</summary>
        private static bool Put(EntityManager em, Entity node, Entity edge, bool atStart, RoadEndShape shape, in RoadEndValues values)
        {
            if (IsSame(atStart ? shape.start : shape.end, values)) return false;
            if (atStart) shape.start = values;
            else shape.end = values;
            Write(em, edge, shape);
            Rebuild(em, node, edge);
            return true;
        }

        private static bool IsSame(in RoadEndValues a, in RoadEndValues b)
            => a.offset == b.offset && a.shift == b.shift && a.rotation == b.rotation && a.slope == b.slope && a.level == b.level
               && a.stretch == b.stretch && a.twist == b.twist;

        /// <summary>Takes the values back that a node type does not leave to the player, and for a
        /// new type the added degrees of the slope too. Returns whether there were
        /// any.</summary>
        internal static bool Fit(EntityManager em, Entity node, Entity edge, in JunctionTypeRights rights, bool isNew)
        {
            if (!IsRoadEnd(em, edge, node, out bool atStart) || GetLock(em, edge) != RoadEndLock.None) return false;
            var shape = Read(em, edge);
            var values = rights.Keep(atStart ? shape.start : shape.end);
            if (isNew) values.slope = 0f;
            if (isNew && !rights.level) values.level = RoadEndLevel.Game;
            return Put(em, node, edge, atStart, shape, values);
        }

        /// <summary>Whether a road end has a value that a node type with these rights would not
        /// leave to the player.</summary>
        internal static bool HasOther(EntityManager em, Entity node, Entity edge, in JunctionTypeRights rights)
        {
            if (!em.TryGetComponent(edge, out RoadEndShape shape)) return false;
            var values = em.GetComponentData<Edge>(edge).m_Start == node ? shape.start : shape.end;
            return !IsSame(values, rights.Keep(values));
        }

        /// <summary>Sets all values of a road end, each as <see cref="SetValue"/> does: for values
        /// that come from a file (Systems.City.JunctionShapeFileKind), whatever the node type. Returns
        /// whether the end has any now.</summary>
        public static bool SetValues(EntityManager em, Entity node, Entity edge, RoadEndValues wanted)
        {
            if (!IsRoadEnd(em, edge, node, out bool atStart) || GetChangeLock(em, edge) != RoadEndLock.None) return false;
            // The level first: another one drops the added degrees.
            Change(em, node, edge, RoadEndValue.Level, (float)wanted.level);
            Change(em, node, edge, RoadEndValue.Offset, wanted.offset);
            Change(em, node, edge, RoadEndValue.Shift, wanted.shift);
            Change(em, node, edge, RoadEndValue.Rotation, wanted.rotation);
            Change(em, node, edge, RoadEndValue.Stretch, 100f + wanted.stretch);
            Change(em, node, edge, RoadEndValue.Twist, wanted.twist);
            if (wanted.HasSlope)
            {
                var shape = Read(em, edge);
                Change(em, node, edge, RoadEndValue.Slope, BaseSlope(em, node, edge, atStart ? shape.start : shape.end) + wanted.slope);
            }
            return HasValues(em, edge, atStart);
        }

        /// <summary>Makes the whole junction flat. Returns how many road ends changed.</summary>
        public static int MakeFlat(EntityManager em, Entity node)
            => SetLevels(em, node, Entity.Null, Entity.Null, RoadEndLevel.Flat);

        /// <summary>Has the junction follow the slope of its main road, the two road ends given
        /// or, with Entity.Null, the two largest; the side roads meet it. Returns how many road
        /// ends changed.</summary>
        public static int MakeSloped(EntityManager em, Entity node, Entity first, Entity second)
        {
            if (first == Entity.Null || second == Entity.Null) FindMainRoad(em, node, out first, out second);
            return SetLevels(em, node, first, second, RoadEndLevel.Meet);
        }

        /// <summary>Added degrees stay, as in the first game (NodeData.Flatten and
        /// UnFlatten).</summary>
        private static int SetLevels(EntityManager em, Entity node, Entity first, Entity second, RoadEndLevel others)
        {
            if (!JunctionTypeUtils.RightsAt(em, node).level) return 0;
            // Writing moves entities between chunks and invalidates the buffer handle, so collect
            // first.
            var roads = new List<Entity>();
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (IsRoadEnd(em, edges[i].m_Edge, node, out _) && GetChangeLock(em, edges[i].m_Edge) == RoadEndLock.None) roads.Add(edges[i].m_Edge);
            }

            int changed = 0;
            for (int i = 0; i < roads.Count; i++)
            {
                var level = roads[i] == first || roads[i] == second ? RoadEndLevel.Own : others;
                var shape = Read(em, roads[i]);
                bool atStart = em.GetComponentData<Edge>(roads[i]).m_Start == node;
                if ((atStart ? shape.start : shape.end).level == level) continue;
                if (atStart) shape.start.level = level;
                else shape.end.level = level;
                Write(em, roads[i], shape);
                Rebuild(em, node, roads[i]);
                changed++;
            }
            return changed;
        }

        /// <summary>The two road ends that are the main road, by the order of the first game's
        /// NodeData.CompareSegments: more lanes in one direction, then wider, then a highway.
        /// Among equals the two that run most straight on into each other.</summary>
        private static void FindMainRoad(EntityManager em, Entity node, out Entity first, out Entity second)
        {
            first = second = Entity.Null;
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            float3 bestHigh = default, bestLow = default;
            float bestDot = 0f;
            for (int i = 0; i < edges.Length; i++)
            {
                if (!IsRoadEnd(em, edges[i].m_Edge, node, out bool atStart)) continue;
                if (first == Entity.Null) first = edges[i].m_Edge;
                float3 size = SizeOf(em, edges[i].m_Edge);
                float2 direction = DirectionOf(em, edges[i].m_Edge, atStart);
                for (int j = 0; j < i; j++)
                {
                    if (!IsRoadEnd(em, edges[j].m_Edge, node, out bool otherAtStart)) continue;
                    float3 otherSize = SizeOf(em, edges[j].m_Edge);
                    float dot = math.dot(direction, DirectionOf(em, edges[j].m_Edge, otherAtStart));
                    bool larger = Compare(size, otherSize) >= 0;
                    float3 high = larger ? size : otherSize;
                    float3 low = larger ? otherSize : size;
                    int order = second == Entity.Null ? 1 : Compare(high, bestHigh);
                    if (order == 0) order = Compare(low, bestLow);
                    if (order < 0 || (order == 0 && dot >= bestDot)) continue;
                    first = edges[i].m_Edge;
                    second = edges[j].m_Edge;
                    bestHigh = high;
                    bestLow = low;
                    bestDot = dot;
                }
            }
        }

        private static float2 DirectionOf(EntityManager em, Entity edge, bool atStart)
            => JunctionHeights.Read(em.GetComponentData<Curve>(edge).m_Bezier, atStart, default).direction;

        /// <summary>Lanes for vehicles in the road's own direction, width in steps of a tenth of a
        /// metre, and whether it is a highway.</summary>
        private static float3 SizeOf(EntityManager em, Entity edge)
        {
            float3 size = default;
            if (em.TryGetComponent(edge, out Composition composition))
            {
                if (em.TryGetBuffer(composition.m_Edge, true, out DynamicBuffer<NetCompositionLane> lanes))
                {
                    const Game.Prefabs.LaneFlags kOther = Game.Prefabs.LaneFlags.Master | Game.Prefabs.LaneFlags.Invert | Game.Prefabs.LaneFlags.BicyclesOnly;
                    for (int i = 0; i < lanes.Length; i++)
                    {
                        if ((lanes[i].m_Flags & Game.Prefabs.LaneFlags.Road) != 0 && (lanes[i].m_Flags & kOther) == 0) size.x++;
                    }
                }
                if (em.TryGetComponent(composition.m_Edge, out NetCompositionData data)) size.y = Round(data.m_Width);
            }
            if (em.TryGetComponent(em.GetComponentData<PrefabRef>(edge).m_Prefab, out RoadData road)
                && (road.m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0) size.z = 1f;
            return size;
        }

        private static int Compare(float3 a, float3 b)
            => a.x != b.x ? (a.x > b.x ? 1 : -1) : a.y != b.y ? (a.y > b.y ? 1 : -1) : a.z != b.z ? (a.z > b.z ? 1 : -1) : 0;

        /// <summary>Takes all values of the junction back. Returns how many road ends had
        /// any.</summary>
        public static int ResetJunction(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<ConnectedEdge>(node)) return 0;
            var changed = new List<Entity>();
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (IsRoadEnd(em, edges[i].m_Edge, node, out bool atStart) && HasValues(em, edges[i].m_Edge, atStart)) changed.Add(edges[i].m_Edge);
            }
            for (int i = 0; i < changed.Count; i++)
            {
                var shape = Read(em, changed[i]);
                if (em.GetComponentData<Edge>(changed[i]).m_Start == node) shape.start = default;
                else shape.end = default;
                Write(em, changed[i], shape);
                Rebuild(em, node, changed[i]);
            }
            return changed.Count;
        }

        /// <summary>Takes back the offset <see cref="HasLooseOffset"/> found; shift and rotation
        /// stay. Returns whether there was one.</summary>
        public static bool DropLooseOffset(EntityManager em, Entity node)
        {
            Entity edge = FindLooseOffset(em, node);
            if (edge == Entity.Null) return false;
            var shape = Read(em, edge);
            if (em.GetComponentData<Edge>(edge).m_Start == node) shape.start.offset = shape.start.gameOffset = 0f;
            else shape.end.offset = shape.end.gameOffset = 0f;
            Write(em, edge, shape);
            Rebuild(em, node, edge);
            return true;
        }

        private static bool HasValues(EntityManager em, Entity edge, bool atStart)
            => em.TryGetComponent(edge, out RoadEndShape shape) && !(atStart ? shape.start : shape.end).IsDefault;

        /// <summary>Works the values into the road's curve and saves them; a road without any
        /// gets its own curve back and loses the component. The game would undo the heights of a
        /// building's road, so that is held while it has values
        /// (<see cref="BuildingRoads.HoldHeight"/>).</summary>
        private static void Write(EntityManager em, Entity edge, RoadEndShape shape)
        {
            if (shape.IsDefault) BuildingRoads.FreeHeight(em, edge);
            else BuildingRoads.HoldHeight(em, edge, arranged: false);
            shape.applied = RoadEndCurve.Apply(shape.road, shape.start, shape.end);
            em.SetComponentData(edge, new Curve { m_Bezier = shape.applied, m_Length = MathUtils.Length(shape.applied) });
            if (shape.IsDefault) em.RemoveComponent<RoadEndShape>(edge);
            else if (em.HasComponent<RoadEndShape>(edge)) em.SetComponentData(edge, shape);
            else em.AddComponentData(edge, shape);
        }

        /// <summary>The curve a road gets when <paramref name="road"/> is its curve without values:
        /// the same with the values worked in.</summary>
        internal static Bezier4x3 WithValues(EntityManager em, Entity edge, Bezier4x3 road)
        {
            var shape = Read(em, edge);
            return RoadEndCurve.Apply(road, shape.start, shape.end);
        }

        /// <summary>Gives a road another curve without values and works its values in again, once:
        /// both curves are saved with them, so <see cref="Refresh"/> finds nothing left to do.
        /// When all roads and nodes that change are written, <see cref="RebuildRoad"/> has the game
        /// build them.</summary>
        internal static void SetRoad(EntityManager em, Entity edge, Bezier4x3 road)
        {
            var shape = Read(em, edge);
            shape.road = road;
            Write(em, edge, shape);
        }

        /// <summary>Has the game build a road and the junctions at both its ends again.</summary>
        internal static void RebuildRoad(EntityManager em, Entity edge)
        {
            var ends = em.GetComponentData<Edge>(edge);
            Rebuild(em, ends.m_Start, edge);
            Rebuild(em, ends.m_End, edge);
        }

        /// <summary>Has the game build the junction and its roads again, and place the name on
        /// the road's street anew, as it does when it changes a street (AggregateSystem).</summary>
        private static void Rebuild(EntityManager em, Entity node, Entity edge)
        {
            MarkUpdated(em, node);
            if (em.TryGetComponent(edge, out Aggregated street) && em.Exists(street.m_Aggregate) && !em.HasComponent<BatchesUpdated>(street.m_Aggregate))
                em.AddComponent<BatchesUpdated>(street.m_Aggregate);
            var ends = em.GetComponentData<Edge>(edge);
            s_Reshaped.Add(edge);
            s_Reshaped.Add(ends.m_Start);
            s_Reshaped.Add(ends.m_End);
            // The roads beside it can go along (JunctionHeightSystem).
            var beside = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < beside.Length; i++) s_Reshaped.Add(beside[i].m_Edge);
        }

        /// <summary>Has the game build the junction, its roads and the paths that end at the side of
        /// those roads again: the game runs such a path up to the finished edge of the road, and
        /// takes it along itself when its own tools change the road (GenerateNodesSystem,
        /// AddConnectedNodes).</summary>
        public static void MarkUpdated(EntityManager em, Entity node)
        {
            // Tagging invalidates the buffer handles, so collect first.
            var sides = new List<Entity>();
            var edges = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < edges.Length; i++)
            {
                if (!IsRoadEnd(em, edges[i].m_Edge, node, out _) || !em.TryGetBuffer(edges[i].m_Edge, true, out DynamicBuffer<ConnectedNode> nodes)) continue;
                for (int j = 0; j < nodes.Length; j++)
                {
                    Entity side = nodes[j].m_Node;
                    if (em.Exists(side) && em.HasBuffer<ConnectedEdge>(side) && !em.HasComponent<Deleted>(side)) sides.Add(side);
                }
            }
            TrafficLightUtils.MarkJunctionUpdated(em, node);
            for (int i = 0; i < sides.Count; i++) TrafficLightUtils.MarkJunctionUpdated(em, sides[i]);
        }

        /// <summary>Moves the junctions and roads reshaped since the last call into
        /// <paramref name="into"/>: what is drawn on them has to be worked out again once the
        /// game has built them.</summary>
        public static void DrainReshaped(List<Entity> into)
        {
            into.AddRange(s_Reshaped);
            s_Reshaped.Clear();
        }

        /// <summary>For a road with values that the game just rebuilt: keeps the values in step
        /// with its curve, and works them in again when the curve came back without them.
        /// </summary>
        public static void Refresh(EntityManager em, Entity edge)
        {
            var curve = em.GetComponentData<Curve>(edge).m_Bezier;
            var shape = em.GetComponentData<RoadEndShape>(edge);
            if (RoadEndCurve.IsSame(shape.applied, curve)) return;
            if (!RoadEndCurve.IsWithoutValues(shape, curve))
            {
                em.SetComponentData(edge, Read(em, edge));
                return;
            }
            shape.road = curve;
            Write(em, edge, shape);
            var ends = em.GetComponentData<Edge>(edge);
            Rebuild(em, ends.m_Start, edge);
            Rebuild(em, ends.m_End, edge);
            Mod.log.Debug($"junction shape: edge {edge.Index} came back without its values, applied again");
        }

        /// <summary>After a split, a join or a replacement: the ends of <paramref name="old"/> that are ends of
        /// <paramref name="piece"/> now, at the same junction, take their values along. The curve
        /// of the piece has them already, since the game made it from the old road's. What stays
        /// with the old road is gone with it and is counted by JunctionShapeValidationSystem.
        /// </summary>
        public static void CarryOver(EntityManager em, Entity old, Entity piece, bool sameWay)
        {
            if (!em.HasComponent<RoadEndShape>(old)) return;
            var from = Read(em, old);
            if (!sameWay) from = RoadEndCurve.Turned(from);
            var ends = em.GetComponentData<Edge>(old);
            var to = em.GetComponentData<Edge>(piece);
            bool start = !from.start.IsDefault && (sameWay ? ends.m_Start : ends.m_End) == to.m_Start;
            bool end = !from.end.IsDefault && (sameWay ? ends.m_End : ends.m_Start) == to.m_End;
            if (!start && !end) return;

            var shape = Read(em, piece);
            if (start)
            {
                RoadEndCurve.TakeStart(ref shape, from);
                from.start = default;
            }
            if (end)
            {
                RoadEndCurve.TakeEnd(ref shape, from);
                from.end = default;
            }
            if (em.HasComponent<RoadEndShape>(piece)) em.SetComponentData(piece, shape);
            else em.AddComponentData(piece, shape);
            em.SetComponentData(old, sameWay ? from : RoadEndCurve.Turned(from));
            BuildingRoads.CarryHold(em, old, piece);
            // The game built the junction this frame before the piece had its values, so the
            // heights, widths and tilts that are not in the curve are missing.
            if (start && (shape.start.HasSlope || shape.start.HasSection)) s_Rebuild.Add(to.m_Start);
            if (end && (shape.end.HasSlope || shape.end.HasSection)) s_Rebuild.Add(to.m_End);
        }

        /// <summary>For a road made again with one end at another junction (Edit Network, Join nodes
        /// and Split node): it takes the values of both ends along, whatever junction they are at
        /// now. Its curve is the old one with that end moved (MovedRoadCurve) and the values worked
        /// in; what the game changed of the heights is followed.</summary>
        public static void CarryOverMoved(EntityManager em, Entity old, Entity made, Entity to)
        {
            if (!em.HasComponent<RoadEndShape>(old)) return;
            var shape = Read(em, old);
            if (shape.IsDefault) return;
            var ends = em.GetComponentData<Edge>(made);
            shape.road = MovedRoadCurve.MoveEnd(shape.road, ends.m_Start == to, em.GetComponentData<Node>(to).m_Position);
            shape.applied = RoadEndCurve.Apply(shape.road, shape.start, shape.end);
            RoadEndCurve.Follow(ref shape, em.GetComponentData<Curve>(made).m_Bezier);
            if (em.HasComponent<RoadEndShape>(made)) em.SetComponentData(made, shape);
            else em.AddComponentData(made, shape);
            BuildingRoads.CarryHold(em, old, made);
            // Nothing of it is dropped (JunctionShapeValidationSystem counts what is left).
            em.RemoveComponent<RoadEndShape>(old);
            if (shape.start.HasSlope || shape.start.HasSection) s_Rebuild.Add(ends.m_Start);
            if (shape.end.HasSlope || shape.end.HasSection) s_Rebuild.Add(ends.m_End);
        }

        /// <summary>Has the junction built once more in the next frame, for what was set on it only
        /// after the game had built it in this one.</summary>
        public static void RebuildLater(Entity node) => s_Rebuild.Add(node);

        /// <summary>Moves the junctions that have to be built once more into
        /// <paramref name="into"/>.</summary>
        public static void DrainRebuild(List<Entity> into)
        {
            into.AddRange(s_Rebuild);
            s_Rebuild.Clear();
        }

        /// <summary>How many ends of the road have values.</summary>
        public static int CountEnds(in RoadEndShape shape)
            => (shape.start.IsDefault ? 0 : 1) + (shape.end.IsDefault ? 0 : 1);
    }
}
