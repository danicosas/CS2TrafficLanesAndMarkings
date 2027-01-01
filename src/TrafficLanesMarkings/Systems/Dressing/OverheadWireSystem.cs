using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using Edge = Game.Net.Edge;
using Node = Game.Net.Node;
using SubLane = Game.Net.SubLane;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Systems.Dressing
{
    /// <summary>
    /// Hides the overhead wires of tracks, their poles, or both: on the roads and tracks the player
    /// chose (<see cref="RoadDressing"/> of the kind Wires), or in the whole city
    /// (PolicyId.HideOverheadWires and HideWirePoles).
    ///
    /// Nothing is taken away. The wires and poles get the game's own Overridden tag, which has it
    /// not draw them, as CrosswalkPaintSystem does with crosswalks. The lanes and objects stay, so
    /// the vehicles run as before, a pantograph still finds the height of its wire
    /// (ObjectInterpolateSystem.FindCatenaryHeight looks it up in the lane search tree), and the
    /// wires still hang from the places the poles give them (LaneSystem.FindAnchors).
    ///
    /// The wires at a junction or a point between two roads are hidden when all roads there that
    /// have wires are set to it: those of a road that keeps its wires end there.
    ///
    /// It looks at the roads and nodes the game has built again in the frame, and at all of them after
    /// a load and when one of the two policies changes. The game's OverrideSystem takes the tag off
    /// again, for objects that give way to others, whenever something is built next to one; it tags
    /// those Updated, and they are hidden again before the frame is drawn. For that this runs in
    /// ModificationEnd, after everything that builds. It looks at the roads of a tool's preview too, for
    /// which only the game's own tag is written. A preview road can become a road of the city (a join,
    /// another road type), and then that tag comes along, also where the new road is not set to hide
    /// anything; see <see cref="IsLeftOver"/>.
    /// </summary>
    public partial class OverheadWireSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private struct Change
        {
            public Entity entity;
            public bool isLane;
            public bool hide;
            public bool preview;
        }

        private EntityQuery _updatedQuery;
        private EntityQuery _trackQuery;
        private EntityQuery _dressedQuery;
        private EntityQuery _hiddenQuery;
        private EntityQuery _lostQuery;
        private EntityQuery _leftOverQuery;
        private Game.Net.SearchSystem _netSearchSystem;
        private Game.Objects.SearchSystem _objectSearchSystem;
        private ToolSystem _toolSystem;
        private OverheadLines _lines;
        private OverriddenTag _tag;
        private OverheadParts _city;
        private bool _loadPending;
        private readonly HashSet<Entity> _seen = new HashSet<Entity>();
        private readonly List<Change> _changes = new List<Change>();

        /// <summary>Which lanes and objects are wires and poles.</summary>
        internal OverheadLines Lines => _lines;

        protected override void OnCreate()
        {
            base.OnCreate();
            _netSearchSystem = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            _objectSearchSystem = World.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _lines = new OverheadLines(EntityManager, GetEntityQuery(OverheadLines.Query));
            _tag = new OverriddenTag(ref CheckedStateRef);
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<Updated>() },
                Any = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Node>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _trackQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<SubLane>() },
                Any = new[] { ComponentType.ReadOnly<TramTrack>(), ComponentType.ReadOnly<TrainTrack>(), ComponentType.ReadOnly<SubwayTrack>() },
                None = notTempDeleted,
            });
            _dressedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<RoadDressing>() },
                None = notTempDeleted,
            });
            _hiddenQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<HiddenWire>() },
                None = notTempDeleted,
            });
            _lostQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<HiddenWire>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Overridden>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _leftOverQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Overridden>(), ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Owner>() },
                None = new[] { ComponentType.ReadOnly<HiddenWire>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loadPending = true;
        }

        protected override void OnUpdate()
        {
            OverheadParts city = (CitySettingsSystem.IsSet(PolicyId.HideOverheadWires) ? OverheadParts.Wires : OverheadParts.None)
                                 | (CitySettingsSystem.IsSet(PolicyId.HideWirePoles) ? OverheadParts.Poles : OverheadParts.None);
            bool all = _loadPending || city != _city;
            _loadPending = false;
            _city = city;
            if (!all && _updatedQuery.IsEmptyIgnoreFilter && _lostQuery.IsEmptyIgnoreFilter) return;
            // Nothing is hidden and nothing is to be, in a city that does not use this. The last road
            // with hidden wires can have gone in a join, and left its tag on the new one.
            if (city == OverheadParts.None && _dressedQuery.IsEmptyIgnoreFilter && _hiddenQuery.IsEmptyIgnoreFilter && _leftOverQuery.IsEmptyIgnoreFilter) return;

            _lines.Refresh();
            _seen.Clear();
            _changes.Clear();
            if (all) LookAtAll();
            using (var updated = _updatedQuery.ToEntityArray(Allocator.Temp))
                for (int i = 0; i < updated.Length; i++) Look(updated[i]);
            LookAtLost();
            if (_changes.Count > 0) Apply();
        }

        private void LookAtAll()
        {
            using var tracks = _trackQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < tracks.Length; i++)
            {
                Look(tracks[i]);
                var ends = EntityManager.GetComponentData<Edge>(tracks[i]);
                Look(ends.m_Start);
                Look(ends.m_End);
            }
        }

        /// <summary>What the game has shown again on its own.</summary>
        private void LookAtLost()
        {
            if (_lostQuery.IsEmptyIgnoreFilter) return;
            using var lost = _lostQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < lost.Length; i++)
            {
                // One whose road was built again was looked at already.
                if (_changes.Exists(change => change.entity == lost[i])) continue;
                _changes.Add(new Change { entity = lost[i], isLane = EntityManager.HasComponent<Lane>(lost[i]), hide = true });
            }
        }

        /// <summary>Compares the wires and poles of a road or node with what they should be.</summary>
        private void Look(Entity owner)
        {
            if (!EntityManager.Exists(owner) || !_seen.Add(owner)) return;
            bool preview = EntityManager.HasComponent<Temp>(owner);
            Entity stored = preview ? EntityManager.GetComponentData<Temp>(owner).m_Original : owner;
            OverheadParts hidden = _city | HiddenAt(stored);
            bool wires = (hidden & OverheadParts.Wires) != 0;
            bool poles = (hidden & OverheadParts.Poles) != 0;
            LookAtLanes(owner, wires, preview);
            if (!EntityManager.HasBuffer<SubObject>(owner)) return;
            var objects = EntityManager.GetBuffer<SubObject>(owner, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                Entity entity = objects[i].m_SubObject;
                if (!EntityManager.Exists(entity) || !_lines.IsPole(entity)) continue;
                Compare(entity, isLane: false, poles, preview);
                // A pole can carry a stretch of the wire itself.
                LookAtLanes(entity, wires, preview);
            }
        }

        private void LookAtLanes(Entity owner, bool hide, bool preview)
        {
            if (!EntityManager.HasBuffer<SubLane>(owner)) return;
            var lanes = EntityManager.GetBuffer<SubLane>(owner, isReadOnly: true);
            for (int i = 0; i < lanes.Length; i++)
                if (EntityManager.Exists(lanes[i].m_SubLane) && _lines.IsWire(lanes[i].m_SubLane)) Compare(lanes[i].m_SubLane, isLane: true, hide, preview);
        }

        private void Compare(Entity entity, bool isLane, bool hide, bool preview)
        {
            if (EntityManager.HasComponent<Deleted>(entity)) return;
            bool ours = EntityManager.HasComponent<HiddenWire>(entity);
            bool isRight = hide ? EntityManager.HasComponent<Overridden>(entity) && (preview || ours) : !ours && (preview || !IsLeftOver(entity, isLane));
            if (!isRight) _changes.Add(new Change { entity = entity, isLane = isLane, hide = hide, preview = preview });
        }

        /// <summary>Whether a wire or pole that is not marked as hidden by TLM has the tag from the
        /// preview it was. The game itself tags only fences among the lanes (OverrideSystem of
        /// Game.Net) and only objects that give way to others (that of Game.Objects). Such a pole it
        /// has checked again in this frame, so there the tag is the game's own.</summary>
        private bool IsLeftOver(Entity entity, bool isLane)
        {
            if (!EntityManager.HasComponent<Overridden>(entity)) return false;
            if (isLane) return true;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
            const Game.Objects.GeometryFlags kChecked = Game.Objects.GeometryFlags.Overridable | Game.Objects.GeometryFlags.DeleteOverridden;
            return !EntityManager.HasComponent<ObjectGeometryData>(prefab)
                   || (EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Flags & kChecked) != Game.Objects.GeometryFlags.Overridable;
        }

        /// <summary>What the player hid at a road or node of the city.</summary>
        private OverheadParts HiddenAt(Entity entity)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity)) return OverheadParts.None;
            if (EntityManager.HasComponent<Edge>(entity)) return HiddenOn(entity);
            if (!EntityManager.HasBuffer<ConnectedEdge>(entity)) return OverheadParts.None;
            var hidden = OverheadParts.Wires | OverheadParts.Poles;
            bool any = false;
            var connected = EntityManager.GetBuffer<ConnectedEdge>(entity, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!RouteUtils.Touches(EntityManager, edge, entity) || EntityManager.HasComponent<Deleted>(edge) || !_lines.HasAny(edge)) continue;
                any = true;
                hidden &= HiddenOn(edge);
            }
            return any ? hidden : OverheadParts.None;
        }

        private OverheadParts HiddenOn(Entity edge)
            => RoadDressingUtils.TryGet(EntityManager, edge, RoadDressingKind.Wires, out RoadDressing dressing) ? (OverheadParts)dressing.side : OverheadParts.None;

        private void Apply()
        {
            int hidden = 0;
            for (int i = 0; i < _changes.Count; i++)
            {
                Entity entity = _changes[i].entity;
                if (_changes[i].hide)
                {
                    EntityManager.AddComponent<Overridden>(entity);
                    // Nothing of TLM's on a preview.
                    if (!_changes[i].preview) EntityManager.AddComponent<HiddenWire>(entity);
                    hidden++;
                }
                else
                {
                    EntityManager.RemoveComponent<Overridden>(entity);
                    EntityManager.RemoveComponent<HiddenWire>(entity);
                }
                EntityManager.MarkUpdated(entity);
            }

            // Written here, so every job that reads or writes the trees has to be done first. The
            // lookups come after the tags, which move the entities.
            _tag.Update(ref CheckedStateRef);
            bool editor = _toolSystem.actionMode.IsEditor();
            NativeQuadTree<Entity, QuadTreeBoundsXZ> lanes = _netSearchSystem.GetLaneSearchTree(readOnly: false, out JobHandle laneJobs);
            NativeQuadTree<Entity, QuadTreeBoundsXZ> objects = _objectSearchSystem.GetStaticSearchTree(readOnly: false, out JobHandle objectJobs);
            laneJobs.Complete();
            objectJobs.Complete();
            for (int i = 0; i < _changes.Count; i++)
            {
                if (_changes[i].isLane) _tag.UpdateLane(lanes, _changes[i].entity, _changes[i].hide, editor);
                else _tag.UpdateObject(objects, _changes[i].entity, _changes[i].hide, editor);
            }
            log.Debug($"overhead wires: {hidden} wires and poles hidden, {_changes.Count - hidden} shown again");
            _changes.Clear();
        }
    }
}
