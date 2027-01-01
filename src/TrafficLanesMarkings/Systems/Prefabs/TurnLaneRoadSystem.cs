using System;
using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UniqueAssetTrackingSystem = Game.UI.InGame.UniqueAssetTrackingSystem;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Makes the road types with a center turn lane: one for each of the game's two-way city
    /// roads whose two directions meet at a median without a width ('Road Median 0'). A copy of
    /// the road gets a 3 m section in that median's place, made from the game's own drive
    /// section. Its one car lane is driven both ways (CarLane.m_Twoway).
    ///
    /// The game puts neighbouring car lanes that run the same way into one group and does not
    /// look at Twoway for that (NetCompositionHelpers.AddCompositionLanes), so directly beside the
    /// through lanes the center lane would become one more through lane. A lane that is no road
    /// lane ends a group: the bare 'Tiled Dummy Lane 2', which the game has in the median of its
    /// pedestrian street, lies on either side of the center lane. No piece blocks traffic, so all
    /// lanes stay one carriageway and driveways join every one of them.
    ///
    /// How vehicles use the lane is in CustomLaneSystem.TurnLane.cs. The lines along it are two
    /// markings, one per theme, cloned from the game's line for a road on which one direction may
    /// pass: solid on the side of the through lanes, dashed on that of the center lane.
    ///
    /// Makes them once per session, first in a PrefabUpdate: what is added there is new to the
    /// game's own prefab systems later in the same phase, like the prefabs the game loads. That is
    /// the first update in which every piece of the game it copies is found; until then it tries
    /// again each update. After that it only takes the road types into the road menu and out of
    /// it, as the option says.
    /// </summary>
    public partial class TurnLaneRoadSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        /// <summary>In front of the name of the game's prefab a copy is made from. The names of
        /// the roads and lanes are saved with a city, so neither this nor the names below may
        /// ever change.</summary>
        public const string kPrefix = "TrafficLanesMarkings Turn Lane ";

        public const string kSmallRoad = "Small Road";
        public const string kSmallRoadParking = "Small Road - Double Sided Parking";
        public const string kSmallRoadAngledParking = "Small Road - Double Sided Parking Angled";
        public const string kMediumRoad = "Medium Road";
        public const string kMediumRoadParking = "Medium Road - Double Sided Parking";
        public const string kMediumRoadAngledParking = "Medium Road - Double Sided Parking Angled";
        public const string kLargeRoad = "Large Road";

        // The number is added to the source's place in the road menu. The game leaves no free
        // number behind the roads with parking; an equal one still puts the two side by side.
        private static readonly (string source, int menuOffset)[] kRoads =
        {
            (kSmallRoad, 1),
            (kSmallRoadParking, 0),
            (kSmallRoadAngledParking, 0),
            (kMediumRoad, 1),
            (kMediumRoadParking, 0),
            (kMediumRoadAngledParking, 0),
            (kLargeRoad, 1),
        };

        private const string kDriveLane = "Car Drive Lane 3";
        private const string kSeparatorLane = "Tiled Dummy Lane 2";
        private const string kDriveSection = "Car Drive Section 3";
        private const string kMedianSection = "Road Median 0";
        // Lanes are sorted by their place across the road, so this only has to be more than 0.
        private const float kSeparatorOffsetM = 0.1f;

        private static readonly (string source, string clone)[] kLines =
        {
            ("EU Highway Center Line - Passing One", "TrafficLanesMarkings EU Turn Lane Line"),
            ("NA Highway Center Line - Passing One", "TrafficLanesMarkings NA Turn Lane Line"),
        };

        // Updates of the phase to wait for a piece of the game before giving up for the session.
        private const int kMaxTries = 600;

        private PrefabSystem _prefabSystem;
        private EntityQuery _lanePrefabQuery;
        private EntityQuery _sectionPrefabQuery;
        private EntityQuery _roadPrefabQuery;
        private bool _made;
        private int _tries;
        // The road types are in the road menu, and where in it each belongs.
        private bool _inMenu;
        private readonly List<(RoadPrefab road, UIGroupPrefab group)> _roads = new();
        // The lines along the center lane, in kLines order.
        private readonly NetLanePrefab[] _lines = new NetLanePrefab[2];

        /// <summary>The lines on either side of the center lane, per theme; Entity.Null for one
        /// that does not exist.</summary>
        public void GetLines(out Entity lineEU, out Entity lineNA)
        {
            lineEU = _lines[0] != null ? _prefabSystem.GetEntity(_lines[0]) : Entity.Null;
            lineNA = _lines[1] != null ? _prefabSystem.GetEntity(_lines[1]) : Entity.Null;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _lanePrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetLaneData>());
            _sectionPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetSectionData>());
            _roadPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<RoadData>());
            RequireForUpdate(_lanePrefabQuery);
        }

        protected override void OnUpdate()
        {
            if (_made)
            {
                FollowOption();
                return;
            }
            // Runs with the option off too: a city keeps its roads by the names of their
            // prefabs, and a road whose prefab is missing is lost when the city loads. The option
            // only takes the road types out of the menu. For the same reason Mod.OnLoad registers
            // this system even when TLM then switches itself off for the session.
            try { _made = AddRoads(); }
            catch (Exception e)
            {
                _made = true;
                log.Error(e, "TurnLaneRoadSystem failed");
            }
        }

        /// <summary>False while a piece of the game is not there yet: the next update tries again.
        /// Nothing is added before every piece is found, so a later try starts clean.</summary>
        private bool AddRoads()
        {
            var wanted = new HashSet<string>(EdgeLineCloneSystem.kCityLaneNames) { kDriveLane, kSeparatorLane };
            foreach (var line in kLines) wanted.Add(line.source);
            var lanes = LaneCloning.FindLanes(_prefabSystem, _lanePrefabQuery, wanted);
            // By name over the prefabs themselves, as the lanes are found: a prefab's ID also
            // holds a hash when the prefab comes from an asset, and then its type and name alone
            // do not find it.
            var sections = FindByName<NetSectionPrefab>(_sectionPrefabQuery, new HashSet<string> { kDriveSection });
            var sourceNames = new HashSet<string>();
            foreach (var (source, _) in kRoads) sourceNames.Add(source);
            var sources = FindByName<RoadPrefab>(_roadPrefabQuery, sourceNames);

            var missing = new List<string>();
            if (!lanes.TryGetValue(kDriveLane, out var driveLane)) missing.Add($"lane '{kDriveLane}'");
            if (!lanes.TryGetValue(kSeparatorLane, out var separator)) missing.Add($"lane '{kSeparatorLane}'");
            if (!sections.TryGetValue(kDriveSection, out var driveSection)) missing.Add($"section '{kDriveSection}'");
            bool core = missing.Count == 0;
            foreach (var (source, _) in kRoads)
                if (!sources.ContainsKey(source)) missing.Add($"road '{source}'");
            // Wait while anything is missing. At the end go on with the roads that are there, if
            // the lanes and the section are: a road the game dropped costs only its own version.
            if (missing.Count > 0 && ++_tries < kMaxTries) return false;
            if (!core || sources.Count == 0)
            {
                log.Error($"TurnLaneRoadSystem: not in the game after {_tries} tries: {string.Join(", ", missing)}. No road types with a turn lane. "
                    + $"Seen: {_lanePrefabQuery.CalculateEntityCount()} lanes, {_sectionPrefabQuery.CalculateEntityCount()} sections, {_roadPrefabQuery.CalculateEntityCount()} roads");
                return true;
            }

            var centerLane = Copy(driveLane);
            if (!centerLane.TryGet<CarLane>(out var carLane))
            {
                log.Error($"TurnLaneRoadSystem: '{kDriveLane}' is no car lane any more, no road types with a turn lane");
                return true;
            }
            carLane.m_Twoway = true;
            _prefabSystem.AddPrefab(centerLane);
            AddLines(lanes, centerLane);

            var section = MakeSection(driveSection, driveLane, centerLane, separator);
            // No settings: TLM has switched itself off, so there are no names for the roads and
            // no lane rules. Those in the city stay; no new ones are offered.
            bool inMenu = _inMenu = Mod.Settings != null && Mod.Settings.TurnLaneRoadsEnabled;
            int added = 0;
            foreach (var (source, menuOffset) in kRoads)
                if (AddRoad(sources, source, menuOffset, section, inMenu)) added++;
            log.Info($"TurnLaneRoadSystem: {added} of {kRoads.Length} road types with a turn lane, {(inMenu ? "in" : "not in")} the road menu{(_tries > 0 ? $", after {_tries} tries" : "")}");
            return true;
        }

        /// <summary>The section for the middle of the road: the pieces of the game's drive
        /// section, those with a lane replaced by copies that have the center lane. The section
        /// knows what to show as a road's median (the game's 'Small Road Asymmetric' uses it as
        /// one).</summary>
        private NetSectionPrefab MakeSection(NetSectionPrefab source, NetLanePrefab driveLane, NetLanePrefab centerLane, NetLanePrefab separator)
        {
            var section = Copy(source);
            var pieces = new Dictionary<NetPiecePrefab, NetPiecePrefab>();
            foreach (var info in section.m_Pieces)
            {
                if (info.m_Piece == null || !info.m_Piece.Has<NetPieceLanes>()) continue;
                if (!pieces.TryGetValue(info.m_Piece, out var piece))
                {
                    piece = MakePiece(info.m_Piece, driveLane, centerLane, separator);
                    pieces[info.m_Piece] = piece;
                }
                info.m_Piece = piece;
            }
            _prefabSystem.AddPrefab(section);
            return section;
        }

        private NetPiecePrefab MakePiece(NetPiecePrefab source, NetLanePrefab driveLane, NetLanePrefab centerLane, NetLanePrefab separator)
        {
            var piece = Copy(source);
            // Arrows and symbols on the road, for a lane driven one way.
            piece.Remove<NetPieceObjects>();
            if (piece.TryGet<NetPieceLanes>(out var pieceLanes))
            {
                var lanes = new List<NetLaneInfo>();
                foreach (var info in pieceLanes.m_Lanes)
                {
                    if (info.m_Lane != driveLane)
                    {
                        lanes.Add(info);
                        continue;
                    }
                    var aside = new float3(kSeparatorOffsetM, 0f, 0f);
                    lanes.Add(new NetLaneInfo { m_Lane = separator, m_Position = info.m_Position - aside });
                    lanes.Add(new NetLaneInfo { m_Lane = centerLane, m_Position = info.m_Position, m_FindAnchor = info.m_FindAnchor });
                    lanes.Add(new NetLaneInfo { m_Lane = separator, m_Position = info.m_Position + aside });
                }
                pieceLanes.m_Lanes = lanes.ToArray();
            }
            _prefabSystem.AddPrefab(piece);
            return piece;
        }

        private bool AddRoad(Dictionary<string, RoadPrefab> sources, string sourceName, int menuOffset, NetSectionPrefab section, bool inMenu)
        {
            if (!sources.TryGetValue(sourceName, out RoadPrefab source))
            {
                log.Warn($"TurnLaneRoadSystem: '{sourceName}' not found, no version with a turn lane");
                return false;
            }
            var road = Copy(source);
            int median = Array.FindIndex(road.m_Sections, s => s.m_Median && s.m_Section != null && s.m_Section.name == kMedianSection);
            if (median < 0)
            {
                log.Warn($"TurnLaneRoadSystem: '{sourceName}' has no '{kMedianSection}' any more, no version with a turn lane");
                return false;
            }
            road.m_Sections[median].m_Section = section;

            if (road.TryGet<UIObject>(out var menu))
            {
                menu.m_Priority += menuOffset;
                if (menu.m_Group != null) _roads.Add((road, menu.m_Group));
                if (!inMenu) menu.m_Group = null;
            }
            return _prefabSystem.AddPrefab(road);
        }

        private void FollowOption()
        {
            // Without settings TLM is off, or the game closes.
            if (Mod.Settings == null || Mod.Settings.TurnLaneRoadsEnabled == _inMenu) return;
            _inMenu = !_inMenu;
            // None was made: there is nothing to move, and nothing to report.
            if (_roads.Count == 0) return;
            foreach (var (road, group) in _roads) SetInMenu(road, group);
            // Has the game's toolbar list its roads anew; that is all its listeners do.
            World.GetExistingSystemManaged<UniqueAssetTrackingSystem>()?.EventUniqueAssetStatusChanged?.Invoke(Entity.Null, false);
            log.Info($"TurnLaneRoadSystem: the road types with a turn lane are now {(_inMenu ? "in" : "not in")} the road menu");
        }

        /// <summary>What UIObject.LateInitialize does for a road type with a place in a menu, or what
        /// UIInitializeSystem does when one goes.</summary>
        private void SetInMenu(RoadPrefab road, UIGroupPrefab group)
        {
            if (!road.TryGet<UIObject>(out var menu)) return;
            if (!_prefabSystem.TryGetEntity(road, out Entity roadEntity) || !EntityManager.HasComponent<UIObjectData>(roadEntity)) return;
            menu.m_Group = _inMenu ? group : null;

            UIGroupPrefab shown = UIAssetCategoryMerge.Resolve(group);
            Entity groupEntity = _prefabSystem.GetEntity(shown);
            var elements = EntityManager.GetBuffer<UIGroupElement>(groupEntity);
            for (int i = elements.Length - 1; i >= 0; i--)
                if (elements[i].m_Prefab == roadEntity) elements.RemoveAt(i);
            var requirements = EntityManager.GetBuffer<UnlockRequirement>(groupEntity);
            for (int i = requirements.Length - 1; i >= 0; i--)
                if (requirements[i].m_Prefab == roadEntity) requirements.RemoveAt(i);
            if (_inMenu) shown.AddElement(EntityManager, roadEntity);

            var data = EntityManager.GetComponentData<UIObjectData>(roadEntity);
            data.m_Group = _inMenu ? groupEntity : Entity.Null;
            EntityManager.SetComponentData(roadEntity, data);
        }

        /// <summary>The lines on either side of the center lane. The game paints a line between
        /// two lanes only where a marking lists both, and none lists the new lane.</summary>
        private void AddLines(Dictionary<string, NetLanePrefab> lanes, NetLanePrefab centerLane)
        {
            var through = new List<SecondaryLaneInfo>();
            foreach (var lane in LaneCloning.ResolveLanes(lanes, EdgeLineCloneSystem.kCityLaneNames, "through lane"))
                through.Add(new SecondaryLaneInfo { m_Lane = lane, m_RequireSafe = true });

            for (int i = 0; i < kLines.Length; i++)
            {
                if (!LaneCloning.TryGetOrDuplicate(_prefabSystem, lanes, kLines[i].source, kLines[i].clone, out _lines[i], out var line)) continue;
                // The mesh is solid on the side of m_LeftLanes. One of the two through lanes runs
                // the way the center lane is drawn and the other against it, so the line may not
                // ask for either, and has to be allowed to turn round.
                line.m_LeftLanes = through.ToArray();
                line.m_RightLanes = new[] { new SecondaryLaneInfo { m_Lane = centerLane, m_RequireSafe = true } };
                line.m_CrossingLanes = Array.Empty<SecondaryLaneInfo2>();
                line.m_CanFlipSides = true;
                line.m_RequireOpposite = false;
                line.m_RequireParallel = false;
            }
        }

        /// <summary>The prefabs of <paramref name="query"/> with one of <paramref name="names"/>, by
        /// name. The first with a name wins, as in <see cref="LaneCloning.FindLanes"/>.</summary>
        private Dictionary<string, T> FindByName<T>(EntityQuery query, HashSet<string> names) where T : PrefabBase
        {
            var result = new Dictionary<string, T>();
            var entities = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < entities.Length; i++)
            {
                if (!_prefabSystem.TryGetPrefab<T>(entities[i], out var prefab) || prefab == null) continue;
                if (names.Contains(prefab.name) && !result.ContainsKey(prefab.name)) result[prefab.name] = prefab;
            }
            entities.Dispose();
            return result;
        }

        /// <summary>A copy that is not added yet: what a prefab is made of has to be settled
        /// before PrefabSystem.AddPrefab, which gives its entity the components for it.</summary>
        private static T Copy<T>(T source) where T : PrefabBase
        {
            var copy = (T)source.Clone(kPrefix + source.name);
            copy.Remove<ObsoleteIdentifiers>();
            return copy;
        }
    }
}
