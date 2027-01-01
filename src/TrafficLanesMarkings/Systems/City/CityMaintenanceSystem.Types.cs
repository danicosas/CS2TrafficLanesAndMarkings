using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    // "Remove now" on the City tools tab: every vehicle of the ticked kinds, removed like the
    // vehicles of Clear traffic. Pedestrians are tagged Deleted too, which is what the game's
    // own debug tool does (DebugSystem.cs:3415); Game.Creatures.ReferencesSystem then takes
    // them off their citizens. Which vehicles count is Traffic Utils' choice: nothing that has
    // not come out of its building yet (Unspawned), because such a vehicle is sent again at once.
    public partial class CityMaintenanceSystem
    {
        private EntityQuery _anyVehicleQuery;
        private EntityQuery _walkingQuery;

        private void CreateTypeQueries()
        {
            _anyVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Vehicle>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Unspawned>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // Someone in a vehicle goes or stays with it.
            _walkingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Human>(), ComponentType.ReadOnly<InterpolatedTransform>() },
                None = new[]
                {
                    ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.ReadOnly<Unspawned>(),
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                },
            });
        }

        /// <summary>Removes everything of these kinds. Returns how many vehicles and people
        /// that was.</summary>
        private int RemoveTypes(TrafficTypes types)
        {
            int removed = 0;
            using (var vehicles = new NativeList<Entity>(1024, Allocator.Temp))
            {
                CollectVehicles(types, vehicles);
                removed += DeleteVehicles(vehicles.AsArray());
            }
            if ((types & TrafficTypes.Pedestrians) != 0)
            {
                removed += _walkingQuery.CalculateEntityCount();
                EntityManager.AddComponent<Deleted>(_walkingQuery);
            }
            return removed;
        }

        private void CollectVehicles(TrafficTypes types, NativeList<Entity> into)
        {
            using var chunks = _anyVehicleQuery.ToArchetypeChunkArray(Allocator.Temp);
            EntityTypeHandle entityType = GetEntityTypeHandle();
            for (int i = 0; i < chunks.Length; i++)
            {
                TrafficTypes type = TrafficTypeUtils.OfVehicles(chunks[i]);
                bool rail = type == TrafficTypes.Trains;
                if (!rail && (types & type) == 0) continue;
                NativeArray<Entity> entities = chunks[i].GetNativeArray(entityType);
                for (int j = 0; j < entities.Length; j++)
                {
                    if (rail)
                    {
                        Entity prefab = EntityManager.GetComponentData<PrefabRef>(entities[j]).m_Prefab;
                        TrafficTypes onRails = EntityManager.HasComponent<TrainData>(prefab)
                            ? TrafficTypeUtils.Rail(EntityManager.GetComponentData<TrainData>(prefab))
                            : type;
                        if ((types & onRails) == 0) continue;
                    }
                    into.Add(entities[j]);
                }
            }
        }
    }
}
