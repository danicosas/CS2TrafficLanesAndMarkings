using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Logging;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Utilities;
using PedestrianLane = Game.Net.PedestrianLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Hides the game's crosswalk paint across a road set to have none or one of TLM's own
    /// patterns (<see cref="MarkingApproach"/>). The game
    /// paints a crosswalk with the crosswalk lane's own mesh, and does not draw a lane tagged
    /// <see cref="Overridden"/> (PreCullingSystem gives it the debug layer only). This system
    /// keeps that tag in line with the setting on every crosswalk lane of a junction: tagged
    /// when the paint is hidden on the road the lane crosses (<see cref="CrosswalkPaint"/>), not
    /// tagged otherwise. Nothing else of the lane is touched: its prefab, its flags and what
    /// path-finding, pedestrians and vehicles read stay as the game built them.
    ///
    /// It runs on junctions that are being rebuilt (Updated; every edit of the setting, a
    /// reset, a paste, a preset and an import tag the node), after the lanes exist again: the
    /// game keeps a lane that did not change, with its tag, so the tag is removed as well as
    /// added. And once after a load, on every junction with a MarkingApproach buffer, for
    /// cities saved before this system existed, and on every tagged crosswalk of a junction
    /// without one: the game saves the tag, so it is still there when TLM was removed for a
    /// while and the settings were lost.
    ///
    /// It runs on the junctions of a road tool's preview too, so a crossing across a road
    /// without paint has none there either. TLM paints no pattern in a preview, so a road set to
    /// one shows the game's paint until the change is applied: the junction is then Updated, and
    /// its crosswalks are tagged as any others. The setting is read from the junction the preview
    /// stands for, and on the preview's lanes only the game's own tag is written, as the game's
    /// LaneSystem does for the preview of a covered fence (CreateObjectLane).
    ///
    /// A changed lane is handled as the game's own Game.Net.OverrideSystem handles a covered
    /// fence (its lines 457-468): the tag and Updated through ModificationBarrier5, and the
    /// lane's entry in the lane search tree rewritten, because Game.Net.SearchSystem has
    /// already run this frame and the camera culling reads that entry's layers. Modification5,
    /// registered after the game's systems of the phase. Main thread, and it only does
    /// anything on frames where a junction is rebuilt.
    /// </summary>
    public partial class CrosswalkPaintSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private struct Change
        {
            public Entity lane;
            public bool hide;
        }

        private EntityQuery _updatedNodes;
        private EntityQuery _updatedPreviewNodes;
        private EntityQuery _previewNodes;
        private EntityQuery _previewRoads;
        private EntityQuery _approachNodes;
        private EntityQuery _taggedCrosswalks;
        private ModificationBarrier5 _barrier;
        private Game.Net.SearchSystem _netSearchSystem;
        private ToolSystem _toolSystem;
        private CrosswalkCloneSystem _clones;
        private bool _loadPending;
        private readonly List<Change> _changes = new List<Change>();
        // Nodes and roads of the city that go when the preview is applied, and the roads of the
        // preview that are new ones then.
        private readonly HashSet<Entity> _goneNodes = new HashSet<Entity>();
        private readonly HashSet<Entity> _goneRoads = new HashSet<Entity>();
        private NativeList<Entity> _newRoads;

        private BufferLookup<SubLane> _subLanes;
        private BufferLookup<ConnectedEdge> _connectedEdges;
        private BufferLookup<MarkingApproach> _approaches;
        private ComponentLookup<PedestrianLane> _pedestrianLanes;
        private ComponentLookup<Curve> _curves;
        private ComponentLookup<Edge> _edges;
        private ComponentLookup<EdgeGeometry> _edgeGeometries;
        private ComponentLookup<Overridden> _overridden;
        private ComponentLookup<Deleted> _deleted;
        private ComponentLookup<Temp> _temps;
        private ComponentLookup<Hidden> _hidden;
        private ComponentLookup<Owner> _owners;
        private OverriddenTag _tag;

        protected override void OnCreate()
        {
            base.OnCreate();
            _barrier = World.GetOrCreateSystemManaged<ModificationBarrier5>();
            _netSearchSystem = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            _toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            _clones = World.GetOrCreateSystemManaged<CrosswalkCloneSystem>();

            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _updatedNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            _updatedPreviewNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Temp>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _previewNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Temp>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _previewRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Temp>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _approachNodes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<SubLane>(), ComponentType.ReadOnly<MarkingApproach>() },
                None = notTempDeleted,
            });
            // The game tags fences only (Game.Net.OverrideSystem), so a tagged pedestrian lane
            // is one of ours.
            _taggedCrosswalks = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<PedestrianLane>(), ComponentType.ReadOnly<Overridden>() },
                None = notTempDeleted,
            });

            _subLanes = GetBufferLookup<SubLane>(isReadOnly: true);
            _connectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true);
            _approaches = GetBufferLookup<MarkingApproach>(isReadOnly: true);
            _pedestrianLanes = GetComponentLookup<PedestrianLane>(isReadOnly: true);
            _curves = GetComponentLookup<Curve>(isReadOnly: true);
            _edges = GetComponentLookup<Edge>(isReadOnly: true);
            _edgeGeometries = GetComponentLookup<EdgeGeometry>(isReadOnly: true);
            _overridden = GetComponentLookup<Overridden>(isReadOnly: true);
            _deleted = GetComponentLookup<Deleted>(isReadOnly: true);
            _temps = GetComponentLookup<Temp>(isReadOnly: true);
            _hidden = GetComponentLookup<Hidden>(isReadOnly: true);
            _owners = GetComponentLookup<Owner>(isReadOnly: true);
            _tag = new OverriddenTag(ref CheckedStateRef);
            _newRoads = new NativeList<Entity>(Allocator.Persistent);
        }

        protected override void OnDestroy()
        {
            _newRoads.Dispose();
            base.OnDestroy();
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loadPending = true;
        }

        protected override void OnUpdate()
        {
            bool loaded = _loadPending;
            _loadPending = false;
            if (!loaded && _updatedNodes.IsEmptyIgnoreFilter && _updatedPreviewNodes.IsEmptyIgnoreFilter) return;
            // No junction has a setting and no crosswalk carries the tag: nothing to add and
            // nothing to remove, in a city that does not use the setting.
            if (_approachNodes.IsEmptyIgnoreFilter && _taggedCrosswalks.IsEmptyIgnoreFilter) return;

            // Read on the main thread below: the jobs of this frame that write the node's lane
            // list and the lanes (the lane references systems of 4B and 5) have to be done.
            CompleteDependency();
            _subLanes.Update(this);
            _connectedEdges.Update(this);
            _approaches.Update(this);
            _pedestrianLanes.Update(this);
            _curves.Update(this);
            _edges.Update(this);
            _edgeGeometries.Update(this);
            _overridden.Update(this);
            _deleted.Update(this);
            _temps.Update(this);
            _hidden.Update(this);
            _owners.Update(this);
            _tag.Update(ref CheckedStateRef);

            _changes.Clear();
            Collect(_updatedNodes, skipUpdated: false);
            if (!_updatedPreviewNodes.IsEmptyIgnoreFilter)
            {
                CollectPreviewChanges();
                Collect(_updatedPreviewNodes, skipUpdated: false);
            }
            if (loaded)
            {
                // Junctions rebuilt in the frame of the load are in the first list already.
                Collect(_approachNodes, skipUpdated: true);
                CollectLeftovers();
            }
            if (_changes.Count == 0) return;

            Apply();
            _changes.Clear();
        }

        /// <summary>Every crosswalk lane of the query's junctions whose tag is not what the
        /// setting of the road it crosses says.</summary>
        private void Collect(EntityQuery query, bool skipUpdated)
        {
            using var nodes = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                Entity node = nodes[i];
                if (skipUpdated && EntityManager.HasComponent<Updated>(node)) continue;
                if (!_subLanes.TryGetBuffer(node, out var subLanes)) continue;
                // The junction with the settings: for a preview, the one it stands for. What
                // happens to the lanes of one that is going is the game's business.
                Entity junction = node;
                bool preview = _temps.TryGetComponent(node, out Temp temp);
                if (preview)
                {
                    if ((temp.m_Flags & TempFlags.Delete) != 0) continue;
                    junction = temp.m_Original;
                }
                bool hasSettings = _approaches.TryGetBuffer(junction, out var approaches) && approaches.Length > 0;
                bool hasRoads = _connectedEdges.HasBuffer(node);
                for (int j = 0; j < subLanes.Length; j++)
                {
                    Entity lane = subLanes[j].m_SubLane;
                    if (!_pedestrianLanes.TryGetComponent(lane, out var pedestrian) || (pedestrian.m_Flags & PedestrianLaneFlags.Crosswalk) == 0) continue;
                    if (_deleted.HasComponent(lane)) continue;
                    bool hide = false;
                    if (hasSettings && hasRoads && _curves.TryGetComponent(lane, out var curve))
                    {
                        float2 middle = MathUtils.Position(curve.m_Bezier, 0.5f).xz;
                        // The game's own list of a junction's roads, which for a preview is
                        // its new roads and those of the city that stay.
                        var roads = new EdgeIterator(Entity.Null, node, _connectedEdges, _edges, _temps, _hidden);
                        Entity crossed = CrosswalkPaint.CrossedRoad(roads, middle, ref _edgeGeometries, out bool atEnd);
                        var setting = CrosswalkPaint.SettingOf(approaches, RoadWithSettings(crossed, atEnd, junction));
                        hide = preview ? CrosswalkPaint.IsSwitchedOff(setting) : CrosswalkPaint.IsHidden(setting, _clones);
                    }
                    if (hide != _overridden.HasComponent(lane)) _changes.Add(new Change { lane = lane, hide = hide });
                }
            }
        }

        /// <summary>Tagged crosswalks of junctions without any setting. Those of the other
        /// junctions, and of junctions that are being rebuilt, are in the lists already.</summary>
        private void CollectLeftovers()
        {
            using var lanes = _taggedCrosswalks.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < lanes.Length; i++)
            {
                Entity lane = lanes[i];
                if ((_pedestrianLanes[lane].m_Flags & PedestrianLaneFlags.Crosswalk) == 0) continue;
                if (_owners.TryGetComponent(lane, out Owner owner) && (_approaches.HasBuffer(owner.m_Owner) || EntityManager.HasComponent<Updated>(owner.m_Owner))) continue;
                _changes.Add(new Change { lane = lane, hide = false });
            }
        }

        private void CollectPreviewChanges()
        {
            _goneNodes.Clear();
            _goneRoads.Clear();
            _newRoads.Clear();
            using var temps = _previewNodes.ToComponentDataArray<Temp>(Allocator.Temp);
            for (int i = 0; i < temps.Length; i++)
                if ((temps[i].m_Flags & TempFlags.Delete) != 0) _goneNodes.Add(temps[i].m_Original);

            using var roads = _previewRoads.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < roads.Length; i++)
            {
                Temp temp = _temps[roads[i]];
                bool deletes = (temp.m_Flags & TempFlags.Delete) != 0;
                if (!deletes && !IsNewRoad(temp)) continue;
                if (temp.m_Original != Entity.Null) _goneRoads.Add(temp.m_Original);
                if (!deletes) _newRoads.Add(roads[i]);
            }
        }

        /// <summary>Whether a road of a preview that is not there to delete one is a new road when the
        /// preview is applied. ApplyNetSystem (HandleTempEntitiesJob) else changes the road of the city
        /// it stands for; with one of these flags it deletes that road. GenerateEdgesSystem sets
        /// Replace, and leaves the old road in <c>m_Original</c>, where the types differ in zoning or
        /// electricity, and NodeReductionSystem sets Combine for two roads that become one.</summary>
        private static bool IsNewRoad(in Temp temp)
            => temp.m_Original == Entity.Null || (temp.m_Flags & (TempFlags.Replace | TempFlags.Combine)) != 0;

        /// <summary>The junction a road of a preview ends at when the preview is applied, for the node
        /// it ends at now (ApplyNetSystem, PatchTempReferencesJob).</summary>
        private Entity JunctionAfter(Entity node)
            => _temps.TryGetComponent(node, out Temp temp) && temp.m_Original != Entity.Null && (temp.m_Flags & (TempFlags.Delete | TempFlags.Replace)) == 0
                ? temp.m_Original : node;

        /// <summary>The road of the city whose settings at <paramref name="junction"/> count for
        /// <paramref name="road"/>: a road of the city itself; for a road of a preview the one it
        /// stands for; and for one that will be new when the preview is applied, the old road
        /// whose settings SegmentRuleSystem will hand over to it, found with the same tests, as a
        /// piece of a road that is split, as the road that takes the place of one, whatever its type
        /// and whichever way it is drawn, or as the road two are joined into. Entity.Null when it
        /// gets none.</summary>
        private Entity RoadWithSettings(Entity road, bool atEnd, Entity junction)
        {
            if (!_temps.TryGetComponent(road, out Temp temp)) return road;
            if (!IsNewRoad(temp)) return temp.m_Original;
            if (!_connectedEdges.TryGetBuffer(junction, out var connected)) return Entity.Null;

            using var old = connected.Reinterpret<Entity>().ToNativeArray(Allocator.Temp);
            for (int i = 0; i < old.Length; i++)
            {
                Edge ends = _edges[old[i]];
                if ((atEnd ? ends.m_End : ends.m_Start) != junction) continue;
                if (SegmentRuleSystem.IsPiece(EntityManager, old[i], road, out bool sameWay) && sameWay) return old[i];
            }
            for (int i = 0; i < old.Length; i++)
            {
                if (_goneRoads.Contains(old[i])
                    && SegmentRuleSystem.FindReplacement(EntityManager, old[i], _edges[old[i]], _newRoads.AsArray(), out _, junctionOf: JunctionAfter) == road) return old[i];
            }
            return SegmentRuleSystem.FindJoinedPart(EntityManager, old, road, junction, !atEnd, _goneNodes.Contains, anyType: true).edge;
        }

        private void Apply()
        {
            EntityCommandBuffer commands = _barrier.CreateCommandBuffer();
            bool editor = _toolSystem.actionMode.IsEditor();
            // Written here, so every job that reads or writes the tree has to be done first.
            NativeQuadTree<Entity, QuadTreeBoundsXZ> tree = _netSearchSystem.GetLaneSearchTree(readOnly: false, out JobHandle treeJobs);
            treeJobs.Complete();

            int hidden = 0;
            for (int i = 0; i < _changes.Count; i++)
            {
                Entity lane = _changes[i].lane;
                bool hide = _changes[i].hide;
                commands.AddComponent<Updated>(lane);
                if (hide)
                {
                    commands.AddComponent<Overridden>(lane);
                    hidden++;
                }
                else
                {
                    commands.RemoveComponent<Overridden>(lane);
                }
                _tag.UpdateLane(tree, lane, hide, editor);
            }
            log.Debug($"crosswalk paint: {hidden} crosswalk lane(s) hidden, {_changes.Count - hidden} shown again");
        }
    }
}
