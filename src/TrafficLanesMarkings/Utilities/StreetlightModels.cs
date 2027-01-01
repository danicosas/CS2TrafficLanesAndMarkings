using System;
using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The streetlights that are installed, the game's and those of asset packs: every object
    /// with the game's Street Light Object part (StreetLightData), which is what makes the road
    /// switch it on at dusk. Left out: stand-ins, which the game replaces with one of several
    /// models; traffic lights with a lamp on them; poles that hold up wires; and lights made for
    /// the wall or roof of a building or for a tunnel. Main thread.
    /// </summary>
    public sealed class StreetlightModels : DressingModels
    {
        // Parts of the names of lights that need something to hang on.
        private static readonly string[] kHanging = { "wall", "roof", "tunnel" };

        // An arm has to reach this much further, in metres, than the model does towards +Z, where
        // the game's own models have it.
        private const float kArmMargin = 0.25f;

        /// <summary>For the system's GetEntityQuery. Leaves out models whose asset is missing:
        /// their PrefabData is switched off. TLM's copies of models for the objects of lines are none to
        /// pick.</summary>
        public static EntityQueryDesc Query => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<StreetLightData>(), ComponentType.ReadOnly<ObjectData>() },
            None = new[] { ComponentType.ReadOnly<PlaceholderObjectData>(), ComponentType.ReadOnly<TrafficLightData>(), ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<ScaledModel>() },
        };

        /// <param name="query">Made from <see cref="Query"/>.</param>
        public StreetlightModels(EntityManager em, PrefabSystem prefabs, EntityQuery query) : base(em, prefabs, query)
        {
        }

        /// <summary>Whether a light of this model is a streetlight and nothing else, so it can go
        /// or change its model. The wires of a tram line hang on some.</summary>
        public static bool IsPole(EntityManager em, Entity prefab)
            => em.HasComponent<StreetLightData>(prefab) && !em.HasComponent<TrafficLightData>(prefab) && !em.HasBuffer<SubLane>(prefab);

        /// <summary>Whether the game can put up a light of this model.</summary>
        public static bool CanPlace(EntityManager em, Entity prefab)
            => prefab != Entity.Null && em.Exists(prefab) && em.HasComponent<PrefabData>(prefab) && em.IsComponentEnabled<PrefabData>(prefab)
               && IsPole(em, prefab) && em.HasComponent<ObjectData>(prefab) && em.GetComponentData<ObjectData>(prefab).m_Archetype.Valid;

        protected override bool CanPlace(Entity prefab) => CanPlace(_em, prefab);

        // The game's editor can give the part to a marker as well, which cannot be seen.
        protected override bool IsOffered(PrefabBase model) => model is StaticObjectPrefab && !Hangs(model.name);

        /// <summary>The models to pick from, by name.</summary>
        public List<RoadTypeChoice> Collect() => Collect(null);

        private static bool Hangs(string name)
        {
            foreach (string part in kHanging)
                if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>The model the road type has at one place across its roads. Where it has no light
        /// at that place, that of another one it has along the road, a path lamp last. Entity.Null
        /// for a type without streetlights.</summary>
        /// <param name="light">From StreetlightPlaces.TryGetPlace.</param>
        /// <param name="standing">The streetlights that stand on the road, whose style is kept; null
        /// to only learn whether there is a model.</param>
        public static Entity OfRoadType(EntityManager em, Entity composition, Entity light, List<Entity> standing)
        {
            Entity model = Resolve(em, light, standing);
            if (model != Entity.Null || !em.HasBuffer<NetCompositionObject>(composition)) return model;
            Entity pathLamp = Entity.Null;
            var objects = em.GetBuffer<NetCompositionObject>(composition, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                model = Resolve(em, objects[i].m_Prefab, standing);
                if (model == Entity.Null) continue;
                if (em.GetComponentData<StreetLightData>(objects[i].m_Prefab).m_Layer == StreetLightLayer.Default) return model;
                if (pathLamp == Entity.Null) pathLamp = model;
            }
            return pathLamp;
        }

        /// <summary>The model a light of a road type stands for: itself, or of the models of a
        /// stand-in the one that stands on the road already, else one of the same style as a light
        /// there (the game keeps a road to one style, a Randomization Group), else the first.
        /// Entity.Null when none can be put up.</summary>
        private static Entity Resolve(EntityManager em, Entity light, List<Entity> standing)
        {
            if (light == Entity.Null || !IsPole(em, light)) return Entity.Null;
            if (!em.HasBuffer<PlaceholderObjectElement>(light)) return CanPlace(em, light) ? light : Entity.Null;
            Entity first = Entity.Null, alike = Entity.Null;
            var models = em.GetBuffer<PlaceholderObjectElement>(light, isReadOnly: true);
            for (int i = 0; i < models.Length; i++)
            {
                Entity model = models[i].m_Object;
                if (!CanPlace(em, model)) continue;
                if (first == Entity.Null) first = model;
                if (standing == null) continue;
                Entity style = StyleOf(em, model);
                for (int k = 0; k < standing.Count; k++)
                {
                    Entity prefab = em.GetComponentData<PrefabRef>(standing[k]).m_Prefab;
                    if (prefab == model) return model;
                    if (alike == Entity.Null && style != Entity.Null && StyleOf(em, prefab) == style) alike = model;
                }
            }
            return alike != Entity.Null ? alike : first;
        }

        private static Entity StyleOf(EntityManager em, Entity prefab)
            => em.HasComponent<SpawnableObjectData>(prefab) ? em.GetComponentData<SpawnableObjectData>(prefab).m_RandomizationGroup : Entity.Null;

        /// <summary>Which way the arm of a model points, in radians from its own +Z towards its
        /// +X. The game's lights with one arm have it at +Z, those with two along X; other models
        /// are measured. 0 for one without an arm.</summary>
        public static float ArmAngle(EntityManager em, Entity prefab)
        {
            if (!em.HasComponent<ObjectGeometryData>(prefab)) return 0f;
            Bounds3 bounds = em.GetComponentData<ObjectGeometryData>(prefab).m_Bounds;
            float best = bounds.max.z + kArmMargin;
            float angle = 0f;
            if (bounds.max.x > best) { best = bounds.max.x; angle = math.PI * 0.5f; }
            if (-bounds.min.x > best) { best = -bounds.min.x; angle = -math.PI * 0.5f; }
            if (-bounds.min.z > best) angle = math.PI;
            return angle;
        }
    }
}
