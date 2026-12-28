using System;
using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>Where a road type's default for a line comes from.</summary>
    public enum RoadTypeLineLayer : byte
    {
        None = 0,
        /// <summary>A pack's file, or TLM's own or the player's (RoadTypeLineSystem.SetPackLayer).</summary>
        Pack = 1,
        /// <summary>The city's own default.</summary>
        City = 2,
    }

    /// <summary>The default for one line of a road type. <see cref="lateralM"/>,
    /// <see cref="mode"/> and <see cref="style"/> are as in <see cref="MarkingEdgeLine"/>;
    /// mode Game says the line stays as the game paints it.</summary>
    public struct RoadTypeDefault
    {
        public float lateralM;
        public MarkingEdgeLineMode mode;
        public int style;
        /// <summary>Filled in for a default that is read; ignored in one that is written.</summary>
        public RoadTypeLineLayer layer;
    }

    /// <summary>The effective defaults of every installed road type, for the secondary lane
    /// pass: a slice of <see cref="lines"/> per prefab. Never written after it was built, see
    /// <see cref="RoadTypeLineSystem.GetTable"/>.</summary>
    public struct RoadTypeLineTable
    {
        [ReadOnly] public NativeHashMap<Entity, int2> slices;
        [ReadOnly] public NativeArray<RoadTypeDefault> lines;
        /// <summary>False when no installed road type has a default.</summary>
        public bool any;
    }

    /// <summary>
    /// The defaults per road type for the game's lines along a road (<see cref="RoadTypeLine"/>)
    /// and what makes a change take effect. Two layers: the city's, a buffer on the game's city
    /// entity (where RoadTypeSpeedSystem keeps the default speeds), and the packs', in memory
    /// only. Who wins, for each line: the road's own <see cref="MarkingEdgeLine"/>, the city's
    /// default, a pack's default, the game's paint. The packs' layer holds what all the files
    /// say, TLM's own and the player's too; RoadTypeFileSystem has their order.
    ///
    /// Main thread: the static members below; <c>Version</c> goes up with every change and
    /// every load. The secondary lane pass gets the same defaults as a native table through
    /// <see cref="GetTable"/> (CustomSecondaryLaneSystem.Tlm.cs).
    ///
    /// Names are matched to the installed prefabs after a load, after a change, and in a frame
    /// in which a net prefab was created: PrefabSystem.AddPrefab creates its entity with the
    /// Created tag, and UpdatePrefab replaces the entity by a new one with that tag (Road
    /// Builder does both in a running city) and moves the roads over to it, before this system
    /// runs in the same frame.
    ///
    /// When the lines of a type are no longer the ones its roads were painted with
    /// (<see cref="RoadTypeLinePaint"/>, saved with the city), its roads are painted again, a
    /// batch per frame; Modification1, so what is tagged is painted in the same frame. That
    /// covers a changed default as well as a pack file that changed between two sessions. It
    /// starts once the city has finished loading.
    /// </summary>
    public partial class RoadTypeLineSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private const int kBatch = 100;

        /// <summary>A road type as a save names it, see <see cref="RoadTypeLine"/>.</summary>
        private struct TypeName : IEquatable<TypeName>
        {
            public FixedString64Bytes type;
            public FixedString128Bytes name;

            public TypeName(in RoadTypeLine entry) { type = entry.prefabType; name = entry.prefabName; }
            public TypeName(in RoadTypeLinePaint entry) { type = entry.prefabType; name = entry.prefabName; }

            public bool Equals(TypeName other) => name.Equals(other.name) && type.Equals(other.type);
            public override bool Equals(object obj) => obj is TypeName other && Equals(other);
            public override int GetHashCode() => name.GetHashCode() ^ type.GetHashCode();
            public override string ToString() => $"'{name}' ({type})";
        }

        /// <summary>The roads of one type that have to be painted again.</summary>
        private sealed class Repaint
        {
            public TypeName type;
            public ulong fingerprint;
            public readonly List<Entity> edges = new List<Entity>();
            public int cursor;
        }

        private static RoadTypeLineSystem s_Instance;
        private static int s_Version = 1;
        // Static, so that it can be filled before the system exists and outlives every load.
        private static readonly List<RoadTypeLine> s_Pack = new List<RoadTypeLine>();

        private CitySystem _citySystem;
        private PrefabSystem _prefabSystem;
        private EntityQuery _edgeQuery;
        private EntityQuery _netPrefabQuery;
        private EntityQuery _createdPrefabQuery;

        // The old world is still there while a load runs; nothing is read from it.
        private bool _loading;
        // The city has finished loading: its roads may be painted again.
        private bool _ready;
        // The lookups below and the table are behind the layers or the installed prefabs.
        private bool _stale = true;
        private bool _comparePending;

        // Both layers together. The city's lines come first in each list.
        private readonly Dictionary<TypeName, List<RoadTypeDefault>> _lines = new Dictionary<TypeName, List<RoadTypeDefault>>();
        // Every type named by a layer or by the paint record, and those of them installed. Two
        // installed prefabs can share a name; a default then counts for both.
        private readonly HashSet<TypeName> _wanted = new HashSet<TypeName>();
        private readonly Dictionary<Entity, TypeName> _installed = new Dictionary<Entity, TypeName>();

        private RoadTypeLineTable _table;
        private JobHandle _tableReaders;

        private readonly List<Repaint> _work = new List<Repaint>();
        private readonly List<RoadTypeLine> _scratch = new List<RoadTypeLine>();

        // ---- For callers ----

        /// <summary>Goes up with every change of a default, every load, and when road prefabs
        /// are created while a default waits for them or uses them.</summary>
        public static int Version => s_Version;

        /// <summary>The entity the city's defaults sit on, or Entity.Null while no city is loaded.</summary>
        public static Entity CityEntity
        {
            get
            {
                RoadTypeLineSystem system = s_Instance;
                if (system == null || system._loading) return Entity.Null;
                Entity city = system._citySystem.City;
                return city != Entity.Null && system.EntityManager.Exists(city) ? city : Entity.Null;
            }
        }

        /// <summary>The effective default of a road type for the line at
        /// <paramref name="lateralM"/> (as seen along the road), and the layer it comes from.</summary>
        public static bool TryGetEffective(Entity prefab, float lateralM, out RoadTypeDefault line)
        {
            line = default;
            if (s_Instance == null || !s_Instance.TryGetLines(prefab, out var lines)) return false;
            int at = Find(lines, lateralM);
            if (at < 0) return false;
            line = lines[at];
            return true;
        }

        /// <summary>All effective defaults of a road type, left to right.</summary>
        public static void GetEffective(Entity prefab, List<RoadTypeDefault> into)
        {
            into.Clear();
            if (s_Instance == null || !s_Instance.TryGetLines(prefab, out var lines)) return;
            into.AddRange(lines);
            into.Sort((a, b) => a.lateralM.CompareTo(b.lateralM));
        }

        /// <summary>Whether the city has a default of its own for this road type.</summary>
        public static bool CityHasDefault(Entity prefab)
        {
            if (s_Instance == null || !s_Instance.TryGetLines(prefab, out var lines)) return false;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].layer == RoadTypeLineLayer.City) return true;
            return false;
        }

        /// <summary>The layers the effective defaults of a road type come from. A pack whose
        /// lines all have a city default does not count.</summary>
        public static void GetLayers(Entity prefab, out bool city, out bool pack)
        {
            city = pack = false;
            if (s_Instance == null || !s_Instance.TryGetLines(prefab, out var lines)) return;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].layer == RoadTypeLineLayer.City) city = true;
                else pack = true;
            }
        }

        /// <summary>Whether a pack has a default for the line at <paramref name="lateralM"/>,
        /// also where the city's own default wins over it.</summary>
        public static bool PackHasDefault(Entity prefab, float lateralM)
        {
            if (s_Instance == null || s_Pack.Count == 0 || !s_Instance.TryGetName(prefab, out TypeName type)) return false;
            for (int i = 0; i < s_Pack.Count; i++)
                if (math.abs(s_Pack[i].lateralM - lateralM) < MarkingEdgeLine.kMatchM && new TypeName(s_Pack[i]).Equals(type)) return true;
            return false;
        }

        /// <summary>Whether roads of this type may still have the paint of an earlier default:
        /// a change was not looked at yet, or the type's roads are being painted again.</summary>
        public static bool IsRepaintPending(Entity prefab)
        {
            RoadTypeLineSystem system = s_Instance;
            if (system == null) return false;
            if (system._stale || system._comparePending) return true;
            if (system._work.Count == 0 || !system._installed.TryGetValue(prefab, out TypeName type)) return false;
            for (int i = 0; i < system._work.Count; i++)
                if (system._work[i].type.Equals(type)) return true;
            return false;
        }

        /// <summary>Makes <paramref name="lines"/> the city's default for a road type, in place
        /// of the one it had; an empty list clears it. Of two entries for one line the later one
        /// counts. A line that is not in the list follows a pack's default, or the game; to keep
        /// a pack's default out, give it mode Game. False when nothing changed or no city is
        /// loaded. The roads of the type are painted again over the following frames.</summary>
        public static bool SetCityDefault(Entity prefab, IReadOnlyList<RoadTypeDefault> lines)
        {
            RoadTypeLineSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null || !system.TryGetName(prefab, out TypeName type)) return false;

            var wanted = system._scratch;
            wanted.Clear();
            for (int i = 0; i < lines.Count; i++)
            {
                Put(wanted, new RoadTypeLine
                {
                    prefabType = type.type,
                    prefabName = type.name,
                    lateralM = lines[i].lateralM,
                    mode = lines[i].mode,
                    style = lines[i].style,
                });
            }

            EntityManager em = system.EntityManager;
            bool has = em.HasBuffer<RoadTypeLine>(city);
            if (!has && wanted.Count == 0) return false;
            var entries = has ? em.GetBuffer<RoadTypeLine>(city) : em.AddBuffer<RoadTypeLine>(city);
            int old = 0, same = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                if (!new TypeName(entries[i]).Equals(type)) continue;
                old++;
                for (int w = 0; w < wanted.Count; w++)
                    if (SameEntry(entries[i], wanted[w])) { same++; break; }
            }
            if (old == wanted.Count && same == old) return false;

            for (int i = entries.Length - 1; i >= 0; i--)
                if (new TypeName(entries[i]).Equals(type)) entries.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++) entries.Add(wanted[i]);
            if (entries.Length == 0) em.RemoveComponent<RoadTypeLine>(city);
            system.Changed();
            log.Info($"road type lines: city default for {type}: {(wanted.Count == 0 ? "cleared" : wanted.Count + " line(s)")}");
            return true;
        }

        /// <summary>Takes the city's default for a road type away. False when it had none.</summary>
        public static bool ClearCityDefault(Entity prefab) => SetCityDefault(prefab, Array.Empty<RoadTypeDefault>());

        /// <summary>Takes every default of the city away, those of types that are not installed
        /// included; the packs' stay. Returns how many road types had one. Their roads are
        /// painted again over the following frames.</summary>
        public static int ClearCityDefaults()
        {
            RoadTypeLineSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null || !system.EntityManager.HasBuffer<RoadTypeLine>(city)) return 0;
            var types = new HashSet<TypeName>();
            var entries = system.EntityManager.GetBuffer<RoadTypeLine>(city, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++) types.Add(new TypeName(entries[i]));
            system.EntityManager.RemoveComponent<RoadTypeLine>(city);
            system.Changed();
            log.Info($"road type lines: city defaults of {types.Count} road type(s) cleared");
            return types.Count;
        }

        /// <summary>Every default of the city, those of types that are not installed included.</summary>
        public static void GetCityEntries(List<RoadTypeLine> into)
        {
            into.Clear();
            RoadTypeLineSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null || !system.EntityManager.HasBuffer<RoadTypeLine>(city)) return;
            var entries = system.EntityManager.GetBuffer<RoadTypeLine>(city, isReadOnly: true);
            for (int i = 0; i < entries.Length; i++) into.Add(entries[i]);
        }

        /// <summary>The city's defaults for the road type of this name, installed or not.</summary>
        public static void GetCityEntries(string prefabType, string prefabName, List<RoadTypeLine> into)
        {
            GetCityEntries(into);
            var type = new TypeName(new RoadTypeLine(prefabType, prefabName, 0f, default, 0));
            for (int i = into.Count - 1; i >= 0; i--)
                if (!new TypeName(into[i]).Equals(type)) into.RemoveAt(i);
        }

        /// <summary>Adds defaults to the city by name, whether the type is installed or not. One
        /// for a line the type already has a city default for takes its place; the type's other
        /// lines stay. Returns how many entries were added or changed.</summary>
        public static int AddCityEntries(IReadOnlyList<RoadTypeLine> entries)
        {
            RoadTypeLineSystem system = s_Instance;
            Entity city = CityEntity;
            if (system == null || city == Entity.Null || entries.Count == 0) return 0;

            var all = system._scratch;
            GetCityEntries(all);
            int changed = 0;
            for (int i = 0; i < entries.Count; i++)
                if (Put(all, entries[i])) changed++;
            if (changed == 0) return 0;

            EntityManager em = system.EntityManager;
            var buffer = em.HasBuffer<RoadTypeLine>(city) ? em.GetBuffer<RoadTypeLine>(city) : em.AddBuffer<RoadTypeLine>(city);
            buffer.Clear();
            for (int i = 0; i < all.Count; i++) buffer.Add(all[i]);
            system.Changed();
            log.Info($"road type lines: {changed} city default(s) added by name");
            return changed;
        }

        /// <summary>Replaces everything the packs gave, for every road type. Of two entries for
        /// one line of a type the later one counts. Can be called at any time on the main
        /// thread, before a city is loaded too; best before, because a city that finishes loading
        /// without the entries its roads were painted with has them painted again.</summary>
        public static void SetPackLayer(IReadOnlyList<RoadTypeLine> entries)
        {
            s_Pack.Clear();
            for (int i = 0; i < entries.Count; i++) Put(s_Pack, entries[i]);
            if (s_Instance != null) s_Instance.Changed();
            else s_Version++;
            log.Info($"road type lines: {s_Pack.Count} default(s) from packs");
        }

        /// <summary>The table for the secondary lane pass. It is only valid for jobs whose handle
        /// is given to <see cref="AddTableReader"/> right after scheduling: a table is never
        /// changed, a new one takes its place and the old one is freed after its last reader.</summary>
        public RoadTypeLineTable GetTable() => _table;

        public void AddTableReader(JobHandle handle) => _tableReaders = JobHandle.CombineDependencies(_tableReaders, handle);

        // ---- The layers ----

        private void Changed()
        {
            _stale = true;
            s_Version++;
        }

        private static int Find(List<RoadTypeDefault> lines, float lateralM)
        {
            for (int i = 0; i < lines.Count; i++)
                if (math.abs(lines[i].lateralM - lateralM) < MarkingEdgeLine.kMatchM) return i;
            return -1;
        }

        private static bool SameEntry(in RoadTypeLine a, in RoadTypeLine b)
            => a.lateralM == b.lateralM && a.mode == b.mode && (a.mode != MarkingEdgeLineMode.Restyled || a.style == b.style);

        /// <summary>Adds an entry to a layer, in place of the one its type has for the same
        /// line. False when that one says the same already, or the position is not a number.</summary>
        private static bool Put(List<RoadTypeLine> layer, in RoadTypeLine entry)
        {
            if (!math.isfinite(entry.lateralM)) return false;
            var type = new TypeName(entry);
            for (int i = 0; i < layer.Count; i++)
            {
                if (math.abs(layer[i].lateralM - entry.lateralM) >= MarkingEdgeLine.kMatchM || !new TypeName(layer[i]).Equals(type)) continue;
                if (SameEntry(layer[i], entry)) return false;
                layer[i] = entry;
                return true;
            }
            layer.Add(entry);
            return true;
        }

        private bool TryGetName(Entity prefab, out TypeName type)
        {
            type = default;
            if (prefab == Entity.Null || !_prefabSystem.TryGetPrefab<PrefabBase>(prefab, out PrefabBase prefabBase) || prefabBase == null) return false;
            type.type.CopyFromTruncated(prefabBase.GetType().Name);
            type.name.CopyFromTruncated(prefabBase.name);
            return true;
        }

        private bool TryGetLines(Entity prefab, out List<RoadTypeDefault> lines)
        {
            EnsureBuilt();
            lines = null;
            return _installed.TryGetValue(prefab, out TypeName type) && _lines.TryGetValue(type, out lines);
        }

        /// <summary>Works out the lookups and the table again when a layer or the installed
        /// prefabs changed.</summary>
        private void EnsureBuilt()
        {
            if (!_stale) return;
            _stale = false;
            _comparePending = true;
            _lines.Clear();
            _wanted.Clear();
            _installed.Clear();

            Entity city = CityEntity;
            if (city != Entity.Null && EntityManager.HasBuffer<RoadTypeLine>(city))
            {
                var entries = EntityManager.GetBuffer<RoadTypeLine>(city, isReadOnly: true);
                for (int i = 0; i < entries.Length; i++) AddLine(entries[i], RoadTypeLineLayer.City);
            }
            for (int i = 0; i < s_Pack.Count; i++) AddLine(s_Pack[i], RoadTypeLineLayer.Pack);
            if (city != Entity.Null && EntityManager.HasBuffer<RoadTypeLinePaint>(city))
            {
                var painted = EntityManager.GetBuffer<RoadTypeLinePaint>(city, isReadOnly: true);
                for (int i = 0; i < painted.Length; i++) _wanted.Add(new TypeName(painted[i]));
            }

            if (_wanted.Count > 0)
            {
                using var prefabs = _netPrefabQuery.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < prefabs.Length; i++)
                    if (TryGetName(prefabs[i], out TypeName type) && _wanted.Contains(type)) _installed.Add(prefabs[i], type);
            }
            BuildTable();
        }

        /// <summary>A line both layers have is the city's, so that layer is added first.</summary>
        private void AddLine(in RoadTypeLine entry, RoadTypeLineLayer layer)
        {
            var type = new TypeName(entry);
            _wanted.Add(type);
            if (!_lines.TryGetValue(type, out var lines)) _lines[type] = lines = new List<RoadTypeDefault>();
            if (Find(lines, entry.lateralM) >= 0) return;
            lines.Add(new RoadTypeDefault { lateralM = entry.lateralM, mode = entry.mode, style = entry.style, layer = layer });
        }

        private void BuildTable()
        {
            int prefabs = 0, count = 0;
            foreach (var pair in _installed)
            {
                if (!_lines.TryGetValue(pair.Value, out var lines)) continue;
                prefabs++;
                count += lines.Count;
            }
            // Jobs may still read the old table: it is freed after them, never written.
            FreeTable(_tableReaders);
            _tableReaders = default;
            _table = new RoadTypeLineTable
            {
                slices = new NativeHashMap<Entity, int2>(math.max(1, prefabs), Allocator.Persistent),
                lines = new NativeArray<RoadTypeDefault>(math.max(1, count), Allocator.Persistent),
                any = count > 0,
            };
            int next = 0;
            foreach (var pair in _installed)
            {
                if (!_lines.TryGetValue(pair.Value, out var lines)) continue;
                _table.slices.Add(pair.Key, new int2(next, next + lines.Count));
                for (int i = 0; i < lines.Count; i++) _table.lines[next++] = lines[i];
            }
        }

        private void FreeTable(JobHandle after)
        {
            if (!_table.slices.IsCreated) return;
            _table.slices.Dispose(after);
            _table.lines.Dispose(after);
            _table = default;
        }

        // ---- Taking effect ----

        /// <summary>Fingerprint of what a type's defaults paint; 0 when they paint nothing else
        /// than the game does. The same from session to session: positions, modes and styles
        /// only, left to right.</summary>
        private ulong Fingerprint(TypeName type)
        {
            if (!_lines.TryGetValue(type, out var lines)) return 0;
            var changing = new List<RoadTypeDefault>();
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].mode == MarkingEdgeLineMode.Hidden || lines[i].mode == MarkingEdgeLineMode.Restyled) changing.Add(lines[i]);
            if (changing.Count == 0) return 0;
            changing.Sort((a, b) => a.lateralM.CompareTo(b.lateralM));
            var h = Fnv1a.Create();
            for (int i = 0; i < changing.Count; i++)
            {
                h.Add(changing[i].lateralM);
                h.Add((uint)changing[i].mode);
                h.Add(changing[i].mode == MarkingEdgeLineMode.Restyled ? changing[i].style : 0);
            }
            return h.Value == 0 || h.Value == RoadTypeLinePaint.kMixed ? 1 : h.Value;
        }

        private ulong GetPainted(Entity city, TypeName type)
        {
            if (!EntityManager.HasBuffer<RoadTypeLinePaint>(city)) return 0;
            var painted = EntityManager.GetBuffer<RoadTypeLinePaint>(city, isReadOnly: true);
            for (int i = 0; i < painted.Length; i++)
                if (new TypeName(painted[i]).Equals(type)) return painted[i].fingerprint;
            return 0;
        }

        private void SetPainted(Entity city, TypeName type, ulong fingerprint)
        {
            bool has = EntityManager.HasBuffer<RoadTypeLinePaint>(city);
            if (!has && fingerprint == 0) return;
            var painted = has ? EntityManager.GetBuffer<RoadTypeLinePaint>(city) : EntityManager.AddBuffer<RoadTypeLinePaint>(city);
            for (int i = painted.Length - 1; i >= 0; i--)
                if (new TypeName(painted[i]).Equals(type)) painted.RemoveAt(i);
            if (fingerprint != 0) painted.Add(new RoadTypeLinePaint { prefabType = type.type, prefabName = type.name, fingerprint = fingerprint });
            if (painted.Length == 0) EntityManager.RemoveComponent<RoadTypeLinePaint>(city);
        }

        /// <summary>Queues the roads of every installed type whose lines are not the ones they
        /// were painted with.</summary>
        private void Compare(Entity city)
        {
            var queued = new Dictionary<TypeName, Repaint>();
            foreach (TypeName type in new HashSet<TypeName>(_installed.Values))
            {
                ulong now = Fingerprint(type);
                int running = _work.FindIndex(w => w.type.Equals(type));
                if (running >= 0)
                {
                    if (_work[running].fingerprint == now) continue;
                    // Some of the roads have the lines of the pass that stops here, and the
                    // record still names the ones before it.
                    if (_work[running].cursor > 0) SetPainted(city, type, RoadTypeLinePaint.kMixed);
                    _work.RemoveAt(running);
                }
                if (GetPainted(city, type) == now) continue;
                var repaint = new Repaint { type = type, fingerprint = now };
                queued.Add(type, repaint);
                _work.Add(repaint);
            }
            if (queued.Count == 0) return;

            using var edges = _edgeQuery.ToEntityArray(Allocator.Temp);
            using var refs = _edgeQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < edges.Length; i++)
            {
                if (_installed.TryGetValue(refs[i].m_Prefab, out TypeName type) && queued.TryGetValue(type, out Repaint repaint))
                    repaint.edges.Add(edges[i]);
            }
            foreach (Repaint repaint in queued.Values)
                log.Info($"road type lines: {repaint.type}: {repaint.edges.Count} roads to paint again");
        }

        /// <summary>Paints the next batch of roads again. A type's record changes with its last
        /// road, so a save made before that is put right after its next load.</summary>
        private void Step(Entity city)
        {
            int left = kBatch;
            while (_work.Count > 0)
            {
                Repaint repaint = _work[0];
                while (repaint.cursor < repaint.edges.Count && left > 0)
                {
                    Entity edge = repaint.edges[repaint.cursor++];
                    if (!EntityManager.Exists(edge) || EntityManager.HasComponent<Deleted>(edge)) continue;
                    EntityManager.MarkUpdated(edge);
                    left--;
                }
                if (repaint.cursor < repaint.edges.Count) return;
                SetPainted(city, repaint.type, repaint.fingerprint);
                log.Info($"road type lines: {repaint.type}: done");
                _work.RemoveAt(0);
            }
        }

        // ---- System ----

        protected override void OnCreate()
        {
            base.OnCreate();
            _citySystem = World.GetOrCreateSystemManaged<CitySystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            _edgeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<SubLane>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // Without Deleted: UpdatePrefab leaves the replaced entity there until the end of the
            // frame, under the same name.
            _netPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.Exclude<Deleted>());
            _createdPrefabQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<NetData>(), ComponentType.ReadOnly<Created>(), ComponentType.Exclude<Deleted>());
            BuildTable();
            s_Instance = this;
        }

        protected override void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            _tableReaders.Complete();
            FreeTable(default);
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _loading = true;
            _ready = false;
            _work.Clear();
            s_Version++;
        }

        // Before any other phase of the new city runs, so the first roads painted are painted
        // with its defaults (see CitySettingsSystem.OnGameLoaded).
        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loading = false;
            _work.Clear();
            Changed();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _loading = false;
            _ready = true;
            Changed();
            EnsureBuilt();
            foreach (TypeName type in _wanted)
                if (_lines.ContainsKey(type) && !_installed.ContainsValue(type)) log.Info($"road type lines: no installed road type named {type}; its default waits");
        }

        protected override void OnUpdate()
        {
            if (_wanted.Count > 0 && !_createdPrefabQuery.IsEmptyIgnoreFilter) Changed();
            EnsureBuilt();
            if (!_ready || (!_comparePending && _work.Count == 0)) return;
            Entity city = CityEntity;
            if (city == Entity.Null) return;
            if (_comparePending)
            {
                _comparePending = false;
                Compare(city);
            }
            if (_work.Count > 0) Step(city);
        }
    }
}
