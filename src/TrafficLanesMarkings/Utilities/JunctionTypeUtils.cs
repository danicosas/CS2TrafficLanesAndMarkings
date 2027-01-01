using System.Collections.Generic;
using Colossal.Entities;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Tool;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Which values of its road ends a node type leaves to the player; the others are
    /// the type's own.</summary>
    public struct JunctionTypeRights
    {
        public bool offset;
        public bool rotation;
        /// <summary>Shift, the degrees of the slope, stretch and twist.</summary>
        public bool shape;
        /// <summary>How the road ends meet the junction in height (RoadEndLevel).</summary>
        public bool level;

        public bool Allows(RoadEndValue kind)
        {
            switch (kind)
            {
                case RoadEndValue.Offset: return offset;
                case RoadEndValue.Rotation: return rotation;
                case RoadEndValue.Level: return level;
                default: return shape;
            }
        }

        /// <summary>The values with those that are the type's put back to the game's. Setting a
        /// slope makes the road end follow its own, so that level goes with the slope.</summary>
        public RoadEndValues Keep(RoadEndValues values)
        {
            if (!offset) values.offset = values.gameOffset = 0f;
            if (!rotation) values.rotation = 0f;
            if (!shape) values.shift = values.slope = values.stretch = values.twist = 0f;
            if (!level && (!shape || values.level != RoadEndLevel.Own))
            {
                values.level = RoadEndLevel.Game;
                values.slope = 0f;
            }
            return values;
        }
    }

    /// <summary>
    /// The node types of Junction Shape (<see cref="JunctionType"/>), with the rules of the first
    /// game's Node Controller (its Manager/NodeData.cs and SegmentEndData.cs):
    ///
    ///   - which types a junction can have depends on its roads (CanChangeTo): a road's end is
    ///     always End; three roads or more are Custom or Middle; two are Middle, Bend or Custom,
    ///     also Stretch for two road types in a line, Crossing for a straight road with pavements
    ///     on both sides and the same width, and U-turn for a road with lanes both ways;
    ///   - a junction nobody chose a type for has the one the game made it (CalculateDefaults);
    ///   - a type sets the values it does not leave to the player (CanModifyOffset,
    ///     CanModifyCorners, CanModifyFlatJunctions), and U-turn an offset of 8 m; a new type also
    ///     takes the added degrees of the slopes back (NodeTypeDropDown.Apply). The first game had
    ///     no rotation: that one follows the mod of the same name for this game (NodeStyle.cs);
    ///   - a chosen type decides about pedestrian crossings and U-turns (the overrides for Traffic
    ///     Manager at the end of NodeData.cs), and about traffic lights (CanHaveTrafficLights).
    ///     Here that goes through the rules of Junction Restrictions: the crossing flags of the
    ///     roads (<see cref="CrosswalkUtils"/>) and <see cref="JunctionRule"/>. The tool leaves
    ///     those rules alone while a type decides about them, and
    ///     <see cref="Systems.Lanes.JunctionTypeSystem"/> puts them back where something else
    ///     took them away. Only the U-turns of a U-turn node can be banned there road by road, as
    ///     in the first game (IsUturnAllowedConfigurable);
    ///   - at Middle, Bend and Stretch the roads run through the node without the surface of a
    ///     junction (<see cref="Systems.Lanes.JunctionSurfaceSystem"/>). A U-turn node is always
    ///     built as a junction (NeedJunctionFlag), which opens the median: that is the game's own
    ///     flag, kept in the road-upgrade flags of the node like its traffic lights.
    ///
    /// Main thread only.
    /// </summary>
    public static class JunctionTypeUtils
    {
        /// <summary>How far both roads sit back at a U-turn node, in metres.</summary>
        public const float kUTurnOffset = 8f;

        // Cosine between two roads that are in one line, and by how much their widths may differ.
        private const float kStraight = 0.999f;
        private const float kSameWidth = 0.002f;
        private const int kBothPavements = 2;

        /// <summary>What the types depend on. All but the count are for two roads.</summary>
        private struct Roads
        {
            public int count;
            /// <summary>In one line, one on either side of the node.</summary>
            public bool straight;
            /// <summary>In one line, on whichever side.</summary>
            public bool inLine;
            /// <summary>One road type, and its traffic runs on.</summary>
            public bool oneRoad;
            /// <summary>Drawn against each other, with more lanes one way than the other.</summary>
            public bool lanesDiffer;
            public bool sameWidth;
            /// <summary>The wider of the two is a road and no track; it has lanes both
            /// ways.</summary>
            public bool isRoad;
            public bool bothWays;
            public bool pavements;
        }

        /// <summary>The node type of a junction: the player's, or the one the game made it. Custom
        /// where a road end has a value the game's type would not leave to the player. None where
        /// the junction cannot be shaped.</summary>
        public static JunctionTypeKind Get(EntityManager em, Entity node)
            => TryDescribe(em, node, out Roads roads) ? KindOf(em, node, roads) : JunctionTypeKind.None;

        /// <summary>The same with what the window shows of it: the types to choose from, in the
        /// first game's order, and what the player can set.</summary>
        public static JunctionTypeKind Get(EntityManager em, Entity node, List<JunctionTypeKind> allowed, out JunctionTypeRights rights)
        {
            allowed.Clear();
            rights = default;
            if (!TryDescribe(em, node, out Roads roads)) return JunctionTypeKind.None;
            for (var kind = JunctionTypeKind.Middle; kind <= JunctionTypeKind.Custom; kind++)
            {
                if (IsAllowed(roads, kind)) allowed.Add(kind);
            }
            var own = KindOf(em, node, roads);
            rights = RightsOf(roads, own);
            return own;
        }

        /// <summary>What the player can set at a junction. All of it where there is no type.</summary>
        public static JunctionTypeRights RightsAt(EntityManager em, Entity node)
            => TryDescribe(em, node, out Roads roads)
                ? RightsOf(roads, KindOf(em, node, roads))
                : new JunctionTypeRights { offset = true, rotation = true, shape = true, level = true };

        /// <summary>Whether the junction has a type of the player's.</summary>
        public static bool IsChosen(EntityManager em, Entity node) => em.HasComponent<JunctionType>(node);

        /// <summary>Whether the type the player chose is one the junction can still have.</summary>
        public static bool IsStillAllowed(EntityManager em, Entity node)
            => em.TryGetComponent(node, out JunctionType type) && TryDescribe(em, node, out Roads roads) && IsAllowed(roads, type.kind)
               && (type.kind != JunctionTypeKind.UTurn || !IsMedianClosed(em, node));

        /// <summary>Whether the roads run through the node without the surface of a junction, by the
        /// type the player chose. <paramref name="isJunction"/>: for traffic it is one all the same.
        /// In the first game that is a Middle node with more than two roads or with two that are not
        /// in one line (IsNodelessJunction).</summary>
        internal static bool RunsThrough(EntityManager em, Entity node, out bool isJunction)
        {
            isJunction = false;
            if (!em.TryGetComponent(node, out JunctionType type)
                || (type.kind != JunctionTypeKind.Middle && type.kind != JunctionTypeKind.Bend && type.kind != JunctionTypeKind.Stretch)
                || !TryDescribe(em, node, out Roads roads) || !IsAllowed(roads, type.kind)) return false;
            isJunction = !BarsLights(roads, type.kind);
            return true;
        }

        /// <summary>A chosen type decides whether the roads of its node have pedestrian
        /// crossings: false when it leaves that to the player.</summary>
        public static bool DecidesCrossing(EntityManager em, Entity node, out bool crossing)
        {
            bool? decided = em.TryGetComponent(node, out JunctionType type) ? CrossingOf(type.kind) : null;
            crossing = decided == true;
            return decided != null;
        }

        /// <summary>A chosen type has no U-turns, whatever the player wants. At a U-turn node the
        /// player can ban them.</summary>
        public static bool DecidesUTurn(EntityManager em, Entity node) => UTurnByType(em, node) == JunctionRuleFlags.BanUTurn;

        /// <summary>The U-turn rule that a road with lanes both ways has at the junction by its
        /// chosen type; None without one, or where the type leaves it to the player.</summary>
        public static JunctionRuleFlags UTurnByType(EntityManager em, Entity node)
            => em.TryGetComponent(node, out JunctionType type) ? UTurnOf(type.kind) : JunctionRuleFlags.None;

        /// <summary>A chosen type allows no traffic lights.</summary>
        public static bool BarsLights(EntityManager em, Entity node)
            => em.TryGetComponent(node, out JunctionType type) && TryDescribe(em, node, out Roads roads) && BarsLights(roads, type.kind);

        /// <summary>U-turns are built by TLM's lane system from the rules of Junction Restrictions,
        /// so without either there are none.</summary>
        public static bool CanTurnRound
            => AdjustRoadsToolSystem.IsAvailable(JunctionRestrictionToolSystem.kToolKey) && AdjustRoadsToolSystem.IsAvailable(LaneArrowToolSystem.kToolKey);

        /// <summary>Whether a road there with lanes both ways has a median that is closed even at a
        /// junction, so that no vehicle can turn round.</summary>
        public static bool IsMedianClosed(EntityManager em, Entity node)
        {
            var surfaces = em.World.GetOrCreateSystemManaged<JunctionSurfaceSystem>();
            var ends = EndsOf(em, node);
            for (int i = 0; i < ends.Count; i++)
            {
                if (HasLanesBothWays(CompositionOf(em, ends[i])) && surfaces.BlocksUTurn(ends[i], em.GetComponentData<Edge>(ends[i]).m_Start == node)) return true;
            }
            return false;
        }

        /// <summary>Gives a junction another type. False when it has it already or cannot have
        /// it.</summary>
        public static bool Set(EntityManager em, Entity node, JunctionTypeKind kind, bool leftHandTraffic)
        {
            if (!TryDescribe(em, node, out Roads roads) || !IsAllowed(roads, kind) || KindOf(em, node, roads) == kind) return false;
            if (em.TryGetComponent(node, out JunctionType old))
            {
                // The values of the road ends stay, as in the first game.
                em.RemoveComponent<JunctionType>(node);
                var ends = EndsOf(em, node);
                for (int i = 0; i < ends.Count; i++) ReleaseRules(em, node, ends[i], old.kind, leftHandTraffic);
                if (old.kind == JunctionTypeKind.UTurn) SetJunction(em, node, false);
            }
            if (kind != GameKind(roads)) em.AddComponentData(node, new JunctionType { kind = kind });
            Put(em, node, kind, roads, isNew: true, leftHandTraffic);
            JunctionShapeUtils.MarkUpdated(em, node);
            return true;
        }

        /// <summary>Has a junction be what its type says again, after a road there was replaced
        /// or something else took a part of it away. Returns whether that needed
        /// anything.</summary>
        public static bool Restore(EntityManager em, Entity node, bool leftHandTraffic)
            => em.TryGetComponent(node, out JunctionType type) && TryDescribe(em, node, out Roads roads)
               && Put(em, node, type.kind, roads, isNew: false, leftHandTraffic);

        /// <summary>Takes the player's type back, with what it set. Returns false when there was
        /// none.</summary>
        public static bool Reset(EntityManager em, Entity node, bool leftHandTraffic)
        {
            if (!em.TryGetComponent(node, out JunctionType type)) return false;
            em.RemoveComponent<JunctionType>(node);
            var ends = EndsOf(em, node);
            for (int i = 0; i < ends.Count; i++) Release(em, node, ends[i], type.kind, leftHandTraffic);
            if (type.kind == JunctionTypeKind.UTurn) SetJunction(em, node, false);
            if (em.HasBuffer<ConnectedEdge>(node)) JunctionShapeUtils.MarkUpdated(em, node);
            return true;
        }

        /// <summary>Takes back what a type set for one road at a junction that does not have it any
        /// more. The caller has the junction built again.</summary>
        internal static void Release(EntityManager em, Entity node, Entity edge, JunctionTypeKind kind, bool leftHandTraffic)
        {
            ReleaseRules(em, node, edge, kind, leftHandTraffic);
            if (kind == JunctionTypeKind.UTurn) JunctionShapeUtils.Change(em, node, edge, RoadEndValue.Offset, 0f);
        }

        private static void ReleaseRules(EntityManager em, Entity node, Entity edge, JunctionTypeKind kind, bool leftHandTraffic)
        {
            if (CrossingOf(kind) != null) CrosswalkUtils.Clear(em, node, edge, leftHandTraffic);
            // Not a U-turn the player banned at a U-turn node.
            if ((JunctionRuleUtils.Get(em, node, edge) & UTurnOf(kind)) != 0) SetUTurn(em, node, edge, JunctionRuleFlags.None);
        }

        /// <summary>Sets what the type decides about, where it is not so yet. The type the game made
        /// a junction only decides about the values.</summary>
        private static bool Put(EntityManager em, Entity node, JunctionTypeKind kind, in Roads roads, bool isNew, bool leftHandTraffic)
        {
            bool wrote = false;
            bool chosen = IsChosen(em, node);
            var rights = RightsOf(roads, kind);
            bool turns = kind == JunctionTypeKind.UTurn;
            // Set before the others: an offset that is there knows how far the game itself sets the
            // road back.
            rights.offset |= turns;
            bool? crossing = CrossingOf(kind);
            var ends = EndsOf(em, node);
            for (int i = 0; i < ends.Count; i++)
            {
                if (turns) wrote |= JunctionShapeUtils.Change(em, node, ends[i], RoadEndValue.Offset, kUTurnOffset) == RoadEndChange.Changed;
                wrote |= JunctionShapeUtils.Fit(em, node, ends[i], rights, isNew);
                if (!chosen) continue;
                if (crossing != null) wrote |= SetCrossing(em, node, ends[i], crossing == true, isNew, leftHandTraffic);
                JunctionRuleFlags uTurn = UTurnOf(kind);
                if (uTurn == JunctionRuleFlags.None) continue;
                if (!HasLanesBothWays(CompositionOf(em, ends[i]))) uTurn = JunctionRuleFlags.None;
                else if (turns && !isNew && (JunctionRuleUtils.Get(em, node, ends[i]) & JunctionRuleFlags.UTurn) != 0) continue;
                wrote |= SetUTurn(em, node, ends[i], uTurn);
            }
            if (chosen && turns) wrote |= SetJunction(em, node, true);
            // A junction with a timed or manual program keeps its lights.
            if (chosen && BarsLights(roads, kind) && TrafficLightUtils.GetState(em, node) == JunctionLightState.On)
                wrote |= TrafficLightUtils.ResetToDefault(em, node);
            return wrote;
        }

        /// <summary>For a new type always: what is built there now can come from the type
        /// before.</summary>
        private static bool SetCrossing(EntityManager em, Entity node, Entity edge, bool crossing, bool isNew, bool leftHandTraffic)
        {
            var state = CrosswalkUtils.GetState(em, node, edge, leftHandTraffic);
            if (state == CrossingState.NotApplicable) return false;
            bool has = state == CrossingState.DefaultOn || state == CrossingState.Added;
            if (!isNew && has == crossing) return false;
            CrosswalkUtils.SetByType(em, node, edge, crossing, leftHandTraffic);
            return true;
        }

        private static bool SetUTurn(EntityManager em, Entity node, Entity edge, JunctionRuleFlags uTurn)
        {
            var flags = JunctionRuleUtils.Get(em, node, edge);
            if ((flags & JunctionRuleFlags.UTurn) == uTurn) return false;
            JunctionRuleUtils.Set(em, node, edge, (flags & ~JunctionRuleFlags.UTurn) | uTurn);
            return true;
        }

        /// <summary>Has the game build the node as a junction, also in the middle of one road, or
        /// leaves that to the game again. CompositionSelectSystem.GetNodeFlags takes the flags of the
        /// node over before it decides about traffic lights, so there can be some.</summary>
        private static bool SetJunction(EntityManager em, Entity node, bool on)
        {
            const CompositionFlags.General kJunction = CompositionFlags.General.Intersection;
            bool hadUpgrade = em.TryGetComponent(node, out Upgraded upgraded);
            if (((upgraded.m_Flags.m_General & kJunction) != 0) == on) return false;
            if (on) upgraded.m_Flags.m_General |= kJunction;
            else upgraded.m_Flags.m_General &= ~kJunction;
            if (hadUpgrade) em.SetComponentData(node, upgraded);
            else em.AddComponentData(node, upgraded);
            if (em.HasBuffer<ConnectedEdge>(node)) TrafficLightUtils.MarkJunctionUpdated(em, node);
            return true;
        }

        /// <summary>True: always, false: never, null: as the game and the player have it.</summary>
        private static bool? CrossingOf(JunctionTypeKind kind)
        {
            switch (kind)
            {
                case JunctionTypeKind.Crossing:
                    return true;
                case JunctionTypeKind.Middle:
                case JunctionTypeKind.Bend:
                case JunctionTypeKind.Stretch:
                case JunctionTypeKind.UTurn:
                    return false;
                default:
                    return null;
            }
        }

        private static JunctionRuleFlags UTurnOf(JunctionTypeKind kind)
        {
            switch (kind)
            {
                case JunctionTypeKind.UTurn:
                    return JunctionRuleFlags.AllowUTurn;
                case JunctionTypeKind.Middle:
                case JunctionTypeKind.Bend:
                case JunctionTypeKind.Stretch:
                case JunctionTypeKind.Crossing:
                    return JunctionRuleFlags.BanUTurn;
                default:
                    return JunctionRuleFlags.None;
            }
        }

        private static bool BarsLights(in Roads roads, JunctionTypeKind kind)
            => kind == JunctionTypeKind.Bend || kind == JunctionTypeKind.Stretch || (kind == JunctionTypeKind.Middle && roads.inLine);

        private static JunctionTypeRights RightsOf(in Roads roads, JunctionTypeKind kind)
        {
            bool free = kind == JunctionTypeKind.Bend || kind == JunctionTypeKind.Stretch || kind == JunctionTypeKind.Custom;
            bool end = kind == JunctionTypeKind.End;
            return new JunctionTypeRights
            {
                offset = free,
                rotation = free || end,
                shape = free || end || kind == JunctionTypeKind.Middle,
                level = kind != JunctionTypeKind.Middle || !roads.inLine,
            };
        }

        private static bool IsAllowed(in Roads roads, JunctionTypeKind kind)
        {
            if (roads.count == 1) return kind == JunctionTypeKind.End;
            if (roads.count > 2) return kind == JunctionTypeKind.Middle || kind == JunctionTypeKind.Custom;
            switch (kind)
            {
                case JunctionTypeKind.Middle:
                case JunctionTypeKind.Bend:
                case JunctionTypeKind.Custom:
                    return true;
                case JunctionTypeKind.Stretch:
                    return roads.isRoad && roads.straight && GameKind(roads) != JunctionTypeKind.Middle;
                case JunctionTypeKind.Crossing:
                    return roads.pavements && roads.sameWidth && roads.straight;
                case JunctionTypeKind.UTurn:
                    return roads.isRoad && roads.bothWays;
                default:
                    return false;
            }
        }

        /// <summary>The type the game makes a junction by itself.</summary>
        private static JunctionTypeKind GameKind(in Roads roads)
        {
            if (roads.count == 1) return JunctionTypeKind.End;
            if (roads.count > 2 || !roads.oneRoad) return JunctionTypeKind.Custom;
            return roads.straight && !roads.lanesDiffer ? JunctionTypeKind.Middle : JunctionTypeKind.Bend;
        }

        private static JunctionTypeKind KindOf(EntityManager em, Entity node, in Roads roads)
        {
            if (em.TryGetComponent(node, out JunctionType type)) return type.kind;
            var kind = GameKind(roads);
            var rights = RightsOf(roads, kind);
            if (kind == JunctionTypeKind.End) return kind;
            var ends = EndsOf(em, node);
            for (int i = 0; i < ends.Count; i++)
            {
                if (JunctionShapeUtils.HasOther(em, node, ends[i], rights)) return JunctionTypeKind.Custom;
            }
            return kind;
        }

        private static bool TryDescribe(EntityManager em, Entity node, out Roads roads)
        {
            roads = default;
            if (JunctionShapeUtils.GetRefusal(em, node) != JunctionShapeRefusal.None) return false;
            var ends = EndsOf(em, node);
            roads.count = ends.Count;
            if (ends.Count == 2) Describe(em, node, ends[0], ends[1], ref roads);
            return ends.Count > 0;
        }

        private static void Describe(EntityManager em, Entity node, Entity one, Entity other, ref Roads roads)
        {
            float dot = math.dot(DirectionOf(em, node, one), DirectionOf(em, node, other));
            roads.straight = dot < -kStraight;
            roads.inLine = math.abs(dot) > kStraight;

            var first = CompositionOf(em, one);
            var second = CompositionOf(em, other);
            roads.sameWidth = math.abs(first.m_Width - second.m_Width) < kSameWidth;
            bool wider = second.m_Width > first.m_Width;
            roads.isRoad = em.HasComponent<Road>(wider ? other : one);
            roads.bothWays = HasLanesBothWays(wider ? second : first);
            roads.pavements = math.max(CountPavements(em, one), CountPavements(em, other)) >= kBothPavements;

            bool sameType = em.GetComponentData<PrefabRef>(one).m_Prefab == em.GetComponentData<PrefabRef>(other).m_Prefab;
            bool against = (em.GetComponentData<Edge>(one).m_Start == node) == (em.GetComponentData<Edge>(other).m_Start == node);
            roads.oneRoad = sameType && !(against && (RouteUtils.IsOneWay(em, one) || RouteUtils.IsOneWay(em, other)));
            roads.lanesDiffer = against && (first.m_State & CompositionState.Asymmetric) != 0;
        }

        /// <summary>The way a road leaves the junction, without the player's values.</summary>
        internal static float2 DirectionOf(EntityManager em, Entity node, Entity edge)
            => JunctionHeights.Read(JunctionShapeUtils.Read(em, edge).road, em.GetComponentData<Edge>(edge).m_Start == node, default).direction;

        private static NetCompositionData CompositionOf(EntityManager em, Entity edge)
            => em.TryGetComponent(edge, out Composition composition) && em.TryGetComponent(composition.m_Edge, out NetCompositionData data) ? data : default;

        private static bool HasLanesBothWays(in NetCompositionData composition)
        {
            const CompositionState kBothWays = CompositionState.HasForwardRoadLanes | CompositionState.HasBackwardRoadLanes;
            return (composition.m_State & kBothWays) == kBothWays;
        }

        private static int CountPavements(EntityManager em, Entity edge)
        {
            if (!em.TryGetComponent(edge, out Composition composition)
                || !em.TryGetBuffer(composition.m_Edge, true, out DynamicBuffer<NetCompositionLane> lanes)) return 0;
            int count = 0;
            for (int i = 0; i < lanes.Length; i++)
            {
                if ((lanes[i].m_Flags & Game.Prefabs.LaneFlags.Pedestrian) != 0) count++;
            }
            return count;
        }

        /// <summary>The roads that end at the junction. A list of its own: the callers change the
        /// roads, which invalidates the buffer.</summary>
        private static List<Entity> EndsOf(EntityManager em, Entity node)
        {
            var ends = new List<Entity>();
            if (!em.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return ends;
            for (int i = 0; i < edges.Length; i++)
            {
                if (JunctionShapeUtils.IsRoadEnd(em, edges[i].m_Edge, node, out _)) ends.Add(edges[i].m_Edge);
            }
            return ends;
        }
    }
}
