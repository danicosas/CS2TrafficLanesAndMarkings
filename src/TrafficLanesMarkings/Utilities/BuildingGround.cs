using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The ground a building keeps for its own roads (Edit Network, Unlock): its lot, the lots of
    /// its upgrades, and what else of it stands solid. A road or junction there that is not the
    /// building's is refused by the game at every change, the test being the one of
    /// Net.ValidationHelpers (ObjectIterator.CheckOverlap). For the roads of the building the game
    /// leaves the test out, so it has to be made before they are let go. Main thread.
    /// </summary>
    public static class BuildingGround
    {
        /// <summary>One solid part, seen from above.</summary>
        public struct Part
        {
            public Quad2 corners;
            public Bounds2 bounds;
            /// <summary>From its lowest to its highest point in the world.</summary>
            public Bounds1 heights;
            public CollisionMask mask;
            /// <summary>It may stand on the parts of a road that are free for it, such as a wide
            /// median.</summary>
            public bool fitsOnRoads;
        }

        /// <summary>Adds the parts of the building, of its upgrades and of what stands on
        /// it.</summary>
        public static void Collect(EntityManager em, Entity holder, ref ComponentLookup<CollisionVolumeData> volumes, List<Part> parts)
        {
            AddParts(em, holder, ref volumes, parts);
            if (em.TryGetBuffer(holder, true, out DynamicBuffer<Game.Objects.SubObject> objects))
                for (int i = 0; i < objects.Length; i++) Collect(em, objects[i].m_SubObject, ref volumes, parts);
            if (em.TryGetBuffer(holder, true, out DynamicBuffer<Game.Buildings.InstalledUpgrade> upgrades))
                for (int i = 0; i < upgrades.Length; i++) Collect(em, upgrades[i].m_Upgrade, ref volumes, parts);
        }

        /// <summary>Whether the road itself, without its ends, meets one of the parts.</summary>
        public static bool MeetsRoad(EntityManager em, Entity road, List<Part> parts)
        {
            if (!em.TryGetComponent(road, out Composition composition) || !em.TryGetComponent(composition.m_Edge, out NetCompositionData data)
                || !em.TryGetComponent(road, out EdgeGeometry geometry)) return false;
            var ends = em.GetComponentData<Edge>(road);
            var mask = NetUtils.GetCollisionMask(data, true);
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                Bounds2 overlap = default;
                if (CanMeet(part, mask, geometry.m_Bounds)
                    && Game.Net.ValidationHelpers.Intersect(ends, Entity.Null, geometry, float2.zero, part.corners, part.bounds, data,
                        FreeAreas(em, part, composition.m_Edge), ref overlap)) return true;
            }
            return false;
        }

        /// <summary>Whether the surface of the junction at one end of the road meets one of the
        /// parts, as far as it belongs to this road.</summary>
        public static bool MeetsRoadEnd(EntityManager em, Entity road, Entity node, List<Part> parts)
        {
            if (!em.TryGetComponent(road, out Composition composition)) return false;
            bool atStart = em.GetComponentData<Edge>(road).m_Start == node;
            Entity surface = atStart ? composition.m_StartNode : composition.m_EndNode;
            if (!em.TryGetComponent(surface, out NetCompositionData data)
                || !em.TryGetComponent(road, out StartNodeGeometry start) || !em.TryGetComponent(road, out EndNodeGeometry end)) return false;
            var geometry = atStart ? start.m_Geometry : end.m_Geometry;
            var mask = NetUtils.GetCollisionMask(data, true);
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                Bounds2 overlap = default;
                if (CanMeet(part, mask, geometry.m_Bounds)
                    && Game.Net.ValidationHelpers.Intersect(node, Entity.Null, geometry, float2.zero, part.corners, part.bounds, data,
                        FreeAreas(em, part, surface), ref overlap)) return true;
            }
            return false;
        }

        /// <summary>On the ground nothing may share a place with the other; off it, only what is
        /// at another height.</summary>
        private static bool CanMeet(Part part, CollisionMask road, Bounds3 surface)
            => CommonUtils.ExclusiveGroundCollision(road, part.mask)
               || ((road & part.mask) != 0 && MathUtils.Intersect(surface.y, part.heights));

        private static DynamicBuffer<NetCompositionArea> FreeAreas(EntityManager em, Part part, Entity composition)
            => part.fitsOnRoads && em.HasBuffer<NetCompositionArea>(composition) ? em.GetBuffer<NetCompositionArea>(composition, true) : default;

        private static void AddParts(EntityManager em, Entity holder, ref ComponentLookup<CollisionVolumeData> volumes, List<Part> parts)
        {
            if (em.HasComponent<Deleted>(holder) || em.HasComponent<Overridden>(holder)
                || !em.TryGetComponent(holder, out PrefabRef prefabRef) || !em.TryGetComponent(holder, out Game.Objects.Transform transform)
                || !em.TryGetComponent(prefabRef.m_Prefab, out ObjectGeometryData geometry)) return;
            Entity prefab = prefabRef.m_Prefab;
            geometry = Game.Objects.ObjectUtils.GetCollisionGeometry(prefab, geometry, ref volumes);
            // Trees and the like give way to a road.
            const Game.Objects.GeometryFlags kGivesWay = Game.Objects.GeometryFlags.Overridable | Game.Objects.GeometryFlags.DeleteOverridden;
            if ((geometry.m_Flags & kGivesWay) == Game.Objects.GeometryFlags.Overridable) return;
            if ((geometry.m_Flags & Game.Objects.GeometryFlags.IgnoreSecondaryCollision) != 0 && em.HasComponent<Game.Objects.Secondary>(holder)) return;

            var part = new Part
            {
                mask = em.TryGetComponent(holder, out Game.Objects.Elevation elevation)
                    ? Game.Objects.ObjectUtils.GetCollisionMask(geometry, elevation, true)
                    : Game.Objects.ObjectUtils.GetCollisionMask(geometry, true),
                fitsOnRoads = !em.TryGetComponent(prefab, out BuildingData building) || (building.m_Flags & BuildingFlags.CanBeOnRoadArea) != 0,
            };
            if (part.mask == 0) return;

            var bounds = geometry.m_Bounds;
            if ((geometry.m_Flags & Game.Objects.GeometryFlags.IgnoreBottomCollision) != 0) bounds.min.y = math.max(bounds.min.y, 0f);
            if (Game.Objects.ObjectUtils.GetStandingLegCount(geometry, out int legs))
            {
                // It stands on legs or on a smaller foot; only these are on the ground.
                if ((geometry.m_Flags & Game.Objects.GeometryFlags.IgnoreLegCollision) == 0)
                {
                    float2 half = geometry.m_LegSize.xz * 0.5f;
                    var leg = new Bounds3(new float3(-half.x, bounds.min.y, -half.y), new float3(half.x, geometry.m_LegSize.y, half.y));
                    for (int i = 0; i < legs; i++)
                        AddPart(part, Game.Objects.ObjectUtils.GetStandingLegPosition(geometry, transform, i), transform.m_Rotation, leg, parts);
                }
                bounds.min.y = geometry.m_LegSize.y;
                part.mask &= ~(CollisionMask.OnGround | CollisionMask.ExclusiveGround);
            }
            AddPart(part, transform.m_Position, transform.m_Rotation, bounds, parts);
        }

        private static void AddPart(Part part, float3 position, quaternion rotation, Bounds3 bounds, List<Part> parts)
        {
            var corners = Game.Objects.ObjectUtils.CalculateBaseCorners(position, rotation, bounds);
            part.corners = corners.xz;
            part.bounds = MathUtils.Bounds(corners).xz;
            part.heights = bounds.y + position.y;
            parts.Add(part);
        }
    }
}
