using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Rendering;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using Elevation = Game.Objects.Elevation;
using SubObject = Game.Objects.SubObject;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// Puts objects up at a road or track of the kind the game's SecondaryObjectSystem places
    /// there: Secondary, and owned by the road. SecondaryObjectReferencesSystem (Modification5)
    /// enters them in the road's list, and the game removes them with the road and whenever it
    /// rebuilds it. Main thread, never for previews (Temp).
    /// </summary>
    public static class RoadObjects
    {
        /// <summary>As SecondaryObjectSystem.CreateSecondaryObject works it out for an object of a
        /// road, <paramref name="height"/> metres above its surface.</summary>
        public static Elevation ElevationOf(EntityManager em, Entity edge, Entity composition, float height)
        {
            float road = em.HasComponent<Game.Net.Elevation>(edge) ? math.cmin(em.GetComponentData<Game.Net.Elevation>(edge).m_Elevation) : 0f;
            float elevation = road + height;
            if (road >= 0f && elevation >= -0.5f && elevation < 0f) elevation = 0f;
            CompositionFlags flags = em.GetComponentData<NetCompositionData>(composition).m_Flags;
            bool lowered = ((flags.m_Left | flags.m_Right) & CompositionFlags.Side.Lowered) != 0;
            return new Elevation(elevation, elevation < 0f && lowered ? ElevationFlags.Lowered : 0);
        }

        /// <summary>As the game makes an object of a road (SecondaryObjectSystem.
        /// CreateSecondaryObject). Without an <paramref name="elevation"/> it stands on the
        /// ground.</summary>
        public static Entity Make(EntityManager em, Entity owner, Entity prefab, Transform transform, Elevation? elevation)
        {
            // Through the array overload, as in JunctionSurfaceSystem.
            var one = new NativeArray<Entity>(1, Allocator.Temp);
            em.CreateEntity(em.GetComponentData<ObjectData>(prefab).m_Archetype, one);
            Entity made = one[0];
            one.Dispose();
            em.AddComponent<Secondary>(made);
            em.AddComponentData(made, new Owner(owner));
            if (elevation.HasValue) em.AddComponentData(made, elevation.Value);
            em.SetComponentData(made, new PrefabRef(prefab));
            em.SetComponentData(made, transform);
            if (em.HasComponent<PseudoRandomSeed>(made))
                em.SetComponentData(made, new PseudoRandomSeed((ushort)math.hash(transform.m_Position)));
            if (em.HasComponent<Native>(owner)) em.AddComponent<Native>(made);
            return made;
        }

        /// <summary>Whether a lane of a road is a driveway or the path to a building's door, which
        /// leave the road at its side.</summary>
        public static bool IsSideConnection(EntityManager em, Entity lane)
            => (em.HasComponent<Game.Net.CarLane>(lane) && (em.GetComponentData<Game.Net.CarLane>(lane).m_Flags & Game.Net.CarLaneFlags.SideConnection) != 0)
               || (em.HasComponent<Game.Net.PedestrianLane>(lane) && (em.GetComponentData<Game.Net.PedestrianLane>(lane).m_Flags & Game.Net.PedestrianLaneFlags.SideConnection) != 0);

        /// <summary>As the game removes an object of a road (SecondaryObjectSystem.
        /// RemoveUnusedOldSubObjects).</summary>
        public static void Remove(EntityManager em, Entity made)
        {
            em.RemoveComponent<Applied>(made);
            em.RemoveComponent<Created>(made);
            em.RemoveComponent<Updated>(made);
            em.AddComponent<Deleted>(made);
        }

        /// <summary>Whether an object or lane stands there for a line the player drew. An object is that
        /// only where it was put up: one that is elsewhere the game took for a light or sign of its own
        /// and moved (SecondaryObjectSystem.FindOldSecondaryObject), and it is that now.</summary>
        public static bool IsOfLine(EntityManager em, Entity entity)
            => em.HasComponent<LineObject>(entity)
               && (!em.HasComponent<Transform>(entity) || em.GetComponentData<Transform>(entity).Equals(em.GetComponentData<LineObject>(entity).place));

        /// <summary>A guardrail, fence or another lane with a mesh along a curve, made as the game makes
        /// a lane of a road's lines (SecondaryLaneSystem.CreateSecondaryLane). It goes, as those do,
        /// when the game rebuilds the road or junction.</summary>
        /// <param name="slot">The first of three path slots of the owner (MarkingSublanes).</param>
        public static Entity MakeLane(EntityManager em, Entity owner, Entity model, Bezier4x3 curve, int slot)
        {
            // Through the array overload, as in JunctionSurfaceSystem.
            var one = new NativeArray<Entity>(1, Allocator.Temp);
            em.CreateEntity(em.GetComponentData<NetLaneArchetypeData>(model).m_LaneArchetype, one);
            Entity lane = one[0];
            one.Dispose();
            em.AddComponent<Game.Net.SecondaryLane>(lane);
            em.AddComponentData(lane, new Owner(owner));
            em.AddComponentData(lane, default(Game.Net.Elevation));
            em.SetComponentData(lane, new PrefabRef(model));
            em.SetComponentData(lane, new Curve { m_Bezier = curve, m_Length = MathUtils.Length(curve) });
            em.SetComponentData(lane, new Lane
            {
                m_StartNode = new PathNode(new PathNode(owner, (ushort)slot), secondaryNode: true),
                m_MiddleNode = new PathNode(new PathNode(owner, (ushort)(slot + 1)), secondaryNode: true),
                m_EndNode = new PathNode(new PathNode(owner, (ushort)(slot + 2)), secondaryNode: true),
            });
            // The same seed everywhere, so a model that comes in several colours has one along the
            // whole road. The other switch is for a colour the player gives a single fence.
            if (em.HasComponent<PseudoRandomSeed>(lane)) em.SetComponentData(lane, new PseudoRandomSeed(1));
            if (em.HasBuffer<CustomMeshColor>(lane)) em.SetComponentEnabled<CustomMeshColor>(lane, false);
            return lane;
        }

        /// <summary>Everything that stands on an object, whatever stands on that included.</summary>
        public static void CollectChildren(EntityManager em, Entity parent, List<Entity> into)
        {
            if (!em.HasBuffer<SubObject>(parent)) return;
            var objects = em.GetBuffer<SubObject>(parent, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                Entity child = objects[i].m_SubObject;
                if (!em.Exists(child) || em.HasComponent<Deleted>(child) || !em.HasComponent<Owner>(child)
                    || em.GetComponentData<Owner>(child).m_Owner != parent) continue;
                into.Add(child);
                CollectChildren(em, child, into);
            }
        }

        /// <summary>Whether the road or point counts as lit. The game takes that from the road
        /// type; it switches the lights of lit roads only, and vehicles use their high beams on
        /// highways that are not.</summary>
        public static void SetLit(EntityManager em, Entity owner, bool lit)
        {
            if (!em.HasComponent<Road>(owner)) return;
            var road = em.GetComponentData<Road>(owner);
            var flags = lit
                ? (road.m_Flags | Game.Net.RoadFlags.IsLit) & ~Game.Net.RoadFlags.AlwaysLit
                : road.m_Flags & ~(Game.Net.RoadFlags.IsLit | Game.Net.RoadFlags.AlwaysLit);
            if (flags == road.m_Flags) return;
            road.m_Flags = flags;
            em.SetComponentData(owner, road);
        }
    }
}
