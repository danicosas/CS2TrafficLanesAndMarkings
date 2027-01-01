using System;
using System.Collections.Generic;
using Colossal.Entities;
using Game.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>A road type to pick from: its prefab, its name in the game's language and the
    /// address of its picture in the game's menus.</summary>
    public readonly struct RoadTypeChoice
    {
        public readonly Entity prefab;
        public readonly string name;
        public readonly string icon;

        public RoadTypeChoice(Entity prefab, string name, string icon)
        {
            this.prefab = prefab;
            this.name = name;
            this.icon = icon;
        }
    }

    /// <summary>
    /// The road types a tool that builds roads can use: those the game's own menus offer now, in
    /// the order of the menus. Bridges made of fixed pieces are left out, no TLM tool builds
    /// them. Main thread.
    /// </summary>
    public static class RoadTypeList
    {
        /// <summary>For the system's GetEntityQuery. Leaves out types whose asset is missing:
        /// their PrefabData is switched off.</summary>
        public static EntityQueryDesc Roads => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<RoadData>(),
                ComponentType.ReadOnly<NetGeometryData>(), ComponentType.ReadOnly<UIObjectData>(),
            },
            None = new[] { ComponentType.ReadOnly<FixedNetElement>(), ComponentType.ReadOnly<ServiceUpgradeData>() },
        };

        /// <summary>Whether a tool can build a road of this type.</summary>
        public static bool CanBuild(EntityManager em, Entity prefab)
            => em.Exists(prefab) && em.HasComponent<PrefabData>(prefab) && em.IsComponentEnabled<PrefabData>(prefab)
               && em.HasComponent<RoadData>(prefab) && em.HasComponent<NetGeometryData>(prefab)
               && !em.HasBuffer<FixedNetElement>(prefab);

        /// <summary>The road types in <paramref name="roads"/>, made from <see cref="Roads"/>,
        /// that the player has unlocked.</summary>
        public static List<RoadTypeChoice> Collect(EntityManager em, PrefabSystem prefabs, EntityQuery roads)
        {
            var found = new List<(int group, int place, RoadTypeChoice choice)>();
            var names = GameManager.instance.localizationManager.activeDictionary;
            using (var entities = roads.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = entities[i];
                    var menu = em.GetComponentData<UIObjectData>(entity);
                    if (menu.m_Group == Entity.Null || em.HasEnabledComponent<Locked>(entity)) continue;
                    if (!prefabs.TryGetPrefab(entity, out PrefabBase prefab)) continue;
                    string name = names.TryGetValue($"Assets.NAME[{prefab.name}]", out string title) ? title : prefab.name;
                    int group = em.TryGetComponent(menu.m_Group, out UIObjectData groupMenu) ? groupMenu.m_Priority : int.MaxValue;
                    found.Add((group, menu.m_Priority, new RoadTypeChoice(entity, name, ImageSystem.GetThumbnail(prefab) ?? "")));
                }
            }
            found.Sort((a, b) =>
            {
                int order = a.group.CompareTo(b.group);
                if (order == 0) order = a.place.CompareTo(b.place);
                return order != 0 ? order : string.Compare(a.choice.name, b.choice.name, StringComparison.CurrentCulture);
            });
            var choices = new List<RoadTypeChoice>(found.Count);
            foreach (var road in found) choices.Add(road.choice);
            return choices;
        }
    }
}
