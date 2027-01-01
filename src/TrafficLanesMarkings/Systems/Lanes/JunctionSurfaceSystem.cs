using System.Collections.Generic;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// The surface of the node types Middle, Bend and Stretch (<see cref="JunctionTypeUtils"/>): the
    /// roads run through the node instead of ending at the surface of a junction. The first game's
    /// Node Controller leaves the node's own mesh out for the first and draws the road's for the
    /// other two.
    ///
    /// The game builds a node from the parts each road type has for it (NetCompositionPiece), and
    /// takes those of a junction where the flag Intersection is set: where three roads or two
    /// different road types meet (CompositionSelectSystem.GetNodeFlags). That flag cannot be taken
    /// away beforehand. So this runs after the game has chosen the set of parts for every road end
    /// (Modification3) and before anything reads it (NetCompositionSystem, first of those in
    /// Modification4), and gives the road ends at such a node the set without the flag, the one the
    /// game uses at a node in the middle of one road. The game's GeometrySystem then leads widths,
    /// kerbs and medians over from one road to the other, as it does there.
    ///
    /// Where the node is no junction for traffic either, that is the same set of parts the game
    /// itself would make, shared with it. A Middle node that stays one for traffic
    /// (<see cref="JunctionTypeUtils.RunsThrough"/>) gets a set of TLM's with the parts of the
    /// road and the flags of the junction. Nothing of this is saved: the game chooses anew after
    /// every load, and so does this.
    ///
    /// Previews of the game's road tool are left alone and show the junction as the game makes
    /// it.
    /// </summary>
    public partial class JunctionSurfaceSystem : GameSystemBase
    {
        private EntityQuery _typeQuery;
        private EntityQuery _updatedQuery;
        private bool _checkAll;
        private BufferLookup<NetSubSection> _subSections;
        private BufferLookup<NetSectionPiece> _sectionPieces;
        private ComponentLookup<NetPieceData> _pieces;
        private ComponentLookup<NetVertexMatchData> _vertexMatch;
        // TLM's own sets, by road type and the flags the game had chosen. Like the game's they last
        // for the session.
        private readonly Dictionary<(Entity prefab, CompositionFlags flags), Entity> _junctions = new Dictionary<(Entity prefab, CompositionFlags flags), Entity>();
        private readonly List<Entity> _roads = new List<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _typeQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<JunctionType>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Composition>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _subSections = GetBufferLookup<NetSubSection>(isReadOnly: true);
            _sectionPieces = GetBufferLookup<NetSectionPiece>(isReadOnly: true);
            _pieces = GetComponentLookup<NetPieceData>(isReadOnly: true);
            _vertexMatch = GetComponentLookup<NetVertexMatchData>(isReadOnly: true);
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // The game chooses for every road of the city in its next update.
            _checkAll = true;
        }

        protected override void OnUpdate()
        {
            bool all = _checkAll;
            _checkAll = false;
            if (_typeQuery.IsEmptyIgnoreFilter || (!all && _updatedQuery.IsEmptyIgnoreFilter)) return;
            using var nodes = _typeQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++)
            {
                CollectRoads(nodes[i], all);
                if (_roads.Count > 0 && JunctionTypeUtils.RunsThrough(EntityManager, nodes[i], out bool isJunction)) Apply(nodes[i], isJunction);
            }
        }

        /// <summary>The roads for which the game has just chosen.</summary>
        private void CollectRoads(Entity node, bool all)
        {
            _roads.Clear();
            if (!EntityManager.TryGetBuffer(node, true, out DynamicBuffer<ConnectedEdge> edges)) return;
            for (int i = 0; i < edges.Length; i++)
            {
                Entity road = edges[i].m_Edge;
                if (JunctionShapeUtils.IsRoadEnd(EntityManager, road, node, out _) && EntityManager.HasComponent<Composition>(road)
                    && (all || EntityManager.HasComponent<Updated>(road))) _roads.Add(road);
            }
        }

        private void Apply(Entity node, bool isJunction)
        {
            for (int i = 0; i < _roads.Count; i++)
            {
                bool atStart = EntityManager.GetComponentData<Edge>(_roads[i]).m_Start == node;
                var composition = EntityManager.GetComponentData<Composition>(_roads[i]);
                Entity chosen = atStart ? composition.m_StartNode : composition.m_EndNode;
                if (!EntityManager.TryGetComponent(chosen, out NetCompositionData data)
                    || (data.m_Flags.m_General & CompositionFlags.General.Intersection) == 0) continue;
                // Lights that stay, those of a program, need the junction.
                bool keep = isJunction || (data.m_Flags.m_General & CompositionFlags.General.TrafficLights) != 0;
                Entity surface = Find(EntityManager.GetComponentData<PrefabRef>(_roads[i]).m_Prefab, data.m_Flags, keep);
                if (atStart) composition.m_StartNode = surface;
                else composition.m_EndNode = surface;
                EntityManager.SetComponentData(_roads[i], composition);
            }
        }

        private Entity Find(Entity prefab, CompositionFlags flags, bool isJunction)
        {
            CompositionFlags through = WithoutJunction(flags);
            if (isJunction)
            {
                if (_junctions.TryGetValue((prefab, flags), out Entity known) && EntityManager.Exists(known)) return known;
                known = Create(prefab, through, flags);
                _junctions[(prefab, flags)] = known;
                return known;
            }
            var compositions = EntityManager.GetBuffer<NetGeometryComposition>(prefab, isReadOnly: true);
            for (int i = 0; i < compositions.Length; i++)
            {
                if (compositions[i].m_Mask == through) return compositions[i].m_Composition;
            }
            Entity made = Create(prefab, through, through);
            // Where the game looks for it from now on.
            EntityManager.GetBuffer<NetGeometryComposition>(prefab).Add(new NetGeometryComposition { m_Composition = made, m_Mask = through });
            return made;
        }

        /// <summary>The flags the game gives the same node where it is no intersection
        /// (GetNodeFlags, its last two conditions): with it go the all-way stop and the bans on
        /// turning.</summary>
        private static CompositionFlags WithoutJunction(CompositionFlags flags)
        {
            const CompositionFlags.Side kTurns = CompositionFlags.Side.ForbidLeftTurn | CompositionFlags.Side.ForbidRightTurn | CompositionFlags.Side.ForbidStraight;
            flags.m_General &= ~(CompositionFlags.General.Intersection | CompositionFlags.General.TrafficLights | CompositionFlags.General.AllWayStop);
            flags.m_Left &= ~kTurns;
            flags.m_Right &= ~kTurns;
            return flags;
        }

        /// <summary>A set of parts as CompositionSelectSystem.CreateComposition makes one, of the
        /// parts for <paramref name="parts"/>. The game's systems of this phase work out the rest of
        /// it, and its mesh.</summary>
        private Entity Create(Entity prefab, CompositionFlags parts, CompositionFlags flags)
        {
            var pieces = new NativeList<NetCompositionPiece>(32, Allocator.Temp);
            CollectPieces(prefab, parts, pieces);
            bool shapesTerrain = false;
            for (int i = 0; i < pieces.Length && !shapesTerrain; i++) shapesTerrain = EntityManager.HasComponent<NetTerrainData>(pieces[i].m_Piece);

            // Through the array overload: the one that takes only an archetype sits beside a
            // ReadOnlySpan overload, which this project's framework cannot compile against.
            var one = new NativeArray<Entity>(1, Allocator.Temp);
            EntityManager.CreateEntity(EntityManager.GetComponentData<NetGeometryData>(prefab).m_NodeCompositionArchetype, one);
            Entity made = one[0];
            one.Dispose();
            EntityManager.SetComponentData(made, new PrefabRef(prefab));
            EntityManager.SetComponentData(made, new NetCompositionData { m_Flags = flags });
            EntityManager.GetBuffer<NetCompositionPiece>(made).CopyFrom(pieces.AsArray());
            if (shapesTerrain) EntityManager.AddComponent<TerrainComposition>(made);
            pieces.Dispose();
            return made;
        }

        private void CollectPieces(Entity prefab, CompositionFlags flags, NativeList<NetCompositionPiece> into)
        {
            _subSections.Update(this);
            _sectionPieces.Update(this);
            var sections = EntityManager.GetBuffer<NetGeometrySection>(prefab, isReadOnly: true).ToNativeArray(Allocator.Temp);
            NetCompositionHelpers.GetCompositionPieces(into, sections, flags, _subSections, _sectionPieces);
            sections.Dispose();
        }

        /// <summary>Whether a road keeps vehicles from turning round at one of its ends even where
        /// that is a junction without a pedestrian crossing: some road types have a barrier there
        /// too. Worked out with the game's own function, so it is what the lane system will find
        /// (CompositionState.BlockUTurn).</summary>
        internal bool BlocksUTurn(Entity road, bool atStart)
        {
            var composition = EntityManager.GetComponentData<Composition>(road);
            if (!EntityManager.TryGetComponent(atStart ? composition.m_StartNode : composition.m_EndNode, out NetCompositionData data)) return false;
            var junction = new NetCompositionData { m_Flags = data.m_Flags };
            junction.m_Flags.m_General = (junction.m_Flags.m_General | CompositionFlags.General.Intersection) & ~CompositionFlags.General.Crosswalk;
            var pieces = new NativeList<NetCompositionPiece>(32, Allocator.Temp);
            CollectPieces(EntityManager.GetComponentData<PrefabRef>(road).m_Prefab, junction.m_Flags, pieces);
            _pieces.Update(this);
            _vertexMatch.Update(this);
            NetCompositionHelpers.CalculateCompositionData(ref junction, pieces.AsArray(), _pieces, _vertexMatch);
            pieces.Dispose();
            return (junction.m_State & CompositionState.BlockUTurn) != 0;
        }
    }
}
