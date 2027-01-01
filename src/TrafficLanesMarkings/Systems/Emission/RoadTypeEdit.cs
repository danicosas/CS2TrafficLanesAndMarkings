using System.Collections.Generic;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Where the lines of a road type are after an edit of the type itself, from its layout before
    /// to the one after (both without upgrades). Road Builder adds, takes away, moves and exchanges
    /// lanes, each a road section or a few; that moves the middle of the road, which the positions
    /// of <see cref="RoadTypeLine"/> are measured from, and the numbers of the sections.
    ///
    /// The sections are paired in order: as many equal ones as there can be, and between those a
    /// group that was exchanged for as many others one by one. A line then goes with its lanes:
    /// one between two driving lanes while both are there and still touch; the edge of the driving
    /// lanes stays their edge, also when lanes were added or taken away there. A line that is
    /// neither any more is gone, so that no default ends up on another line.
    /// </summary>
    internal sealed class RoadTypeEdit
    {
        private readonly RoadTypeLayout _before;
        private readonly RoadTypeLayout _after;
        // Section before → section after, and the ones of those that were exchanged for another.
        private readonly Dictionary<int, int> _sections = new Dictionary<int, int>();
        private readonly HashSet<int> _exchanged = new HashSet<int>();
        // Every section with lanes is there as it was, and no other one.
        private readonly bool _sameLanes;
        // The number of a lane after the edit, by its number before; -1 when it is gone.
        private readonly int[] _now;
        // By number after the edit: whether the lane was there before.
        private readonly bool[] _old;

        public RoadTypeEdit(in RoadTypeLayoutData data, RoadTypeLayout before, NativeArray<NetGeometrySection> sectionsBefore,
            RoadTypeLayout after, NativeArray<NetGeometrySection> sectionsAfter)
        {
            _before = before;
            _after = after;
            List<int> from = WithLanes(data, sectionsBefore), to = WithLanes(data, sectionsAfter);
            _sameLanes = Pair(sectionsBefore, from, sectionsAfter, to);
            _now = new int[before.lanes.Count];
            _old = new bool[after.lanes.Count];
            for (int i = 0; i < _now.Length; i++)
            {
                _now[i] = Counterpart(before.lanes[i]);
                if (_now[i] >= 0) _old[_now[i]] = true;
            }
        }

        /// <summary>Gives a default the position its line has after the edit. False when the road
        /// does not have the line any more.</summary>
        public bool TryMove(ref RoadTypeLine line)
        {
            float mirrored = _before.side * _after.side;
            if (line.measure == RoadTypeLineMeasure.Section)
            {
                if (_exchanged.Contains(line.section) || !_sections.TryGetValue(line.section, out int section)) return false;
                line.section = section;
                line.lateralM *= mirrored;
                return true;
            }

            float at = line.lateralM * _before.side;
            int left = Beside(_before, at, 1), right = Beside(_before, at, 0);
            if (left < 0 && right < 0)
            {
                // The road without upgrades never had it, so nothing tells how far it moved.
                line.lateralM *= mirrored;
                return _sameLanes;
            }
            bool drivingLeft = Drives(_before, left), drivingRight = Drives(_before, right);
            float moved;
            if (drivingLeft != drivingRight)
            {
                if (!TryMoveEdge(at, drivingLeft ? left : right, drivingLeft ? 1 : 0, out moved)) return false;
            }
            else
            {
                if (!TryMoveWith(at, left, 1, out float byLeft) || !TryMoveWith(at, right, 0, out float byRight)) return false;
                if (left >= 0 && right >= 0 && !Near(byLeft, byRight)) return false;
                moved = left >= 0 ? byLeft : byRight;
            }
            // Something else can have come beside it, which makes it another line.
            if (Drives(_after, Beside(_after, moved, 1)) != drivingLeft || Drives(_after, Beside(_after, moved, 0)) != drivingRight) return false;
            line.lateralM = moved * _after.side;
            return true;
        }

        /// <summary>The position of a line at one side of a lane, after the edit. True without a
        /// lane, which has nothing to say; false when the lane is gone.</summary>
        private bool TryMoveWith(float at, int lane, int side, out float moved)
        {
            moved = at;
            if (lane < 0) return true;
            if (_now[lane] < 0) return false;
            moved = at + _after.lanes[_now[lane]].Side(side) - _before.lanes[lane].Side(side);
            return true;
        }

        /// <summary>The same for the edge of driving lanes that touch each other, at side
        /// <paramref name="side"/> of the outermost, <paramref name="lane"/>: from the outermost one
        /// that is still there, past the lanes that were added there.</summary>
        private bool TryMoveEdge(float at, int lane, int side, out float moved)
        {
            moved = at - _before.lanes[lane].Side(side);
            for (int i = 0; _now[lane] < 0; i++)
            {
                lane = Beside(_before, _before.lanes[lane].Side(1 - side), side);
                if (i >= _now.Length || !Drives(_before, lane)) return false;
            }
            int now = _now[lane];
            for (int i = 0; i < _old.Length; i++)
            {
                int next = Beside(_after, _after.lanes[now].Side(side), 1 - side);
                if (!Drives(_after, next)) break;
                // Two carriageways that became one: where they touch is not an edge now.
                if (_old[next]) return false;
                now = next;
            }
            moved += _after.lanes[now].Side(side);
            return true;
        }

        /// <summary>The number of the lane that has its side <paramref name="side"/> (0 left, 1
        /// right) at a position, a driving lane before others, then the nearest; -1 for none.</summary>
        private static int Beside(RoadTypeLayout layout, float at, int side)
        {
            int best = -1;
            float distance = 0f;
            for (int i = 0; i < layout.lanes.Count; i++)
            {
                RoadTypeLayout.Lane lane = layout.lanes[i];
                if (!Near(lane.Side(side), at)) continue;
                float d = math.abs(lane.Side(side) - at) + (lane.IsDriving ? 0f : 1f);
                if (best >= 0 && d >= distance) continue;
                best = i;
                distance = d;
            }
            return best;
        }

        private static bool Drives(RoadTypeLayout layout, int lane) => lane >= 0 && layout.lanes[lane].IsDriving;

        private static bool Near(float a, float b) => math.abs(a - b) < MarkingEdgeLine.kMatchM;

        private int Counterpart(RoadTypeLayout.Lane lane)
        {
            if (!_sections.TryGetValue(lane.section, out lane.section)) return -1;
            if (!_after.TryFind(lane, out RoadTypeLayout.Lane found)) return -1;
            // A section can be exchanged for one with another use of the same width.
            if (found.IsDriving != lane.IsDriving || (!lane.IsDriving && found.kind != lane.kind)) return -1;
            return _after.lanes.FindIndex(l => l.section == found.section && l.order == found.order);
        }

        /// <summary>The sections that can have lines. The others are left out of the pairing: Road
        /// Builder puts an empty median in the middle of every road with an even number of lanes,
        /// so an added lane moves or removes it.</summary>
        private static List<int> WithLanes(in RoadTypeLayoutData data, NativeArray<NetGeometrySection> sections)
        {
            var result = new List<int>();
            for (int i = 0; i < sections.Length; i++)
                if (RoadTypeLayout.HasLanes(data, sections[i].m_Section)) result.Add(i);
            return result;
        }

        /// <summary>Fills in which section is which. True when all of them are the same.</summary>
        private bool Pair(NativeArray<NetGeometrySection> before, List<int> from, NativeArray<NetGeometrySection> after, List<int> to)
        {
            // How many equal sections can be paired from here on: the longest common subsequence.
            var most = new int[from.Count + 1, to.Count + 1];
            for (int i = from.Count - 1; i >= 0; i--)
                for (int k = to.Count - 1; k >= 0; k--)
                    most[i, k] = Same(before[from[i]], after[to[k]]) ? most[i + 1, k + 1] + 1 : math.max(most[i + 1, k], most[i, k + 1]);

            int a = 0, b = 0, gapA = 0, gapB = 0;
            while (a < from.Count && b < to.Count)
            {
                if (Same(before[from[a]], after[to[b]]))
                {
                    Exchange(from, gapA, a, to, gapB, b);
                    _sections[from[a]] = to[b];
                    a++;
                    b++;
                    gapA = a;
                    gapB = b;
                }
                else if (most[a + 1, b] >= most[a, b + 1]) a++;
                else b++;
            }
            Exchange(from, gapA, from.Count, to, gapB, to.Count);
            return from.Count == to.Count && most[0, 0] == from.Count;
        }

        /// <summary>Pairs the sections between two pairs of equal ones, when there are as many
        /// after the edit as before.</summary>
        private void Exchange(List<int> from, int gapA, int endA, List<int> to, int gapB, int endB)
        {
            if (endA - gapA != endB - gapB) return;
            for (int i = 0; i < endA - gapA; i++)
            {
                _sections[from[gapA + i]] = to[gapB + i];
                _exchanged.Add(from[gapA + i]);
            }
        }

        private static bool Same(in NetGeometrySection a, in NetGeometrySection b)
            => a.m_Section == b.m_Section && ((a.m_Flags ^ b.m_Flags) & NetSectionFlags.Invert) == 0;
    }
}
