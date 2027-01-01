using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Lanes;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>Where a <see cref="MarkingSymbol"/> is: its road, its lane, and how far from the
    /// road's start its middle is.</summary>
    public struct SymbolPlace
    {
        public RoadSurface road;
        public RoadLane lane;
        public float distanceM;

        /// <summary>The place <paramref name="aheadM"/> further along the lane as its traffic runs,
        /// and <paramref name="asideM"/> to the driver's right in metres of the road type.</summary>
        public float3 At(float asideM, float aheadM)
        {
            float way = lane.against ? -1f : 1f;
            return road.At(lane.lateralM + asideM * way, distanceM + aheadM * way);
        }

        /// <summary>The straight line a picture is painted along, in the direction of the traffic.
        /// Pictures lie flat, so one on a bend or a crest goes by its two ends.</summary>
        public Bezier4x3 Line(float asideM, float lengthM) => NetUtils.StraightCurve(At(asideM, lengthM * -0.5f), At(asideM, lengthM * 0.5f));
    }

    /// <summary>One picture as <see cref="MarkingSymbolEmissionSystem"/> paints it.</summary>
    public struct SymbolPaint
    {
        public string picture;
        public RoadSymbolColour colour;
        public Bezier4x3 curve;
        public float widthM;
    }

    /// <summary>
    /// Reading, writing and handing over the symbols and texts of the marking editor
    /// (<see cref="MarkingSymbol"/>). Main thread. The painting follows from what is stored
    /// (<see cref="MarkingSymbolEmissionSystem"/> watches the buffer).
    /// </summary>
    public static class MarkingSymbolUtils
    {
        private static readonly List<RoadLane> s_Lanes = new List<RoadLane>(16);
        private static readonly List<RoadGlyph> s_Glyphs = new List<RoadGlyph>(16);

        public static bool Has(EntityManager em, Entity owner) => Count(em, owner) > 0;

        public static int Count(EntityManager em, Entity owner)
            => em.HasBuffer<MarkingSymbol>(owner) ? em.GetBuffer<MarkingSymbol>(owner, isReadOnly: true).Length : 0;

        /// <summary>False when the road is gone, not built yet, or has no such lane any
        /// more.</summary>
        public static bool TryPlace(EntityManager em, in MarkingSymbol symbol, out SymbolPlace place)
        {
            place = default;
            if (!RoadSurface.TryGet(em, symbol.edge, out var road)) return false;
            RoadLanes.Collect(em, symbol.edge, s_Lanes);
            int lane = RoadLanes.Find(s_Lanes, symbol.lateralM);
            if (lane < 0) return false;
            float distance = symbol.atEnd ? road.length - symbol.distanceM : symbol.distanceM;
            place = new SymbolPlace { road = road, lane = s_Lanes[lane], distanceM = KeepOnRoad(symbol.kind, s_Lanes[lane], road, distance) };
            return true;
        }

        /// <summary>The road's lane under <paramref name="point"/>, and the place there.</summary>
        public static bool TryFindPlace(EntityManager em, Entity edge, float3 point, RoadSymbolKind kind, out SymbolPlace place)
        {
            place = default;
            if (!RoadSurface.TryGet(em, edge, out var road) || !road.TryFind(point, out float lateral, out float distance)) return false;
            RoadLanes.Collect(em, edge, s_Lanes);
            for (int i = 0; i < s_Lanes.Count; i++)
            {
                if (math.abs(lateral - s_Lanes[i].lateralM) > s_Lanes[i].widthM * 0.5f) continue;
                place = new SymbolPlace { road = road, lane = s_Lanes[i], distanceM = KeepOnRoad(kind, s_Lanes[i], road, distance) };
                return true;
            }
            return false;
        }

        /// <summary>The distance at which the whole symbol is on the road; its middle on a road
        /// that is too short.</summary>
        private static float KeepOnRoad(RoadSymbolKind kind, in RoadLane lane, in RoadSurface road, float distanceM)
        {
            float half = RoadSymbolLayout.LengthM(kind, lane.widthM) * 0.5f;
            return half * 2f >= road.length ? road.length * 0.5f : math.clamp(distanceM, half, road.length - half);
        }

        /// <summary>The symbol moved to a place: <paramref name="atEnd"/> says from which end of the
        /// road its distance is counted from now on.</summary>
        public static MarkingSymbol MovedTo(MarkingSymbol symbol, Entity edge, in SymbolPlace place, bool atEnd)
        {
            symbol.edge = edge;
            symbol.lateralM = place.lane.lateralM;
            symbol.atEnd = atEnd;
            // In centimetres, as the panel's field.
            symbol.distanceM = math.round((atEnd ? place.road.length - place.distanceM : place.distanceM) * 100f) / 100f;
            return symbol;
        }

        /// <summary>Adds the pictures the symbol is painted with to <paramref name="into"/>. False
        /// when it has no place (<see cref="TryPlace"/>).</summary>
        public static bool Build(EntityManager em, in MarkingSymbol symbol, bool leftHandTraffic, List<SymbolPaint> into)
        {
            if (!TryPlace(em, symbol, out var place)) return false;
            RoadSymbolLayout.Build(symbol.kind, symbol.text.ToString(), leftHandTraffic, place.lane.widthM, s_Glyphs);
            AddPaint(place, RoadSymbolLayout.LengthM(symbol.kind, place.lane.widthM), symbol.colour, into);
            return true;
        }

        /// <summary>Adds one of TLM's own lane arrows, in white and the size of the editor's, to
        /// <paramref name="into"/>.</summary>
        public static void BuildArrow(EntityManager em, Entity edge, in PaintedArrow arrow, List<SymbolPaint> into)
        {
            var symbol = new MarkingSymbol { edge = edge, lateralM = arrow.lateralM, distanceM = arrow.distanceM, kind = RoadSymbolKind.Straight };
            if (!TryPlace(em, symbol, out var place)) return;
            s_Glyphs.Clear();
            RoadSymbolLayout.AddArrow(arrow.picture, place.lane.widthM, s_Glyphs);
            AddPaint(place, RoadSymbolLayout.LengthM(RoadSymbolKind.Straight, place.lane.widthM), RoadSymbolColour.White, into);
        }

        private static void AddPaint(in SymbolPlace place, float lengthM, RoadSymbolColour colour, List<SymbolPaint> into)
        {
            float factor = place.road.WidthFactor(place.distanceM);
            for (int i = 0; i < s_Glyphs.Count; i++)
            {
                into.Add(new SymbolPaint
                {
                    picture = s_Glyphs[i].picture,
                    colour = colour,
                    curve = place.Line(s_Glyphs[i].asideM, lengthM),
                    widthM = s_Glyphs[i].widthM * factor,
                });
            }
        }

        // ---- Road changes ----

        /// <summary>Hands the symbols of a road over to a piece of it, or to the road it was joined
        /// into: those that lie on it, each to the same place on the ground. With
        /// <paramref name="moved"/> it is the whole road made again with an end somewhere else, and
        /// they keep their distance instead. Returns how many it got.</summary>
        public static int CarryOver(EntityManager em, Entity from, Entity piece, bool sameWay, bool moved)
        {
            if (!Has(em, from) || !RoadSurface.TryGet(em, from, out var before) || !RoadSurface.TryGet(em, piece, out var after)) return 0;
            RoadLanes.Collect(em, piece, s_Lanes);
            var carried = new List<MarkingSymbol>();
            var source = em.GetBuffer<MarkingSymbol>(from, isReadOnly: true);
            for (int i = 0; i < source.Length; i++)
            {
                var symbol = source[i];
                bool kept = moved
                    ? symbol.distanceM <= after.length && RoadLanes.Find(s_Lanes, symbol.lateralM) >= 0
                    : TryMoveOnto(before, after, sameWay, ref symbol);
                if (!kept) continue;
                symbol.edge = piece;
                carried.Add(symbol);
            }
            AddTo(em, piece, carried);
            return carried.Count;
        }

        /// <summary>Names the same place on the ground on another road, the lanes of which are in
        /// <see cref="s_Lanes"/>; false when it is not on that road.</summary>
        private static bool TryMoveOnto(in RoadSurface before, in RoadSurface after, bool sameWay, ref MarkingSymbol symbol)
        {
            float lateral = sameWay ? symbol.lateralM : -symbol.lateralM;
            float3 point = before.At(symbol.lateralM, symbol.atEnd ? before.length - symbol.distanceM : symbol.distanceM);
            if (RoadLanes.Find(s_Lanes, lateral) < 0 || !after.TryFind(point, out _, out float distance)) return false;
            symbol.lateralM = lateral;
            symbol.atEnd = distance > after.length * 0.5f;
            symbol.distanceM = symbol.atEnd ? after.length - distance : distance;
            return true;
        }

        private static void AddTo(EntityManager em, Entity road, List<MarkingSymbol> symbols)
        {
            if (symbols.Count == 0) return;
            var target = em.HasBuffer<MarkingSymbol>(road) ? em.GetBuffer<MarkingSymbol>(road) : em.AddBuffer<MarkingSymbol>(road);
            for (int i = 0; i < symbols.Count; i++) target.Add(symbols[i]);
            MarkingEdgeLines.EnsureLayout(em, road);
        }

        /// <summary>At a junction: the symbols on <paramref name="old"/> are on
        /// <paramref name="piece"/> now, which meets the junction in its place. One further away than
        /// the piece is long stays behind, for <see cref="LeaveOnRoad"/>.</summary>
        public static void Rename(EntityManager em, Entity node, Entity old, Entity piece)
        {
            if (!Has(em, node) || !RoadSurface.TryGet(em, piece, out var road)) return;
            var symbols = em.GetBuffer<MarkingSymbol>(node);
            for (int i = 0; i < symbols.Length; i++)
            {
                var symbol = symbols[i];
                if (symbol.edge != old || symbol.distanceM > road.length) continue;
                symbol.edge = piece;
                symbols[i] = symbol;
            }
        }

        /// <summary>The symbols of a junction that lie on a <paramref name="piece"/> of
        /// <paramref name="old"/> which does not meet the junction, or on the road it was joined into
        /// when the junction goes, belong to that road from now on.</summary>
        public static void LeaveOnRoad(EntityManager em, Entity node, Entity old, Entity piece, bool sameWay)
        {
            if (!em.Exists(node) || !Has(em, node)) return;
            if (!RoadSurface.TryGet(em, old, out var before) || !RoadSurface.TryGet(em, piece, out var after)) return;
            RoadLanes.Collect(em, piece, s_Lanes);
            var left = new List<MarkingSymbol>();
            var symbols = em.GetBuffer<MarkingSymbol>(node);
            for (int i = symbols.Length - 1; i >= 0; i--)
            {
                var symbol = symbols[i];
                if (symbol.edge != old || !TryMoveOnto(before, after, sameWay, ref symbol)) continue;
                symbol.edge = piece;
                left.Add(symbol);
                symbols.RemoveAt(i);
            }
            AddTo(em, piece, left);
        }

        /// <summary>For a road that runs the other way now, on the road itself or at one of its
        /// junctions: what was right is left, and the other end is the end.</summary>
        public static void Turn(EntityManager em, Entity owner, Entity edge)
        {
            if (!Has(em, owner)) return;
            var symbols = em.GetBuffer<MarkingSymbol>(owner);
            for (int i = 0; i < symbols.Length; i++)
            {
                var symbol = symbols[i];
                if (symbol.edge != edge) continue;
                symbol.lateralM = -symbol.lateralM;
                symbol.atEnd = !symbol.atEnd;
                symbols[i] = symbol;
            }
        }

        /// <summary>Whether the road has a lane where the symbol is. Only for a road whose lanes the
        /// game has worked out.</summary>
        public static bool HasLane(EntityManager em, in MarkingSymbol symbol)
        {
            RoadLanes.Collect(em, symbol.edge, s_Lanes);
            return RoadLanes.Find(s_Lanes, symbol.lateralM) >= 0;
        }
    }
}
