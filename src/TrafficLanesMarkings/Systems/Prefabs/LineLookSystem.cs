using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The marking prefabs of lines with a colour, a width or settings of their own
    /// (<see cref="MarkingLineLook"/>), made when the first line needs one and kept until the game
    /// closes: a copy of the prefab of the line's style with a mesh of its own
    /// (<see cref="LineLookMesh"/>). A prefab per look, because the game gives a painted lane neither
    /// a colour nor a width: its lane decal shader has no colour that belongs to the lane (the
    /// colours of MeshColor go to the shader of fences only), and dashes would be squeezed with the
    /// width. So every colour and every length is drawn exactly as set.
    ///
    /// Only adds prefabs. Those that lanes are painted with already are never touched, which is what
    /// must not happen in a running city (see <see cref="EdgeLineCloneSystem"/>). They have no place
    /// in a saved city either: <see cref="LinePaintSystem"/> puts them on the lanes after the lanes
    /// are made or loaded, and takes them off while the game saves.
    ///
    /// Runs in PrefabUpdate, before the game's systems that set up a new prefab, like
    /// <see cref="LineMeshSystem"/>.
    /// </summary>
    public partial class LineLookSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Each takes a moment to draw. A city that loads with many looks gets them over some frames.
        private const int kPerFrame = 2;

        private PrefabSystem _prefabSystem;
        // By the entity of the style's prefab, the style and what differs from it
        // (LineLooks.ForStyle). A null prefab could not be made.
        private readonly Dictionary<(Entity, int, MarkingLineLook), NetLanePrefab> _prefabs = new();
        // The same mesh serves both themes.
        private readonly Dictionary<(int, MarkingLineLook), RenderPrefab> _meshes = new();
        private readonly List<(Entity stylePrefab, int style, MarkingLineLook look)> _wanted = new();

        /// <summary>Goes up when a prefab that was asked for is there.</summary>
        public int Version { get; private set; }

        /// <summary>The prefab for a lane that was made with <paramref name="stylePrefab"/>, the prefab
        /// of its style. False when it is not there yet: it is made in one of the next frames, and
        /// <see cref="Version"/> goes up. False too for a look that is the style's own, and for one
        /// that could not be made; the line then stays as its style draws it.</summary>
        public bool TryGetPrefab(Entity stylePrefab, int style, MarkingLineLook look, out Entity prefab)
        {
            prefab = Entity.Null;
            if (stylePrefab == Entity.Null) return false;
            look = LineLooks.ForStyle(style, look);
            if (look.IsDefault) return false;
            var key = (stylePrefab, style, look);
            if (_prefabs.TryGetValue(key, out NetLanePrefab made))
                return made != null && _prefabSystem.TryGetEntity(made, out prefab);
            if (!_wanted.Contains(key)) _wanted.Add(key);
            return false;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnUpdate()
        {
            if (_wanted.Count == 0) return;
            int count = Math.Min(kPerFrame, _wanted.Count);
            for (int i = 0; i < count; i++)
            {
                var (stylePrefab, style, look) = _wanted[i];
                NetLanePrefab made = null;
                try { made = Make(stylePrefab, style, look); }
                catch (Exception e) { log.Error(e, $"LineLookSystem: a {(MarkingStyle)style} line with '{LineLooks.ToText(look)}' could not be made"); }
                _prefabs[(stylePrefab, style, look)] = made;
            }
            _wanted.RemoveRange(0, count);
            Version++;
        }

        private NetLanePrefab Make(Entity stylePrefab, int style, MarkingLineLook look)
        {
            if (!_prefabSystem.TryGetPrefab<NetLanePrefab>(stylePrefab, out var source) || source == null) return null;
            if (!_meshes.TryGetValue((style, look), out RenderPrefab mesh))
            {
                if (!PictureAssets.TryOpen(out var database, out _)) return null;
                mesh = LineLookMesh.Build(database, $"TrafficLanesMarkings {(MarkingStyle)style} Line {_meshes.Count + 1} Mesh", (MarkingStyle)style, look);
                _prefabSystem.AddPrefab(mesh);
                _meshes[(style, look)] = mesh;
            }
            // The copy hosts nothing, as its source, and is not in a city file, so its name is free.
            // PrefabSystem.DuplicatePrefab would add it before it has its mesh.
            var made = (NetLanePrefab)source.Clone($"{source.name} {_meshes.Count}/{_prefabs.Count + 1}");
            LaneCloning.SwapMesh(made, mesh);
            _prefabSystem.AddPrefab(made);
            log.Debug($"LineLookSystem: made '{made.name}' ({LineLooks.ToText(look)})");
            return made;
        }
    }
}
