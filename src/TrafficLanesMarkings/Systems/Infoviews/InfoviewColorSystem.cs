using Game;
using Game.Buildings;
using Game.Common;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Color = Game.Objects.Color;
using Edge = Game.Net.Edge;
using Elevation = Game.Objects.Elevation;
using Node = Game.Net.Node;
using Object = Game.Objects.Object;

namespace TrafficLanesMarkings.Systems.Infoviews
{
    /// <summary>
    /// Colours the roads and buildings while one of TLM's info views is open. Each frame the game's
    /// ObjectColorSystem and NetColorSystem write the colour of every building and road; they know no
    /// row of TLM's views, so they make everything grey. This system runs right behind them and before
    /// BatchDataSystem, which hands the colours to the graphics card, and writes over what has a
    /// result (<see cref="InfoviewDataSystem"/>). That is the whole mechanism: no patch, and the
    /// game's systems run as always. The mods Vehicle Use and Building Use patch ObjectColorSystem
    /// instead, to save its work while their views are open.
    ///
    /// What a tool shows in place of a road or building under the cursor gets the colour of the
    /// original, as in the game's systems. So do the lanes with a colour of their own (tram tracks,
    /// bicycle lanes, cables) that of their road, and the trees on a building or a coloured lot.
    ///
    /// Mod.cs registers it with UpdateAfter&lt;InfoviewColorSystem, NetColorSystem&gt;.
    /// </summary>
    public partial class InfoviewColorSystem : GameSystemBase
    {
        private InfoviewPrefabSystem _infoviews;
        private ParkingUseSystem _parking;
        private TransitAccessSystem _transit;
        private EntityQuery _objectQuery;
        private EntityQuery _treeQuery;
        private EntityQuery _edgeQuery;
        private EntityQuery _nodeQuery;
        private EntityQuery _laneQuery;
        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<Temp> _tempType;
        private ComponentTypeHandle<Color> _objectColorType;
        private ComponentTypeHandle<EdgeColor> _edgeColorType;
        private ComponentTypeHandle<NodeColor> _nodeColorType;
        private ComponentTypeHandle<LaneColor> _laneColorType;
        private ComponentTypeHandle<Owner> _ownerType;
        private ComponentTypeHandle<Elevation> _elevationType;
        private ComponentTypeHandle<EdgeLane> _edgeLaneType;
        private BufferTypeHandle<ConnectedEdge> _connectedEdgeType;
        private ComponentLookup<Owner> _owners;
        private ComponentLookup<Building> _buildings;
        private ComponentLookup<Edge> _edges;
        private ComponentLookup<EdgeColor> _edgeColors;
        private ComponentLookup<NodeColor> _nodeColors;
        private ComponentLookup<Color> _objectColors;
        private ComponentLookup<Elevation> _elevations;
        private ComponentLookup<Vehicle> _vehicles;
        private BufferLookup<ConnectedEdge> _connectedEdges;

