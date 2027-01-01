using System.Collections.Generic;
using Colossal.Mathematics;
using Game.City;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Picks the traffic light for a head TLM adds, by the game's own rules
    /// (SecondaryObjectSystem.CreateSecondaryObject, SecondaryObjectSystem.cs:3251-3361). A road
    /// names no traffic light but a stand-in (PlaceholderObject), and the game takes the variant of
    /// it that fits best: in the city's theme and climate, with lamps to the side the lanes are on, and with a
    /// reach (TrafficLightData.m_ReachOffset, from the tip of its arm) that the farthest of these
    /// lanes lies in. The variants come from the stand-in of the light that stands there, so a road
    /// pack with lights of its own gets those. Main thread.
    /// </summary>
    public sealed class SignalHeadPrefabs
    {
        // The stand-in of the game's own roads (StaticObjectPrefab).
        private const string kGameStandIn = "Traffic Sign Placeholder";
        private const TrafficLightType kVehicles = TrafficLightType.VehicleLeft | TrafficLightType.VehicleRight;
        private const TrafficLightType kCrossings = TrafficLightType.CrossingLeft | TrafficLightType.CrossingRight;

        private readonly EntityManager _em;
        private readonly PrefabSystem _prefabSystem;
        private readonly CityConfigurationSystem _city;
        private readonly EntityQuery _standIns;
        private readonly EntityQuery _climate;
        private readonly Dictionary<Entity, Entity> _standInOf = new Dictionary<Entity, Entity>();

        public SignalHeadPrefabs(World world)
        {
            _em = world.EntityManager;
            _prefabSystem = world.GetOrCreateSystemManaged<PrefabSystem>();
            _city = world.GetOrCreateSystemManaged<CityConfigurationSystem>();
            // The game gives every stand-in for signals an empty TrafficLightObject.
            _standIns = _em.CreateEntityQuery(ComponentType.ReadOnly<PlaceholderObjectElement>(), ComponentType.ReadOnly<TrafficLightData>());
            // Lies on a system of the game (SecondaryObjectSystem.cs:4463).
            _climate = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<GlobalSpawnableFilterData>()
                .WithOptions(EntityQueryOptions.IncludeSystems)
                .Build(_em);
        }

        /// <summary>After a load, which can bring other packs.</summary>
        public void Forget() => _standInOf.Clear();

        /// <summary>Whether it has lamps for vehicles.</summary>
        public bool IsForVehicles(Entity prefab)
            => _em.HasComponent<TrafficLightData>(prefab) && _em.HasComponent<ObjectGeometryData>(prefab)
               && (_em.GetComponentData<TrafficLightData>(prefab).m_Type & kVehicles) != 0;

        /// <summary>Whether it moves a barrier: the light the game puts at a level crossing.</summary>
        public bool HasBarrier(Entity prefab)
        {
            if (!_em.HasBuffer<SubMesh>(prefab)) return false;
            var meshes = _em.GetBuffer<SubMesh>(prefab, isReadOnly: true);
            for (int i = 0; i < meshes.Length; i++)
            {
                Entity mesh = meshes[i].m_SubMesh;
                if (!_em.HasBuffer<ProceduralBone>(mesh)) continue;
                var bones = _em.GetBuffer<ProceduralBone>(mesh, isReadOnly: true);
                for (int b = 0; b < bones.Length; b++)
                {
                    if (bones[b].m_Type == BoneType.TrafficBarrierDirection) return true;
                }
            }
            return false;
        }

        /// <summary>The traffic light for lanes that lie up to <paramref name="left"/> and
        /// <paramref name="right"/> metres to the two sides of a post (0: none on that side), one
        /// without lamps for pedestrians. Entity.Null when there is none.
        /// <paramref name="there"/>: the light that stands on the post.</summary>
        public Entity Choose(Entity there, float left, float right)
        {
            Entity prefab = Entity.Null;
            if (!HasBarrier(there)) prefab = Best(StandInOf(there), left, right);
            return prefab != Entity.Null ? prefab : Best(GameStandIn(), left, right);
        }

        private Entity Best(Entity standIn, float left, float right)
        {
            Entity best = Entity.Null;
            if (standIn == Entity.Null) return best;
            float bestMiss = float.MaxValue;
            var variants = _em.GetBuffer<PlaceholderObjectElement>(standIn, isReadOnly: true);
            for (int i = 0; i < variants.Length; i++)
            {
                Entity prefab = variants[i].m_Object;
                if (!IsForVehicles(prefab) || (_em.GetComponentData<TrafficLightData>(prefab).m_Type & kCrossings) != 0) continue;
                if (!Reaches(prefab, left, right, out float miss) || miss >= bestMiss) continue;
                if (!IsInTheme(prefab) || !IsInClimate(prefab) || HasBarrier(prefab) || !_em.GetComponentData<ObjectData>(prefab).m_Archetype.Valid) continue;
                bestMiss = miss;
                best = prefab;
            }
            return best;
        }

        /// <summary>Whether the game would let this light serve lanes at these distances, and by how
        /// many metres they lie outside its reach. A side it has and does not need counts as one
        /// more, as in the game's score.</summary>
        public bool Reaches(Entity prefab, float left, float right, out float miss)
        {
            var light = _em.GetComponentData<TrafficLightData>(prefab);
            Bounds3 bounds = _em.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
            miss = 0f;
            bool fits = ReachesSide((light.m_Type & TrafficLightType.VehicleLeft) != 0, -bounds.min.x, light.m_ReachOffset, left, ref miss);
            fits &= ReachesSide((light.m_Type & TrafficLightType.VehicleRight) != 0, bounds.max.x, light.m_ReachOffset, right, ref miss);
            return fits;
        }

        private static bool ReachesSide(bool has, float tip, Bounds1 reach, float lane, ref float miss)
        {
            if (!has)
            {
                miss += lane;
                return lane <= 0f;
            }
            float near = tip + reach.min, far = tip + reach.max;
            if (lane <= 0f) miss += 1f;
            miss += math.max(0f, math.max(near - lane, lane - far));
            return near <= math.max(lane, 1f);
        }

        /// <summary>Over which lanes the end of its arm is, in the distances of
        /// <see cref="Choose"/>: positive for lanes on the right side, negative for lanes on the
        /// left, 0 for a light without an arm.</summary>
        public float ArmEnd(Entity prefab)
        {
            var type = _em.GetComponentData<TrafficLightData>(prefab).m_Type & kVehicles;
            if (type == kVehicles) return 0f;
            Bounds3 bounds = _em.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
            return type == TrafficLightType.VehicleRight ? bounds.max.x : bounds.min.x;
        }

        // As SecondaryObjectSystem.CheckRequirements, where the city's theme is the only
        // requirement a road object can meet. The requirements of a group are alternatives.
        private bool IsInTheme(Entity prefab)
        {
            if (!_em.HasBuffer<ObjectRequirementElement>(prefab)) return true;
            var requirements = _em.GetBuffer<ObjectRequirementElement>(prefab, isReadOnly: true);
            int group = -1;
            bool met = true;
            for (int i = 0; i < requirements.Length; i++)
            {
                var requirement = requirements[i];
                if ((requirement.m_Type & ObjectRequirementType.SelectOnly) != 0) continue;
                if (requirement.m_Group != group)
                {
                    if (!met) break;
                    group = requirement.m_Group;
                    met = false;
                }
                met |= requirement.m_Requirement != Entity.Null && requirement.m_Requirement == _city.defaultTheme;
            }
            return met;
        }

        private bool IsInClimate(Entity prefab)
        {
            if (!_em.HasComponent<SpawnableObjectData>(prefab)) return false;
            var variant = _em.GetComponentData<SpawnableObjectData>(prefab);
            return !_climate.TryGetSingleton(out GlobalSpawnableFilterData climate) || climate.IsAllowed(in variant);
        }

        /// <summary>The stand-in this light is a variant of; the one with the most lights when
        /// there are several, or Entity.Null.</summary>
        private Entity StandInOf(Entity prefab)
        {
            if (_standInOf.TryGetValue(prefab, out Entity known)) return known;
            Entity best = Entity.Null;
            int bestCount = 0;
            using var standIns = _standIns.ToEntityArray(Allocator.Temp);
            for (int s = 0; s < standIns.Length; s++)
            {
                var variants = _em.GetBuffer<PlaceholderObjectElement>(standIns[s], isReadOnly: true);
                bool isVariant = false;
                int count = 0;
                for (int i = 0; i < variants.Length; i++)
                {
                    isVariant |= variants[i].m_Object == prefab;
                    if (IsForVehicles(variants[i].m_Object)) count++;
                }
                if (!isVariant || count <= bestCount) continue;
                bestCount = count;
                best = standIns[s];
            }
            _standInOf[prefab] = best;
            return best;
        }

        private Entity GameStandIn()
            => _prefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), kGameStandIn), out PrefabBase prefab)
               && _prefabSystem.TryGetEntity(prefab, out Entity entity) && _em.HasBuffer<PlaceholderObjectElement>(entity)
                ? entity : Entity.Null;
    }
}
