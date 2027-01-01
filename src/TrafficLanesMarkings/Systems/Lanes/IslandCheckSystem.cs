using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.SceneFlow;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Systems.UI;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Looks at the raised islands (MarkingFillKind.Island) again when something around them changed,
    /// with the checks the marking tool makes when one is drawn (<see cref="IslandLanes"/>).
    ///
    /// A junction that was built again: what its islands close is compared with what they closed
    /// before. Ways that are closed now are reported in the "Road changed" notice
    /// (<see cref="DroppedSettings"/>). The marking tool asks the player before a lane loses its only
    /// way on; here nobody can be asked, so such a way stays open (<see cref="IslandOpenWay"/>), the
    /// junction is built once more and the notice says so. What the player draws or a city's file
    /// brings is told here (<see cref="Accept"/>), and is not reported again.
    ///
    /// A road that was built again, or whose parking ban changed: an island on one of its lanes goes,
    /// because nothing closes a lane of a road. So does an island of a junction on a lane of one of its
    /// roads, when the junction or one of those roads was built again: a road end that is moved, turned
    /// or given other lanes can come to lie under it.
    ///
    /// Modification1, after the marking systems: by then the lanes of the frame before exist, and a
    /// junction or road that is about to be built once more because its drawings moved is tagged
    /// Updated and waits. While a city loads they wait as well, because no notice is shown then.
    /// Main thread.
    /// </summary>
    public partial class IslandCheckSystem : GameSystemBase
    {
        private EntityQuery _islandJunctions;
        private EntityQuery _islandRoads;
        private EntityQuery _builtJunctions;
        private EntityQuery _unusedOpenWays;
        private EntityQuery _changedBans;
        private NameSystem _names;

        // What the islands of each junction closed when it was last looked at.
        private readonly Dictionary<Entity, IslandLanes.ClosedWays> _closed = new Dictionary<Entity, IslandLanes.ClosedWays>();
        private readonly HashSet<Entity> _junctions = new HashSet<Entity>();
        // Junctions and roads with islands that can lie on a lane of a road now.
        private readonly HashSet<Entity> _rebuilt = new HashSet<Entity>();
        // Those that lost an island in this frame and are built once more.
        private readonly HashSet<Entity> _removedFrom = new HashSet<Entity>();
        private readonly List<Entity> _ready = new List<Entity>();
        private bool _loadPending;
        private int _closureOrder;
        private int _banOrder;
        private int _cityVersion;

        protected override void OnCreate()
        {
            base.OnCreate();
            _names = World.GetOrCreateSystemManaged<NameSystem>();
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _islandJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<MarkingArea>() },
                None = notTempDeleted,
            });
            _islandRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<MarkingArea>() },
                None = notTempDeleted,
            });
            // The lane system writes the list anew each time it builds a junction with islands.
            _builtJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<IslandClosure>() },
                None = notTempDeleted,
            });
            _builtJunctions.SetChangedVersionFilter(ComponentType.ReadOnly<IslandClosure>());
            _unusedOpenWays = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<IslandOpenWay>() },
                None = new[] { ComponentType.ReadOnly<IslandClosure>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _changedBans = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<ParkingBan>() },
                None = notTempDeleted,
            });
            _changedBans.SetChangedVersionFilter(ComponentType.ReadOnly<ParkingBan>());
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Of the city before.
            _closed.Clear();
            _junctions.Clear();
            _rebuilt.Clear();
            _loadPending = true;
        }

        /// <summary>The islands of a junction were changed, and <paramref name="effect"/> is what they
        /// do now: the player was told, or asked, or the summary of an import says so.</summary>
        public void Accept(Entity node, IslandLanes.Effect effect)
        {
            if (!EntityManager.HasComponent<Node>(node)) return;
            IslandLanes.CloseOpenWays(EntityManager, node, effect);
            _closed[node] = new IslandLanes.ClosedWays { ways = effect.known };
        }

        /// <summary>Islands went from one junction to another with <paramref name="roads"/>, each old
        /// road with the one that took its place and has the same lanes: what they closed between
        /// these roads, or kept open, is nothing new there. Called by JunctionCarryOver, before the
        /// lanes are built.</summary>
        public void IslandsMoved(Entity from, Entity to, Dictionary<Entity, Entity> roads)
        {
            if (!IslandLanes.HasIslands(EntityManager, to)) return;
            IslandLanes.MoveOpenWays(EntityManager, from, to, roads);
            // A junction that was not looked at since the load has no list of what is closed.
            if (!_closed.TryGetValue(from, out var known) || known.allButThese) return;
            if (!_closed.TryGetValue(to, out var there)) _closed[to] = there = new IslandLanes.ClosedWays();
            if (!there.allButThese) there.ways.AddRange(IslandLanes.AtOtherJunction(known.ways, roads));
        }

        /// <summary>The road, or the junction or a road that ends at it, is being built again in this
        /// frame. Called by SegmentRuleSystem for roads and by MarkingMotionSystem for
        /// junctions.</summary>
        public void Rebuilt(Entity owner)
        {
            if (IslandLanes.HasIslands(EntityManager, owner)) _rebuilt.Add(owner);
        }

        protected override void OnUpdate()
        {
            if (_loadPending)
            {
                _loadPending = false;
                RememberLoaded();
            }
            CheckRoadLanes();
            WatchParkingBans();
            if (TLMUISystem.TlmBuildsLanes()) CheckJunctions();
            DropUnused();
        }

        /// <summary>Before the first lanes of a loaded city are built.</summary>
        private void RememberLoaded()
        {
            _banOrder = EntityManager.GetComponentOrderVersion<ParkingBan>();
            _cityVersion = CitySettingsSystem.Version;
            using var nodes = _islandJunctions.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
                if (IslandLanes.HasIslands(EntityManager, nodes[i])) _closed[nodes[i]] = IslandLanes.ClosedInSave(EntityManager, nodes[i]);
        }

        /// <summary>Whether a junction or road that waits is built: nothing has it built once more in
        /// this frame.</summary>
        private void CollectReady(HashSet<Entity> waiting)
        {
            _ready.Clear();
            foreach (Entity owner in waiting)
                if (!EntityManager.HasComponent<Updated>(owner)) _ready.Add(owner);
            for (int i = 0; i < _ready.Count; i++) waiting.Remove(_ready[i]);
        }

        private bool IsThere(Entity owner) => EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner);

        // ----- lanes of roads --------------------------------------------------------------

        private void CheckRoadLanes()
        {
            _removedFrom.Clear();
            if (_rebuilt.Count == 0 || GameManager.instance.isGameLoading) return;
            CollectReady(_rebuilt);
            for (int i = 0; i < _ready.Count; i++)
            {
                Entity owner = _ready[i];
                if (!IsThere(owner)) continue;
                int removed = IslandLanes.RemoveOnRoadLanes(EntityManager, owner);
                if (removed == 0) continue;
                _removedFrom.Add(owner);
                DroppedSettings.Add(DroppedKind.RoadDrawing, removed);
                // The marking tool may have this junction or road selected.
                World.GetExistingSystemManaged<MarkingNodeToolSystem>()?.RefreshSelection(owner);
                Mod.log.Info($"islands: {(EntityManager.HasComponent<Node>(owner) ? "node" : "edge")} {owner.Index}: {removed} raised island(s) removed, a lane, parking or a driveway of a road is there now");
            }
        }

        /// <summary>A ban that came, went or was switched off for the city changes where cars park. The
        /// lanes have it at the end of the frame (ParkingBanSystem), so the junctions and roads are
        /// looked at in the next one.</summary>
        private void WatchParkingBans()
        {
            int order = EntityManager.GetComponentOrderVersion<ParkingBan>();
            if (order == _banOrder && CitySettingsSystem.Version == _cityVersion && _changedBans.IsEmpty) return;
            _banOrder = order;
            _cityVersion = CitySettingsSystem.Version;
            using var roads = _islandRoads.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < roads.Length; i++) Rebuilt(roads[i]);
            using var junctions = _islandJunctions.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < junctions.Length; i++) Rebuilt(junctions[i]);
        }

        // ----- junctions -----------------------------------------------------------------

        private void CheckJunctions()
        {
            if (!_builtJunctions.IsEmpty)
            {
                using var nodes = _builtJunctions.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) _junctions.Add(nodes[i]);
            }
            if (_junctions.Count == 0 || GameManager.instance.isGameLoading) return;
            CollectReady(_junctions);
            for (int i = 0; i < _ready.Count; i++)
            {
                // Its list of what is closed still has the ways of the island that went; it is written
                // anew when the junction is built again.
                if (_removedFrom.Contains(_ready[i])) continue;
                if (IsThere(_ready[i]) && EntityManager.HasBuffer<IslandClosure>(_ready[i])) CheckJunction(_ready[i]);
            }
        }

        private void CheckJunction(Entity node)
        {
            // Without an entry its islands are not known to have closed anything.
            if (!_closed.TryGetValue(node, out var known)) known = new IslandLanes.ClosedWays();
            var effect = IslandLanes.JudgeBuilt(EntityManager, node, known);
            _closed[node] = new IslandLanes.ClosedWays { ways = effect.known };
            if (effect.closed.Count > 0)
            {
                string ways = IslandLanes.WayNames(EntityManager, _names, node, effect.closed);
                DroppedSettings.Add(DroppedKind.ClosedWay, effect.closed.Count, ways);
                Mod.log.Info($"islands: node {node.Index}: {effect.closed.Count} more way(s) closed: {ways}");
            }
            if (effect.newDeadEnds.Count > 0)
            {
                string lanes = IslandLanes.LaneNames(EntityManager, _names, node, effect.newDeadEnds);
                DroppedSettings.Add(DroppedKind.OpenWay, effect.newDeadEnds.Count, lanes);
                Mod.log.Info($"islands: node {node.Index}: the only way on stays open over an island for: {lanes}");
            }
            if (IslandLanes.SetOpenWays(EntityManager, node, effect.keepOpen)) TrafficLightUtils.MarkJunctionUpdated(EntityManager, node);
        }

        /// <summary>Forgets junctions that are gone or have no island any more. One that goes in this
        /// frame is kept for it: its islands can be about to move (<see cref="IslandsMoved"/>).</summary>
        private void DropUnused()
        {
            int order = EntityManager.GetComponentOrderVersion<IslandClosure>();
            if (order != _closureOrder)
            {
                _closureOrder = order;
                _ready.Clear();
                foreach (Entity node in _closed.Keys)
                    if (!EntityManager.Exists(node) || !IslandLanes.HasIslands(EntityManager, node)) _ready.Add(node);
                for (int i = 0; i < _ready.Count; i++) _closed.Remove(_ready[i]);
            }
            if (_unusedOpenWays.IsEmptyIgnoreFilter) return;
            using var nodes = _unusedOpenWays.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
                if (!IslandLanes.HasIslands(EntityManager, nodes[i])) EntityManager.RemoveComponent<IslandOpenWay>(nodes[i]);
        }
    }
}
