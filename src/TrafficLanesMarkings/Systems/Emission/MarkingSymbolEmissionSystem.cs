using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// Paints the symbols and texts of the marking editor (<see cref="MarkingSymbol"/>) and the lane
    /// arrows the game has none for (<see cref="LaneArrowPaintSystem"/>): one SecondaryLane sublane
    /// per picture, tagged <see cref="TLMSymbolLink"/>, along a short straight line on the lane, with
    /// the marking prefabs of <see cref="SymbolCloneSystem"/>. Owned by the junction or road that
    /// has the symbols, so they go with it.
    ///
    /// Works as <see cref="AutoMarkingSystem"/> does: what an owner should show is worked out again
    /// when it is rebuilt (in the frame after, when its geometry is final) or when its symbols
    /// change, and only the difference to what is there is created and deleted. A rebuild removes all
    /// marking lanes of an owner (<see cref="CustomSecondaryLaneSystem"/>); the count of ours then
    /// tells that some are missing.
    ///
    /// Modification1, after the other marking systems.
    /// </summary>
    public partial class MarkingSymbolEmissionSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Two banks of slots, as in AutoMarkingSystem (kSlotsPerBank there).
        private const int kSlotsPerBank = 2048;
        private const int kMaxItems = kSlotsPerBank / 3;
        private const int kOwnersPerFrame = 256;

        private readonly Dictionary<Entity, List<SymbolPaint>> _items = new Dictionary<Entity, List<SymbolPaint>>();
        private readonly Dictionary<Entity, int> _bank = new Dictionary<Entity, int>();
        // Owner -> frame it was queued in; worked out from the next frame on.
        private readonly Dictionary<Entity, int> _dirty = new Dictionary<Entity, int>();
        private readonly List<Entity> _ready = new List<Entity>(kOwnersPerFrame);
        private readonly HashSet<Entity> _arrowRoads = new HashSet<Entity>();
        private int _frame;
        private bool _loadPending;
        private bool _diffPending;
        private int _countAfterPass = -1;

        private EntityQuery _owners;
        private EntityQuery _changedSymbols;
        private EntityQuery _updatedRoads;
        private EntityQuery _updatedJunctions;
        private EntityQuery _ourLanes;
        private EntityQuery _untagged;
        private EntityQuery _notedRoads;
        private SymbolCloneSystem _clones;
        private LaneArrowPaintSystem _laneArrows;
        private CityConfigurationSystem _cityConfig;

        protected override void OnCreate()
        {
            base.OnCreate();
            _clones = World.GetOrCreateSystemManaged<SymbolCloneSystem>();
            _laneArrows = World.GetOrCreateSystemManaged<LaneArrowPaintSystem>();
            _cityConfig = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _owners = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingSymbol>() },
                Any = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Edge>() },
                None = notTempDeleted,
            });
            // A change-filtered query needs a component set of its own (see the segment emission).
            _changedSymbols = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<MarkingSymbol>() },
                None = notTempDeleted,
            });
            _changedSymbols.SetChangedVersionFilter(ComponentType.ReadOnly<MarkingSymbol>());
            _updatedRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            _updatedJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<MarkingSymbol>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            _ourLanes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TLMSymbolLink>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            _untagged = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SecondaryLane>(), ComponentType.ReadOnly<Lane>() },
                None = new[] { ComponentType.ReadOnly<TLMSymbolLink>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _notedRoads = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<LaneArrowPaint>() },
                None = notTempDeleted,
            });
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Entity indices are reused between saves.
            _items.Clear();
            _bank.Clear();
            _dirty.Clear();
            _loadPending = true;
            _diffPending = true;
        }

        protected override void OnUpdate()
        {
            _frame++;
            if (_loadPending)
            {
                _loadPending = false;
                SweepUntagged();
                if (!LaneArrowPaintSystem.IsRegistered) ForgetArrows();
                using var owners = _owners.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < owners.Length; i++) QueueNow(owners[i]);
            }
            QueueChanged();
            ProcessDirty();
            if (_diffPending || _ourLanes.CalculateEntityCount() != _countAfterPass) Diff();
        }

        /// <summary>The game saves our sublanes but not their tags. They are all painted anew after a
        /// load, so the copies in the save go (as in AutoMarkingSystem).</summary>
        private void SweepUntagged()
        {
            int removed = 0;
            using var lanes = _untagged.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < lanes.Length; i++)
            {
                int slot = EntityManager.GetComponentData<Lane>(lanes[i]).m_StartNode.GetLaneIndex();
                if (slot < MarkingSublanes.kSymbolSlotBase || slot >= MarkingSublanes.kAutoSlotBase) continue;
                EntityManager.AddComponent<Deleted>(lanes[i]);
                removed++;
            }
            if (removed > 0) log.Info($"symbols: removed {removed} untagged sublane(s) restored by the save");
        }

        /// <summary>TLM does not build the lanes in this session, so its connectors and U-turns do
        /// not count: roads saved with arrows for them get the game's back.</summary>
        private void ForgetArrows()
        {
            using var roads = _notedRoads.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < roads.Length; i++)
            {
                EntityManager.RemoveComponent<LaneArrowPaint>(roads[i]);
                EntityManager.MarkUpdated(roads[i]);
            }
        }

        private void QueueNow(Entity owner)
        {
            // Worked out this frame: nothing about the road changed.
            if (!_dirty.TryGetValue(owner, out int stamp) || stamp >= _frame) _dirty[owner] = _frame - 1;
        }

        private bool IsOurs(Entity owner) => _items.ContainsKey(owner) || EntityManager.HasBuffer<MarkingSymbol>(owner);

        private void QueueChanged()
        {
            if (!_changedSymbols.IsEmpty)
            {
                using var owners = _changedSymbols.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < owners.Length; i++) QueueNow(owners[i]);
            }
            // Read by the arrow system at the end of the last frame, when everything was final.
            _arrowRoads.Clear();
            _laneArrows.Take(_arrowRoads);
            foreach (Entity edge in _arrowRoads) QueueNow(edge);

            if (!_updatedJunctions.IsEmptyIgnoreFilter)
            {
                using var nodes = _updatedJunctions.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) _dirty[nodes[i]] = _frame;
            }
            if (_updatedRoads.IsEmptyIgnoreFilter) return;
            using var edges = _updatedRoads.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                if (IsOurs(edges[i])) _dirty[edges[i]] = _frame;
                var ends = EntityManager.GetComponentData<Edge>(edges[i]);
                if (IsOurs(ends.m_Start)) _dirty[ends.m_Start] = _frame;
                if (IsOurs(ends.m_End)) _dirty[ends.m_End] = _frame;
            }
        }

        private void ProcessDirty()
        {
            if (_dirty.Count == 0) return;
            _ready.Clear();
            foreach (var kv in _dirty)
            {
                if (kv.Value >= _frame) continue;
                _ready.Add(kv.Key);
                if (_ready.Count >= kOwnersPerFrame) break;
            }
            for (int i = 0; i < _ready.Count; i++)
            {
                Entity owner = _ready[i];
                var items = new List<SymbolPaint>();
                if (EntityManager.Exists(owner) && !EntityManager.HasComponent<Deleted>(owner) && !Collect(owner, items))
                {
                    // A road is not ready yet (the first frames after a load): try again.
                    _dirty[owner] = _frame;
                    continue;
                }
                _dirty.Remove(owner);
                bool had = _items.TryGetValue(owner, out var old);
                if (items.Count == 0)
                {
                    if (had) { _items.Remove(owner); _diffPending = true; }
                    continue;
                }
                if (had && AreSame(old, items)) continue;
                _items[owner] = items;
                _bank[owner] = _bank.TryGetValue(owner, out int bank) ? 1 - bank : 0;
                _diffPending = true;
            }
        }

        /// <summary>Works out what the owner should show. False when one of its roads exists but has
        /// no geometry yet.</summary>
        private bool Collect(Entity owner, List<SymbolPaint> items)
        {
            if (MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, owner)) return false;
            int count = MarkingSymbolUtils.Count(EntityManager, owner);
            for (int i = 0; i < count; i++)
            {
                var symbol = EntityManager.GetBuffer<MarkingSymbol>(owner, isReadOnly: true)[i];
                if (MarkingEndpointExtractor.IsEdgeAliveButUnready(EntityManager, symbol.edge)) return false;
                MarkingSymbolUtils.Build(EntityManager, symbol, _cityConfig.leftHandTraffic, items);
            }
            var arrows = _laneArrows.ArrowsOf(owner);
            for (int i = 0; arrows != null && i < arrows.Count; i++)
                MarkingSymbolUtils.BuildArrow(EntityManager, owner, arrows[i], items);
            if (items.Count > kMaxItems)
            {
                log.Warn($"symbols: {items.Count} pictures on one road or junction (#{owner.Index}), {kMaxItems} are painted");
                items.RemoveRange(kMaxItems, items.Count - kMaxItems);
            }
            return true;
        }

        private static bool AreSame(List<SymbolPaint> a, List<SymbolPaint> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (HashOf(a[i]) != HashOf(b[i])) return false;
            return true;
        }

        private static int HashOf(in SymbolPaint item)
        {
            var h = Fnv1a.Create();
            for (int i = 0; i < item.picture.Length; i++) h.Add((int)item.picture[i]);
            h.Add((uint)item.colour);
            h.Add((int)math.round(item.widthM * 100f));
            float3 a = math.round(item.curve.a * 50f), d = math.round(item.curve.d * 50f);
            h.Add((int)a.x); h.Add((int)a.y); h.Add((int)a.z);
            h.Add((int)d.x); h.Add((int)d.y); h.Add((int)d.z);
            return h.Value32;
        }

        /// <summary>Keeps one sublane per wanted picture: creates the missing, deletes the
        /// rest.</summary>
        private void Diff()
        {
            _diffPending = false;
            var wanted = new Dictionary<(Entity, int, int), (SymbolPaint item, int hash)>();
            var gone = new List<Entity>();
            foreach (var kv in _items)
            {
                if (!EntityManager.Exists(kv.Key) || EntityManager.HasComponent<Deleted>(kv.Key)) { gone.Add(kv.Key); continue; }
                int bank = _bank.TryGetValue(kv.Key, out int b) ? b : 0;
                for (int i = 0; i < kv.Value.Count; i++) wanted[(kv.Key, i, bank)] = (kv.Value[i], HashOf(kv.Value[i]));
            }
            for (int i = 0; i < gone.Count; i++) { _items.Remove(gone[i]); _bank.Remove(gone[i]); }

            var ecb = new EntityCommandBuffer(Allocator.Temp);
            int deleted = 0, created = 0;
            using (var existing = _ourLanes.ToEntityArray(Allocator.Temp))
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    var link = EntityManager.GetComponentData<TLMSymbolLink>(existing[i]);
                    var key = (link.owner, link.itemIndex, link.bank);
                    if (wanted.TryGetValue(key, out var w) && w.hash == link.hash) { wanted.Remove(key); continue; }
                    ecb.AddComponent<Deleted>(existing[i]);
                    deleted++;
                }
            }
            foreach (var entry in wanted)
            {
                var (owner, index, bank) = entry.Key;
                var item = entry.Value.item;
                if (!_clones.TryResolve(item.picture, item.colour, out var pair))
                {
                    // Not ready yet: again in the next frame. Without its picture it stays out.
                    if (_clones.CanPaint(item.picture, item.colour)) _diffPending = true;
                    continue;
                }
                int slot = MarkingSublanes.kSymbolSlotBase + bank * kSlotsPerBank + index * 3;
                Entity e = MarkingSublanes.Spawn(ecb, pair.arch, pair.prefab, owner, (ushort)slot, item.curve);
                ecb.AddComponent(e, SymbolCloneSystem.ScaledTo(item.widthM));
                ecb.AddComponent(e, new TLMSymbolLink { owner = owner, itemIndex = index, bank = bank, hash = entry.Value.hash });
                created++;
            }
            ecb.Playback(EntityManager);
            ecb.Dispose();
            _countAfterPass = _ourLanes.CalculateEntityCount();
            if (created > 0 || deleted > 0) log.Debug($"symbols: +{created} created, -{deleted} deleted ({_items.Count} road(s) and junction(s))");
        }
    }
}
