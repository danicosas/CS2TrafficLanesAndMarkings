using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using NodeLane = Game.Net.NodeLane;
using NodeLaneFlags = Game.Net.NodeLaneFlags;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The marking prefabs symbols, texts and TLM's own lane arrows are painted with
    /// (<see cref="MarkingSymbolEmissionSystem"/>), one per picture of <see cref="SymbolPictures"/>,
    /// made the way <see cref="CrosswalkCloneSystem"/> makes the crosswalk patterns, from the same
    /// source. They host nothing, so the marking pass never paints them. One prefab serves both
    /// themes: the theme only counts when the game picks a marking itself, so it is taken off.
    /// </summary>
    public partial class SymbolCloneSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const string kSourceName = "EU Car Bay Line";
        // Saved with the painted lanes, so it must never change.
        private static string CloneName(string name) => $"TrafficLanesMarkings Symbol {name}";

        private PrefabSystem _prefabSystem;
        private EntityQuery _lanePrefabQuery;
        private EntityQuery _meshPrefabQuery;
        private bool _done;
        // The prefabs, not their entities: UpdatePrefab recreates those (see EdgeLineCloneSystem).
        private readonly Dictionary<string, NetLanePrefab> _clones = new();
        private readonly HashSet<string> _paintable = new();

        /// <summary>Whether the picture could be loaded.</summary>
        public bool CanPaint(string picture, RoadSymbolColour colour) => _paintable.Contains(SymbolPictures.NameOf(picture, colour));

        /// <summary>The clone for a picture, and what its lanes are made of. False for a picture that
        /// cannot be painted, and while the clone is not ready yet.</summary>
        public bool TryResolve(string picture, RoadSymbolColour colour, out (Entity prefab, EntityArchetype arch) pair)
        {
            pair = default;
            if (!CanPaint(picture, colour)) return false;
            var clone = _clones[SymbolPictures.NameOf(picture, colour)];
            if (!MarkingSublanes.TryResolvePrefab(EntityManager, _prefabSystem.GetEntity(clone), out pair)) return false;
            // Without a width of its own the game would draw every lane of it as wide as its mesh;
            // set here for the reason given in CrosswalkCloneSystem.TryResolve.
            var lane = EntityManager.GetComponentData<NetLaneData>(pair.prefab);
            if (lane.m_Width != SymbolPictures.kMeshWidthM)
            {
                lane.m_Width = SymbolPictures.kMeshWidthM;
                EntityManager.SetComponentData(pair.prefab, lane);
            }
            return true;
        }

        /// <summary>What a painted lane needs to be drawn this wide; see
        /// <see cref="CrosswalkCloneSystem.ScaledTo"/>.</summary>
        public static NodeLane ScaledTo(float widthM) => new NodeLane
        {
            m_WidthOffset = widthM - SymbolPictures.kMeshWidthM,
            m_Flags = NodeLaneFlags.StartWidthOffset | NodeLaneFlags.EndWidthOffset,
        };

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _lanePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetLaneData>());
            _meshPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<MeshData>());
            RequireForUpdate(_lanePrefabQuery);
        }

        // Runs once, with no mid-session re-run on purpose (see EdgeLineCloneSystem).

        protected override void OnUpdate()
        {
            if (_done) return;
            _done = true;
            Enabled = false;
            try { MakeClones(); }
            catch (Exception e) { log.Error(e, "SymbolCloneSystem failed"); }
        }

        private void MakeClones()
        {
            var laneNames = new HashSet<string> { kSourceName };
            var meshNames = new List<string>();
            foreach (string name in SymbolPictures.kNames)
            {
                laneNames.Add(CloneName(name));
                meshNames.Add(SymbolPictures.MeshName(name));
            }
            var laneByName = LaneCloning.FindLanes(_prefabSystem, _lanePrefabQuery, laneNames);
            var meshByName = LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, meshNames);

            foreach (string name in SymbolPictures.kNames)
            {
                // Made without its mesh too: a saved city names the clones. The picture is then not
                // painted.
                meshByName.TryGetValue(SymbolPictures.MeshName(name), out var mesh);
                if (MakeClone(laneByName, name, mesh) && mesh != null) _paintable.Add(name);
                else log.Warn($"symbol '{name}' is not available: mesh {(mesh != null ? "found" : "missing")}");
            }
            log.Info($"SymbolCloneSystem: {_paintable.Count} of {SymbolPictures.kNames.Length} symbol pictures available");
        }

        private bool MakeClone(Dictionary<string, NetLanePrefab> laneByName, string name, RenderPrefab mesh)
        {
            if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, kSourceName, CloneName(name), out var clone, out var sec)) return false;
            // DuplicatePrefab copies the source's hosting and theme.
            sec.m_LeftLanes = Array.Empty<SecondaryLaneInfo>();
            sec.m_RightLanes = Array.Empty<SecondaryLaneInfo>();
            sec.m_CrossingLanes = Array.Empty<SecondaryLaneInfo2>();
            sec.m_CanFlipSides = false;
            if (clone.Has<ThemeObject>()) clone.Remove<ThemeObject>();
            LaneCloning.SwapMesh(clone, mesh);
            _prefabSystem.UpdatePrefab(clone);
            _clones[name] = clone;
            return true;
        }
    }
}
