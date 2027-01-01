using System;
using System.Collections.Generic;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Emission;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The road types a roundabout can be made of: the one-way roads of the game's menus, as in the
    /// first game's Roundabout Builder (UINetInfoDropDown.IsEligible), and which of them suits a
    /// junction. The first game's builder does not look at the junction for that; the rule is that
    /// of section2change (InterchangeToolSystem.ChooseRingRoad, RampMatcher.PickClosest): as many
    /// lanes as the largest road there has in one direction, but two at least, and a highway for a
    /// highway. Main thread.
    /// </summary>
    internal sealed class RingRoadTypes
    {
        private const int kLeastLanes = 2;

        // Roads for a place or use of their own are never suggested. By name, as in section2change:
        // the game has nothing else to tell them by.
        private static readonly string[] s_Special =
        {
            "Bridge", "Harbor", "Quay", "Dam", "Gravel", "Public Transport", "Golden Gate", "Alley", "Pedestrian",
        };

        private readonly SystemBase _system;
        private readonly PrefabSystem _prefabs;
        private readonly EntityQuery _roads;
        private RoadTypeLayoutData _layouts;
        // Lanes in one direction by road type, for the types looked at since the last Refresh.
        private readonly Dictionary<Entity, int> _lanes = new Dictionary<Entity, int>();

        /// <summary>The types to pick from, in the order of the menus.</summary>
        public List<RoadTypeChoice> Choices { get; private set; } = new List<RoadTypeChoice>();

        /// <param name="roads">Made from <see cref="RoadTypeList.Roads"/>.</param>
        public RingRoadTypes(SystemBase system, PrefabSystem prefabs, EntityQuery roads, RoadTypeLayoutData layouts)
        {
            _system = system;
            _prefabs = prefabs;
            _roads = roads;
            _layouts = layouts;
        }

        /// <summary>Reads the types anew: the player unlocks roads, and road packs add some.</summary>
        public void Refresh()
        {
            var em = _system.EntityManager;
            _lanes.Clear();
            Choices = RoadTypeList.Collect(em, _prefabs, _roads).FindAll(road => IsOneWay(em, road.prefab));
        }

        private static bool IsOneWay(EntityManager em, Entity prefab)
            => em.HasComponent<RoadData>(prefab)
               && (em.GetComponentData<RoadData>(prefab).m_Flags & (Game.Prefabs.RoadFlags.DefaultIsForward | Game.Prefabs.RoadFlags.DefaultIsBackward)) != 0;

        /// <summary>Whether the traffic of a one-way type runs from the start of a road to its end.
        /// The type says so for the side of the road it was made for; one that is flipped for the
        /// other side runs the other way there (CompositionSelectSystem.GetHandednessFlags).</summary>
        public static bool RunsForward(EntityManager em, Entity prefab, bool leftHandTraffic)
        {
            bool forward = (em.GetComponentData<RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.DefaultIsForward) != 0;
            var geometry = em.GetComponentData<NetGeometryData>(prefab).m_Flags;
            bool otherSide = (geometry & Game.Net.GeometryFlags.IsLefthanded) != 0 != leftHandTraffic;
            return forward != (otherSide && (geometry & Game.Net.GeometryFlags.FlipCompositionHandedness) != 0);
        }

        /// <summary>The type for a ring round the junction; a road that meets there comes before
        /// others that suit as well. Entity.Null when there is no one-way road.</summary>
        public Entity Suggest(Entity junction)
        {
            var em = _system.EntityManager;
            _layouts.Update(_system);
            var meeting = new HashSet<Entity>();
            int lanes = 0;
            float width = 0f;
            bool highway = false;
            var connected = em.GetBuffer<ConnectedEdge>(junction, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!RouteUtils.IsRoad(em, edge) || !RouteUtils.Touches(em, edge, junction)) continue;
                Entity prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab;
                if (!RoadTypeList.CanBuild(em, prefab) || !meeting.Add(prefab)) continue;
                int here = LanesPerDirection(em, prefab);
                float wide = em.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth;
                if (here < lanes || (here == lanes && wide <= width)) continue;
                lanes = here;
                width = wide;
                highway = IsHighway(em, prefab);
            }

            lanes = math.max(lanes, kLeastLanes);
            Entity best = Entity.Null;
            var bestRank = default((int, int, int, int, float, int));
            for (int i = 0; i < Choices.Count; i++)
            {
                Entity prefab = Choices[i].prefab;
                if (!RoadTypeList.CanBuild(em, prefab)) continue;
                bool meets = meeting.Contains(prefab);
                string name = _prefabs.TryGetPrefab(prefab, out PrefabBase asset) ? asset.name : "";
                int own = LanesPerDirection(em, prefab);
                // The lowest wins. Of types that are equally close the one with more lanes, so that
                // the ring holds nobody up, then the narrower one, then the one with the shorter
                // name, which has no parking or other extras.
                var rank = (IsSpecial(name) && !meets ? 1 : 0, IsHighway(em, prefab) == highway ? 0 : 1, math.abs(own - lanes) * 2 - (own > lanes ? 1 : 0),
                    meets ? 0 : 1, em.GetComponentData<NetGeometryData>(prefab).m_DefaultWidth, name.Length);
                if (best != Entity.Null && rank.CompareTo(bestRank) >= 0) continue;
                best = prefab;
                bestRank = rank;
            }
            return best;
        }

        private static bool IsSpecial(string name) => Array.Exists(s_Special, part => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool IsHighway(EntityManager em, Entity prefab)
            => (em.GetComponentData<RoadData>(prefab).m_Flags & Game.Prefabs.RoadFlags.UseHighwayRules) != 0;

        private int LanesPerDirection(EntityManager em, Entity prefab)
        {
            if (_lanes.TryGetValue(prefab, out int known)) return known;
            if (!em.HasBuffer<NetGeometrySection>(prefab)) return 1;
            var flags = new CompositionFlags(CompositionFlags.General.Edge, (CompositionFlags.Side)0u, (CompositionFlags.Side)0u);
            var layout = new RoadTypeLayout(_layouts, em.GetBuffer<NetGeometrySection>(prefab, isReadOnly: true).AsNativeArray(), flags);
            int lanes = 0;
            for (int i = 0; i < layout.lanes.Count; i++)
                if (layout.lanes[i].IsDriving) lanes++;
            lanes = math.max(1, IsOneWay(em, prefab) ? lanes : (lanes + 1) / 2);
            _lanes[prefab] = lanes;
            return lanes;
        }
    }
}
