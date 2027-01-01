using System;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using CarLane = Game.Net.CarLane;
using CarLaneFlags = Game.Net.CarLaneFlags;
using Edge = Game.Net.Edge;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>One lane of a <see cref="LaneRow"/>, with what is needed to see which lanes it
    /// leads to.</summary>
    internal struct RowLane
    {
        public Entity m_Lane;
        public Lane m_Path;
        public SlaveLaneFlags m_Flags;

        /// <summary>Whether a vehicle that stays in <paramref name="from"/> comes out in
        /// <paramref name="to"/>. The test the game makes when it picks lanes
        /// (CarLaneSelectIterator.cs:189-223).</summary>
        public static bool Leads(in RowLane from, in RowLane to)
        {
            if ((from.m_Flags & SlaveLaneFlags.MiddleEnd) != 0) return from.m_Path.m_EndNode.EqualsIgnoreCurvePos(to.m_Path.m_MiddleNode);
            if ((to.m_Flags & SlaveLaneFlags.MiddleStart) != 0) return from.m_Path.m_MiddleNode.EqualsIgnoreCurvePos(to.m_Path.m_StartNode);
            return from.m_Path.m_EndNode.Equals(to.m_Path.m_StartNode);
        }
    }

    /// <summary>
    /// One step of a vehicle's route: the lanes it can choose between there, side by side. A
    /// lane is named by its place, counted from the slow side of the road (right in right-hand
    /// traffic, left in left-hand traffic), and a set of lanes is a mask with one bit per place.
    /// Where the lane is settled the row has that lane alone.
    /// </summary>
    internal struct LaneRow
    {
        /// <summary>Where the row's lanes start in <see cref="HighwayRows.m_Lanes"/>.</summary>
        public int m_First;
        public int m_Count;
        /// <summary>Along a road; false inside a junction.</summary>
        public bool m_IsEdge;
        /// <summary>The road has the game's highway rules (inside a junction: both roads).</summary>
        public bool m_IsHighway;
        /// <summary>One of the lanes is a bus lane this vehicle may use.</summary>
        public bool m_HasBusLane;
        /// <summary>Lanes the vehicle may use.</summary>
        public uint m_Open;
        /// <summary>Of those, the lanes that do not begin or end here; all of them when none is
        /// left.</summary>
        public uint m_Through;
        /// <summary>Metres the vehicle drives in this row.</summary>
        public float m_Length;
        /// <summary>The lanes that lead to where the route goes, as far ahead as was asked for
        /// (<see cref="HighwayRows.FindWay"/>).</summary>
        public uint m_Way;
        /// <summary>Metres from the end of this row to the point that not every lane leads to;
        /// negative when there is none within the distance asked for.</summary>
        public float m_Need;
    }

    /// <summary>The rows of one vehicle's route, from the one it is in. Plain lists that are
    /// filled again for every vehicle.</summary>
    internal struct HighwayRows : IDisposable
    {
        public NativeList<LaneRow> m_Rows;
        public NativeList<RowLane> m_Lanes;

        public HighwayRows(Allocator allocator)
        {
            m_Rows = new NativeList<LaneRow>(24, allocator);
            m_Lanes = new NativeList<RowLane>(64, allocator);
        }

        public void Clear()
        {
            m_Rows.Clear();
            m_Lanes.Clear();
        }

        public void Dispose()
        {
            m_Rows.Dispose();
            m_Lanes.Dispose();
        }

        public Entity LaneAt(int row, int place) => m_Lanes[m_Rows[row].m_First + place].m_Lane;

        /// <summary>The lane's place in the row, or -1.</summary>
        public int PlaceOf(int row, Entity lane)
        {
            LaneRow lanes = m_Rows[row];
            for (int place = 0; place < lanes.m_Count; place++)
            {
                if (m_Lanes[lanes.m_First + place].m_Lane == lane) return place;
            }
            return -1;
        }

        /// <summary>The lanes of the next row that this one leads to.</summary>
        public uint LanesFrom(int row, int place)
        {
            RowLane from = m_Lanes[m_Rows[row].m_First + place];
            LaneRow next = m_Rows[row + 1];
            uint mask = 0;
            for (int i = 0; i < next.m_Count; i++)
            {
                if (RowLane.Leads(in from, m_Lanes[next.m_First + i])) mask |= 1u << i;
            }
            return mask;
        }

        /// <summary>The lanes of this row that lead to one of <paramref name="wanted"/> in the
        /// next.</summary>
        private uint LanesInto(int row, uint wanted)
        {
            uint mask = 0;
            for (int place = 0; place < m_Rows[row].m_Count; place++)
            {
                if ((LanesFrom(row, place) & wanted) != 0) mask |= 1u << place;
            }
            return mask;
        }

        /// <summary>The place in the mask nearest to <paramref name="place"/>, the slower one of
        /// two; -1 for an empty mask.</summary>
        public static int Nearest(uint mask, int place)
        {
            for (int distance = 0; distance < 32; distance++)
            {
                int slower = place - distance;
                if (slower >= 0 && (mask & (1u << slower)) != 0) return slower;
                int faster = place + distance;
                if (faster < 32 && (mask & (1u << faster)) != 0) return faster;
            }
            return -1;
        }

        /// <summary>
        /// Works out, from the far end of the route back to the vehicle, which lanes of each row
        /// lead on: where not every lane goes the vehicle's way (an exit, a split, a lane that
        /// ends), the lanes that do, and the same for the rows before it as long as that point
        /// is less than <paramref name="distance"/> metres ahead of them.
        /// </summary>
        public void FindWay(float distance)
        {
            float need = -1f;
            for (int i = m_Rows.Length - 1; i >= 0; i--)
            {
                LaneRow row = m_Rows[i];
                uint all = row.m_IsEdge ? row.m_Through : row.m_Open;
                row.m_Way = all;
                row.m_Need = -1f;
                uint reach = i + 1 < m_Rows.Length ? LanesInto(i, uint.MaxValue) & row.m_Open : 0u;
                if (reach != 0)
                {
                    LaneRow next = m_Rows[i + 1];
                    bool ahead = need >= 0f && need < distance;
                    uint wanted = ahead ? next.m_Way : (next.m_IsEdge ? next.m_Through : uint.MaxValue);
                    uint way = LanesInto(i, wanted) & row.m_Open;
                    if (way == 0) way = reach;
                    if ((way & all) != 0) way &= all;
                    if (row.m_IsEdge && ((reach & all) != all || row.m_Through != row.m_Open))
                    {
                        // This row's own end is such a point.
                        row.m_Way = way;
                        row.m_Need = 0f;
                    }
                    else if (ahead && way != all)
                    {
                        row.m_Way = way;
                        row.m_Need = need;
                    }
                    else if (!row.m_IsEdge)
                    {
                        // Inside a junction: only which of the lanes is the better one.
                        row.m_Way = way;
                    }
                }
                need = row.m_Need >= 0f ? row.m_Need + row.m_Length : -1f;
                m_Rows[i] = row;
            }
        }
    }

    /// <summary>Read access to the road's lanes for a job, and how a row is put together from
    /// them.</summary>
    internal struct HighwayLaneReader
    {
        [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
        [ReadOnly] public ComponentLookup<Lane> m_LaneData;
        [ReadOnly] public ComponentLookup<CarLane> m_CarLaneData;
        [ReadOnly] public ComponentLookup<SlaveLane> m_SlaveLaneData;
        [ReadOnly] public ComponentLookup<MasterLane> m_MasterLaneData;
        [ReadOnly] public ComponentLookup<Curve> m_CurveData;
        [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
        [ReadOnly] public ComponentLookup<EdgeLane> m_EdgeLaneData;
        [ReadOnly] public BufferLookup<SubLane> m_SubLanes;
        public bool m_LeftHandTraffic;

        public void Update(SystemBase system)
        {
            m_OwnerData.Update(system);
            m_LaneData.Update(system);
            m_CarLaneData.Update(system);
            m_SlaveLaneData.Update(system);
            m_MasterLaneData.Update(system);
            m_CurveData.Update(system);
            m_EdgeData.Update(system);
            m_EdgeLaneData.Update(system);
            m_SubLanes.Update(system);
        }

        /// <summary>The lane that stands for an element of a planned route. The game plans on
        /// one lane per direction (the master) and picks the real one later; for such an element
        /// this is any of the real lanes and <paramref name="isOpenChoice"/> is true.</summary>
        public Entity RouteLane(Entity target, out bool isOpenChoice)
        {
            isOpenChoice = false;
            if (!m_MasterLaneData.TryGetComponent(target, out MasterLane master) || !m_OwnerData.TryGetComponent(target, out Owner owner)) return target;
            if (!m_SubLanes.TryGetBuffer(owner.m_Owner, out DynamicBuffer<SubLane> lanes) || master.m_MinIndex >= lanes.Length) return target;
            isOpenChoice = true;
            return lanes[master.m_MinIndex].m_SubLane;
        }

        /// <summary>Adds the row <paramref name="lane"/> is in, or the lane alone when it is
        /// settled (<paramref name="isOpenChoice"/> false). False when it is no lane for cars or
        /// all its lanes are closed to the vehicle.</summary>
        public bool TryAddRow(ref HighwayRows rows, Entity lane, bool isOpenChoice, float2 driven, bool mayUseBusLanes)
        {
            if (!m_CarLaneData.TryGetComponent(lane, out CarLane carLane) || !m_OwnerData.TryGetComponent(lane, out Owner owner) || !m_LaneData.HasComponent(lane)) return false;
            var row = new LaneRow
            {
                m_First = rows.m_Lanes.Length,
                m_IsEdge = m_EdgeData.HasComponent(owner.m_Owner),
                m_IsHighway = (carLane.m_Flags & CarLaneFlags.Highway) != 0,
                m_Length = m_CurveData.TryGetComponent(lane, out Curve curve) ? curve.m_Length * math.abs(driven.y - driven.x) : 0f,
                m_Need = -1f,
            };
            if (isOpenChoice && m_SlaveLaneData.TryGetComponent(lane, out SlaveLane slaveLane) && m_SubLanes.TryGetBuffer(owner.m_Owner, out DynamicBuffer<SubLane> lanes))
            {
                int min = slaveLane.m_MinIndex;
                int max = math.min(slaveLane.m_MaxIndex, lanes.Length - 1);
                if (max < min || max - min >= 32) return false;
                // The game numbers the lanes from left to right along the road's own direction,
                // and this is its test for the outer side (CarLaneSelectIterator.GetLaneDriveCost).
                bool slowIsLast = (carLane.m_Flags & CarLaneFlags.Invert) != 0 == m_LeftHandTraffic;
                for (int place = 0; place <= max - min; place++)
                {
                    SubLane subLane = lanes[slowIsLast ? max - place : min + place];
                    AddLane(ref rows, ref row, subLane.m_SubLane, (subLane.m_PathMethods & PathMethod.Road) != 0, mayUseBusLanes);
                }
            }
            else
            {
                // The route goes through it, whatever it is.
                AddLane(ref rows, ref row, lane, isForCars: true, mayUseBusLanes: true);
                row.m_Open = 1u;
                row.m_HasBusLane = false;
            }
            if (row.m_Open == 0) return false;
            if (row.m_Through == 0) row.m_Through = row.m_Open;
            row.m_Way = row.m_IsEdge ? row.m_Through : row.m_Open;
            rows.m_Rows.Add(in row);
            return true;
        }

        private void AddLane(ref HighwayRows rows, ref LaneRow row, Entity lane, bool isForCars, bool mayUseBusLanes)
        {
            var entry = new RowLane { m_Lane = lane };
            m_LaneData.TryGetComponent(lane, out entry.m_Path);
            if (m_SlaveLaneData.TryGetComponent(lane, out SlaveLane slaveLane)) entry.m_Flags = slaveLane.m_Flags;
            uint bit = 1u << row.m_Count;
            if (isForCars && m_CarLaneData.TryGetComponent(lane, out CarLane carLane) && (carLane.m_Flags & CarLaneFlags.Forbidden) == 0)
            {
                bool isBusLane = (carLane.m_Flags & CarLaneFlags.PublicOnly) != 0;
                if (!isBusLane || mayUseBusLanes)
                {
                    row.m_Open |= bit;
                    // The game's mark for a lane that begins or ends here (LaneOverlapSystem),
                    // and in a junction for a connection that merges or splits off.
                    if ((entry.m_Flags & SlaveLaneFlags.MergingLane) == 0) row.m_Through |= bit;
                    row.m_HasBusLane |= isBusLane;
                }
            }
            row.m_Count++;
            rows.m_Lanes.Add(in entry);
        }
    }
}
