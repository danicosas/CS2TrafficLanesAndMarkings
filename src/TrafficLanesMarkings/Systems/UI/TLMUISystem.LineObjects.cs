using System;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.SceneFlow;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Dressing;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>An object a line can have; mirrored by LineObjectVM in hooks/useLineObjects.ts.
    /// <c>key</c>: its name in the text of a look (LineLooks.ModelText). <c>colours</c>: how many it
    /// comes in, 0 for one without a choice; <c>ownColour</c>: it can have one of the player's. Its
    /// own size in metres: across, up and along the line.</summary>
    public class LineObjectVM
    {
        public int id;
        public string name = "";
        public string icon = "";
        public string key = "";
        public int colours;
        public bool ownColour;
        public float width;
        public float height;
        public float length;
    }

    /// <summary>The objects of one of the line styles that have objects, by name.</summary>
    public class LineObjectListVM
    {
        public int style;
        public LineObjectVM[] objects = Array.Empty<LineObjectVM>();
    }

    // The objects to pick from for the lines of props, trees, decals and networks (mods/
    // line-objects.tsx). Which one a line has is part of its look (the MarkingLooks part). The lists
    // are long, so they are only read when the panel first shows such a line.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<LineObjectListVM[]> _lineObjects;
        private LineObjectSystem _lineObjectSystem;
        // What the lists were read for.
        private int _listedObjects = -1;
        private string _listedLanguage;

        private void CreateLineObjectBindings()
        {
            _lineObjectSystem = World.GetOrCreateSystemManaged<LineObjectSystem>();
            _lineObjects = CreateBinding("GetLineObjects", Array.Empty<LineObjectListVM>());
            CreateTrigger("LoadLineObjects", OnLoadLineObjects);
        }

        /// <summary>Reads the lists, if nothing was installed or removed since, only once.</summary>
        private void OnLoadLineObjects()
        {
            int count = _lineObjectSystem.ModelCount;
            string language = GameManager.instance.localizationManager.activeLocaleId;
            if (count == _listedObjects && language == _listedLanguage) return;
            _listedObjects = count;
            _listedLanguage = language;
            var styles = new[] { MarkingStyle.Props, MarkingStyle.Trees, MarkingStyle.Decals, MarkingStyle.Network };
            var lists = new LineObjectListVM[styles.Length];
            for (int i = 0; i < styles.Length; i++)
            {
                var models = _lineObjectSystem.CollectModels(styles[i]);
                var objects = new LineObjectVM[models.Count];
                for (int k = 0; k < objects.Length; k++) objects[k] = ReadLineObject(models[k]);
                lists[i] = new LineObjectListVM { style = (int)styles[i], objects = objects };
            }
            _lineObjects.Value = lists;
            log.Debug($"UI: objects for lines listed: {lists[0].objects.Length} props, {lists[1].objects.Length} trees, {lists[2].objects.Length} decals, {lists[3].objects.Length} networks");
        }

        private LineObjectVM ReadLineObject(RoadTypeChoice model)
        {
            Entity prefab = model.prefab;
            float3 size = EntityManager.HasComponent<ObjectGeometryData>(prefab) ? MathUtils.Size(EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Bounds) : 0f;
            int colours = LineObjectModels.ColoursOf(EntityManager, prefab, out bool ownColour);
            return new LineObjectVM
            {
                id = prefab.Index,
                name = model.name,
                icon = model.icon,
                key = _lineObjectSystem.NameOf(prefab),
                colours = colours,
                ownColour = ownColour,
                width = size.x,
                height = size.y,
                length = size.z,
            };
        }
    }
}
