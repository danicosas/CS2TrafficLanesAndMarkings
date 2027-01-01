using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The painted apron of a roundabout made of roads: a band of TLM's red paint along the inner
    /// edge of the ring. It consists of ordinary fills of the marking editor, one on each road of
    /// the ring and one at each junction between two of them, so the player finds them there, can
    /// give them another look and can delete them.
    ///
    /// The middle of a ring is open ground, and fills are anchored to the dots of the editor. So the
    /// band hangs on the dots of the ring's own roads: those of the first and the last row along the
    /// road, and at a junction those where the two roads meet it. Its long sides bend with the road
    /// (AreaEdgeKind.Arc). Where the ring has a strip for parking on its inner side, which stays
    /// empty because parking is banned on the ring, the band is that strip. Where it has none it
    /// lies beside the innermost lane, on the shoulder or the sidewalk; beyond the lane the editor
    /// has no dots of its own, so there the dots on the far side of that lane are moved over it
    /// (MarkingPointOffset), as the player could do by hand. Main thread.
    /// </summary>
    public static class RingApron
    {
        // The slot of FillSurfaces.kRedBusLane in MarkingAreaEmissionSystem: thin red paint, the
        // colour of the brick or concrete aprons of real roundabouts.
        private const int kStyle = 6;
        // A parking strip narrower than this is none, in metres.
        private const float kLeastStripM = 1f;
        // How wide the band is beside the lane, and the least it is worth painting.
        private const float kBesideLaneM = 2f;
        private const float kLeastBandM = 0.5f;
        // Two roads whose dots are closer together than this meet without a junction between them.
        private const float kNoGapM = 1f;

        /// <summary>Which dots of a road the band lies between: those at the edge of the innermost
        /// lane, and those on the ring's inner side, moved by <see cref="offsetM"/>.</summary>
        private struct Band
        {
            public int laneGap;
            public int innerGap;
            public float offsetM;
        }

        /// <summary>Paints the band along a ring (RouteUtils.IsOneWayRing). Returns how many fills
        /// it drew.</summary>
        public static int Paint(EntityManager em, Route ring)
        {
            float2 centre = float2.zero;
            for (int i = 0; i < ring.nodes.Count; i++) centre += em.GetComponentData<Node>(ring.nodes[i]).m_Position.xz;
            centre /= math.max(1, ring.nodes.Count);

            var bands = new Dictionary<Entity, Band>();
            for (int i = 0; i < ring.edges.Count; i++)
                if (TryFindBand(em, ring.edges[i], centre, out Band band)) bands.Add(ring.edges[i], band);

            int painted = 0;
            foreach (var road in bands) if (PaintRoad(em, road.Key, road.Value)) painted++;
            for (int i = 0; i < ring.nodes.Count; i++)
            {
                if (!RouteUtils.EdgesAt(ring, ring.nodes[i], out Entity before, out Entity after)) continue;
                if (bands.TryGetValue(before, out Band first) && bands.TryGetValue(after, out Band second)
                    && PaintJunction(em, ring.nodes[i], before, first, after, second)) painted++;
            }
            return painted;
        }

        /// <summary>False when the road leaves no room for a band on its inner side.</summary>
        private static bool TryFindBand(EntityManager em, Entity edge, float2 centre, out Band band)
        {
            band = default;
            var gaps = new List<(int gap, float f)>();
            if (!MarkingEndpointExtractor.TryGetRoadLayout(em, edge, gaps, out _)
                || !MarkingEdgeLineExtractor.TryGetWidth(em, edge, out float width)) return false;
            var start = em.GetComponentData<EdgeGeometry>(edge).m_Start;
            bool innerIsLeft = math.distancesq(centre, start.m_Left.a.xz) < math.distancesq(centre, start.m_Right.a.xz);

            // How far each dot is from the edge of the road on the inner side.
            var lanes = new List<(int gap, float at)>();
            (int gap, float at) strip = (-1, float.MaxValue);
            for (int i = 0; i < gaps.Count; i++)
            {
                float at = (innerIsLeft ? gaps[i].f : 1f - gaps[i].f) * width;
                if (gaps[i].gap < MarkingEndpointExtractor.kExtendedGapBase) lanes.Add((gaps[i].gap, at));
                else if (at < strip.at) strip = (gaps[i].gap, at);
            }
            if (lanes.Count < 2) return false;
            lanes.Sort((a, b) => a.at.CompareTo(b.at));
            band.laneGap = lanes[0].gap;
            if (strip.gap >= 0 && lanes[0].at - strip.at >= kLeastStripM)
            {
                band.innerGap = strip.gap;
                return true;
            }

            float across = lanes[1].at - lanes[0].at;
            float wide = math.min(math.min(kBesideLaneM, lanes[0].at), MarkingPointOffset.kMaxOffsetM - across);
            if (wide < kLeastBandM) return false;
            band.innerGap = lanes[1].gap;
            // Positive to the right of the road, which is away from an inner side on the left.
            band.offsetM = innerIsLeft ? -(across + wide) : across + wide;
            return true;
        }

        private static bool PaintRoad(EntityManager em, Entity edge, Band band)
        {
            const int kLast = MarkingEndpointExtractor.kEndRow * MarkingEndpointExtractor.kRowStride;
            if (!AddFill(em, edge,
                (edge, band.laneGap, 0f, AreaEdgeKind.Arc),
                (edge, kLast + band.laneGap, 0f, AreaEdgeKind.Straight),
                (edge, kLast + band.innerGap, band.offsetM, AreaEdgeKind.Arc),
                (edge, band.innerGap, band.offsetM, AreaEdgeKind.Straight))) return false;
            MarkingRoadDrawing.Touch(em, edge);
            return true;
        }

        private static bool PaintJunction(EntityManager em, Entity node, Entity before, Band first, Entity after, Band second)
        {
            var dots = MarkingEndpointExtractor.Extract(em, node);
            int from = FindDot(dots, before, first.laneGap), to = FindDot(dots, after, second.laneGap);
            if (from < 0 || to < 0 || math.distance(dots[from].position.xz, dots[to].position.xz) < kNoGapM) return false;
            if (!AddFill(em, node,
                (before, first.laneGap, 0f, AreaEdgeKind.Arc),
                (after, second.laneGap, 0f, AreaEdgeKind.Straight),
                (after, second.innerGap, second.offsetM, AreaEdgeKind.Arc),
                (before, first.innerGap, first.offsetM, AreaEdgeKind.Straight))) return false;
            // As the editor does when the player first draws at a junction: its markings from the
            // traffic rules stay.
            if (!em.HasComponent<MarkingNodeSettings>(node)) em.AddComponentData(node, new MarkingNodeSettings { autoMode = MarkingAutoMode.Automatic });
            em.MarkUpdated(node);
            return true;
        }

        private static int FindDot(List<MarkingEndpoint> dots, Entity edge, int gap) => dots.FindIndex(dot => dot.edge == edge && dot.gapIndex == gap);

        /// <summary>Adds a fill with these dots for corners, moved by the offsets given, to a road
        /// or a junction. False, and nothing changed, when it has not got all of them.</summary>
        private static bool AddFill(EntityManager em, Entity owner, params (Entity edge, int gap, float offsetM, AreaEdgeKind next)[] corners)
        {
            var dots = MarkingEndpointExtractor.Extract(em, owner);
            var vertices = new MarkingAreaVertex[corners.Length];
            for (int i = 0; i < corners.Length; i++)
            {
                int dot = FindDot(dots, corners[i].edge, corners[i].gap);
                if (dot < 0) return false;
                vertices[i] = new MarkingAreaVertex
                {
                    kind = AreaAnchorKind.LaneEndpoint,
                    refIndex = dot,
                    edgeToNext = corners[i].next,
                    refEdgeA = corners[i].edge,
                    refGap = corners[i].gap,
                    refPos = MarkingEndpointExtractor.AtOffset(dots[dot], corners[i].offsetM),
                };
            }

            for (int i = 0; i < corners.Length; i++)
            {
                if (corners[i].offsetM == 0f) continue;
                var offsets = em.HasBuffer<MarkingPointOffset>(owner) ? em.GetBuffer<MarkingPointOffset>(owner) : em.AddBuffer<MarkingPointOffset>(owner);
                offsets.Add(new MarkingPointOffset { edge = corners[i].edge, gapIndex = corners[i].gap, offsetM = corners[i].offsetM });
            }
            if (!em.HasBuffer<MarkingArea>(owner)) em.AddBuffer<MarkingArea>(owner);
            if (!em.HasBuffer<MarkingAreaVertex>(owner)) em.AddBuffer<MarkingAreaVertex>(owner);
            var stored = em.GetBuffer<MarkingAreaVertex>(owner);
            int first = stored.Length;
            for (int i = 0; i < vertices.Length; i++) stored.Add(vertices[i]);
            em.GetBuffer<MarkingArea>(owner).Add(new MarkingArea
            {
                styleId = kStyle,
                visible = true,
                firstVertex = first,
                vertexCount = vertices.Length,
                fillKind = MarkingFillKind.Surface,
                fillAngleDeg = MarkingArea.kDefaultFillAngleDeg,
                fillSpacingM = MarkingArea.kDefaultFillSpacingM,
                fillLineStyle = (int)MarkingStyle.Solid,
            });
            return true;
        }
    }
}
