using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Reading and writing which tracks are held at their signal
    /// (<see cref="TrainSignalHold"/>). Main thread only.</summary>
    public static class TrainSignalUtils
    {
        /// <summary>Goes up with every change made here; TrainSignalSystem compares it.</summary>
        public static int Version { get; private set; }

        /// <summary>False for a hold whose track has changed since: its lane can be another
        /// now.</summary>
        public static bool IsHeld(EntityManager em, Entity node, Entity edge, byte lane)
        {
            if (!em.HasBuffer<TrainSignalHold>(node)) return false;
            var holds = em.GetBuffer<TrainSignalHold>(node, isReadOnly: true);
            for (int i = 0; i < holds.Length; i++)
                if (holds[i].edge == edge && holds[i].lane == lane && holds[i].signature == LaneConnectorUtils.Signature(em, edge, ConnectorKinds.Track)) return true;
            return false;
        }

        /// <summary>Holds the trains of a track that leads to the junction, or gives its signal back
        /// to the traffic.</summary>
        public static void SetHeld(EntityManager em, Entity node, Entity edge, byte lane, bool held)
        {
            if (IsHeld(em, node, edge, lane) == held) return;
            if (held)
            {
                uint signature = LaneConnectorUtils.Signature(em, edge, ConnectorKinds.Track);
                if (!em.HasBuffer<TrainSignalHold>(node)) em.AddBuffer<TrainSignalHold>(node);
                em.GetBuffer<TrainSignalHold>(node).Add(new TrainSignalHold { edge = edge, lane = lane, signature = signature });
            }
            else
            {
                var holds = em.GetBuffer<TrainSignalHold>(node);
                for (int i = holds.Length - 1; i >= 0; i--)
                    if (holds[i].edge == edge && holds[i].lane == lane) holds.RemoveAt(i);
                if (holds.Length == 0) em.RemoveComponent<TrainSignalHold>(node);
            }
            Version++;
        }

        /// <summary>Gives every signal of the junction back to the traffic. Returns how many were
        /// held.</summary>
        public static int Reset(EntityManager em, Entity node)
        {
            if (!em.HasBuffer<TrainSignalHold>(node)) return 0;
            int count = em.GetBuffer<TrainSignalHold>(node, isReadOnly: true).Length;
            em.RemoveComponent<TrainSignalHold>(node);
            Version++;
            return count;
        }
    }
}
