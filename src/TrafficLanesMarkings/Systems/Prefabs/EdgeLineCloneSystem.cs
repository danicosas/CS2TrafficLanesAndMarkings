using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Emission;
using EdgeStyle = TrafficLanesMarkings.TLMSetting.EdgeLineStyleEnum;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Clones vanilla marking prefabs for two purposes. All of them are made once, before any city
    /// loads, whatever the options say.
    ///
    /// Auto edge line: ordinary city roads (3 m car lanes) get the curb-side edge line that
    /// highways already have. A clone of 'EU/NA Highway Edge Line' lists the city lanes in
    /// m_LeftLanes, and NetInitializeSystem indexes those entries onto the lane prefabs'
    /// SecondaryNetLane buffers, so every road using these lanes (Road Builder roads included)
    /// gets the line. Cloning instead of editing the vanilla prefab lets the mesh be swapped while
    /// the vanilla highway line stays untouched. These clones, and the one of the yellow left line,
    /// are in the lists of the lanes for good; what the options say now is up to the secondary
    /// lane pass (TlmAutoLines in CustomSecondaryLaneSystem.Tlm.cs), lane by lane: whether the
    /// line is painted, on which sides, and with the clone of which style
    /// (<see cref="GetEdgeLine"/>). While another mod paints the markings, AutoLineListSystem has
    /// the lists follow the options.
    ///
    /// Tool styles: one EU and one NA clone per <see cref="MarkingStyle"/>, used as the prefab for
    /// the sublanes that the marking tool spawns; see <see cref="GetCloneEntity(MarkingStyle, bool)"/>.
    /// Each source must be a vanilla NetLaneGeometryPrefab with SecondaryLane.
    /// </summary>
    public partial class EdgeLineCloneSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // City lanes that get the edge line. 'Car Drive Lane 3' uses the same 'Car Lane 3 Mesh' as
        // 'Highway Drive Lane 3', so the edge line fits without offsets; the tram and public transport
        // variants have the same 3 m width.
        internal static readonly string[] kCityLaneNames =
        {
            "Car Drive Lane 3",
            "Car Drive Lane 3 - Tram",
            "Public Transport Lane 3",
            "Public Transport Lane 3 - Tram",
        };

        // To add a style: append it to MarkingStyle and add an EU and an NA row to kStyleRecipes.
        private struct StyleRecipe
        {
            public MarkingStyle style;
            public bool isNA;
            public string sourcePrefabName;
            public string cloneName;
            public string fallbackMesh;
            // True for the auto edge line: hosted on the city lanes, not registered as a tool
            // style. False for tool styles: the clone is only a
            // prefab for spawned sublanes and must host nothing, otherwise the vanilla secondary
            // lane pass draws it on every city road (the dashed styles are cloned from the vanilla
            // lane divider 'Car Lane Line').
            public bool hostOnCityLanes;
            // True for the US-style yellow left edge line: hosted on the city lanes in m_RightLanes
            // only (the lane's left edge, see the side note in ApplyOrUpdate) with
            // canFlipSides=false. Mutually exclusive with hostOnCityLanes.
            public bool hostYellowLeft;
            // Not None: the source is the game's own crossing marking of that kind, found by
            // FindCrossingSource; sourcePrefabName is ignored and the clone keeps its mesh.
            public CrossingSource crossingSource;
        }

        private enum CrossingSource { None, Stop, Yield }

        private static readonly StyleRecipe[] kStyleRecipes =
        {
            // Auto edge line, hosted on city lanes. The pass paints it with the clone of the chosen
            // style (MakeEdgeStyles). Only cities saved before there was one per style have lanes of
            // these two, so these get the mesh of the style chosen when the game starts: such a city
            // looks as it did until its roads are painted again (AutoLineSystem).
            new() { style = MarkingStyle.Solid,     isNA = false, sourcePrefabName = "EU Highway Edge Line", cloneName = "TrafficLanesMarkings EU Auto Edge Line",       fallbackMesh = "White Solid Line Mesh",  hostOnCityLanes = true  },
            new() { style = MarkingStyle.Solid,     isNA = true,  sourcePrefabName = "NA Highway Edge Line", cloneName = "TrafficLanesMarkings NA Auto Edge Line",       fallbackMesh = "White Solid Line Mesh",  hostOnCityLanes = true  },
            // US-style yellow left edge line. NA source only: the clone inherits the NA
            // ThemeObject, so theme requirements keep it out of EU cities. Renders on the lane's
            // left (median) edge; the pass does not mirror the white NA line above while the
            // option is on.
            new() { style = MarkingStyle.YellowSolid, isNA = true, sourcePrefabName = "NA Highway Edge Line", cloneName = "TrafficLanesMarkings NA Auto Yellow Left Line", fallbackMesh = "Yellow Solid Line Mesh", hostYellowLeft = true },
            // Tool styles. Clone names are saved with the spawned sublanes, so they must never
            // change. Solid is always white, whatever the edge line settings.
            new() { style = MarkingStyle.Solid,     isNA = false, sourcePrefabName = "EU Highway Edge Line", cloneName = "TrafficLanesMarkings EU City Edge Line",       fallbackMesh = "White Solid Line Mesh",  hostOnCityLanes = false },
            new() { style = MarkingStyle.Solid,     isNA = true,  sourcePrefabName = "NA Highway Edge Line", cloneName = "TrafficLanesMarkings NA City Edge Line",       fallbackMesh = "White Solid Line Mesh",  hostOnCityLanes = false },
            new() { style = MarkingStyle.Dashed,    isNA = false, sourcePrefabName = "EU Car Lane Line",     cloneName = "TrafficLanesMarkings EU City Dashed Line",     fallbackMesh = "White Dashed Line Mesh", hostOnCityLanes = false },
            new() { style = MarkingStyle.Dashed,    isNA = true,  sourcePrefabName = "NA Car Lane Line",     cloneName = "TrafficLanesMarkings NA City Dashed Line",     fallbackMesh = "White Dashed Line Mesh", hostOnCityLanes = false },
            // TLM's own meshes (LineMeshSystem). "G87" in a style or clone name is where the look
            // came from before; the clone names are saved, so they stay. Cloned from 'Car Bay
            // Line': these decals render at full brightness on it but look washed out on Highway
            // Edge Line or Car Lane Line, probably because of their different mesh info and
            // material setup.
            new() { style = MarkingStyle.G87Solid,  isNA = false, sourcePrefabName = "EU Car Bay Line", cloneName = "TrafficLanesMarkings EU City G87 Solid Line",  fallbackMesh = LineMeshSystem.kWhiteSolid,  hostOnCityLanes = false },
            new() { style = MarkingStyle.G87Solid,  isNA = true,  sourcePrefabName = "NA Car Bay Line", cloneName = "TrafficLanesMarkings NA City G87 Solid Line",  fallbackMesh = LineMeshSystem.kWhiteSolid,  hostOnCityLanes = false },
            new() { style = MarkingStyle.G87Dashed, isNA = false, sourcePrefabName = "EU Car Bay Line", cloneName = "TrafficLanesMarkings EU City G87 Dashed Line", fallbackMesh = LineMeshSystem.kWhiteDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.G87Dashed, isNA = true,  sourcePrefabName = "NA Car Bay Line", cloneName = "TrafficLanesMarkings NA City G87 Dashed Line", fallbackMesh = LineMeshSystem.kWhiteDashed, hostOnCityLanes = false },
            // Double lines come from a single vanilla mesh, not from two sublanes.
            new() { style = MarkingStyle.DoubleSolid, isNA = false, sourcePrefabName = "EU Car Bay Line", cloneName = "TrafficLanesMarkings EU City Double Solid Line", fallbackMesh = "White Double Solid Line Mesh", hostOnCityLanes = false },
            new() { style = MarkingStyle.DoubleSolid, isNA = true,  sourcePrefabName = "NA Car Bay Line", cloneName = "TrafficLanesMarkings NA City Double Solid Line", fallbackMesh = "White Double Solid Line Mesh", hostOnCityLanes = false },
            // '- Dense' and '- Long' are vanilla dashed mesh variants. If a game patch renames one,
            // the clone keeps the source's regular dashed mesh.
            new() { style = MarkingStyle.DashedDense,     isNA = false, sourcePrefabName = "EU Car Lane Line", cloneName = "TrafficLanesMarkings EU City Dashed Dense Line",     fallbackMesh = "White Dashed Line Mesh - Dense", hostOnCityLanes = false },
            new() { style = MarkingStyle.DashedDense,     isNA = true,  sourcePrefabName = "NA Car Lane Line", cloneName = "TrafficLanesMarkings NA City Dashed Dense Line",     fallbackMesh = "White Dashed Line Mesh - Dense", hostOnCityLanes = false },
            new() { style = MarkingStyle.G87Yellow,       isNA = false, sourcePrefabName = "EU Car Bay Line",  cloneName = "TrafficLanesMarkings EU City G87 Yellow Line",        fallbackMesh = LineMeshSystem.kYellowSolid,       hostOnCityLanes = false },
            new() { style = MarkingStyle.G87Yellow,       isNA = true,  sourcePrefabName = "NA Car Bay Line",  cloneName = "TrafficLanesMarkings NA City G87 Yellow Line",        fallbackMesh = LineMeshSystem.kYellowSolid,       hostOnCityLanes = false },
            new() { style = MarkingStyle.G87YellowDashed, isNA = false, sourcePrefabName = "EU Car Bay Line",  cloneName = "TrafficLanesMarkings EU City G87 Yellow Dashed Line", fallbackMesh = LineMeshSystem.kYellowDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.G87YellowDashed, isNA = true,  sourcePrefabName = "NA Car Bay Line",  cloneName = "TrafficLanesMarkings NA City G87 Yellow Dashed Line", fallbackMesh = LineMeshSystem.kYellowDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.DashedLong,      isNA = false, sourcePrefabName = "EU Car Lane Line", cloneName = "TrafficLanesMarkings EU City Dashed Long Line",       fallbackMesh = "White Dashed Line Mesh - Long", hostOnCityLanes = false },
            new() { style = MarkingStyle.DashedLong,      isNA = true,  sourcePrefabName = "NA Car Lane Line", cloneName = "TrafficLanesMarkings NA City Dashed Long Line",       fallbackMesh = "White Dashed Line Mesh - Long", hostOnCityLanes = false },
            // TLM's own flat curb for island and median edges; vanilla has no curb lane mesh.
            new() { style = MarkingStyle.Curb,            isNA = false, sourcePrefabName = "EU Car Bay Line",  cloneName = "TrafficLanesMarkings EU City Curb Line",              fallbackMesh = LineMeshSystem.kCurb, hostOnCityLanes = false },
            new() { style = MarkingStyle.Curb,            isNA = true,  sourcePrefabName = "NA Car Bay Line",  cloneName = "TrafficLanesMarkings NA City Curb Line",              fallbackMesh = LineMeshSystem.kCurb, hostOnCityLanes = false },
            // Vanilla yellow styles: same source prefabs as their white counterparts.
            new() { style = MarkingStyle.YellowSolid,       isNA = false, sourcePrefabName = "EU Highway Edge Line", cloneName = "TrafficLanesMarkings EU City Yellow Solid Line",        fallbackMesh = "Yellow Solid Line Mesh",               hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowSolid,       isNA = true,  sourcePrefabName = "NA Highway Edge Line", cloneName = "TrafficLanesMarkings NA City Yellow Solid Line",        fallbackMesh = "Yellow Solid Line Mesh",               hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowDashed,      isNA = false, sourcePrefabName = "EU Car Lane Line",     cloneName = "TrafficLanesMarkings EU City Yellow Dashed Line",       fallbackMesh = "Yellow Dashed Line Mesh - Long",       hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowDashed,      isNA = true,  sourcePrefabName = "NA Car Lane Line",     cloneName = "TrafficLanesMarkings NA City Yellow Dashed Line",       fallbackMesh = "Yellow Dashed Line Mesh - Long",       hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowDoubleSolid, isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Yellow Double Solid Line", fallbackMesh = "Yellow Double Solid Line Mesh",        hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowDoubleSolid, isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Yellow Double Solid Line", fallbackMesh = "Yellow Double Solid Line Mesh",        hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowSolidDashed, isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Yellow Solid Dashed Line", fallbackMesh = "Yellow Solid Dashed Line Mesh - Long", hostOnCityLanes = false },
            new() { style = MarkingStyle.YellowSolidDashed, isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Yellow Solid Dashed Line", fallbackMesh = "Yellow Solid Dashed Line Mesh - Long", hostOnCityLanes = false },
            // Thick white: the source and mesh of the auto edge line's WhiteSolidThick option.
            new() { style = MarkingStyle.WhiteSolidThick,   isNA = false, sourcePrefabName = "EU Highway Edge Line", cloneName = "TrafficLanesMarkings EU City Thick Solid Line",       fallbackMesh = "White Solid Line Mesh - Thick", hostOnCityLanes = false },
            new() { style = MarkingStyle.WhiteSolidThick,   isNA = true,  sourcePrefabName = "NA Highway Edge Line", cloneName = "TrafficLanesMarkings NA City Thick Solid Line",       fallbackMesh = "White Solid Line Mesh - Thick", hostOnCityLanes = false },
            // Blue: the G87Solid recipe with TLM's blue meshes, as the blue parking line options.
            new() { style = MarkingStyle.G87BlueSolid,      isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City G87 Blue Solid Line",      fallbackMesh = LineMeshSystem.kBlueSolid,       hostOnCityLanes = false },
            new() { style = MarkingStyle.G87BlueSolid,      isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City G87 Blue Solid Line",      fallbackMesh = LineMeshSystem.kBlueSolid,       hostOnCityLanes = false },
            new() { style = MarkingStyle.G87BlueDashed,     isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City G87 Blue Dashed Line",     fallbackMesh = LineMeshSystem.kBlueDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.G87BlueDashed,     isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City G87 Blue Dashed Line",     fallbackMesh = LineMeshSystem.kBlueDashed, hostOnCityLanes = false },
            // The game's stop and yield lines. Its own pass draws them along a straight curve
            // across a lane (SecondaryLaneSystem's crossing lanes), which is how a line drawn
            // between two dots across an approach is emitted too.
            new() { style = MarkingStyle.StopLine,          isNA = false, crossingSource = CrossingSource.Stop,  cloneName = "TrafficLanesMarkings EU City Stop Line",        hostOnCityLanes = false },
            new() { style = MarkingStyle.StopLine,          isNA = true,  crossingSource = CrossingSource.Stop,  cloneName = "TrafficLanesMarkings NA City Stop Line",        hostOnCityLanes = false },
            new() { style = MarkingStyle.SharkTeeth,        isNA = false, crossingSource = CrossingSource.Yield, cloneName = "TrafficLanesMarkings EU City Shark Teeth Line", hostOnCityLanes = false },
            new() { style = MarkingStyle.SharkTeeth,        isNA = true,  crossingSource = CrossingSource.Yield, cloneName = "TrafficLanesMarkings NA City Shark Teeth Line", hostOnCityLanes = false },
            // Styles TLM draws itself (LineLookMesh), on the same source as its other meshes.
            new() { style = MarkingStyle.SolidDashed,      isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Solid Dashed Line", fallbackMesh = LineMeshSystem.kSolidDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.SolidDashed,      isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Solid Dashed Line", fallbackMesh = LineMeshSystem.kSolidDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.DoubleDashed,     isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Double Dashed Line", fallbackMesh = LineMeshSystem.kDoubleDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.DoubleDashed,     isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Double Dashed Line", fallbackMesh = LineMeshSystem.kDoubleDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.UnevenDashed,     isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Uneven Dashed Line", fallbackMesh = LineMeshSystem.kUnevenDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.UnevenDashed,     isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Uneven Dashed Line", fallbackMesh = LineMeshSystem.kUnevenDashed, hostOnCityLanes = false },
            new() { style = MarkingStyle.ZigZag,           isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Zigzag Line", fallbackMesh = LineMeshSystem.kZigZag, hostOnCityLanes = false },
            new() { style = MarkingStyle.ZigZag,           isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Zigzag Line", fallbackMesh = LineMeshSystem.kZigZag, hostOnCityLanes = false },
            new() { style = MarkingStyle.Pavement,         isNA = false, sourcePrefabName = "EU Car Bay Line",      cloneName = "TrafficLanesMarkings EU City Pavement Line", fallbackMesh = LineMeshSystem.kPavement, hostOnCityLanes = false },
            new() { style = MarkingStyle.Pavement,         isNA = true,  sourcePrefabName = "NA Car Bay Line",      cloneName = "TrafficLanesMarkings NA City Pavement Line", fallbackMesh = LineMeshSystem.kPavement, hostOnCityLanes = false },
        };

        private PrefabSystem _prefabSystem;
        private EntityQuery _lanePrefabQuery;
        private EntityQuery _meshPrefabQuery;
        private bool _done;

        // Tool-style clones per (style, isNA). The PrefabBase survives UpdatePrefab but the entity
        // behind it is recreated, so entities are always resolved through GetCloneEntity.
        private readonly Dictionary<(MarkingStyle, bool), NetLanePrefab> _clonesByStyle = new();

        // The clones the auto edge line is painted with, per (style, isNA); in no lane's list.
        private readonly Dictionary<(EdgeStyle, bool), NetLanePrefab> _edgeLines = new();
        // The markings of the options in the lanes' lists.
        private NetLanePrefab _edgeHostEU, _edgeHostNA, _yellowLeft, _highwayEdgeNA;
        // The lanes with the auto edge line, and those of highways, which have the game's.
        private readonly List<NetLanePrefab> _cityLanes = new();
        private readonly List<NetLanePrefab> _highwayLanes = new();

        /// <summary>Current entity of the clone for this style and theme, or Entity.Null while it
        /// is not loaded (callers fall back to Solid). Resolved through PrefabSystem on every call
        /// because UpdatePrefab recreates the entity.</summary>
        public Entity GetCloneEntity(MarkingStyle style, bool isNA)
        {
            if (_prefabSystem == null) return Entity.Null;
            return _clonesByStyle.TryGetValue((style, isNA), out var pb) ? EntityOf(pb) : Entity.Null;
        }

        private Entity EntityOf(NetLanePrefab prefab) => prefab != null ? _prefabSystem.GetEntity(prefab) : Entity.Null;

        /// <summary>The markings of the edge line options in the lists of the lanes: the auto edge
        /// line per theme, the yellow left line, and the game's own edge line of North American
        /// highways. Entity.Null for one that does not exist.</summary>
        public void GetHostedLines(out Entity edgeEU, out Entity edgeNA, out Entity yellowLeft, out Entity highwayEdgeNA)
        {
            edgeEU = EntityOf(_edgeHostEU);
            edgeNA = EntityOf(_edgeHostNA);
            yellowLeft = EntityOf(_yellowLeft);
            highwayEdgeNA = EntityOf(_highwayEdgeNA);
        }

        /// <summary>The clone the auto edge line is painted with, or Entity.Null.</summary>
        public Entity GetEdgeLine(EdgeStyle style, bool isNA)
            => _edgeLines.TryGetValue((style, isNA), out var clone) ? EntityOf(clone) : Entity.Null;

        /// <summary>Adds the prefabs of the lanes with the auto edge line, or of those with the
        /// game's highway edge line that the yellow left option changes.</summary>
        public void AddLanes(HashSet<Entity> into, bool highways)
        {
            foreach (var lane in highways ? _highwayLanes : _cityLanes) into.Add(EntityOf(lane));
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _lanePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetLaneData>());
            _meshPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<MeshData>());
            RequireForUpdate(_lanePrefabQuery);
        }

        // There is deliberately no way to re-run this mid-session. UpdatePrefab in a live world,
        // in any phase, leaves existing sublanes with stale PrefabRefs, and the next secondary lane
        // rebuild (any road edit, even a bulldozer hover) crashes natively in a Burst job. The
        // system runs once per save load, before lanes are spawned.

        protected override void OnUpdate()
        {
            if (_done) return;
            _done = true;
            Enabled = false;
            // Runs even when EdgeLineEnabled is off: saved games reference the clones by name (the
            // tool's sublanes are spawned from them) and MarkingSegmentEmissionSystem needs the
            // Solid clone every tick. Without them a save loads with "Unknown prefab ID" errors
            // and the emission ECB crashes natively.
            try { ApplyOrUpdate(); }
            catch (Exception e) { log.Error(e, "EdgeLineCloneSystem failed"); }
        }

        /// <summary>
        /// Creates or refreshes every clone in <see cref="kStyleRecipes"/> and those of
        /// <see cref="MakeEdgeStyles"/>. Idempotent.
        /// </summary>
        public void ApplyOrUpdate()
        {
            // Only for the hosted auto edge clones; the others always use their recipe mesh.
            string edgeMeshName = TLMSetting.MeshName(AutoLineOptions.Current.edgeStyle);

            // Resolve every prefab we need by name in one pass over NetLanePrefab entities.
            var wantedLanes = new HashSet<string>(kCityLaneNames);
            foreach (var r in kStyleRecipes)
            {
                if (r.sourcePrefabName != null) wantedLanes.Add(r.sourcePrefabName);
                wantedLanes.Add(r.cloneName);
            }
            foreach (EdgeStyle style in kEdgeStyles)
            {
                wantedLanes.Add(EdgeStyleName(style, false));
                wantedLanes.Add(EdgeStyleName(style, true));
            }
            var laneByName = LaneCloning.FindLanes(_prefabSystem, _lanePrefabQuery, wantedLanes);
            var crossingSources = FindCrossingSources(laneByName);

            var cityLanes = LaneCloning.ResolveLanes(laneByName, kCityLaneNames, "city host lane");
            if (cityLanes.Count == 0) { log.Warn("no city host lanes found — aborting"); return; }
            _cityLanes.Clear();
            _cityLanes.AddRange(cityLanes);
            _highwayLanes.Clear();

            // Yellow left line on highways. Vanilla 'NA Highway Edge Line' hosts the highway lanes
            // in m_LeftLanes with canFlipSides=true, so it draws white on both edges. Its host
            // entries are copied to the yellow clone's m_RightLanes, so highways get the yellow
            // median edge with the lanes and flags vanilla uses. While the option is on, the pass
            // paints the yellow line and does not mirror the white one (it stays on the curb side).
            //
            // The vanilla prefab itself is not changed. It must not go through UpdatePrefab either:
            // re-initializing it makes NetInitializeSystem add its m_LeftLanes entries to the host
            // lanes' SecondaryNetLane buffers again (vanilla dedupes only the right side), and the
            // duplicate sublanes with identical PathNode keys crash natively in the Modification4B
            // barrier playback.
            SecondaryLaneInfo[] highwayYellowInfos = Array.Empty<SecondaryLaneInfo>();
            if (laneByName.TryGetValue("NA Highway Edge Line", out var naVanillaEdge) && naVanillaEdge != null
                && naVanillaEdge.TryGet<SecondaryLane>(out var naVanillaSec) && naVanillaSec.m_LeftLanes != null)
            {
                highwayYellowInfos = (SecondaryLaneInfo[])naVanillaSec.m_LeftLanes.Clone();
                _highwayEdgeNA = naVanillaEdge;
                foreach (var info in highwayYellowInfos)
                    if (info.m_Lane != null && !_highwayLanes.Contains(info.m_Lane)) _highwayLanes.Add(info.m_Lane);
            }

            // Resolve every mesh that might be needed in one query pass.
            var meshNames = new HashSet<string>();
            foreach (EdgeStyle style in kEdgeStyles) meshNames.Add(TLMSetting.MeshName(style));
            foreach (var r in kStyleRecipes) meshNames.Add(r.fallbackMesh);
            var meshByName = LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, meshNames);

            int touched = 0;
            foreach (var recipe in kStyleRecipes)
            {
                string sourceName = recipe.sourcePrefabName;
                RenderPrefab mesh = null;
                if (recipe.crossingSource != CrossingSource.None)
                {
                    // An existing clone (same session) is reused without looking for a source.
                    if (!laneByName.ContainsKey(recipe.cloneName)
                        && !crossingSources.TryGetValue((recipe.crossingSource, recipe.isNA), out sourceName))
                    {
                        log.Warn($"no game {recipe.crossingSource} crossing marking found for '{recipe.cloneName}' — the style draws as Solid");
                        continue;
                    }
                }
                else
                {
                    string wantedMesh = recipe.hostOnCityLanes ? edgeMeshName : recipe.fallbackMesh;
                    mesh = LaneCloning.PickMesh(meshByName, wantedMesh, recipe.fallbackMesh, recipe.cloneName);
                }

                if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, sourceName, recipe.cloneName, out var cloneBase, out var sec))
                    continue;

                LaneCloning.ClearHosting(sec);
                sec.m_CanFlipSides = false;

                int hostCount = 0;
                if (recipe.hostOnCityLanes)
                {
                    // Sides: m_LeftLanes lists the host lanes lying to the left of the line, so the
                    // line renders on the lane's right edge, and vice versa. (Vanilla Car Bay Line
                    // has the drive lane in left and the bay lane in right, the line between them.)
                    // Mirrored to the other side too; not by the pass while the median (left) side
                    // belongs to the yellow left clone.
                    sec.m_LeftLanes = MakeCityLaneInfos(cityLanes);
                    sec.m_CanFlipSides = true;
                    hostCount = cityLanes.Count * 2;
                    if (recipe.isNA) _edgeHostNA = cloneBase;
                    else _edgeHostEU = cloneBase;
                }
                else if (recipe.hostYellowLeft)
                {
                    // Hosted in m_RightLanes, so the line renders on the lane's left (median) edge.
                    // City lanes plus the highway entries copied from the vanilla NA edge line.
                    var yellowInfos = MakeCityLaneInfos(cityLanes);
                    if (highwayYellowInfos.Length > 0)
                    {
                        var combined = new SecondaryLaneInfo[yellowInfos.Length + highwayYellowInfos.Length];
                        yellowInfos.CopyTo(combined, 0);
                        highwayYellowInfos.CopyTo(combined, yellowInfos.Length);
                        yellowInfos = combined;
                    }
                    sec.m_RightLanes = yellowInfos;
                    sec.m_CanFlipSides = false;
                    hostCount = yellowInfos.Length;
                    _yellowLeft = cloneBase;
                }
                // Tool-style clones host nothing, so the vanilla secondary lane pass never draws them.

                int swapped = LaneCloning.SwapMesh(cloneBase, mesh);
                _prefabSystem.UpdatePrefab(cloneBase);

                // Hosted clones are not tool styles and would collide with the tool's entry under
                // the same (style, isNA) key.
                if (!recipe.hostOnCityLanes && !recipe.hostYellowLeft) _clonesByStyle[(recipe.style, recipe.isNA)] = cloneBase;
                touched++;
                log.Debug($"applied '{recipe.cloneName}' [{recipe.style}/{(recipe.isNA ? "NA" : "EU")}]: hostedEntries={hostCount} mesh='{(mesh != null ? mesh.name : "<source>")}' swapped={swapped}");
            }

            touched += MakeEdgeStyles(laneByName, meshByName);
            log.Info($"EdgeLineCloneSystem: applied {touched} prefab(s)");
        }

        private static readonly EdgeStyle[] kEdgeStyles = (EdgeStyle[])Enum.GetValues(typeof(EdgeStyle));

        // Saved with the lanes, so it must never change.
        private static string EdgeStyleName(EdgeStyle style, bool isNA) => $"TrafficLanesMarkings {(isNA ? "NA" : "EU")} Auto Edge Line {style}";

        /// <summary>The clones the auto edge line is painted with: one per theme and "Edge line
        /// style", from the source of the hosted clones, so they lie and are cut the same. Kept
        /// apart from the tool styles, whose sources differ.</summary>
        private int MakeEdgeStyles(Dictionary<string, NetLanePrefab> laneByName, Dictionary<string, RenderPrefab> meshByName)
        {
            int made = 0;
            foreach (EdgeStyle style in kEdgeStyles)
            {
                for (int t = 0; t < 2; t++)
                {
                    bool isNA = t == 1;
                    string name = EdgeStyleName(style, isNA);
                    if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, isNA ? "NA Highway Edge Line" : "EU Highway Edge Line", name, out var clone, out var sec))
                        continue;
                    LaneCloning.ClearHosting(sec);
                    LaneCloning.SwapMesh(clone, LaneCloning.PickMesh(meshByName, TLMSetting.MeshName(style), "White Solid Line Mesh", name));
                    _prefabSystem.UpdatePrefab(clone);
                    _edgeLines[(style, isNA)] = clone;
                    made++;
                }
            }
            return made;
        }

        /// <summary>
        /// The game's stop line and yield line, per theme, found by their hosting instead of by
        /// name: a crossing marking hosted with RequireStop or RequireYield (SecondaryLaneInfo2,
        /// read by SecondaryLaneSystem to draw it across a lane at a stop sign, traffic lights
        /// or a yield sign). A marking that crosses 'Car Drive Lane 3' wins over one that
        /// does not, then the first name in ordinal order, so the pick does not depend on load
        /// order. The theme comes from the marking's ThemeObject; one without serves both.
        /// Found sources are added to <paramref name="laneByName"/>.
        /// </summary>
        private Dictionary<(CrossingSource, bool), string> FindCrossingSources(Dictionary<string, NetLanePrefab> laneByName)
        {
            var best = new Dictionary<(CrossingSource, bool), (NetLanePrefab prefab, bool onCityLane)>();
            using (var ents = _lanePrefabQuery.ToEntityArray(Unity.Collections.Allocator.Temp))
            {
                for (int i = 0; i < ents.Length; i++)
                {
                    if (!_prefabSystem.TryGetPrefab<NetLanePrefab>(ents[i], out var lane) || lane == null) continue;
                    if (lane.name.StartsWith(nameof(TrafficLanesMarkings))) continue;
                    if (!(lane is NetLaneGeometryPrefab) || !lane.TryGet<SecondaryLane>(out var sec) || sec.m_CrossingLanes == null) continue;
                    bool stop = false, yield = false, onCityLane = false;
                    foreach (var info in sec.m_CrossingLanes)
                    {
                        if (info == null) continue;
                        stop |= info.m_RequireStop;
                        yield |= info.m_RequireYield;
                        onCityLane |= info.m_Lane != null && info.m_Lane.name == kCityLaneNames[0];
                    }
                    if (!stop && !yield) continue;
                    string theme = lane.TryGet<ThemeObject>(out var th) && th.m_Theme != null ? th.m_Theme.name : null;
                    bool themed = !string.IsNullOrEmpty(theme);
                    bool na = themed && (theme.Contains("North America") || theme.StartsWith("NA"));
                    for (int t = 0; t < 2; t++)
                    {
                        bool forNA = t == 1;
                        if (themed && forNA != na) continue;
                        if (stop) Consider(best, (CrossingSource.Stop, forNA), lane, onCityLane);
                        if (yield) Consider(best, (CrossingSource.Yield, forNA), lane, onCityLane);
                    }
                }
            }
            var result = new Dictionary<(CrossingSource, bool), string>();
            foreach (var kv in best)
            {
                result[kv.Key] = kv.Value.prefab.name;
                laneByName[kv.Value.prefab.name] = kv.Value.prefab;
                log.Info($"crossing marking source for {kv.Key.Item1}/{(kv.Key.Item2 ? "NA" : "EU")}: '{kv.Value.prefab.name}'");
            }
            return result;
        }

        private static void Consider(Dictionary<(CrossingSource, bool), (NetLanePrefab prefab, bool onCityLane)> best,
            (CrossingSource, bool) key, NetLanePrefab lane, bool onCityLane)
        {
            if (best.TryGetValue(key, out var cur))
            {
                if (cur.onCityLane && !onCityLane) return;
                if (cur.onCityLane == onCityLane && string.CompareOrdinal(cur.prefab.name, lane.name) <= 0) return;
            }
            best[key] = (lane, onCityLane);
        }

        /// <summary>
        /// Two SecondaryLaneInfo entries per city lane, matching what vanilla uses for 'Highway Drive Lane 3':
        ///   - { RequireSafe } draws the edge line on straight segments.
        ///   - { RequireMerge, RequireSafeMaster } continues the line through merges (onramps, width
        ///     transitions) on the master side of the merge.
        /// Without the second entry the line would stop at every merge point.
        /// </summary>
        private static SecondaryLaneInfo[] MakeCityLaneInfos(IReadOnlyList<NetLanePrefab> lanes)
        {
            var arr = new SecondaryLaneInfo[lanes.Count * 2];
            for (int i = 0; i < lanes.Count; i++)
            {
                arr[i * 2] = new SecondaryLaneInfo { m_Lane = lanes[i], m_RequireSafe = true };
                arr[i * 2 + 1] = new SecondaryLaneInfo { m_Lane = lanes[i], m_RequireMerge = true, m_RequireSafeMaster = true };
            }
            return arr;
        }
    }
}
