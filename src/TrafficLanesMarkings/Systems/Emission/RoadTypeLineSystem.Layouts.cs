using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Emission
{
    // The defaults at the positions of one road: a road type has a composition for every set of
    // upgrades, for bridges, and mirrored ones where the city drives on the left. Each gets the
    // type's defaults once, through a RoadTypeLineMap.
    public partial class RoadTypeLineSystem
    {
        private static readonly List<RoadTypeDefault> s_NoLines = new List<RoadTypeDefault>();

        // The compositions of roads, not those of their ends.
        private EntityQuery _compositionQuery;
        private RoadTypeLayoutData _layoutData;

        // By road type, by composition; kept until a net prefab changes.
        private readonly Dictionary<Entity, RoadTypeLayout> _plainLayouts = new Dictionary<Entity, RoadTypeLayout>();
        private readonly Dictionary<Entity, RoadTypeLineMap> _maps = new Dictionary<Entity, RoadTypeLineMap>();
        // The effective defaults by composition, city's lines first; kept until a default changes.
        private readonly Dictionary<Entity, List<RoadTypeDefault>> _linesOf = new Dictionary<Entity, List<RoadTypeDefault>>();
        // The table lacks a composition that has lines.
        private bool _tableStale;
        // Which compositions there were when the table was built.
        private int _compositionVersion;

        /// <summary>Goes up when a composition is made or removed.</summary>
        private int CompositionVersion => EntityManager.GetComponentOrderVersion<NetCompositionLane>();

        private void CreateLayouts()
        {
            _compositionQuery = GetEntityQuery(ComponentType.ReadOnly<NetCompositionData>(), ComponentType.ReadOnly<NetCompositionLane>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>());
            _layoutData = new RoadTypeLayoutData
            {
                subSections = GetBufferLookup<NetSubSection>(isReadOnly: true),
                sectionPieces = GetBufferLookup<NetSectionPiece>(isReadOnly: true),
                pieceLanes = GetBufferLookup<NetPieceLane>(isReadOnly: true),
                laneMarkings = GetBufferLookup<SecondaryNetLane>(isReadOnly: true),
                pieces = GetComponentLookup<NetPieceData>(isReadOnly: true),
                vertexMatch = GetComponentLookup<NetVertexMatchData>(isReadOnly: true),
                lanes = GetComponentLookup<NetLaneData>(isReadOnly: true),
            };
        }

        private void ForgetLayouts()
        {
            _plainLayouts.Clear();
            _maps.Clear();
        }

        private bool TryGetComposition(Entity edge, out Entity composition)
        {
            composition = EntityManager.HasComponent<Composition>(edge) ? EntityManager.GetComponentData<Composition>(edge).m_Edge : Entity.Null;
            return composition != Entity.Null && EntityManager.HasComponent<NetCompositionData>(composition) && EntityManager.HasComponent<PrefabRef>(composition);
        }

        /// <summary>The effective defaults on the roads of a composition, at their positions along
        /// those roads. Lines the roads do not have are left out.</summary>
        private List<RoadTypeDefault> LinesOf(Entity composition)
        {
            EnsureBuilt();
            if (_linesOf.TryGetValue(composition, out var known)) return known;
            List<RoadTypeDefault> result = s_NoLines;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(composition).m_Prefab;
            if (TryGetLines(prefab, out List<Entry> lines) && TryGetMapOf(composition, prefab, out RoadTypeLineMap map))
            {
                result = new List<RoadTypeDefault>(lines.Count);
                for (int i = 0; i < lines.Count; i++)
                {
                    RoadTypeLine line = lines[i].line;
                    if (!map.TryPlace(line, out float at) || Find(result, at) >= 0) continue;
                    result.Add(new RoadTypeDefault { lateralM = at, mode = line.mode, style = line.style, look = line.look, layer = lines[i].layer });
                }
                if (result.Count > 0) _tableStale = true;
            }
            _linesOf[composition] = result;
            return result;
        }

        /// <summary>The type of a road and the map between its type's defaults and its own
        /// lines.</summary>
        private bool TryGetMap(Entity edge, out RoadTypeName type, out RoadTypeLineMap map)
        {
            type = default;
            map = null;
            if (!TryGetComposition(edge, out Entity composition)) return false;
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(composition).m_Prefab;
            return TryGetName(prefab, out type) && TryGetMapOf(composition, prefab, out map);
        }

        private bool TryGetMapOf(Entity composition, Entity prefab, out RoadTypeLineMap map)
        {
            if (_maps.TryGetValue(composition, out map)) return true;
            if (!TryGetPlain(prefab, out RoadTypeLayout plain)) return false;
            _layoutData.Update(this);
            CompositionFlags flags = EntityManager.GetComponentData<NetCompositionData>(composition).m_Flags;
            _maps[composition] = map = new RoadTypeLineMap(plain, new RoadTypeLayout(_layoutData, SectionsOf(prefab), flags));
            return true;
        }

        /// <summary>The layout a road type's defaults are written for.</summary>
        private bool TryGetPlain(Entity prefab, out RoadTypeLayout plain)
        {
            if (_plainLayouts.TryGetValue(prefab, out plain)) return true;
            if (!EntityManager.HasBuffer<NetGeometrySection>(prefab) || !EntityManager.HasComponent<NetGeometryData>(prefab)) return false;
            _layoutData.Update(this);
            _plainLayouts[prefab] = plain = new RoadTypeLayout(_layoutData, SectionsOf(prefab), PlainFlags(prefab));
            return true;
        }

        private NativeArray<NetGeometrySection> SectionsOf(Entity prefab) => EntityManager.GetBuffer<NetGeometrySection>(prefab, isReadOnly: true).AsNativeArray();

        /// <summary>What an edit did to the lines of a road type, from the entity the prefab had
        /// before it to the one it has now. Null when one of them is not a road with
        /// sections.</summary>
        private RoadTypeEdit EditOf(Entity before, Entity after)
        {
            if (!TryGetPlain(before, out RoadTypeLayout old) || !TryGetPlain(after, out RoadTypeLayout now)) return null;
            _layoutData.Update(this);
            return new RoadTypeEdit(_layoutData, old, SectionsOf(before), now, SectionsOf(after));
        }

        /// <summary>The flags the game gives a road of this type on the ground, without upgrades,
        /// in a city that drives on the right (CompositionSelectSystem.GetEdgeFlags).</summary>
        private CompositionFlags PlainFlags(Entity prefab)
        {
            var flags = new CompositionFlags(CompositionFlags.General.Edge, (CompositionFlags.Side)0u, (CompositionFlags.Side)0u);
            GeometryFlags geometry = EntityManager.GetComponentData<NetGeometryData>(prefab).m_Flags;
            // Made for driving on the left, so it is this city that has it the other way.
            if ((geometry & GeometryFlags.IsLefthanded) != 0)
            {
                if ((geometry & GeometryFlags.InvertCompositionHandedness) != 0) flags.m_General |= CompositionFlags.General.Invert;
                if ((geometry & GeometryFlags.FlipCompositionHandedness) != 0) flags.m_General |= CompositionFlags.General.Flip;
            }
            if (!EntityManager.HasBuffer<NetGeometryEdgeState>(prefab)) return flags;
            var states = EntityManager.GetBuffer<NetGeometryEdgeState>(prefab, isReadOnly: true);
            CompositionFlags result = flags;
            for (int i = 0; i < states.Length; i++)
                if (NetCompositionHelpers.TestEdgeFlags(states[i], flags)) result |= states[i].m_State;
            return result;
        }

        /// <summary>Gives the city's entries from before <see cref="RoadTypeLineMeasure"/>, and
        /// those of an older export, their present measure, once the road type is installed. A
        /// position where the road without upgrades has a line is that line's, mirrored where the
        /// city drives on the left and the game mirrors the type. One where it has none was taken
        /// from an upgraded road, so it is the line which a composition of the type has there. The
        /// compositions are made in the first frame of a city, so those entries wait for
        /// that.</summary>
        private void MeasureSeen(Entity city)
        {
            var entries = EntityManager.GetBuffer<RoadTypeLine>(city);
            bool leftHandTraffic = _cityConfigurationSystem.leftHandTraffic;
            for (int i = entries.Length - 1; i >= 0; i--)
            {
                RoadTypeLine entry = entries[i];
                if (entry.measure != RoadTypeLineMeasure.AsSeen) continue;
                if (!TryFindInstalled(new RoadTypeName(entry), out Entity prefab)) continue;
                RoadTypeLine plain = entry;
                plain.measure = RoadTypeLineMeasure.PlainRoad;
                if (leftHandTraffic && EntityManager.HasComponent<NetGeometryData>(prefab)
                    && (EntityManager.GetComponentData<NetGeometryData>(prefab).m_Flags & GeometryFlags.InvertCompositionHandedness) != 0)
                    plain.lateralM = -plain.lateralM;
                if (TryGetPlain(prefab, out RoadTypeLayout layout) && !layout.HasLine(plain.lateralM * layout.side))
                {
                    if (TryNameUpgraded(prefab, ref entry))
                    {
                        // What the city has for that line already was set for the line itself.
                        if (HasOther(entries, i, entry)) entries.RemoveAt(i);
                        else entries[i] = entry;
                        continue;
                    }
                    if (!_ready) continue;
                }
                entry = plain;
                entries[i] = entry;
                // It came later than an entry the city has for the same line.
                for (int k = entries.Length - 1; k >= 0; k--)
                {
                    if (k == i || !entries[k].SameLine(entry) || !RoadTypeRecords.SameType(entries[k], entry)) continue;
                    entries.RemoveAt(k);
                    if (k < i) i--;
                }
            }
        }

        private static bool HasOther(DynamicBuffer<RoadTypeLine> entries, int index, in RoadTypeLine entry)
        {
            for (int i = 0; i < entries.Length; i++)
                if (i != index && entries[i].SameLine(entry) && RoadTypeRecords.SameType(entries[i], entry)) return true;
            return false;
        }

        /// <summary>Names the line that roads of the type have at the entry's position with some
        /// upgrade. False when no composition in the city has one there.</summary>
        private bool TryNameUpgraded(Entity prefab, ref RoadTypeLine entry)
        {
            using var compositions = _compositionQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < compositions.Length; i++)
            {
                if (EntityManager.GetComponentData<PrefabRef>(compositions[i]).m_Prefab != prefab) continue;
                if (TryGetMapOf(compositions[i], prefab, out RoadTypeLineMap map) && map.TryName(entry.lateralM, ref entry)) return true;
            }
            return false;
        }

        private bool TryFindInstalled(RoadTypeName type, out Entity prefab)
        {
            foreach (var pair in _installed)
            {
                if (!pair.Value.Equals(type)) continue;
                prefab = pair.Key;
                return true;
            }
            prefab = Entity.Null;
            return false;
        }
    }
}
