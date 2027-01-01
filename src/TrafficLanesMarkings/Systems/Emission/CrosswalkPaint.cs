using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// The rules behind the crosswalk setting of a road (<see cref="MarkingApproach"/> on the
    /// junction's node): which crosswalks the game paints, which road each one crosses, whether
    /// the game's paint is hidden there, and which pattern TLM paints instead. What hides the
    /// paint is <see cref="CrosswalkPaintSystem"/>; what paints the pattern is
    /// <see cref="AutoMarkingSystem"/>.
    /// </summary>
    public static class CrosswalkPaint
    {
        /// <summary>One piece of a crosswalk the game paints, and the road it crosses.</summary>
        public struct Crossing
        {
            public Entity lane;
            public Entity road;
        }

        /// <summary>The pieces of the crosswalks the game paints at a junction of the city. A
        /// crossing without paint has the Unsafe flag: the mesh of a crosswalk lane is only drawn
        /// on a safe one (BatchInstanceSystem, SubMeshFlags.RequireSafe).</summary>
        public static void CollectCrossings(EntityManager em, Entity node, List<Crossing> into)
        {
            into.Clear();
            if (node == Entity.Null || !em.HasBuffer<SubLane>(node) || !em.HasBuffer<ConnectedEdge>(node)) return;
            var subLanes = em.GetBuffer<SubLane>(node, isReadOnly: true);
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity lane = subLanes[i].m_SubLane;
                if (!em.HasComponent<PedestrianLane>(lane) || !em.HasComponent<Curve>(lane) || em.HasComponent<Deleted>(lane)) continue;
                var flags = em.GetComponentData<PedestrianLane>(lane).m_Flags;
                if ((flags & (PedestrianLaneFlags.Crosswalk | PedestrianLaneFlags.Unsafe)) != PedestrianLaneFlags.Crosswalk) continue;

                float2 middle = MathUtils.Position(em.GetComponentData<Curve>(lane).m_Bezier, 0.5f).xz;
                Entity crossed = Entity.Null;
                float best = float.MaxValue;
                for (int j = 0; j < connected.Length; j++)
                {
                    Entity road = connected[j].m_Edge;
                    if (!em.HasComponent<Edge>(road) || !em.HasComponent<EdgeGeometry>(road)) continue;
                    var ends = em.GetComponentData<Edge>(road);
                    if (ends.m_Start != node && ends.m_End != node) continue;
                    if (IsNearer(em.GetComponentData<EdgeGeometry>(road), ends.m_End == node, middle, ref best)) crossed = road;
                }
                if (crossed != Entity.Null) into.Add(new Crossing { lane = lane, road = crossed });
            }
        }

        /// <summary>The road a crosswalk lane crosses, one of the <paramref name="roads"/> of its
        /// junction. A crosswalk can be split into pieces at medians, so it is matched to a road
        /// by where it is: the road whose junction-side cap is nearest to
        /// <paramref name="middle"/>, the middle of the piece. <paramref name="atEnd"/>: the road
        /// has its end at the junction, not its start. Entity.Null when no road has
        /// geometry.</summary>
        public static Entity CrossedRoad(EdgeIterator roads, float2 middle, ref ComponentLookup<EdgeGeometry> geometries, out bool atEnd)
        {
            Entity nearest = Entity.Null;
            atEnd = false;
            float best = float.MaxValue;
            while (roads.GetNext(out EdgeIteratorValue road))
            {
                if (!geometries.TryGetComponent(road.m_Edge, out var geometry)) continue;
                if (!IsNearer(geometry, road.m_End, middle, ref best)) continue;
                nearest = road.m_Edge;
                atEnd = road.m_End;
            }
            return nearest;
        }

        /// <summary>Whether the cap of a road at the junction is nearer to
        /// <paramref name="middle"/> than <paramref name="best"/>, which then becomes its
        /// distance.</summary>
        private static bool IsNearer(in EdgeGeometry geometry, bool atEnd, float2 middle, ref float best)
        {
            Line2.Segment cap = atEnd
                ? new Line2.Segment(geometry.m_End.m_Left.d.xz, geometry.m_End.m_Right.d.xz)
                : new Line2.Segment(geometry.m_Start.m_Left.a.xz, geometry.m_Start.m_Right.a.xz);
            float distance = MathUtils.Distance(cap, middle, out _);
            if (distance >= best) return false;
            best = distance;
            return true;
        }

        /// <summary>The road's settings; none (its <c>edge</c> is Entity.Null) for a road without
        /// an entry.</summary>
        public static MarkingApproach SettingOf(DynamicBuffer<MarkingApproach> approaches, Entity road)
        {
            if (road != Entity.Null)
                for (int i = 0; i < approaches.Length; i++)
                    if (approaches[i].edge == road) return approaches[i];
            return default;
        }

        /// <summary>Whether a road with this setting has no crosswalk paint at all, the game's or
        /// TLM's.</summary>
        public static bool IsSwitchedOff(in MarkingApproach setting)
            => (setting.flags & MarkingApproachFlags.HideCrosswalkPaint) != 0;

        /// <summary>The pattern TLM paints across a road with this setting. GamePaint for none:
        /// nothing is chosen, the paint is hidden, or the pattern's picture could not be
        /// loaded.</summary>
        public static CrosswalkStyle PatternOf(in MarkingApproach setting, CrosswalkCloneSystem clones)
            => !IsSwitchedOff(setting) && clones.CanPaint(setting.crosswalk) ? setting.crosswalk : CrosswalkStyle.GamePaint;

        /// <summary>Whether the game's paint is hidden across a road with this setting: it is
        /// switched off, or TLM paints a pattern there.</summary>
        public static bool IsHidden(in MarkingApproach setting, CrosswalkCloneSystem clones)
            => IsSwitchedOff(setting) || PatternOf(setting, clones) != CrosswalkStyle.GamePaint;
    }
}
