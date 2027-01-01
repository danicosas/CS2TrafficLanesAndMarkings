using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>The pedestrian crossing where one road meets a junction.</summary>
    public enum CrossingState
    {
        /// <summary>Nothing to toggle here: not a road, or a dead end.</summary>
        NotApplicable,
        /// <summary>The game built a crossing and the player has not touched it.</summary>
        DefaultOn,
        /// <summary>The game built no crossing and the player has not touched it.</summary>
        DefaultOff,
        /// <summary>The player removed the crossing.</summary>
        Banned,
        /// <summary>The player added a crossing.</summary>
        Added,
    }

    /// <summary>One road arriving at a junction: the edge and which of its ends is here.</summary>
    public struct Approach
    {
        public Entity node;
        public Entity edge;
        public bool isStart;
        /// <summary>Where the approach's icon sits: on the road, just outside the junction.</summary>
        public float3 iconPosition;
        public CrossingState crossing;

        /// <summary>Stable id for the approach's world icon: unique per edge end.</summary>
        public int IconId => edge.Index * 2 + (isStart ? 0 : 1);
    }

    /// <summary>
    /// Reads and writes pedestrian crossings per approach through the game's own road-upgrade
    /// flags, so the mod stores nothing: <see cref="Upgraded"/> on the edge carries
    /// <c>CompositionFlags.Side.AddCrosswalk</c> / <c>RemoveCrosswalk</c> on the side that
    /// belongs to that end of the edge, and vanilla rebuilds the junction from them, dropping
    /// both the crossing lanes and the paint.
    ///
    /// Rules read from the 1.7.0f1 decompile (CompositionSelectSystem.GetNodeFlags):
    ///   - whether an approach has a crossing ends up as <c>General.Crosswalk</c> in the node
    ///     composition of that edge end;
    ///   - the flags for an end live in <c>m_Left</c> when that end's node composition is
    ///     inverted and in <c>m_Right</c> otherwise. Inverted means: the start-node end, unless
    ///     the road prefab swaps sides for the map's driving side
    ///     (GetHandednessFlags), in which case the end-node end;
    ///   - RemoveCrosswalk takes a crossing away, AddCrosswalk puts one where the game built
    ///     none, and the game deletes a flag that changes nothing. At a node joining just two
    ///     roads either road's flag decides for both;
    ///   - a dead end has no crossing and both flags are deleted there.
    /// </summary>
    public static class CrosswalkUtils
    {
        private const CompositionFlags.Side kCrosswalkFlags = CompositionFlags.Side.AddCrosswalk | CompositionFlags.Side.RemoveCrosswalk;
        // The icon sits this far outside the junction's ring, in metres, and never past the
        // middle of a short road.
        private const float kIconSetback = 5f;
        private const float kIconMaxCurveFraction = 0.45f;

        /// <summary>Takes what is set for the junction at one end of the road out of its upgrades:
        /// its crossing there and the turns forbidden with the game's road tools.</summary>
        public static CompositionFlags WithoutEnd(EntityManager em, Entity edge, bool isStart, bool leftHandTraffic, CompositionFlags upgrades)
        {
            const CompositionFlags.Side kOfEnd = kCrosswalkFlags
                | CompositionFlags.Side.ForbidLeftTurn | CompositionFlags.Side.ForbidRightTurn | CompositionFlags.Side.ForbidStraight;
            if (UsesLeftSide(em, edge, isStart, leftHandTraffic)) upgrades.m_Left &= ~kOfEnd;
            else upgrades.m_Right &= ~kOfEnd;
            return upgrades;
        }

        /// <summary>True when this end's flags live in <c>Upgraded.m_Flags.m_Left</c>.</summary>
        private static bool UsesLeftSide(EntityManager em, Entity edge, bool isStart, bool leftHandTraffic)
        {
            bool inverted = false;
            if (em.HasComponent<PrefabRef>(edge))
            {
                Entity prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab;
                if (em.HasComponent<NetGeometryData>(prefab))
                {
                    var flags = em.GetComponentData<NetGeometryData>(prefab).m_Flags;
                    bool prefabIsLeftHanded = (flags & Game.Net.GeometryFlags.IsLefthanded) != 0;
                    if (prefabIsLeftHanded != leftHandTraffic && (flags & Game.Net.GeometryFlags.InvertCompositionHandedness) != 0)
                        inverted = true;
                }
            }
            return isStart ? !inverted : inverted;
        }

        private static CompositionFlags.Side GetSide(Upgraded upgraded, bool left)
            => left ? upgraded.m_Flags.m_Left : upgraded.m_Flags.m_Right;

        private static void SetSide(ref Upgraded upgraded, bool left, CompositionFlags.Side value)
        {
            if (left) upgraded.m_Flags.m_Left = value;
            else upgraded.m_Flags.m_Right = value;
        }

        /// <summary>The crossing state of the end of <paramref name="edge"/> at
        /// <paramref name="node"/>.</summary>
        public static CrossingState GetState(EntityManager em, Entity node, Entity edge, bool leftHandTraffic)
        {
            if (!em.Exists(edge) || !em.HasComponent<Edge>(edge) || !em.HasComponent<Road>(edge)) return CrossingState.NotApplicable;
            if (em.HasComponent<Temp>(edge) || em.HasComponent<Deleted>(edge)) return CrossingState.NotApplicable;
            var ends = em.GetComponentData<Edge>(edge);
            bool isStart = ends.m_Start == node;
            if (!isStart && ends.m_End != node) return CrossingState.NotApplicable;
            if (!em.HasComponent<Composition>(edge)) return CrossingState.NotApplicable;

            var composition = em.GetComponentData<Composition>(edge);
            Entity nodeComposition = isStart ? composition.m_StartNode : composition.m_EndNode;
            if (nodeComposition == Entity.Null || !em.HasComponent<NetCompositionData>(nodeComposition)) return CrossingState.NotApplicable;
            var general = em.GetComponentData<NetCompositionData>(nodeComposition).m_Flags.m_General;
            if ((general & CompositionFlags.General.DeadEnd) != 0) return CrossingState.NotApplicable;

            bool hasCrossing = (general & CompositionFlags.General.Crosswalk) != 0;
            CompositionFlags.Side side = 0;
            if (em.HasComponent<Upgraded>(edge))
                side = GetSide(em.GetComponentData<Upgraded>(edge), UsesLeftSide(em, edge, isStart, leftHandTraffic));

            // A flag that is still there after the game's clean-up is one that took effect.
            if (hasCrossing)
                return (side & CompositionFlags.Side.AddCrosswalk) != 0 ? CrossingState.Added : CrossingState.DefaultOn;
            return (side & CompositionFlags.Side.RemoveCrosswalk) != 0 ? CrossingState.Banned : CrossingState.DefaultOff;
        }

        /// <summary>Flips the crossing on one approach: a player's change is taken back, an
        /// untouched approach gets the opposite of what the game built. Returns whether it
        /// wrote anything: not where the node type decides (JunctionTypeUtils).</summary>
        public static bool Toggle(EntityManager em, Entity node, Entity edge, bool leftHandTraffic)
        {
            var state = GetState(em, node, edge, leftHandTraffic);
            if (state == CrossingState.NotApplicable || JunctionTypeUtils.DecidesCrossing(em, node, out _)) return false;

            switch (state)
            {
                case CrossingState.DefaultOn: Write(em, node, edge, CompositionFlags.Side.RemoveCrosswalk, leftHandTraffic); break;
                case CrossingState.DefaultOff: Write(em, node, edge, CompositionFlags.Side.AddCrosswalk, leftHandTraffic); break;
                // Banned and Added: clearing both flags restores what the game built.
                default: Write(em, node, edge, 0, leftHandTraffic); break;
            }
            return true;
        }

        /// <summary>Has a crossing on one approach, or none, whatever is there now: for callers
        /// that restore crossings (import). The game deletes a flag that only repeats what it
        /// builds anyway (CompositionSelectSystem). False where there can be no crossing, or where
        /// the node type decides otherwise (JunctionTypeUtils).</summary>
        public static bool Set(EntityManager em, Entity node, Entity edge, bool crossing, bool leftHandTraffic)
        {
            if (GetState(em, node, edge, leftHandTraffic) == CrossingState.NotApplicable) return false;
            if (JunctionTypeUtils.DecidesCrossing(em, node, out bool decided)) return decided == crossing;
            SetByType(em, node, edge, crossing, leftHandTraffic);
            return true;
        }

        /// <summary>The same for the node type itself (JunctionTypeUtils), which asks for the state
        /// first.</summary>
        internal static void SetByType(EntityManager em, Entity node, Entity edge, bool crossing, bool leftHandTraffic)
            => Write(em, node, edge, crossing ? CompositionFlags.Side.AddCrosswalk : CompositionFlags.Side.RemoveCrosswalk, leftHandTraffic);

        private static void Write(EntityManager em, Entity node, Entity edge, CompositionFlags.Side crossing, bool leftHandTraffic)
        {
            bool isStart = em.GetComponentData<Edge>(edge).m_Start == node;
            bool left = UsesLeftSide(em, edge, isStart, leftHandTraffic);
            bool hadUpgrade = em.HasComponent<Upgraded>(edge);
            Upgraded upgraded = hadUpgrade ? em.GetComponentData<Upgraded>(edge) : default;
            SetSide(ref upgraded, left, (GetSide(upgraded, left) & ~kCrosswalkFlags) | crossing);

            if (hadUpgrade) em.SetComponentData(edge, upgraded);
            else em.AddComponentData(edge, upgraded);
            TrafficLightUtils.MarkJunctionUpdated(em, node);
        }

        /// <summary>Takes back every crossing change at the junction, except those of its node type
        /// (JunctionTypeUtils). Returns how many approaches were changed.</summary>
        public static int Reset(EntityManager em, Entity node, bool leftHandTraffic)
        {
            if (!em.Exists(node) || !em.HasBuffer<ConnectedEdge>(node) || JunctionTypeUtils.DecidesCrossing(em, node, out _)) return 0;
            // Collected first: the writes below would invalidate the buffer handle.
            var edges = new List<Entity>();
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++) edges.Add(connected[i].m_Edge);

            int changed = 0;
            for (int i = 0; i < edges.Count; i++)
            {
                if (Clear(em, node, edges[i], leftHandTraffic)) changed++;
            }
            if (changed > 0) TrafficLightUtils.MarkJunctionUpdated(em, node);
            return changed;
        }

        /// <summary>Takes back the crossing change of one approach, whoever made it, without a
        /// rebuild. False when there was none.</summary>
        internal static bool Clear(EntityManager em, Entity node, Entity edge, bool leftHandTraffic)
        {
            if (!em.HasComponent<Edge>(edge) || !em.HasComponent<Upgraded>(edge)) return false;
            var ends = em.GetComponentData<Edge>(edge);
            bool isStart = ends.m_Start == node;
            if (!isStart && ends.m_End != node) return false;

            bool left = UsesLeftSide(em, edge, isStart, leftHandTraffic);
            var upgraded = em.GetComponentData<Upgraded>(edge);
            var side = GetSide(upgraded, left);
            if ((side & kCrosswalkFlags) == 0) return false;
            SetSide(ref upgraded, left, side & ~kCrosswalkFlags);
            em.SetComponentData(edge, upgraded);
            return true;
        }

        /// <summary>Adds every approach of the junction that has a crossing state. Returns
        /// false when there is none, which is how the tool tells that a node is not worth
        /// selecting.</summary>
        public static bool CollectApproaches(EntityManager em, Entity node, bool leftHandTraffic, List<Approach> approaches)
        {
            if (node == Entity.Null || !em.Exists(node) || !em.HasComponent<Node>(node) || !em.HasBuffer<ConnectedEdge>(node)) return false;
            int before = approaches.Count;
            float setback = JunctionUtils.RingDiameter(em, node) * 0.5f + kIconSetback;
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                var state = GetState(em, node, edge, leftHandTraffic);
                if (state == CrossingState.NotApplicable) continue;
                bool isStart = em.GetComponentData<Edge>(edge).m_Start == node;
                approaches.Add(new Approach
                {
                    node = node,
                    edge = edge,
                    isStart = isStart,
                    iconPosition = IconPosition(em, edge, isStart, setback),
                    crossing = state,
                });
            }
            return approaches.Count > before;
        }

        /// <summary>Adds the approaches of one edge that carry a player's crossing change.
        /// Used for the overlays that show only what was changed.</summary>
        public static void CollectOverrides(EntityManager em, Entity edge, bool leftHandTraffic, List<Approach> approaches)
        {
            if (!em.HasComponent<Edge>(edge) || !em.HasComponent<Upgraded>(edge)) return;
            var flags = em.GetComponentData<Upgraded>(edge).m_Flags;
            if (((flags.m_Left | flags.m_Right) & kCrosswalkFlags) == 0) return;

            var ends = em.GetComponentData<Edge>(edge);
            for (int end = 0; end < 2; end++)
            {
                bool isStart = end == 0;
                Entity node = isStart ? ends.m_Start : ends.m_End;
                var state = GetState(em, node, edge, leftHandTraffic);
                if (state != CrossingState.Banned && state != CrossingState.Added) continue;
                float setback = JunctionUtils.RingDiameter(em, node) * 0.5f + kIconSetback;
                approaches.Add(new Approach
                {
                    node = node,
                    edge = edge,
                    isStart = isStart,
                    iconPosition = IconPosition(em, edge, isStart, setback),
                    crossing = state,
                });
            }
        }

        private static float3 IconPosition(EntityManager em, Entity edge, bool isStart, float setback)
        {
            var curve = em.GetComponentData<Curve>(edge);
            float fraction = curve.m_Length > 0.01f
                ? math.min(setback / curve.m_Length, kIconMaxCurveFraction)
                : kIconMaxCurveFraction;
            return MathUtils.Position(curve.m_Bezier, isStart ? fraction : 1f - fraction);
        }
    }
}
