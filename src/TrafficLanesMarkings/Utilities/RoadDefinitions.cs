using Colossal.Entities;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Utilities
{
    /// <summary>
    /// The definition entities a tool that changes roads writes (NetworkToolSystemBase): a road
    /// that goes, one that is made again on another course, a new one. The game makes its preview
    /// from them and, on the click, the roads. Shared by Edit Network and the Roundabout builder.
    /// Main thread.
    /// </summary>
    public static class RoadDefinitions
    {
        public static bool HasOwner(EntityManager em, Entity entity)
            => em.TryGetComponent(entity, out Owner owner) && owner.m_Owner != Entity.Null;

        /// <summary>False for tunnels, for the pieces of a bridge made of fixed pieces, and for
        /// a road whose type is no longer there (a removed asset): the game would not split the
        /// last two but leave a loose node (CourseSplitSystem.CheckHeightRange, CanConnect).</summary>
        public static bool CanSplit(EntityManager em, Entity edge, Entity prefab)
        {
            if (em.HasComponent<Fixed>(edge)) return false;
            if (!em.IsComponentEnabled<PrefabData>(prefab)) return false;
            return !em.TryGetComponent(edge, out Composition composition)
                   || !em.TryGetComponent(composition.m_Edge, out NetCompositionData data)
                   || (data.m_Flags.m_General & CompositionFlags.General.Tunnel) == 0;
        }

        /// <summary>Whether the road can be deleted and made again on another course. Also false
        /// for a road with other networks built into it: they would have to be made again as
        /// well.</summary>
        public static bool CanMakeAgain(EntityManager em, Entity edge, Entity prefab)
            => CanSplit(em, edge, prefab)
               && !(em.TryGetBuffer(edge, true, out DynamicBuffer<Game.Net.SubNet> subNets) && subNets.Length > 0);

        public static NetCourse Course(Bezier4x3 curve, Entity start, Entity end)
            => new NetCourse
            {
                m_Curve = curve,
                m_Length = MathUtils.Length(curve),
                m_FixedIndex = -1,
                m_StartPosition = new CoursePos
                {
                    m_Entity = start,
                    m_Position = curve.a,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.StartTangent(curve)),
                    m_ParentMesh = -1,
                },
                m_EndPosition = new CoursePos
                {
                    m_Entity = end,
                    m_Position = curve.d,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.EndTangent(curve)),
                    m_CourseDelta = 1f,
                    m_ParentMesh = -1,
                },
            };

        /// <summary>Deletes the road. Once for a road at most: the game counts the roads that go by
        /// their definitions (CourseSplitSystem.CheckCoursesJob).</summary>
        public static void WriteDelete(EntityManager em, EntityCommandBuffer commandBuffer, Entity edge)
        {
            var ends = em.GetComponentData<Edge>(edge);
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Original = edge,
                m_Flags = CreationFlags.Delete | CreationFlags.Hidden,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            commandBuffer.AddComponent(definition, Course(em.GetComponentData<Curve>(edge).m_Bezier, ends.m_Start, ends.m_End));
        }

        /// <summary>Starts the definition of a road like <paramref name="edge"/>, with its type,
        /// colour and trees, and the owner and upgrades given; the course is up to the
        /// caller. <paramref name="isBought"/>: the road is an upgrade bought for a building and
        /// stays one.</summary>
        public static Entity WriteSameRoad(EntityManager em, EntityCommandBuffer commandBuffer, Entity edge, Entity owner, CompositionFlags upgrades, bool isBought = false)
        {
            // Without CreationFlags.SubElevation, which marks the road as one to pay for
            // (TempFlags.Essential, CostSystem): it is there already. Only with it, though, does
            // the game leave a new road an upgrade (GenerateEdgesSystem.GenerateEdge).
            em.TryGetComponent(edge, out PseudoRandomSeed seed);
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = em.GetComponentData<PrefabRef>(edge).m_Prefab,
                m_Owner = owner,
                m_RandomSeed = seed.m_Seed,
                m_Flags = isBought ? CreationFlags.SubElevation : 0,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            if (upgrades != default(CompositionFlags) || em.HasComponent<Upgraded>(edge))
                commandBuffer.AddComponent(definition, new Upgraded { m_Flags = upgrades });
            if (em.TryGetComponent(edge, out NetCustomColorVariation color))
                commandBuffer.AddComponent(definition, new ColorVariationDefinition { m_ColorSet = color.m_ColorSet });
            if (em.TryGetBuffer(edge, true, out DynamicBuffer<SubReplacement> parts))
            {
                var target = commandBuffer.AddBuffer<SubReplacement>(definition);
                for (int i = 0; i < parts.Length; i++) target.Add(parts[i]);
            }
            return definition;
        }

        public static CompositionFlags UpgradesOf(EntityManager em, Entity edge)
            => em.TryGetComponent(edge, out Upgraded upgraded) ? upgraded.m_Flags : default;

        /// <summary>A new road of that type, which the city pays for.</summary>
        public static void WriteNewRoad(EntityCommandBuffer commandBuffer, Entity prefab, int seed, NetCourse course)
        {
            Entity definition = commandBuffer.CreateEntity();
            commandBuffer.AddComponent(definition, new CreationDefinition
            {
                m_Prefab = prefab,
                m_RandomSeed = seed,
                m_Flags = CreationFlags.SubElevation,
            });
            commandBuffer.AddComponent(definition, default(Updated));
            commandBuffer.AddComponent(definition, course);
        }

        /// <summary>Where the zoning grid starts on a road that is made again with one end somewhere
        /// else: as before at the end that stays, which is that of <paramref name="kept"/>, and at
        /// the other as the length asks for (GenerateEdgesSystem.SplitEdge). After the flags of the
        /// course are set.</summary>
        public static void AlignGrid(EntityManager em, JoinedPart kept, bool movedAtStart, NetGeometryData geometry, ref NetCourse course)
        {
            ref CoursePos moved = ref (movedAtStart ? ref course.m_StartPosition : ref course.m_EndPosition);
            ref CoursePos other = ref (movedAtStart ? ref course.m_EndPosition : ref course.m_StartPosition);
            bool otherAligned = kept.IsHalfAligned(em, atStart: !movedAtStart);
            if (otherAligned) other.m_Flags |= CoursePosFlags.HalfAlign;
            bool oddCells = ((int)math.round(course.m_Length / 4f) & 1) != 0;
            if ((geometry.m_Flags & Game.Net.GeometryFlags.SnapCellSize) != 0 && oddCells != otherAligned) moved.m_Flags |= CoursePosFlags.HalfAlign;
        }
    }
}
