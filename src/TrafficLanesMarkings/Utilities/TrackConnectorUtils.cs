using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Which tracks the game can lead into which at a junction: what the Lane Connectors tool
    /// offers for trams, trains and metros. The rules are those of the game's own track pass
    /// (LaneSystem.ProcessTrackConnectPositions, SortTargets and CreateNodeTrackLanes), worked out
    /// from the tracks as they lie: it has no other notion of a gauge than the kind of track, and
    /// lets no bend be tighter than the track allows (TrackLaneData.m_MaxCurviness).
    /// CustomLaneSystem.Tracks.cs only leaves out what the player did not choose, so what is not
    /// offered here cannot be built there. Main thread only.
    /// </summary>
    public static class TrackConnectorUtils
    {
        /// <summary>The kinds of track, which never connect to each other.</summary>
        public static readonly TrackTypes[] Types = { TrackTypes.Train, TrackTypes.Tram, TrackTypes.Subway };

        /// <summary>The track in a lane, None when it has none or its track does not connect at
        /// that end. <paramref name="laneEnd"/>: the lane's end, not its start.</summary>
        public static TrackTypes TracksAt(EntityManager em, Entity lane, Entity prefab, bool laneEnd)
        {
            if (!em.HasComponent<TrackLane>(lane) || !em.HasComponent<TrackLaneData>(prefab) || !em.HasComponent<NetLaneData>(prefab)) return TrackTypes.None;
            if ((em.GetComponentData<NetLaneData>(prefab).m_Flags & (laneEnd ? LaneFlags.DisconnectedEnd : LaneFlags.DisconnectedStart)) != 0) return TrackTypes.None;
            return em.GetComponentData<TrackLaneData>(prefab).m_TrackTypes;
        }

        private static readonly List<int> s_Targets = new List<int>();
        private static readonly List<int> s_Back = new List<int>();
        private static readonly List<(float order, int end)> s_Sorted = new List<(float order, int end)>();

        /// <summary>Whether the game can lead the track <paramref name="source"/> into the track
        /// <paramref name="target"/>.</summary>
        public static bool CanLead(EntityManager em, List<LaneEnd> ends, in LaneEnd source, in LaneEnd target)
        {
            int from = IndexOf(ends, source.lane, true), to = IndexOf(ends, target.lane, false);
            if (from < 0 || to < 0) return false;
            CollectTargets(em, ends, from, s_Targets);
            return s_Targets.Contains(to);
        }

        /// <summary>Fills <paramref name="targets"/> with the outgoing tracks the game can lead
        /// the incoming track at index <paramref name="source"/> to, as indices into
        /// <paramref name="ends"/>.</summary>
        public static void CollectTargets(EntityManager em, List<LaneEnd> ends, int source, List<int> targets)
        {
            CollectInReach(em, ends, source, targets);
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                int target = targets[i];
                if (CanLay(em, ends[source], ends[target]) && (!ends[source].twoway || !ends[target].twoway || LeadsBack(em, ends, source, target))) continue;
                targets.RemoveAt(i);
            }
        }

        // Between two tracks that are driven both ways the game lays one lane, starting at the one
        // or the other (LaneSystem.CreateNodeLane), so both have to reach each other.
        private static bool LeadsBack(EntityManager em, List<LaneEnd> ends, int source, int target)
        {
            int from = IndexOf(ends, ends[target].lane, true);
            if (from < 0) return false;
            CollectInReach(em, ends, from, s_Back);
            return s_Back.Contains(IndexOf(ends, ends[source].lane, false));
        }

        public static int IndexOf(List<LaneEnd> ends, Entity lane, bool isSource)
        {
            for (int i = 0; i < ends.Count; i++)
                if (ends[i].lane == lane && ends[i].isSource == isSource) return i;
            return -1;
        }

        // The game takes the tracks of a kind that come in on one road or track together. The
        // roads or tracks they can go on to are those whose tracks, taken together too, lie on a
        // bend they can take, and everything between the first and the last of these from left to
        // right.
        private static void CollectInReach(EntityManager em, List<LaneEnd> ends, int source, List<int> targets)
        {
            targets.Clear();
            LaneEnd from = ends[source];
            var right = new float2(from.direction.z, -from.direction.x);
            float3 position = float3.zero, direction = float3.zero;
            float maxCurviness = float.MaxValue;
            int count = 0;
            int first = source;
            for (int i = 0; i < ends.Count; i++)
            {
                LaneEnd end = ends[i];
                if (!end.isSource || end.edge != from.edge || (end.trackTypes & from.trackTypes) == 0) continue;
                position += end.position;
                direction += Flat(end.direction);
                maxCurviness = math.min(maxCurviness, MaxCurviness(em, end));
                count++;
                if (math.dot(end.position.xz - ends[first].position.xz, right) < 0f) first = i;
            }
            if (count == 0) return;
            position /= count;
            direction = math.normalizesafe(direction);

            s_Sorted.Clear();
            for (int i = 0; i < ends.Count; i++)
                if (!ends[i].isSource && (ends[i].trackTypes & from.trackTypes) != 0) s_Sorted.Add((Order(ends[first], ends[i]), i));
            s_Sorted.Sort((a, b) => a.order.CompareTo(b.order));

            int start = s_Sorted.Count, length = 0;
            for (int i = 0; i < s_Sorted.Count;)
            {
                Entity edge = ends[s_Sorted[i].end].edge;
                float3 there = float3.zero, onward = float3.zero;
                int next = i;
                for (; next < s_Sorted.Count && ends[s_Sorted[next].end].edge == edge; next++)
                {
                    there += ends[s_Sorted[next].end].position;
                    onward += Flat(ends[s_Sorted[next].end].direction);
                }
                there /= next - i;
                if (edge != from.edge && Curviness(position, direction, there, math.normalizesafe(onward)) <= maxCurviness)
                {
                    start = math.min(start, i);
                    length = math.max(length, next - start);
                }
                i = next;
            }
            // A track does not lead back onto its own road or track.
            for (int i = start; i < start + length; i++)
                if (ends[s_Sorted[i].end].edge != from.edge) targets.Add(s_Sorted[i].end);
        }

        // LaneSystem.SortTargets: from left to right as the driver sees them, those behind last.
        private static float Order(in LaneEnd source, in LaneEnd target)
        {
            float2 ahead = Flat(source.direction).xz;
            var right = new float2(ahead.y, -ahead.x);
            float2 towards = math.normalizesafe(target.position.xz - source.position.xz + Flat(target.direction).xz);
            float side = math.dot(right, towards);
            if (math.dot(ahead, towards) > 0f) return side * 0.5f;
            return (side >= 0f ? 1f : -1f) - side * 0.5f;
        }

        // What the game leaves out track by track.
        private static bool CanLay(EntityManager em, in LaneEnd source, in LaneEnd target)
        {
            var node = NodeComposition(em, source);
            float3 between = target.position - source.position;
            float distance = math.length(between);
            // Where a track only goes on, there is no way across to the one beside it.
            if ((node.m_Flags.m_General & CompositionFlags.General.Intersection) == 0 && distance > 1f && math.dot(source.direction, target.direction) > 0.99f)
            {
                between /= distance;
                if (math.min(math.dot(source.direction, between), math.dot(between, target.direction)) < 0.01f) return false;
            }
            if ((node.m_State & CompositionState.BlockUTurn) != 0)
            {
                NetUtils.IsTurn(source.position.xz, Flat(source.direction).xz, target.position.xz, -Flat(target.direction).xz, out _, out _, out bool uturn);
                if (uturn) return false;
            }
            // Lanes that cars and trams share are connected for both at once, lane by lane
            // (LaneSystem.CanConnectTrack).
            if (source.roadTypes == RoadTypes.None || target.roadTypes == RoadTypes.None) return true;
            return Curviness(source.position, Flat(source.direction), target.position, Flat(target.direction))
                   <= math.min(MaxCurviness(em, source), MaxCurviness(em, target));
        }

        private static NetCompositionData NodeComposition(EntityManager em, in LaneEnd end)
        {
            if (!em.HasComponent<Composition>(end.edge)) return default;
            var composition = em.GetComponentData<Composition>(end.edge);
            Entity node = end.edgeEnd ? composition.m_EndNode : composition.m_StartNode;
            return em.HasComponent<NetCompositionData>(node) ? em.GetComponentData<NetCompositionData>(node) : default;
        }

        private static float MaxCurviness(EntityManager em, in LaneEnd end)
            => em.GetComponentData<TrackLaneData>(em.GetComponentData<PrefabRef>(end.lane).m_Prefab).m_MaxCurviness;

        private static float Curviness(float3 from, float3 direction, float3 to, float3 onward)
            => NetUtils.CalculateCurviness(direction, onward, math.max(1f, math.distance(from, to)));

        private static float3 Flat(float3 direction) => math.normalizesafe(new float3(direction.x, 0f, direction.z));
    }
}
