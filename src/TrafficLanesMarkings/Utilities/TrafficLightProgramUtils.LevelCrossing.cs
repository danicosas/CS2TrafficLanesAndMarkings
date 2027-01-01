using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Signals;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;
using TrackLane = Game.Net.TrackLane;

namespace TrafficLanesMarkings.Utilities
{
    // Junctions a train or metro track runs through. Trains always go first there and are not
    // part of a program (Systems.Signals.TrainCrossing); a track is listed after the roads, and
    // only for the footpath over it.
    public static partial class TrafficLightProgramUtils
    {
        /// <summary>Whether the game forces signals on the junction because a road meets a train
        /// or metro track, or water.</summary>
        public static bool IsLevelCrossing(EntityManager em, Entity node)
            => em.HasComponent<Game.Net.TrafficLights>(node)
               && (em.GetComponentData<Game.Net.TrafficLights>(node).m_Flags & TrafficLightFlags.LevelCrossing) != 0;

        /// <summary>Whether a waterway meets the junction: the other reason for a level crossing
        /// (CompositionSelectSystem.GetNodeFlags). Its signals are for boats.</summary>
        private static bool MeetsWater(EntityManager em, Entity node)
        {
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!em.HasComponent<PrefabRef>(edge)) continue;
                Entity prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab;
                if (em.HasComponent<NetGeometryData>(prefab) && (em.GetComponentData<NetGeometryData>(prefab).m_MergeLayers & Layer.Waterway) != 0) return true;
            }
            return false;
        }

        private static bool IsTrainLane(EntityManager em, Entity lane)
        {
            if (!em.HasComponent<TrackLane>(lane) || em.HasComponent<CarLane>(lane) || !em.HasComponent<PrefabRef>(lane)) return false;
            Entity prefab = em.GetComponentData<PrefabRef>(lane).m_Prefab;
            return em.HasComponent<TrackLaneData>(prefab) && TrainCrossing.IsTrain(em.GetComponentData<TrackLaneData>(prefab).m_TrackTypes);
        }

        /// <summary>The train and metro tracks through the junction, numbered as in
        /// <paramref name="approaches"/>, as TrafficLightProgramSystem collects them. Empty when
        /// it is no level crossing.</summary>
        private static TrainTracks TracksAt(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            var tracks = new TrainTracks();
            if (!IsLevelCrossing(em, node)) return tracks;
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<LaneSignal>(lane) || !em.HasComponent<Lane>(lane)) continue;
                var path = em.GetComponentData<Lane>(lane);
                int from = IndexOf(approaches, path.m_StartNode.GetOwnerIndex());
                int to = IndexOf(approaches, path.m_EndNode.GetOwnerIndex());
                if (IsTrainLane(em, lane)) tracks.AddTrainLane(em.GetComponentData<LaneSignal>(lane).m_GroupMask, from, to);
                else if (em.HasComponent<CarLane>(lane)) tracks.AddRoadLane(from, to);
            }
            return tracks;
        }

        /// <summary>Marks the approaches that are train or metro tracks and sorts the list: the
        /// roads clockwise from north, then the tracks. So a program is copied and turned from
        /// road to road whatever way a track lies between them.</summary>
        private static void SortApproaches(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            int rails = TracksAt(em, node, approaches).Rails;
            for (int i = 0; i < approaches.Count && rails != 0; i++)
            {
                var approach = approaches[i];
                approach.rail = (rails & (1 << i)) != 0;
                approaches[i] = approach;
            }
            approaches.Sort((a, b) => a.rail != b.rail ? (a.rail ? 1 : -1) : a.angle.CompareTo(b.angle));
        }

        /// <summary>How many of the approaches are train or metro tracks.</summary>
        public static int RailCount(List<SignalApproach> approaches)
        {
            int count = 0;
            for (int i = 0; i < approaches.Count; i++)
            {
                if (approaches[i].rail) count++;
            }
            return count;
        }

        /// <summary>The game's signal group, as a bit, that has the green at a level crossing when
        /// no train comes, while a train keeps every road at red; otherwise 0. The first one of
        /// the roads: nearly always they are all in one.</summary>
        private static int GroupAfterTrain(EntityManager em, Entity node)
        {
            if (!IsLevelCrossing(em, node)) return 0;
            int first = 0;
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<LaneSignal>(lane) || !em.HasComponent<CarLane>(lane)) continue;
                var signal = em.GetComponentData<LaneSignal>(lane);
                if (signal.m_Signal == LaneSignalType.Go) return 0;
                int group = signal.m_GroupMask & -signal.m_GroupMask;
                if (group != 0) first = first == 0 ? group : math.min(first, group);
            }
            return first;
        }

        /// <summary>After a level crossing got or lost a program: its pedestrian crossings have
        /// lights only with one (CustomLaneSystem.LevelCrossing.cs), and the game works its
        /// signals out again, which it would otherwise not do before the next train.</summary>
        public static void RebuildLevelCrossing(EntityManager em, Entity node)
        {
            if (IsLevelCrossing(em, node) && em.HasBuffer<ConnectedEdge>(node)) TrafficLightUtils.MarkJunctionUpdated(em, node);
        }
    }
}
