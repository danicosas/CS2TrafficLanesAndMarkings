using System;
using Colossal.Mathematics;
using Game.Net;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>One signal: the track it stands beside, just before the end of it that meets the
    /// junction, and where its post goes.</summary>
    public struct TrainSignalSite
    {
        public DirectedTrack approach;
        public Entity node;
        public Entity edge;
        /// <summary>The track's index in the composition of <see cref="edge"/>, the game's own name
        /// for it (see <see cref="Components.LaneConnector"/>).</summary>
        public byte lane;
        public float3 position;
        public quaternion rotation;
    }

    /// <summary>
    /// Every signal of the city, and for each the section of track it stands for. Made by
    /// <see cref="TrainSignalPlanJob"/> when tracks change (<see cref="TrainSignalSystem"/>, which
    /// owns it) and read by the job that works out what the signals show
    /// (<see cref="TrainSignalStateSystem"/>). The lists that end in "one per signal" run in the
    /// order of <see cref="m_Sites"/>.
    /// </summary>
    public struct TrainSignalPlan : IDisposable
    {
        public NativeList<TrainSignalSite> m_Sites;
        public NativeParallelHashMap<DirectedTrack, int> m_SiteOf;
        /// <summary>The tracks of every section, those that cross it included.</summary>
        public NativeList<Entity> m_SectionLanes;
        /// <summary>First and count in <see cref="m_SectionLanes"/>; one per signal.</summary>
        public NativeList<int2> m_Sections;
        /// <summary>The posts, Null where none could be put up; one per signal.</summary>
        public NativeList<Entity> m_Posts;
        /// <summary>The player holds the trains here; one per signal.</summary>
        public NativeList<bool> m_Held;
        /// <summary>The signal shows stop; one per signal.</summary>
        public NativeList<bool> m_Stop;

        public static TrainSignalPlan Create() => new TrainSignalPlan
        {
            m_Sites = new NativeList<TrainSignalSite>(64, Allocator.Persistent),
            m_SiteOf = new NativeParallelHashMap<DirectedTrack, int>(64, Allocator.Persistent),
            m_SectionLanes = new NativeList<Entity>(512, Allocator.Persistent),
            m_Sections = new NativeList<int2>(64, Allocator.Persistent),
            m_Posts = new NativeList<Entity>(64, Allocator.Persistent),
            m_Held = new NativeList<bool>(64, Allocator.Persistent),
            m_Stop = new NativeList<bool>(64, Allocator.Persistent),
        };

        public void Clear()
        {
            m_Sites.Clear();
            m_SiteOf.Clear();
            m_SectionLanes.Clear();
            m_Sections.Clear();
            m_Posts.Clear();
            m_Held.Clear();
            m_Stop.Clear();
        }

        public void Dispose()
        {
            m_Sites.Dispose();
            m_SiteOf.Dispose();
            m_SectionLanes.Dispose();
            m_Sections.Dispose();
            m_Posts.Dispose();
            m_Held.Dispose();
            m_Stop.Dispose();
        }
    }

    /// <summary>
    /// Finds where signals stand and what each stands for. The method is that of the mod Railway
    /// Signals: a signal on every track just before a junction where tracks branch, meet or cross,
    /// and before a station. Its section is every track a train can come to from there, up to the
    /// next signal, the far end of a platform, or <see cref="kSectionM"/>. Railway Signals ends a
    /// section at the last two by a signal of its own.
    /// </summary>
    [BurstCompile]
    public struct TrainSignalPlanJob : IJob
    {
        /// <summary>Metres of track one signal looks ahead at most: the distance from signal to
        /// signal on open track in Railway Signals.</summary>
        public const float kSectionM = 500f;
        // Metres from the junction back to the post, from the middle of the track to its side, and
        // from the middle of the track down to the ground, all as in Railway Signals.
        private const float kSetbackM = 3f;
        private const float kSideM = 2.2f;
        private const float kDropM = 0.2f;

        [ReadOnly] public NativeArray<Entity> m_Tracks;
        public RailNetwork m_Network;
        public bool m_LeftHandTraffic;
        public TrainSignalPlan m_Plan;

        private struct Reach
        {
            public DirectedTrack track;
            public float distance;
        }

        public void Execute()
        {
            m_Plan.Clear();
            var near = new NativeList<DirectedTrack>(8, Allocator.Temp);
            var far = new NativeList<DirectedTrack>(8, Allocator.Temp);
            for (int i = 0; i < m_Tracks.Length; i++)
            {
                if (!m_Network.IsOpenTrack(m_Tracks[i]) || !m_Network.IsRail(m_Tracks[i])) continue;
                for (int way = 0; way < 2; way++)
                {
                    var approach = new DirectedTrack(m_Tracks[i], way == 0);
                    if (m_Network.CanRun(approach) && (IsBeforeJunction(approach, ref near, ref far) || IsBeforeStation(approach, ref near, ref far)))
                        AddSite(approach);
                }
            }

            var open = new NativeList<Reach>(64, Allocator.Temp);
            var seen = new NativeParallelHashSet<DirectedTrack>(64, Allocator.Temp);
            for (int i = 0; i < m_Plan.m_Sites.Length; i++) AddSection(m_Plan.m_Sites[i].approach, ref near, ref open, ref seen);
            near.Dispose();
            far.Dispose();
            open.Dispose();
            seen.Dispose();
        }

        /// <summary>Whether tracks branch, meet or cross at the junction the track leads to: on the
        /// track through the junction, or where that runs into the track beyond it.</summary>
        private bool IsBeforeJunction(DirectedTrack approach, ref NativeList<DirectedTrack> next, ref NativeList<DirectedTrack> before)
        {
            if (!m_Network.m_ConnectedEdges.HasBuffer(m_Network.PlaceAhead(approach))) return false;
            DirectedTrack track = approach;
            for (int step = 0; step < 2; step++)
            {
                m_Network.Collect(track, true, ref next);
                if (next.Length != 1) return next.Length > 1;
                track = next[0];
                if (m_Network.HasPoints(track.lane)) return true;
                m_Network.Collect(track, false, ref before);
                if (before.Length > 1) return true;
                if (m_Network.IsOpenTrack(track.lane)) return false;
            }
            return false;
        }

        private bool IsBeforeStation(DirectedTrack approach, ref NativeList<DirectedTrack> next, ref NativeList<DirectedTrack> beyond)
        {
            if (m_Network.IsStation(approach.lane) || !m_Network.m_ConnectedEdges.HasBuffer(m_Network.PlaceAhead(approach))) return false;
            m_Network.Collect(approach, true, ref next);
            for (int i = 0; i < next.Length; i++)
            {
                if (m_Network.IsStation(next[i].lane)) return true;
                if (m_Network.IsOpenTrack(next[i].lane)) continue;
                m_Network.Collect(next[i], true, ref beyond);
                if (AnyStation(beyond)) return true;
            }
            return false;
        }

        private bool AnyStation(NativeList<DirectedTrack> tracks)
        {
            for (int i = 0; i < tracks.Length; i++)
                if (m_Network.IsStation(tracks[i].lane)) return true;
            return false;
        }

        private void AddSite(DirectedTrack approach)
        {
            if (!m_Plan.m_SiteOf.TryAdd(approach, m_Plan.m_Sites.Length)) return;
            Bezier4x3 curve = m_Network.m_CurveData[approach.lane].m_Bezier;
            float back = math.saturate(kSetbackM / math.max(1f, m_Network.Length(approach.lane)));
            float t = approach.forward ? 1f - back : back;
            // Level, so that the post is upright on a slope.
            float2 travel = math.normalizesafe(MathUtils.Tangent(curve, t).xz, new float2(0f, 1f));
            if (!approach.forward) travel = -travel;
            // On the side trains drive on, facing the driver.
            float2 side = new float2(travel.y, -travel.x) * (m_LeftHandTraffic ? -kSideM : kSideM);
            float3 position = MathUtils.Position(curve, t);
            position.xz += side;
            position.y -= kDropM;
            m_Plan.m_Sites.Add(new TrainSignalSite
            {
                approach = approach,
                node = m_Network.PlaceAhead(approach),
                edge = m_Network.m_OwnerData[approach.lane].m_Owner,
                lane = (byte)(m_Network.m_LaneData[approach.lane].m_MiddleNode.GetLaneIndex() & 0xFF),
                position = position,
                rotation = quaternion.LookRotationSafe(new float3(-travel.x, 0f, -travel.y), math.up()),
            });
        }

        private void AddSection(DirectedTrack approach, ref NativeList<DirectedTrack> next, ref NativeList<Reach> open, ref NativeParallelHashSet<DirectedTrack> seen)
        {
            int first = m_Plan.m_SectionLanes.Length;
            open.Clear();
            seen.Clear();
            m_Network.Collect(approach, true, ref next);
            for (int i = 0; i < next.Length; i++) open.Add(new Reach { track = next[i] });
            // Nearest first, or nearly so: a track that can be reached by two ways counts from the
            // one with fewer tracks.
            for (int at = 0; at < open.Length; at++)
            {
                DirectedTrack track = open[at].track;
                if (!seen.Add(track)) continue;
                m_Plan.m_SectionLanes.Add(track.lane);
                if (m_Network.m_LaneOverlaps.TryGetBuffer(track.lane, out DynamicBuffer<LaneOverlap> overlaps))
                {
                    for (int i = 0; i < overlaps.Length; i++)
                        if (m_Network.IsCrossing(overlaps[i])) m_Plan.m_SectionLanes.Add(overlaps[i].m_Other);
                }
                float distance = open[at].distance + m_Network.Length(track.lane);
                if (distance >= kSectionM || m_Plan.m_SiteOf.ContainsKey(track)) continue;
                m_Network.Collect(track, true, ref next);
                if (m_Network.IsStation(track.lane) && !AnyStation(next)) continue;
                for (int i = 0; i < next.Length; i++) open.Add(new Reach { track = next[i], distance = distance });
            }
            m_Plan.m_Sections.Add(new int2(first, m_Plan.m_SectionLanes.Length - first));
        }
    }
}
