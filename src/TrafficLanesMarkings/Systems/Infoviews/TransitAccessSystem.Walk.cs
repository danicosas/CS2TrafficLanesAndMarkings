using System;
using Colossal.Collections;
using Game.Pathfind;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    // The distances: outward from all stops at once, nearest first, along the copied lanes.
    public partial class TransitAccessSystem
    {
        /// <summary>A place on a lane: one of its ends, where another lane joins it, a stop, an
        /// entrance.</summary>
        private struct Place : IComparable<Place>
        {
            public int lane;
            public float position;
            public int node;

            public int CompareTo(Place other) => lane != other.lane ? lane.CompareTo(other.lane) : position.CompareTo(other.position);
        }

        private struct Link
        {
            public int to;
            public float lengthM;
            public bool restricted;
        }

        private struct Step : ILessThan<Step>
        {
            public float distanceM;
            /// <summary>The node times <see cref="WalkJob.kPhases"/>, plus the phase.</summary>
            public int state;

            public bool LessThan(Step other) => distanceM < other.distanceM;
        }

        private struct Entrance
        {
            public Entity building;
            public int node;
            public float offsetM;
        }

        [BurstCompile]
        private struct WalkJob : IJob
        {
            // A walk may use the closed-off paths of the building it starts at and of the one it ends
            // at, but takes no short cut across a third one. So each node is reached in one of three
            // phases: still on the grounds of the station, on the way, and on the grounds of the
            // building, from where the walk does not go on.
            public const int kPhases = 3;
            private const int kStarting = 0;
            private const int kUnderWay = 1;
            private const int kArrived = 2;

            [ReadOnly] public NativeList<WalkLane> m_Lanes;
            public NativeQueue<WalkPoint> m_Stops;
            public NativeQueue<WalkPoint> m_Entrances;
            /// <summary>The longest walk of each row but the last.</summary>
            public FixedList64Bytes<float> m_LimitsM;
            public NativeHashMap<Entity, InfoviewColor> m_Colors;

            public void Execute()
            {
                m_Colors.Clear();
                byte last = (byte)m_LimitsM.Length;

                var laneOf = new NativeHashMap<Entity, int>(m_Lanes.Length + 1, Allocator.Persistent);
                var places = new NativeList<Place>(m_Lanes.Length * 3 + 1, Allocator.Persistent);
                int nodes = PlaceLanes(laneOf, places);

                var starts = new NativeList<Step>(256, Allocator.Persistent);
                while (m_Stops.TryDequeue(out WalkPoint stop))
                {
                    if (!laneOf.TryGetValue(stop.lane, out int lane)) continue;
                    places.Add(new Place { lane = lane, position = math.saturate(stop.curvePosition), node = nodes });
                    starts.Add(new Step { distanceM = stop.offsetM, state = nodes * kPhases + kStarting });
                    nodes++;
                }

                var entrances = new NativeList<Entrance>(1024, Allocator.Persistent);
                while (m_Entrances.TryDequeue(out WalkPoint entrance))
                {
                    m_Colors.TryAdd(entrance.building, new InfoviewColor { row = last });
                    if (!laneOf.TryGetValue(entrance.lane, out int lane)) continue;
                    places.Add(new Place { lane = lane, position = math.saturate(entrance.curvePosition), node = nodes });
                    entrances.Add(new Entrance { building = entrance.building, node = nodes, offsetM = entrance.offsetM });
                    nodes++;
                }
                laneOf.Dispose();

                if (starts.Length != 0 && entrances.Length != 0)
                {
                    places.Sort();
                    NativeArray<float> distances = Walk(places, starts, nodes, m_LimitsM[m_LimitsM.Length - 1]);
                    for (int i = 0; i < entrances.Length; i++) SetRow(entrances[i], distances);
                    distances.Dispose();
                }
                entrances.Dispose();
                starts.Dispose();
                places.Dispose();
            }

            /// <summary>Puts the ends of the lanes, and where lanes join others between their ends, on
            /// the lanes they are on. Gives the number of nodes. Two lanes meet where their path nodes
            /// are equal; a lane that joins another in the middle ends in that one's middle node, with
            /// the place on it as the node's curve position.</summary>
            private int PlaceLanes(NativeHashMap<Entity, int> laneOf, NativeList<Place> places)
            {
                var nodeOf = new NativeHashMap<PathNode, int>(m_Lanes.Length * 2 + 1, Allocator.Persistent);
                var joinedAt = new NativeHashMap<PathNode, int>(m_Lanes.Length + 1, Allocator.Persistent);
                for (int i = 0; i < m_Lanes.Length; i++)
                {
                    laneOf.TryAdd(m_Lanes[i].lane, i);
                    if (m_Lanes[i].joinable) joinedAt.TryAdd(m_Lanes[i].middle.StripCurvePos(), i);
                }
                for (int i = 0; i < m_Lanes.Length; i++)
                {
                    PlaceEnd(i, 0f, m_Lanes[i].start, nodeOf, joinedAt, places);
                    PlaceEnd(i, 1f, m_Lanes[i].end, nodeOf, joinedAt, places);
                }
                int count = nodeOf.Count;
                nodeOf.Dispose();
                joinedAt.Dispose();
                return count;
            }

            private static void PlaceEnd(int lane, float position, PathNode end, NativeHashMap<PathNode, int> nodeOf,
                NativeHashMap<PathNode, int> joinedAt, NativeList<Place> places)
            {
                if (!nodeOf.TryGetValue(end, out int node))
                {
                    node = nodeOf.Count;
                    nodeOf.Add(end, node);
                }
                places.Add(new Place { lane = lane, position = position, node = node });
                if (joinedAt.TryGetValue(end.StripCurvePos(), out int joined) && joined != lane)
                    places.Add(new Place { lane = joined, position = end.GetCurvePos(), node = node });
            }

            /// <summary>The distance to every node in every phase, float.MaxValue beyond the farthest
            /// row.</summary>
            private NativeArray<float> Walk(NativeList<Place> places, NativeList<Step> starts, int nodes, float farthestM)
            {
                // The links of node n: from first[n] up to first[n + 1].
                var first = new NativeArray<int>(nodes + 2, Allocator.Persistent);
                for (int i = 1; i < places.Length; i++)
                {
                    if (places[i].lane != places[i - 1].lane) continue;
                    first[places[i - 1].node + 2]++;
                    first[places[i].node + 2]++;
                }
                for (int i = 1; i < first.Length; i++) first[i] += first[i - 1];
                var links = new NativeArray<Link>(first[first.Length - 1], Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                // first[n + 1] moves from the start of the links of n to their end while they are filled in.
                for (int i = 1; i < places.Length; i++)
                {
                    Place a = places[i - 1], b = places[i];
                    if (a.lane != b.lane) continue;
                    WalkLane lane = m_Lanes[a.lane];
                    var link = new Link { to = b.node, lengthM = lane.lengthM * (b.position - a.position), restricted = lane.restricted };
                    links[first[a.node + 1]++] = link;
                    link.to = a.node;
                    links[first[b.node + 1]++] = link;
                }

                var distances = new NativeArray<float>(nodes * kPhases, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < distances.Length; i++) distances[i] = float.MaxValue;
                var heap = new NativeMinHeap<Step>(1024, Allocator.Persistent);
                for (int i = 0; i < starts.Length; i++)
                {
                    distances[starts[i].state] = starts[i].distanceM;
                    heap.Insert(starts[i]);
                }
                while (heap.Length != 0)
                {
                    Step step = heap.Extract();
                    if (step.distanceM > distances[step.state]) continue;
                    int node = step.state / kPhases;
                    int phase = step.state % kPhases;
                    for (int i = first[node]; i < first[node + 1]; i++)
                    {
                        Link link = links[i];
                        int next = kUnderWay;
                        if (link.restricted) next = phase == kStarting ? kStarting : kArrived;
                        else if (phase == kArrived) continue;
                        var reached = new Step { distanceM = step.distanceM + link.lengthM, state = link.to * kPhases + next };
                        if (reached.distanceM > farthestM || reached.distanceM >= distances[reached.state]) continue;
                        distances[reached.state] = reached.distanceM;
                        heap.Insert(reached);
                    }
                }
                heap.Dispose();
                links.Dispose();
                first.Dispose();
                return distances;
            }

            /// <summary>The nearest of a building's entrances counts.</summary>
            private void SetRow(Entrance entrance, NativeArray<float> distances)
            {
                float distance = float.MaxValue;
                for (int phase = 0; phase < kPhases; phase++) distance = math.min(distance, distances[entrance.node * kPhases + phase]);
                distance += entrance.offsetM;
                byte row = 0;
                while (row < m_LimitsM.Length && distance > m_LimitsM[row]) row++;
                if (row < m_Colors[entrance.building].row) m_Colors[entrance.building] = new InfoviewColor { row = row };
            }
        }
    }
}
