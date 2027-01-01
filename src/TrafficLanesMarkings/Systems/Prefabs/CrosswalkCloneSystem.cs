using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using NodeLane = Game.Net.NodeLane;
using NodeLaneFlags = Game.Net.NodeLaneFlags;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// The marking prefabs AutoMarkingSystem paints crosswalk patterns with: one EU and one NA
    /// clone per <see cref="CrosswalkStyle"/>, made the way <see cref="EdgeLineCloneSystem"/>
    /// makes the line styles, from the same source as the lines with TLM's own meshes
    /// (<see cref="LineMeshSystem"/>). They host nothing, so the marking pass never paints them.
    /// </summary>
    public partial class CrosswalkCloneSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Clone names are saved with the painted lanes, so they must never change.
        private static readonly (CrosswalkStyle style, string name, string mesh)[] kRecipes =
        {
            (CrosswalkStyle.Zebra,         "Crosswalk Zebra",          LineMeshSystem.kCrosswalkZebra),
            (CrosswalkStyle.ZebraStuds,    "Crosswalk Zebra Studs",    LineMeshSystem.kCrosswalkZebraStuds),
            (CrosswalkStyle.DoubleZebra,   "Crosswalk Double Zebra",   LineMeshSystem.kCrosswalkDoubleZebra),
            (CrosswalkStyle.Ladder,        "Crosswalk Ladder",         LineMeshSystem.kCrosswalkLadder),
            (CrosswalkStyle.ParallelLines, "Crosswalk Parallel Lines", LineMeshSystem.kCrosswalkParallelLines),
            (CrosswalkStyle.Solid,         "Crosswalk Solid",          LineMeshSystem.kCrosswalkSolid),
            (CrosswalkStyle.ChessBoard,    "Crosswalk Chess Board",    LineMeshSystem.kCrosswalkChessBoard),
        };

        private static string SourceName(string theme) => theme + " Car Bay Line";
        private static string CloneName(string theme, string name) => $"TrafficLanesMarkings {theme} {name}";
        private static string Theme(bool isNA) => isNA ? "NA" : "EU";

        private PrefabSystem _prefabSystem;
        private EntityQuery _lanePrefabQuery;
        private EntityQuery _meshPrefabQuery;
        private bool _done;
        // The prefabs, not their entities: UpdatePrefab recreates those (see EdgeLineCloneSystem).
        private readonly Dictionary<(CrosswalkStyle, bool), NetLanePrefab> _clones = new();
        private readonly List<CrosswalkStyle> _paintable = new();

        /// <summary>The patterns that can be painted, in the order of the picker. One whose
        /// picture could not be loaded is not in it.</summary>
        public IReadOnlyList<CrosswalkStyle> Paintable => _paintable;

        public bool CanPaint(CrosswalkStyle style) => _paintable.Contains(style);

        /// <summary>The clone for this pattern and theme, and what its lanes are made of. False
        /// for a pattern that cannot be painted, and while the clone is not ready yet.</summary>
        public bool TryResolve(CrosswalkStyle style, bool isNA, out (Entity prefab, EntityArchetype arch) pair)
        {
            pair = default;
            if (!CanPaint(style) || !MarkingSublanes.TryResolvePrefab(EntityManager, _prefabSystem.GetEntity(_clones[(style, isNA)]), out pair)) return false;
            // The game gives a marking prefab no width, and without one it draws every lane of it
            // as wide as its mesh (BatchDataHelpers.BuildCurveScale). Set here and not when the
            // clone is made, because the entity it had then is gone.
            var lane = EntityManager.GetComponentData<NetLaneData>(pair.prefab);
            if (lane.m_Width != LineMeshSystem.kCrosswalkWidthM)
            {
                lane.m_Width = LineMeshSystem.kCrosswalkWidthM;
                EntityManager.SetComponentData(pair.prefab, lane);
            }
            return true;
        }

        /// <summary>What a painted lane needs to be drawn <paramref name="widthM"/> wide at its
        /// start and end, the way the game widens its own crosswalk lanes
        /// (LaneSystem.CreateNodePedestrianLane).</summary>
        public static NodeLane ScaledTo(float2 widthM) => new NodeLane
        {
            m_WidthOffset = widthM - LineMeshSystem.kCrosswalkWidthM,
            // Without these the game does not save the two values.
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
            catch (Exception e) { log.Error(e, "CrosswalkCloneSystem failed"); }
        }

        private void MakeClones()
        {
            var laneNames = new HashSet<string> { SourceName(Theme(false)), SourceName(Theme(true)) };
            var meshNames = new List<string>();
            foreach (var (_, name, mesh) in kRecipes)
            {
                laneNames.Add(CloneName(Theme(false), name));
                laneNames.Add(CloneName(Theme(true), name));
                meshNames.Add(mesh);
            }
            var laneByName = LaneCloning.FindLanes(_prefabSystem, _lanePrefabQuery, laneNames);
            var meshByName = LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, meshNames);

            foreach (var (style, name, meshName) in kRecipes)
            {
                // Made without its mesh too: a saved city names the clones. The style is then not
                // on offer, and roads set to it keep the game's paint.
                meshByName.TryGetValue(meshName, out var mesh);
                bool eu = MakeClone(laneByName, style, name, mesh, isNA: false);
                bool na = MakeClone(laneByName, style, name, mesh, isNA: true);
                if (mesh != null && eu && na) _paintable.Add(style);
                else log.Warn($"crosswalk style {style} is not available: mesh {(mesh != null ? "found" : "missing")}, EU clone {(eu ? "made" : "missing")}, NA clone {(na ? "made" : "missing")}");
            }
            log.Info($"CrosswalkCloneSystem: {_paintable.Count} of {kRecipes.Length} crosswalk styles available");
        }

        private bool MakeClone(Dictionary<string, NetLanePrefab> laneByName, CrosswalkStyle style, string name, RenderPrefab mesh, bool isNA)
        {
            string theme = Theme(isNA);
            if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, SourceName(theme), CloneName(theme, name), out var clone, out var sec)) return false;
            // DuplicatePrefab copies the source's hosting.
            sec.m_LeftLanes = Array.Empty<SecondaryLaneInfo>();
            sec.m_RightLanes = Array.Empty<SecondaryLaneInfo>();
            sec.m_CrossingLanes = Array.Empty<SecondaryLaneInfo2>();
            sec.m_CanFlipSides = false;
            LaneCloning.SwapMesh(clone, mesh);
            _prefabSystem.UpdatePrefab(clone);
            _clones[(style, isNA)] = clone;
            return true;
        }
    }
}
