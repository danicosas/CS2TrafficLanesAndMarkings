using System.Collections.Generic;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>What <see cref="RoadTypeLayout"/> reads of the net prefabs.</summary>
    internal struct RoadTypeLayoutData
    {
        public BufferLookup<NetSubSection> subSections;
        public BufferLookup<NetSectionPiece> sectionPieces;
        public BufferLookup<NetPieceLane> pieceLanes;
        public BufferLookup<SecondaryNetLane> laneMarkings;
        public ComponentLookup<NetPieceData> pieces;
        public ComponentLookup<NetVertexMatchData> vertexMatch;
        public ComponentLookup<NetLaneData> lanes;

        public void Update(SystemBase system)
        {
            subSections.Update(system);
            sectionPieces.Update(system);
            pieceLanes.Update(system);
            laneMarkings.Update(system);
            pieces.Update(system);
            vertexMatch.Update(system);
            lanes.Update(system);
        }
    }

    /// <summary>
    /// The lanes of a road type that can have lines, for one set of composition flags (upgrades,
    /// bridge or ground, mirrored for the other side of the road), each with the section of the
    /// road type it belongs to. The game keeps the positions in a composition but not the
    /// sections, so they are worked out here, with the game's own functions
    /// (NetCompositionHelpers) and so at the same positions.
    ///
    /// Everything in it is seen the way the prefab lists its sections, left to right. That is
    /// the road as it lies, or its mirror image where the composition is inverted:
    /// <see cref="side"/> is what a position is multiplied by to go from one to the other.
    /// </summary>
    internal sealed class RoadTypeLayout
    {
        internal struct Lane
        {
            public int section;
            /// <summary>Its number among the lanes of its section, and how many those are.</summary>
            public int order;
            public int ofSection;
            /// <summary>Its middle, from the middle of its section.</summary>
            public float offset;
            public float left;
            public float right;
            /// <summary>What drives, parks or walks on it.</summary>
            public LaneFlags kind;

            public float Width => right - left;
            public bool IsDriving => (kind & (LaneFlags.Road | LaneFlags.BicyclesOnly | LaneFlags.Parking)) == LaneFlags.Road;
            public float Side(int index) => index == 0 ? left : right;
            public float SideInSection(int index) => index == 0 ? offset - Width * 0.5f : offset + Width * 0.5f;
        }

        private const LaneFlags kKind = LaneFlags.Road | LaneFlags.Pedestrian | LaneFlags.Parking | LaneFlags.Track | LaneFlags.BicyclesOnly;

        public readonly List<Lane> lanes = new List<Lane>();
        public readonly float side;

        public RoadTypeLayout(in RoadTypeLayoutData data, NativeArray<NetGeometrySection> sections, CompositionFlags flags)
        {
            bool inverted = (flags.m_General & CompositionFlags.General.Invert) != 0;
            side = inverted ? -1f : 1f;

            // One section at a time, in the order the game goes through them all, to know which
            // pieces are whose. The pieces of one section share a number, as in the game's list.
            var pieces = new NativeList<NetCompositionPiece>(32, Allocator.Temp);
            var sectionOf = new List<int>();
            for (int i = 0; i < sections.Length; i++)
            {
                int section = inverted ? sections.Length - 1 - i : i;
                int first = pieces.Length;
                NetCompositionHelpers.GetCompositionPieces(pieces, sections.GetSubArray(section, 1), flags, data.subSections, data.sectionPieces);
                if (pieces.Length == first) continue;
                for (int p = first; p < pieces.Length; p++)
                {
                    NetCompositionPiece piece = pieces[p];
                    piece.m_SectionIndex = sectionOf.Count;
                    pieces[p] = piece;
                }
                sectionOf.Add(section);
            }
            if (pieces.Length > 0)
            {
                var composition = new NetCompositionData { m_Flags = flags };
                NetCompositionHelpers.CalculateCompositionData(ref composition, pieces.AsArray(), data.pieces, data.vertexMatch);
                for (int first = 0; first < pieces.Length;)
                {
                    int end = first + 1;
                    while (end < pieces.Length && pieces[end].m_SectionIndex == pieces[first].m_SectionIndex) end++;
                    AddLanes(data, pieces, first, end, sectionOf[pieces[first].m_SectionIndex]);
                    first = end;
                }
            }
            pieces.Dispose();
            Number();
        }

        /// <summary>The lanes of one section, at the positions NetCompositionHelpers.AddCompositionLanes
        /// gives them. Those that can have lines are the ones MarkingEdgeLineExtractor lists.</summary>
        private void AddLanes(in RoadTypeLayoutData data, NativeList<NetCompositionPiece> pieces, int first, int end, int section)
        {
            float low = float.MaxValue, high = float.MinValue;
            for (int p = first; p < end; p++)
            {
                low = math.min(low, pieces[p].m_Offset.x - pieces[p].m_Size.x * 0.5f);
                high = math.max(high, pieces[p].m_Offset.x + pieces[p].m_Size.x * 0.5f);
            }
            float middle = (low + high) * 0.5f;
            for (int p = first; p < end; p++)
            {
                NetCompositionPiece piece = pieces[p];
                if (!data.pieceLanes.TryGetBuffer(piece.m_Piece, out var pieceLanes)) continue;
                bool turned = (piece.m_SectionFlags & NetSectionFlags.Invert) != 0;
                for (int i = 0; i < pieceLanes.Length; i++)
                {
                    NetPieceLane lane = pieceLanes[i];
                    if (!CanHaveLines(data, lane, out NetLaneData laneData, out LaneFlags laneFlags)) continue;
                    float x = piece.m_Offset.x + (turned ? -lane.m_Position.x : lane.m_Position.x);
                    float half = laneData.m_Width * 0.5f;
                    lanes.Add(new Lane
                    {
                        section = section,
                        offset = (x - middle) * side,
                        left = x * side - half,
                        right = x * side + half,
                        kind = laneFlags & kKind,
                    });
                }
            }
        }

        private static bool CanHaveLines(in RoadTypeLayoutData data, in NetPieceLane lane, out NetLaneData laneData, out LaneFlags flags)
        {
            flags = default;
            if (!data.lanes.TryGetComponent(lane.m_Lane, out laneData)) return false;
            flags = laneData.m_Flags | lane.m_ExtraFlags;
            return (flags & (LaneFlags.Secondary | LaneFlags.Utility)) == 0
                   && data.laneMarkings.TryGetBuffer(lane.m_Lane, out var markings) && markings.Length != 0;
        }

        /// <summary>Whether a road section has a lane that can have lines, with whatever
        /// upgrades.</summary>
        public static bool HasLanes(in RoadTypeLayoutData data, Entity section)
        {
            if (data.sectionPieces.TryGetBuffer(section, out var pieces))
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (!data.pieceLanes.TryGetBuffer(pieces[i].m_Piece, out var pieceLanes)) continue;
                    for (int k = 0; k < pieceLanes.Length; k++)
                        if (CanHaveLines(data, pieceLanes[k], out _, out _)) return true;
                }
            }
            if (!data.subSections.TryGetBuffer(section, out var parts)) return false;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].m_SubSection != section && HasLanes(data, parts[i].m_SubSection)) return true;
            return false;
        }

        private void Number()
        {
            lanes.Sort((a, b) => a.section != b.section ? a.section.CompareTo(b.section)
                : a.offset != b.offset ? a.offset.CompareTo(b.offset) : ((int)a.kind).CompareTo((int)b.kind));
            for (int first = 0; first < lanes.Count;)
            {
                int end = first + 1;
                while (end < lanes.Count && lanes[end].section == lanes[first].section) end++;
                for (int i = first; i < end; i++)
                {
                    Lane lane = lanes[i];
                    lane.order = i - first;
                    lane.ofSection = end - first;
                    lanes[i] = lane;
                }
                first = end;
            }
        }

        /// <summary>Whether a lane begins or ends at a position, seen as everything here.</summary>
        public bool HasLine(float at)
        {
            for (int i = 0; i < lanes.Count; i++)
                if (math.abs(lanes[i].left - at) < MarkingEdgeLine.kMatchM || math.abs(lanes[i].right - at) < MarkingEdgeLine.kMatchM) return true;
            return false;
        }

        /// <summary>The lane that is <paramref name="lane"/> of another layout of the same road
        /// type: at the same place in the same section; or, in a section that became wider or
        /// narrower, the one of the same number and kind.</summary>
        public bool TryFind(in Lane lane, out Lane found)
        {
            found = default;
            float best = float.MaxValue;
            for (int i = 0; i < lanes.Count; i++)
            {
                Lane other = lanes[i];
                if (other.section != lane.section) continue;
                float offset = math.abs(other.offset - lane.offset);
                float width = math.abs(other.Width - lane.Width);
                if (offset >= MarkingEdgeLine.kMatchM || width >= MarkingEdgeLine.kMatchM) continue;
                // One of the same kind first: a tram lane can lie in a car lane.
                float difference = offset + width + (other.kind == lane.kind ? 0f : 1f);
                if (difference >= best) continue;
                best = difference;
                found = other;
            }
            if (best < float.MaxValue) return true;
            for (int i = 0; i < lanes.Count; i++)
            {
                Lane other = lanes[i];
                if (other.section != lane.section || other.ofSection != lane.ofSection || other.order != lane.order || other.kind != lane.kind) continue;
                found = other;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Where the lines of a road type's defaults (<see cref="RoadTypeLine"/>) are on the roads of
    /// one composition, and the other way round. A default names a line on the road without
    /// upgrades in a city that drives on the right. The line is that of the lanes beside it, so
    /// it is where those lanes are now: an upgrade that widens a side moves the middle that
    /// positions are measured from, but not a lane against its section. Where the city drives on
    /// the left, the composition of most road types is inverted, which mirrors them (the prefab's
    /// CompositionInvertMode); one that is only flipped, or kept, has its lanes where they were,
    /// and both come out of the composition's own flags.
    ///
    /// On a composition with the lanes of the plain road every line is exactly at its default's
    /// position.
    /// </summary>
    internal sealed class RoadTypeLineMap
    {
        private enum Place : byte
        {
            /// <summary>The plain road has no line there.</summary>
            Unknown = 0,
            Kept = 1,
            /// <summary>The road has none of the lanes beside it any more, or they have moved
            /// apart, so that it is not one line now.</summary>
            Gone = 2,
        }

        /// <summary>A line of the plain road that this road has too: its position on this road,
        /// and how far that is from the one on the plain road.</summary>
        private struct Known
        {
            public float at;
            public float shift;
        }

        private readonly RoadTypeLayout _plain;
        private readonly RoadTypeLayout _road;
        private readonly List<Known> _known = new List<Known>();

        public RoadTypeLineMap(RoadTypeLayout plain, RoadTypeLayout road)
        {
            _plain = plain;
            _road = road;
            for (int i = 0; i < plain.lanes.Count; i++)
            {
                for (int s = 0; s < 2; s++)
                {
                    float at = plain.lanes[i].Side(s);
                    if (Follow(at, out float shift) == Place.Kept) _known.Add(new Known { at = at + shift, shift = shift });
                }
            }
        }

        /// <summary>Whether the road has a line at <paramref name="lateralM"/>, a position along
        /// it as in <see cref="MarkingEdgeLine"/>.</summary>
        public bool HasLine(float lateralM) => _road.HasLine(lateralM * _road.side);

        /// <summary>Where the line of a default is along the road. False when the road does not
        /// have it.</summary>
        public bool TryPlace(in RoadTypeLine line, out float lateralM)
        {
            lateralM = 0f;
            float at = line.lateralM * _plain.side;
            if (line.measure == RoadTypeLineMeasure.Section)
            {
                for (int i = 0; i < _road.lanes.Count; i++)
                {
                    RoadTypeLayout.Lane lane = _road.lanes[i];
                    if (lane.section != line.section) continue;
                    for (int s = 0; s < 2; s++)
                    {
                        if (!Near(lane.SideInSection(s), at) || FindKnown(lane.Side(s)) >= 0) continue;
                        lateralM = lane.Side(s) * _road.side;
                        return true;
                    }
                }
                return false;
            }
            switch (Follow(at, out float shift))
            {
                case Place.Kept:
                    lateralM = (at + shift) * _road.side;
                    return true;
                case Place.Gone:
                    return false;
                default:
                    // Written for a line that only an upgraded road has, before those had a
                    // measure of their own. Never one that the plain road has as well: that line
                    // has moved there from its own place.
                    lateralM = at * _road.side;
                    return FindKnown(at) < 0;
            }
        }

        /// <summary>Fills in where the line at <paramref name="lateralM"/> along the road is for a
        /// default: position, measure and section. False when the road has no line there.</summary>
        public bool TryName(float lateralM, ref RoadTypeLine line)
        {
            float at = lateralM * _road.side;
            int known = FindKnown(at);
            if (known >= 0)
            {
                line.measure = RoadTypeLineMeasure.PlainRoad;
                line.section = 0;
                line.lateralM = (at - _known[known].shift) * _plain.side;
                return true;
            }
            bool found = false;
            for (int i = 0; i < _road.lanes.Count; i++)
            {
                RoadTypeLayout.Lane lane = _road.lanes[i];
                if (found && !lane.IsDriving) continue;
                for (int s = 0; s < 2; s++)
                {
                    if (!Near(lane.Side(s), at)) continue;
                    line.measure = RoadTypeLineMeasure.Section;
                    line.section = lane.section;
                    line.lateralM = lane.SideInSection(s) * _plain.side;
                    found = true;
                    if (lane.IsDriving) return true;
                }
            }
            return found;
        }

        private static bool Near(float a, float b) => math.abs(a - b) < MarkingEdgeLine.kMatchM;

        /// <summary>The known line nearest to a position on the road, or -1.</summary>
        private int FindKnown(float at)
        {
            int best = -1;
            float distance = MarkingEdgeLine.kMatchM;
            for (int i = 0; i < _known.Count; i++)
            {
                float d = math.abs(_known[i].at - at);
                if (d >= distance) continue;
                distance = d;
                best = i;
            }
            return best;
        }

        /// <summary>What became of the line of the plain road at <paramref name="at"/>, and how
        /// far it moved. Driving lanes decide; the other lanes beside it only where no driving
        /// lane of it is left, because those are what most upgrades exchange.</summary>
        private Place Follow(float at, out float shift)
        {
            shift = 0f;
            bool onPlain = false;
            for (int pass = 0; pass < 2; pass++)
            {
                bool any = false;
                float low = 0f, high = 0f, nearest = float.MaxValue;
                for (int i = 0; i < _plain.lanes.Count; i++)
                {
                    RoadTypeLayout.Lane lane = _plain.lanes[i];
                    if (lane.IsDriving != (pass == 0)) continue;
                    for (int s = 0; s < 2; s++)
                    {
                        if (!Near(lane.Side(s), at)) continue;
                        onPlain = true;
                        if (!_road.TryFind(lane, out RoadTypeLayout.Lane now)) continue;
                        float moved = now.Side(s) - lane.Side(s);
                        low = any ? math.min(low, moved) : moved;
                        high = any ? math.max(high, moved) : moved;
                        any = true;
                        float distance = math.abs(lane.Side(s) - at);
                        if (distance >= nearest) continue;
                        nearest = distance;
                        shift = moved;
                    }
                }
                if (any) return high - low < MarkingEdgeLine.kMatchM ? Place.Kept : Place.Gone;
            }
            return onPlain ? Place.Gone : Place.Unknown;
        }
    }
}
