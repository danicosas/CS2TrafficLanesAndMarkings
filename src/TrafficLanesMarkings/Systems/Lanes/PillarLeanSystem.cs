using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Stack = Game.Objects.Stack;
using SubObject = Game.Objects.SubObject;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Junction Shape: pillars under a road that leans to a side. The game's AlignSystem puts them
    /// below the middle of the road, upright, whatever the road's edges do; this takes them on
    /// from there, by the rules of the mod Road Banking (its BankingPillarSystem):
    ///
    ///   - a beam (PillarType.Horizontal) tilts with the road, about the middle of its top;
    ///   - the columns below it (Vertical) stay upright and get longer or shorter, so that each
    ///     still ends at the beam;
    ///   - a pillar without a beam (Standalone) stays upright and goes down until its top is below
    ///     the lower side of the road.
    ///
    /// At a junction the game also lowers a beam with columns to the lowest edge above it
    /// (AlignSystem.LimitNodeHeight). A tilted beam follows those edges, so that is measured again
    /// from the tilted one.
    ///
    /// AlignSystem works each pillar out anew whenever the game touches it, so nothing adds up,
    /// and this looks at the same ones: those updated in this frame. First in Modification4B: only
    /// then has the game exchanged the beams it chose in Modification4 (ModificationBarrier4). The
    /// search tree and the drawing, which read the places, come later in the frame. What the game
    /// stores for a pillar is saved with the city as it is, so after a load there is nothing to do.
    /// </summary>
    public partial class PillarLeanSystem : GameSystemBase
    {
        // Metres. A pillar is not moved by less.
        private const float kMoved = 0.005f;
        // Shorter curves of a junction's surface do not count, as in AlignSystem.
        private const float kShortCurve = 0.05f;

        private JunctionHeightSystem _heights;
        private EntityQuery _query;
        private EntityTypeHandle _entityType;
        private RoadLeanReader _leans;
        private ComponentLookup<PrefabRef> _prefabRefs;
        private ComponentLookup<PillarData> _pillars;
        private ComponentLookup<ObjectGeometryData> _objectGeometry;
        private ComponentLookup<StackData> _prefabStacks;
        private ComponentLookup<Aligned> _aligned;
        private ComponentLookup<Attached> _attached;
        private ComponentLookup<Owner> _owners;
        private ComponentLookup<Updated> _updated;
        private ComponentLookup<Edge> _edges;
        private ComponentLookup<NodeGeometry> _nodeGeometry;
        private ComponentLookup<StartNodeGeometry> _startGeometry;
        private ComponentLookup<EndNodeGeometry> _endGeometry;
        private ComponentLookup<Temp> _temps;
        private ComponentLookup<Hidden> _hidden;
        private BufferLookup<ConnectedEdge> _connectedEdges;
        private BufferLookup<SubObject> _subObjects;
        private ComponentLookup<Transform> _transforms;
        private ComponentLookup<Stack> _stacks;

        protected override void OnCreate()
        {
            base.OnCreate();
            _heights = World.GetOrCreateSystemManaged<JunctionHeightSystem>();
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Aligned>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Transform>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Updated>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _leans = new RoadLeanReader(ref CheckedStateRef);
            _prefabRefs = GetComponentLookup<PrefabRef>(isReadOnly: true);
            _pillars = GetComponentLookup<PillarData>(isReadOnly: true);
            _objectGeometry = GetComponentLookup<ObjectGeometryData>(isReadOnly: true);
            _prefabStacks = GetComponentLookup<StackData>(isReadOnly: true);
            _aligned = GetComponentLookup<Aligned>(isReadOnly: true);
            _attached = GetComponentLookup<Attached>(isReadOnly: true);
            _owners = GetComponentLookup<Owner>(isReadOnly: true);
            _updated = GetComponentLookup<Updated>(isReadOnly: true);
            _edges = GetComponentLookup<Edge>(isReadOnly: true);
            _nodeGeometry = GetComponentLookup<NodeGeometry>(isReadOnly: true);
            _startGeometry = GetComponentLookup<StartNodeGeometry>(isReadOnly: true);
            _endGeometry = GetComponentLookup<EndNodeGeometry>(isReadOnly: true);
            _temps = GetComponentLookup<Temp>(isReadOnly: true);
            _hidden = GetComponentLookup<Hidden>(isReadOnly: true);
            _connectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true);
            _subObjects = GetBufferLookup<SubObject>(isReadOnly: true);
            _transforms = GetComponentLookup<Transform>(isReadOnly: false);
            _stacks = GetComponentLookup<Stack>(isReadOnly: false);
            RequireForUpdate(_query);
        }

        protected override void OnUpdate()
        {
            if (!_heights.HasValues) return;
            _entityType.Update(this);
            _leans.Update(ref CheckedStateRef);
            _prefabRefs.Update(this);
            _pillars.Update(this);
            _objectGeometry.Update(this);
            _prefabStacks.Update(this);
            _aligned.Update(this);
            _attached.Update(this);
            _owners.Update(this);
            _updated.Update(this);
            _edges.Update(this);
            _nodeGeometry.Update(this);
            _startGeometry.Update(this);
            _endGeometry.Update(this);
            _temps.Update(this);
            _hidden.Update(this);
            _connectedEdges.Update(this);
            _subObjects.Update(this);
            _transforms.Update(this);
            _stacks.Update(this);
            var job = new LeanPillarsJob
            {
                m_EntityType = _entityType,
                m_Leans = _leans,
                m_PrefabRefs = _prefabRefs,
                m_Pillars = _pillars,
                m_ObjectGeometry = _objectGeometry,
                m_PrefabStacks = _prefabStacks,
                m_Aligned = _aligned,
                m_Attached = _attached,
                m_Owners = _owners,
                m_Updated = _updated,
                m_Edges = _edges,
                m_NodeGeometry = _nodeGeometry,
                m_StartGeometry = _startGeometry,
                m_EndGeometry = _endGeometry,
                m_Temps = _temps,
                m_Hidden = _hidden,
                m_ConnectedEdges = _connectedEdges,
                m_SubObjects = _subObjects,
                m_Transforms = _transforms,
                m_Stacks = _stacks,
            };
            Dependency = JobChunkExtensions.Schedule(job, _query, Dependency);
        }

        [BurstCompile]
        private struct LeanPillarsJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            public RoadLeanReader m_Leans;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefs;
            [ReadOnly] public ComponentLookup<PillarData> m_Pillars;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometry;
            [ReadOnly] public ComponentLookup<StackData> m_PrefabStacks;
            [ReadOnly] public ComponentLookup<Aligned> m_Aligned;
            [ReadOnly] public ComponentLookup<Attached> m_Attached;
            [ReadOnly] public ComponentLookup<Owner> m_Owners;
            [ReadOnly] public ComponentLookup<Updated> m_Updated;
            [ReadOnly] public ComponentLookup<Edge> m_Edges;
            [ReadOnly] public ComponentLookup<NodeGeometry> m_NodeGeometry;
            [ReadOnly] public ComponentLookup<StartNodeGeometry> m_StartGeometry;
            [ReadOnly] public ComponentLookup<EndNodeGeometry> m_EndGeometry;
            [ReadOnly] public ComponentLookup<Temp> m_Temps;
            [ReadOnly] public ComponentLookup<Hidden> m_Hidden;
            [ReadOnly] public BufferLookup<ConnectedEdge> m_ConnectedEdges;
            [ReadOnly] public BufferLookup<SubObject> m_SubObjects;
            public ComponentLookup<Transform> m_Transforms;
            public ComponentLookup<Stack> m_Stacks;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity pillar = entities[i];
                    Entity prefab = m_PrefabRefs[pillar].m_Prefab;
                    if (!m_Pillars.TryGetComponent(prefab, out PillarData data) || (data.m_Type != PillarType.Horizontal && data.m_Type != PillarType.Standalone)
                        || !m_ObjectGeometry.TryGetComponent(prefab, out ObjectGeometryData geometry)) continue;
                    // AlignSystem leaves one that stands on something else where it is.
                    if (m_Attached.TryGetComponent(pillar, out Attached attached) && attached.m_Parent != Entity.Null) continue;
                    Entity road = m_Owners[pillar].m_Owner;
                    Transform transform = m_Transforms[pillar];
                    if (!m_Leans.TryGet(road, transform.m_Position, out float2 lean)) continue;
                    if (data.m_Type == PillarType.Horizontal) Tilt(pillar, road, transform, geometry, lean);
                    else Lower(pillar, transform, geometry, lean);
                }
            }

            private void Tilt(Entity beam, Entity road, Transform old, ObjectGeometryData geometry, float2 lean)
            {
                ushort index = m_Aligned[beam].m_SubObjectIndex;
                bool hasColumns = HasColumns(beam, road, index);
                float shift = hasColumns ? LimitChange(road, old, geometry, lean) : 0f;
                var toTop = new float3(0f, geometry.m_Bounds.max.y, 0f);
                float3 top = old.m_Position + math.rotate(old.m_Rotation, toTop);
                top.y += shift;
                Transform tilted = old;
                tilted.m_Rotation = math.mul(old.m_Rotation, quaternion.RotateZ(LeanAlong(old.m_Rotation, lean)));
                tilted.m_Position = top - math.rotate(tilted.m_Rotation, toTop);
                MoveObject(beam, old, tilted);
                if (!hasColumns) return;

                DynamicBuffer<SubObject> objects = m_SubObjects[road];
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity column = objects[i].m_SubObject;
                    if (IsColumn(beam, road, column, index)) Raise(column, m_Transforms[column], shift + math.dot(m_Transforms[column].m_Position.xz - top.xz, lean));
                }
            }

            private void Lower(Entity pillar, Transform old, ObjectGeometryData geometry, float2 lean)
            {
                float across = math.dot(math.rotate(old.m_Rotation, new float3(1f, 0f, 0f)).xz, lean);
                float down = math.min(0f, math.min(across * geometry.m_Bounds.min.x, across * geometry.m_Bounds.max.x));
                Raise(pillar, old, down);
            }

            /// <summary>The angle an object turns by about its own length to lean with the road
            /// across it.</summary>
            private static float LeanAlong(quaternion rotation, float2 lean)
                => math.atan(math.dot(math.rotate(rotation, new float3(1f, 0f, 0f)).xz, lean));

            /// <summary>Moves an upright pillar; its foot stays where it is.</summary>
            private void Raise(Entity pillar, Transform old, float by)
            {
                if (math.abs(by) < kMoved) return;
                Transform raised = old;
                raised.m_Position.y += by;
                MoveObject(pillar, old, raised);
                if (!m_Stacks.TryGetComponent(pillar, out Stack stack)) return;
                stack.m_Range.min -= by;
                if (m_PrefabStacks.TryGetComponent(m_PrefabRefs[pillar].m_Prefab, out StackData data)) BatchDataHelpers.AlignStack(ref stack, data, start: false, end: true);
                m_Stacks[pillar] = stack;
            }

            /// <summary>What stands on a pillar goes along with it, as in AlignSystem.</summary>
            private void MoveObject(Entity entity, Transform old, Transform moved)
            {
                m_Transforms[entity] = moved;
                if (!m_SubObjects.TryGetBuffer(entity, out DynamicBuffer<SubObject> objects)) return;
                Transform inverse = ObjectUtils.InverseTransform(old);
                for (int i = 0; i < objects.Length; i++)
                {
                    Entity child = objects[i].m_SubObject;
                    if (!m_Owners.TryGetComponent(child, out Owner owner) || owner.m_Owner != entity || !m_Updated.HasComponent(child) || m_Aligned.HasComponent(child)) continue;
                    Transform before = m_Transforms[child];
                    MoveObject(child, before, ObjectUtils.LocalToWorld(moved, ObjectUtils.WorldToLocal(inverse, before)));
                }
            }

            private bool HasColumns(Entity beam, Entity road, ushort index)
            {
                if (!m_SubObjects.TryGetBuffer(road, out DynamicBuffer<SubObject> objects)) return false;
                for (int i = 0; i < objects.Length; i++)
                {
                    if (IsColumn(beam, road, objects[i].m_SubObject, index)) return true;
                }
                return false;
            }

            /// <summary>The same test as in AlignSystem.FindVerticalPillars.</summary>
            private bool IsColumn(Entity beam, Entity road, Entity entity, ushort index)
                => entity != beam && m_Aligned.TryGetComponent(entity, out Aligned aligned) && aligned.m_SubObjectIndex == index
                   && m_Owners.TryGetComponent(entity, out Owner owner) && owner.m_Owner == road
                   && m_Pillars.TryGetComponent(m_PrefabRefs[entity].m_Prefab, out PillarData data) && data.m_Type == PillarType.Vertical;

            /// <summary>At a junction: how much less, or more, a tilted beam has to go down to stay
            /// below the edges above it than the level one the game measured.</summary>
            private float LimitChange(Entity node, Transform beam, ObjectGeometryData geometry, float2 lean)
            {
                if (!m_NodeGeometry.HasComponent(node) || !m_ConnectedEdges.HasBuffer(node)) return 0f;
                float level = float.MaxValue, tilted = float.MaxValue;
                Limit(node, beam.m_Position, 0f, ref level, ref tilted);
                float3 left = math.rotate(beam.m_Rotation, new float3(geometry.m_Bounds.min.x, 0f, 0f));
                Limit(node, beam.m_Position + left, math.dot(left.xz, lean), ref level, ref tilted);
                float3 right = math.rotate(beam.m_Rotation, new float3(geometry.m_Bounds.max.x, 0f, 0f));
                Limit(node, beam.m_Position + right, math.dot(right.xz, lean), ref level, ref tilted);
                // The game's own measure counts from the height of the junction, which drops out.
                return level == float.MaxValue ? 0f : tilted - level;
            }

            private void Limit(Entity node, float3 place, float rise, ref float level, ref float tilted)
            {
                float nearest = float.MaxValue;
                float height = float.MaxValue;
                var edges = new EdgeIterator(Entity.Null, node, m_ConnectedEdges, m_Edges, m_Temps, m_Hidden);
                while (edges.GetNext(out EdgeIteratorValue end))
                {
                    EdgeNodeGeometry surface;
                    if (end.m_End && m_EndGeometry.TryGetComponent(end.m_Edge, out EndNodeGeometry endGeometry)) surface = endGeometry.m_Geometry;
                    else if (!end.m_End && m_StartGeometry.TryGetComponent(end.m_Edge, out StartNodeGeometry startGeometry)) surface = startGeometry.m_Geometry;
                    else continue;
                    Limit(surface.m_Left, place.xz, ref nearest, ref height);
                    Limit(surface.m_Right, place.xz, ref nearest, ref height);
                }
                if (height == float.MaxValue) return;
                level = math.min(level, height);
                tilted = math.min(tilted, height - rise);
            }

            private static void Limit(in Segment surface, float2 place, ref float nearest, ref float height)
            {
                if (surface.m_Length.x >= kShortCurve) Limit(surface.m_Left, place, ref nearest, ref height);
                if (surface.m_Length.y >= kShortCurve) Limit(surface.m_Right, place, ref nearest, ref height);
            }

            private static void Limit(in Bezier4x3 curve, float2 place, ref float nearest, ref float height)
            {
                float distance = MathUtils.Distance(curve.xz, place, out float t);
                if (distance >= nearest) return;
                nearest = distance;
                height = MathUtils.Position(curve.y, t);
            }
        }
    }
}
