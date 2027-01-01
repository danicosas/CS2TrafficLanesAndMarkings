using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Systems.Emission;
using LineStyle = TrafficLanesMarkings.TLMSetting.ParkingLineStyleEnum;
using EndStyle = TrafficLanesMarkings.TLMSetting.ParkingEndStyleEnum;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Marks parallel street-parking zones, which vanilla leaves as bare asphalt.
    ///
    /// Vanilla only marks perpendicular and angled bays ('Parking Cross Line', 'Car Bay Line').
    /// Parallel parking uses the 'Parking Lane 2' lane prefab, which no vanilla marking references.
    /// Two prefabs per region theme are cloned from the closest vanilla marking, so material, LODs,
    /// submeshes and archetype come along:
    ///
    ///  * "Parallel Parking Line", cloned from 'Car Bay Line' and hosted on 'Parking Lane 2' on the
    ///    parking side: a line along the whole zone.
    ///  * "Parallel Parking End", cloned from 'Parking Cross Line', with 'Parking Lane 2' in
    ///    m_CrossingLanes. That lane has SlotInterval 0 (a single slot), so the crossing path draws
    ///    exactly one tick at the block start and one at the block end; RequireContinue=false keeps
    ///    both ends.
    ///
    /// These four are in the lists of the lanes for good. Of each there is a copy per style in the
    /// options, with that mesh (vanilla or one of TLM's own, <see cref="LineMeshSystem"/>) and in
    /// no lane's list: the secondary lane pass paints the one for the style chosen now, or nothing
    /// (TlmAutoLines in CustomSecondaryLaneSystem.Tlm.cs).
    ///
    /// Vanilla prefabs are never edited. CustomSecondaryLaneSystem places and cuts the lines.
    /// </summary>
    public partial class ParkingLineCloneSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Carriageway-side host lanes for the longitudinal line (from the 'Car Bay Line' left list).
        private static readonly string[] kCarriagewayLaneNames =
        {
            "Car Drive Lane 3", "Car Drive Lane 3 - Tram", "Public Transport Lane 3", "Public Transport Lane 3 - Tram",
        };

        // 'Parking Lane 2' is present in a road section exactly when it has a parallel parking zone.
        // 'Boarding Lane 0' is always present, even with a wide sidewalk and no parking, so hosting on
        // it would draw the line everywhere and cover the curb edge line.
        private const string kParkingLaneName = "Parking Lane 2";

        // Used when the chosen mesh cannot be resolved.
        private const string kFallbackLineMesh = "White Dashed Line Mesh - Dense";
        private const string kFallbackEndMesh = "White Solid Line Mesh";

        private enum Role { Longitudinal, End }
        // The names of the clones, and of their copies per style (the name and the style's), are
        // saved with the lanes, so they must never change.
        private static readonly (string src, string clone, Role role, bool isNA)[] kRecipes =
        {
            ("EU Car Bay Line",       "TrafficLanesMarkings EU Parallel Parking Line", Role.Longitudinal, false),
            ("NA Car Bay Line",       "TrafficLanesMarkings NA Parallel Parking Line", Role.Longitudinal, true),
            ("EU Parking Cross Line", "TrafficLanesMarkings EU Parallel Parking End",  Role.End,          false),
            ("NA Parking Cross Line", "TrafficLanesMarkings NA Parallel Parking End",  Role.End,          true),
        };

        private static readonly LineStyle[] kLineStyles = (LineStyle[])Enum.GetValues(typeof(LineStyle));
        private static readonly EndStyle[] kEndStyles = Array.FindAll((EndStyle[])Enum.GetValues(typeof(EndStyle)), style => style != EndStyle.None);

        private PrefabSystem _prefabSystem;
        private EntityQuery _lanePrefabQuery;
        private EntityQuery _meshPrefabQuery;
        private bool _done;
        // The four clones, in kRecipes order. Entities are resolved through PrefabSystem on
        // every call because UpdatePrefab recreates them (see EdgeLineCloneSystem).
        private readonly NetLanePrefab[] _clones = new NetLanePrefab[4];
        // The copies per style, by (style, isNA).
        private readonly Dictionary<(LineStyle, bool), NetLanePrefab> _lines = new();
        private readonly Dictionary<(EndStyle, bool), NetLanePrefab> _ends = new();
        private NetLanePrefab _parkingLane;

        /// <summary>Current prefab entity of each parallel parking clone in the lists of the lanes
        /// (EU line, NA line, EU end, NA end), Entity.Null for one that does not exist.
        /// CustomSecondaryLaneSystem leaves them out on a road side where parking is
        /// banned.</summary>
        public void GetCloneEntities(out Entity euLine, out Entity naLine, out Entity euEnd, out Entity naEnd)
        {
            euLine = Resolve(0);
            naLine = Resolve(1);
            euEnd = Resolve(2);
            naEnd = Resolve(3);
        }

        /// <summary>The clone parking lines are painted with, or Entity.Null.</summary>
        public Entity GetLine(LineStyle style, bool isNA) => _lines.TryGetValue((style, isNA), out var clone) ? EntityOf(clone) : Entity.Null;

        /// <summary>The clone the ticks at their ends are painted with, or Entity.Null.</summary>
        public Entity GetEnd(EndStyle style, bool isNA) => _ends.TryGetValue((style, isNA), out var clone) ? EntityOf(clone) : Entity.Null;

        /// <summary>Adds the prefab of the lane that every road with parking lines has.</summary>
        public void AddLanes(HashSet<Entity> into)
        {
            if (_parkingLane != null) into.Add(EntityOf(_parkingLane));
        }

        private Entity Resolve(int i) => EntityOf(_clones[i]);

        private Entity EntityOf(NetLanePrefab prefab)
            => _prefabSystem != null && prefab != null ? _prefabSystem.GetEntity(prefab) : Entity.Null;

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _lanePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetLaneData>());
            _meshPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<MeshData>());
            RequireForUpdate(_lanePrefabQuery);
        }

        // Runs once per save load, with no mid-session re-run on purpose (see EdgeLineCloneSystem).

        protected override void OnUpdate()
        {
            if (_done) return;
            _done = true;
            Enabled = false;
            // Runs even when ParkingMarkingsEnabled is off: saved games reference the spawned
            // sublanes' prefabs by name, and missing clones mean "Unknown prefab ID" errors and
            // stale entities.
            try { ApplyOrUpdate(); }
            catch (Exception e) { log.Error(e, "ParkingLineCloneSystem failed"); }
        }

        /// <summary>
        /// Creates or refreshes the parking-marking prefabs. Idempotent.
        /// </summary>
        public void ApplyOrUpdate()
        {
            // For the clones in the lanes' lists. Only cities saved before there was a copy per
            // style have lanes of these, so they get the style chosen when the game starts: such a
            // city looks as it did until its roads are painted again (AutoLineSystem).
            AutoLineOptions options = AutoLineOptions.Current;
            string lineMeshName = TLMSetting.MeshName(options.parkingStyle);
            string endMeshName = TLMSetting.MeshName(options.parkingEndStyle);

            // Resolve every prefab we need by name in one pass over NetLanePrefab entities.
            var wantedLanes = new HashSet<string>(kCarriagewayLaneNames) { kParkingLaneName };
            foreach (var r in kRecipes)
            {
                wantedLanes.Add(r.src);
                wantedLanes.Add(r.clone);
                if (r.role == Role.Longitudinal) foreach (LineStyle style in kLineStyles) wantedLanes.Add(StyleName(r.clone, style));
                else foreach (EndStyle style in kEndStyles) wantedLanes.Add(StyleName(r.clone, style));
            }
            var laneByName = LaneCloning.FindLanes(_prefabSystem, _lanePrefabQuery, wantedLanes);

            var carriageway = LaneCloning.ResolveLanes(laneByName, kCarriagewayLaneNames, "carriageway host lane");
            if (!laneByName.TryGetValue(kParkingLaneName, out var parkingLane) || parkingLane == null)
            { log.Warn($"parallel parking lane '{kParkingLaneName}' not found — aborting"); return; }
            if (carriageway.Count == 0) { log.Warn("no carriageway host lanes found — aborting"); return; }
            _parkingLane = parkingLane;

            var meshNames = new HashSet<string> { kFallbackLineMesh, kFallbackEndMesh };
            foreach (LineStyle style in kLineStyles) meshNames.Add(TLMSetting.MeshName(style));
            foreach (EndStyle style in kEndStyles) meshNames.Add(TLMSetting.MeshName(style));
            var meshByName = LaneCloning.ResolveMeshes(_prefabSystem, _meshPrefabQuery, meshNames);
            RenderPrefab lineMesh = LaneCloning.PickMesh(meshByName, lineMeshName, kFallbackLineMesh, "longitudinal line");
            RenderPrefab endMesh = endMeshName != null ? LaneCloning.PickMesh(meshByName, endMeshName, kFallbackEndMesh, "end tick") : null;

            int touched = 0;
            for (int r = 0; r < kRecipes.Length; r++)
            {
                var (srcName, cloneName, role, isNA) = kRecipes[r];
                if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, srcName, cloneName, out var cloneBase, out var sec))
                    continue;
                _clones[r] = cloneBase;

                Lay(sec, role);
                RenderPrefab mesh;
                if (role == Role.Longitudinal)
                {
                    sec.m_LeftLanes = MakeInfos(carriageway);
                    sec.m_RightLanes = MakeInfos(new[] { parkingLane });
                    mesh = lineMesh;
                    foreach (LineStyle style in kLineStyles)
                        if (TryMakeStyle(laneByName, meshByName, srcName, StyleName(cloneName, style), role, TLMSetting.MeshName(style), out var clone)) { _lines[(style, isNA)] = clone; touched++; }
                }
                else // Role.End
                {
                    sec.m_CrossingLanes = MakeCrossInfos(new[] { parkingLane });
                    mesh = endMesh ?? lineMesh;
                    foreach (EndStyle style in kEndStyles)
                        if (TryMakeStyle(laneByName, meshByName, srcName, StyleName(cloneName, style), role, TLMSetting.MeshName(style), out var clone)) { _ends[(style, isNA)] = clone; touched++; }
                }

                int swapped = LaneCloning.SwapMesh(cloneBase, mesh);
                _prefabSystem.UpdatePrefab(cloneBase);
                touched++;
                log.Debug($"applied '{cloneName}' ({role}): mesh='{(mesh != null ? mesh.name : "<source>")}' swapped={swapped}");
            }

            log.Info($"ParkingLineCloneSystem: applied {touched} prefab(s) (line='{lineMeshName}', end='{endMeshName ?? "(none)"}')");
        }

        private static string StyleName(string cloneName, LineStyle style) => $"{cloneName} {style}";

        private static string StyleName(string cloneName, EndStyle style) => $"{cloneName} {style}";

        /// <summary>A clone to paint with: as the one in the lanes' lists, with the mesh of one
        /// style, and in no list.</summary>
        private bool TryMakeStyle(Dictionary<string, NetLanePrefab> laneByName, Dictionary<string, RenderPrefab> meshByName,
            string srcName, string name, Role role, string meshName, out NetLanePrefab clone)
        {
            if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, laneByName, srcName, name, out clone, out var sec)) return false;
            Lay(sec, role);
            bool line = role == Role.Longitudinal;
            LaneCloning.SwapMesh(clone, LaneCloning.PickMesh(meshByName, meshName, line ? kFallbackLineMesh : kFallbackEndMesh, name));
            _prefabSystem.UpdatePrefab(clone);
            return true;
        }

        /// <summary>How a clone lies on the road, without any lane it is painted along.</summary>
        private static void Lay(SecondaryLane sec, Role role)
        {
            LaneCloning.ClearHosting(sec);
            sec.m_CanFlipSides = true;
            sec.m_FitToParkingSpaces = role == Role.End;
            if (role != Role.End) return;
            sec.m_LengthOffset = new float2(-0.1f, 0f);
            sec.m_PositionOffset = new float3(0.1f, 0f, 0f);
        }

        private static SecondaryLaneInfo[] MakeInfos(IReadOnlyList<NetLanePrefab> lanes)
        {
            var arr = new SecondaryLaneInfo[lanes.Count];
            for (int i = 0; i < lanes.Count; i++) arr[i] = new SecondaryLaneInfo { m_Lane = lanes[i], m_RequireSafe = true };
            return arr;
        }

        private static SecondaryLaneInfo2[] MakeCrossInfos(IReadOnlyList<NetLanePrefab> lanes)
        {
            var arr = new SecondaryLaneInfo2[lanes.Count];
            for (int i = 0; i < lanes.Count; i++) arr[i] = new SecondaryLaneInfo2 { m_Lane = lanes[i], m_RequireContinue = false };
            return arr;
        }
    }
}