        protected override void OnCreate()
        {
            base.OnCreate();
            _infoviews = World.GetOrCreateSystemManaged<InfoviewPrefabSystem>();
            _parking = World.GetOrCreateSystemManaged<ParkingUseSystem>();
            _transit = World.GetOrCreateSystemManaged<TransitAccessSystem>();
            // Buildings, and the stops and the like that stand on their lots.
            _objectQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Object>(), ComponentType.ReadWrite<Color>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Vehicle>(),
                    ComponentType.ReadOnly<Creature>(), ComponentType.ReadOnly<Tree>(), ComponentType.ReadOnly<UtilityObject>(),
                },
            });
            _treeQuery = GetEntityQuery(ComponentType.ReadOnly<Tree>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadWrite<Color>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Hidden>());
            _edgeQuery = GetEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadWrite<EdgeColor>(), ComponentType.Exclude<Deleted>());
            _nodeQuery = GetEntityQuery(ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<ConnectedEdge>(), ComponentType.ReadWrite<NodeColor>(), ComponentType.Exclude<Deleted>());
            _laneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Lane>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadWrite<LaneColor>() },
                Any = new[] { ComponentType.ReadOnly<EdgeLane>(), ComponentType.ReadOnly<NodeLane>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Hidden>() },
            });
            _entityType = GetEntityTypeHandle();
            _tempType = GetComponentTypeHandle<Temp>(isReadOnly: true);
            _objectColorType = GetComponentTypeHandle<Color>();
            _edgeColorType = GetComponentTypeHandle<EdgeColor>();
            _nodeColorType = GetComponentTypeHandle<NodeColor>();
            _laneColorType = GetComponentTypeHandle<LaneColor>();
            _ownerType = GetComponentTypeHandle<Owner>(isReadOnly: true);
            _elevationType = GetComponentTypeHandle<Elevation>(isReadOnly: true);
            _edgeLaneType = GetComponentTypeHandle<EdgeLane>(isReadOnly: true);
            _connectedEdgeType = GetBufferTypeHandle<ConnectedEdge>(isReadOnly: true);
            _owners = GetComponentLookup<Owner>(isReadOnly: true);
            _buildings = GetComponentLookup<Building>(isReadOnly: true);
            _edges = GetComponentLookup<Edge>(isReadOnly: true);
            _edgeColors = GetComponentLookup<EdgeColor>(isReadOnly: true);
            _nodeColors = GetComponentLookup<NodeColor>(isReadOnly: true);
            _objectColors = GetComponentLookup<Color>();
            _elevations = GetComponentLookup<Elevation>(isReadOnly: true);
            _vehicles = GetComponentLookup<Vehicle>(isReadOnly: true);
            _connectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true);
        }

        protected override void OnUpdate()
        {
            InfoviewKind kind = _infoviews.Active;
            if (kind == InfoviewKind.None) return;
            InfoviewDataSystem data = kind == InfoviewKind.Parking ? (InfoviewDataSystem)_parking : _transit;
            NativeHashMap<Entity, InfoviewColor> colors = data.Colors;
            if (colors.IsEmpty) return;
            FixedList32Bytes<byte> indices = _infoviews.GetColorIndices(kind);

            _entityType.Update(this);
            _tempType.Update(this);
            _objectColorType.Update(this);
            _owners.Update(this);
            _buildings.Update(this);
            _ownerType.Update(this);
            _elevationType.Update(this);
            _objectColors.Update(this);
            _elevations.Update(this);
            _vehicles.Update(this);
            JobHandle job = new ColorObjectsJob
            {
                m_EntityType = _entityType,
                m_TempType = _tempType,
                m_ColorType = _objectColorType,
                m_Owners = _owners,
                m_Buildings = _buildings,
                m_Colors = colors,
                m_Indices = indices,
            }.ScheduleParallel(_objectQuery, Dependency);
            job = new ColorTreesJob
            {
                m_EntityType = _entityType,
                m_OwnerType = _ownerType,
                m_ElevationType = _elevationType,
                m_Owners = _owners,
                m_Elevations = _elevations,
                m_Buildings = _buildings,
                m_Vehicles = _vehicles,
                m_Colors = _objectColors,
            }.ScheduleParallel(_treeQuery, job);

            // Only the Parking view has rows for roads.
            if (kind == InfoviewKind.Parking)
            {
                _edgeColorType.Update(this);
                _nodeColorType.Update(this);
                _connectedEdgeType.Update(this);
                _edges.Update(this);
                _edgeColors.Update(this);
                _nodeColors.Update(this);
                _laneColorType.Update(this);
                _edgeLaneType.Update(this);
                _connectedEdges.Update(this);
                job = new ColorEdgesJob
                {
                    m_EntityType = _entityType,
                    m_TempType = _tempType,
                    m_ColorType = _edgeColorType,
                    m_Colors = colors,
                    m_Indices = indices,
                }.ScheduleParallel(_edgeQuery, job);
                job = new ColorNodesJob
                {
                    m_EntityType = _entityType,
                    m_TempType = _tempType,
                    m_ConnectedEdgeType = _connectedEdgeType,
                    m_ColorType = _nodeColorType,
                    m_Edges = _edges,
                    m_EdgeColors = _edgeColors,
                    m_ConnectedEdges = _connectedEdges,
                    m_RoadsIndex = indices[(int)ParkingRow.Roads],
                    m_BannedIndex = indices[(int)ParkingRow.Banned],
                }.ScheduleParallel(_nodeQuery, job);
                job = new ColorLanesJob
                {
                    m_OwnerType = _ownerType,
                    m_EdgeLaneType = _edgeLaneType,
                    m_ColorType = _laneColorType,
                    m_EdgeColors = _edgeColors,
                    m_NodeColors = _nodeColors,
                }.ScheduleParallel(_laneQuery, job);
            }
            data.AddReader(job);
            Dependency = job;
        }

        /// <summary>A building gets its own result; one that belongs to another building and has none,
        /// and a stop on a lot, that of the building it belongs to.</summary>
        [BurstCompile]
        private struct ColorObjectsJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Temp> m_TempType;
            public ComponentTypeHandle<Color> m_ColorType;
            [ReadOnly] public ComponentLookup<Owner> m_Owners;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public NativeHashMap<Entity, InfoviewColor> m_Colors;
            public FixedList32Bytes<byte> m_Indices;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Temp> temps = chunk.GetNativeArray(ref m_TempType);
                NativeArray<Color> colors = chunk.GetNativeArray(ref m_ColorType);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = temps.Length != 0 && temps[i].m_Original != Entity.Null ? temps[i].m_Original : entities[i];
                    if (!TryFind(entity, out InfoviewColor found)) continue;
                    byte index = m_Indices[found.row];
                    if (index == 0) continue;
                    Color color = colors[i];
                    color.m_Index = index;
                    color.m_Value = found.value;
                    colors[i] = color;
                }
            }

            private bool TryFind(Entity entity, out InfoviewColor found)
            {
                while (true)
                {
                    if (m_Buildings.HasComponent(entity) && m_Colors.TryGetValue(entity, out found)) return true;
                    if (!m_Owners.TryGetComponent(entity, out Owner owner)) break;
                    entity = owner.m_Owner;
                }
                found = default;
                return false;
            }
        }

        /// <summary>A tree takes the colour of the building it belongs to when it stands on it, such as
        /// on a roof, or when the lot is coloured as well, as on a parking lot: the game's rule
        /// (ObjectColorSystem, UpdateSubObjectColorsJob).</summary>
        [BurstCompile]
        private struct ColorTreesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Owner> m_OwnerType;
            [ReadOnly] public ComponentTypeHandle<Elevation> m_ElevationType;
            [ReadOnly] public ComponentLookup<Owner> m_Owners;
            [ReadOnly] public ComponentLookup<Elevation> m_Elevations;
            [ReadOnly] public ComponentLookup<Building> m_Buildings;
            [ReadOnly] public ComponentLookup<Vehicle> m_Vehicles;
            // Reads the colours of buildings and writes those of trees, each only its own.
            [NativeDisableParallelForRestriction] public ComponentLookup<Color> m_Colors;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Owner> owners = chunk.GetNativeArray(ref m_OwnerType);
                NativeArray<Elevation> elevations = chunk.GetNativeArray(ref m_ElevationType);
                for (int i = 0; i < entities.Length; i++)
                {
                    bool above = elevations.Length != 0 && IsAbove(elevations[i]);
                    Entity owner = owners[i].m_Owner;
                    // What it stands on has to be above the ground too, up to the first part that is drawn.
                    bool drawn = m_Colors.HasComponent(owner);
                    while (!m_Buildings.HasComponent(owner) && !m_Vehicles.HasComponent(owner) && m_Owners.TryGetComponent(owner, out Owner next))
                    {
                        if (above && !drawn)
                        {
                            drawn = m_Colors.HasComponent(owner);
                            if (!drawn) above = m_Elevations.TryGetComponent(owner, out Elevation elevation) && IsAbove(elevation);
                        }
                        owner = next.m_Owner;
                    }
                    if (m_Colors.TryGetComponent(owner, out Color color) && (above || color.m_SubColor)) m_Colors[entities[i]] = color;
                }
            }

            private static bool IsAbove(Elevation elevation) => (elevation.m_Flags & ElevationFlags.OnGround) == 0;
        }

        [BurstCompile]
        private struct ColorEdgesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Temp> m_TempType;
            public ComponentTypeHandle<EdgeColor> m_ColorType;
            [ReadOnly] public NativeHashMap<Entity, InfoviewColor> m_Colors;
            public FixedList32Bytes<byte> m_Indices;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Temp> temps = chunk.GetNativeArray(ref m_TempType);
                NativeArray<EdgeColor> colors = chunk.GetNativeArray(ref m_ColorType);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = temps.Length != 0 && temps[i].m_Original != Entity.Null ? temps[i].m_Original : entities[i];
                    if (!m_Colors.TryGetValue(entity, out InfoviewColor found)) continue;
                    byte index = m_Indices[found.row];
                    if (index != 0) colors[i] = new EdgeColor(index, found.value, found.value);
                }
            }
        }

        /// <summary>A junction takes the mean of the roads that meet there, or the colour for banned
        /// when more of them are banned, so that the coloured roads do not end before it.</summary>
        [BurstCompile]
        private struct ColorNodesJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Temp> m_TempType;
            [ReadOnly] public BufferTypeHandle<ConnectedEdge> m_ConnectedEdgeType;
            public ComponentTypeHandle<NodeColor> m_ColorType;
            [ReadOnly] public ComponentLookup<Edge> m_Edges;
            [ReadOnly] public ComponentLookup<EdgeColor> m_EdgeColors;
            [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;
            public byte m_RoadsIndex;
            public byte m_BannedIndex;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Temp> temps = chunk.GetNativeArray(ref m_TempType);
                BufferAccessor<ConnectedEdge> connected = chunk.GetBufferAccessor(ref m_ConnectedEdgeType);
                NativeArray<NodeColor> colors = chunk.GetNativeArray(ref m_ColorType);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity node = entities[i];
                    DynamicBuffer<ConnectedEdge> edges = connected[i];
                    if (temps.Length != 0 && m_ConnectedEdges.TryGetBuffer(temps[i].m_Original, out DynamicBuffer<ConnectedEdge> originals))
                    {
                        node = temps[i].m_Original;
                        edges = originals;
                    }
                    int sum = 0, roads = 0, banned = 0;
                    for (int j = 0; j < edges.Length; j++)
                    {
                        Entity edge = edges[j].m_Edge;
                        if (!m_EdgeColors.TryGetComponent(edge, out EdgeColor color) || color.m_Index == 0) continue;
                        // A road that only touches the node from the side does not meet there.
                        if (!m_Edges.TryGetComponent(edge, out Edge ends) || (ends.m_Start != node && ends.m_End != node)) continue;
                        if (color.m_Index == m_RoadsIndex)
                        {
                            sum += color.m_Value0;
                            roads++;
                        }
                        else if (color.m_Index == m_BannedIndex)
                        {
                            banned++;
                        }
                    }
                    if (banned > roads) colors[i] = new NodeColor(m_BannedIndex, 0);
                    else if (roads != 0) colors[i] = new NodeColor(m_RoadsIndex, (byte)(sum / roads));
                }
            }
        }

        /// <summary>Tram tracks, bicycle lanes and cables have a colour of their own, which
        /// NetColorSystem took from the road or junction before it got the colour above.</summary>
        [BurstCompile]
        private struct ColorLanesJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<Owner> m_OwnerType;
            [ReadOnly] public ComponentTypeHandle<EdgeLane> m_EdgeLaneType;
            public ComponentTypeHandle<LaneColor> m_ColorType;
            [ReadOnly] public ComponentLookup<EdgeColor> m_EdgeColors;
            [ReadOnly] public ComponentLookup<NodeColor> m_NodeColors;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Owner> owners = chunk.GetNativeArray(ref m_OwnerType);
                NativeArray<LaneColor> colors = chunk.GetNativeArray(ref m_ColorType);
                bool onEdge = chunk.Has(ref m_EdgeLaneType);
                for (int i = 0; i < owners.Length; i++)
                {
                    Entity owner = owners[i].m_Owner;
                    if (onEdge)
                    {
                        if (m_EdgeColors.TryGetComponent(owner, out EdgeColor edge)) colors[i] = new LaneColor(edge.m_Index, edge.m_Value0, edge.m_Value1);
                    }
                    else if (m_NodeColors.TryGetComponent(owner, out NodeColor node))
                    {
                        colors[i] = new LaneColor(node.m_Index, node.m_Value, node.m_Value);
                    }
                }
            }
        }
    }
}
