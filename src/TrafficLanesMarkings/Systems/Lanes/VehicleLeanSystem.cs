using Game;
using Game.Common;
using Game.Rendering;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Junction Shape: vehicles on a road or junction that leans to a side lean with it. The game
    /// turns a vehicle the way it drives and keeps it upright across (CarMoveSystem, math.up()).
    /// As in the mod Road Banking (its VehicleRollSystem), only the place a vehicle is drawn at,
    /// <see cref="InterpolatedTransform"/>, is changed, once the game has worked it out for the
    /// frame, so what sits in or on the vehicle and its lights follow; the driving itself knows
    /// nothing of it. <see cref="VehicleLeanRestoreSystem"/> takes the lean back before the game's
    /// next turn, which works out from the last frame how the body sways.
    ///
    /// Cars, lorries, buses, bicycles and their trailers near the camera, as there; trams and
    /// trains stay upright, like the rails under them. Idle in a city without Junction Shape
    /// values.
    /// </summary>
    public partial class VehicleLeanSystem : GameSystemBase
    {
        /// <summary>A vehicle that was turned in the last frame: from what, and to what.</summary>
        internal struct Leaned
        {
            public Entity vehicle;
            public quaternion upright;
            public quaternion leaned;
        }

        private JunctionHeightSystem _heights;
        private PreCullingSystem _preCulling;
        private EntityQuery _query;
        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<CullingInfo> _cullingInfoType;
        private ComponentTypeHandle<CarCurrentLane> _currentLaneType;
        private ComponentTypeHandle<CarTrailerLane> _trailerLaneType;
        private ComponentTypeHandle<InterpolatedTransform> _transformType;
        private RoadLeanReader _leans;

        /// <summary>The vehicles turned, for <see cref="VehicleLeanRestoreSystem"/>, which empties
        /// it; the job that is to be waited for before touching it, and whether one filled it since
        /// it was emptied.</summary>
        internal NativeQueue<Leaned> leaned;
        internal JobHandle lastJob;
        internal bool pending;

        protected override void OnCreate()
        {
            base.OnCreate();
            leaned = new NativeQueue<Leaned>(Allocator.Persistent);
            _heights = World.GetOrCreateSystemManaged<JunctionHeightSystem>();
            _preCulling = World.GetOrCreateSystemManaged<PreCullingSystem>();
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<InterpolatedTransform>(), ComponentType.ReadOnly<CullingInfo>() },
                Any = new[] { ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<CarTrailerLane>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _cullingInfoType = GetComponentTypeHandle<CullingInfo>(isReadOnly: true);
            _currentLaneType = GetComponentTypeHandle<CarCurrentLane>(isReadOnly: true);
            _trailerLaneType = GetComponentTypeHandle<CarTrailerLane>(isReadOnly: true);
            _transformType = GetComponentTypeHandle<InterpolatedTransform>(isReadOnly: false);
            _leans = new RoadLeanReader(ref CheckedStateRef);
        }

        protected override void OnDestroy()
        {
            lastJob.Complete();
            leaned.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!_heights.HasValues || _query.IsEmptyIgnoreFilter) return;
            _entityType.Update(this);
            _cullingInfoType.Update(this);
            _currentLaneType.Update(this);
            _trailerLaneType.Update(this);
            _transformType.Update(this);
            _leans.Update(ref CheckedStateRef);
            var job = new LeanJob
            {
                m_EntityType = _entityType,
                m_CullingInfoType = _cullingInfoType,
                m_CurrentLaneType = _currentLaneType,
                m_TrailerLaneType = _trailerLaneType,
                m_TransformType = _transformType,
                m_CullingData = _preCulling.GetCullingData(readOnly: true, out JobHandle cullingJob),
                m_Leans = _leans,
                m_Leaned = leaned.AsParallelWriter(),
            };
            Dependency = JobChunkExtensions.ScheduleParallel(job, _query, JobHandle.CombineDependencies(Dependency, cullingJob, lastJob));
            _preCulling.AddCullingDataReader(Dependency);
            lastJob = Dependency;
            pending = true;
        }

        [BurstCompile]
        private struct LeanJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<CullingInfo> m_CullingInfoType;
            [ReadOnly] public ComponentTypeHandle<CarCurrentLane> m_CurrentLaneType;
            [ReadOnly] public ComponentTypeHandle<CarTrailerLane> m_TrailerLaneType;
            public ComponentTypeHandle<InterpolatedTransform> m_TransformType;
            [ReadOnly] public NativeList<PreCullingData> m_CullingData;
            public RoadLeanReader m_Leans;
            public NativeQueue<Leaned>.ParallelWriter m_Leaned;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<CullingInfo> cullingInfos = chunk.GetNativeArray(ref m_CullingInfoType);
                NativeArray<InterpolatedTransform> transforms = chunk.GetNativeArray(ref m_TransformType);
                bool driving = chunk.Has(ref m_CurrentLaneType);
                NativeArray<CarCurrentLane> lanes = driving ? chunk.GetNativeArray(ref m_CurrentLaneType) : default;
                NativeArray<CarTrailerLane> trailerLanes = driving ? default : chunk.GetNativeArray(ref m_TrailerLaneType);
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!IsDrawn(entities[i], cullingInfos[i].m_CullingIndex)) continue;
                    InterpolatedTransform transform = transforms[i];
                    if (!m_Leans.TryGetForLane(driving ? lanes[i].m_Lane : trailerLanes[i].m_Lane, transform.m_Position, out float2 lean)) continue;
                    quaternion upright = transform.m_Rotation;
                    float3 right = math.rotate(upright, new float3(1f, 0f, 0f));
                    transform.m_Rotation = math.mul(upright, quaternion.RotateZ(math.atan(math.dot(right.xz, lean))));
                    transforms[i] = transform;
                    m_Leaned.Enqueue(new Leaned { vehicle = entities[i], upright = upright, leaned = transform.m_Rotation });
                }
            }

            /// <summary>Whether the game just worked out where to draw the vehicle
            /// (ObjectInterpolateSystem); one that is carried by another follows that one.</summary>
            private bool IsDrawn(Entity entity, int index)
            {
                if (index <= 0 || index >= m_CullingData.Length) return false;
                const PreCullingFlags kLooked = PreCullingFlags.InterpolatedTransform | PreCullingFlags.NearCamera | PreCullingFlags.Temp | PreCullingFlags.Relative;
                PreCullingData data = m_CullingData[index];
                return data.m_Entity == entity && (data.m_Flags & kLooked) == (PreCullingFlags.InterpolatedTransform | PreCullingFlags.NearCamera);
            }
        }
    }

    /// <summary>Right before the game works out where its vehicles are drawn in the next frame:
    /// sets those <see cref="VehicleLeanSystem"/> leaned upright again. One the game has moved
    /// since is left alone.</summary>
    public partial class VehicleLeanRestoreSystem : GameSystemBase
    {
        private VehicleLeanSystem _leanSystem;
        private ComponentLookup<InterpolatedTransform> _transforms;

        protected override void OnCreate()
        {
            base.OnCreate();
            _leanSystem = World.GetOrCreateSystemManaged<VehicleLeanSystem>();
            _transforms = GetComponentLookup<InterpolatedTransform>(isReadOnly: false);
        }

        protected override void OnUpdate()
        {
            if (!_leanSystem.pending) return;
            _leanSystem.pending = false;
            _transforms.Update(this);
            var job = new RestoreJob { m_Leaned = _leanSystem.leaned, m_Transforms = _transforms };
            Dependency = IJobExtensions.Schedule(job, JobHandle.CombineDependencies(Dependency, _leanSystem.lastJob));
            _leanSystem.lastJob = Dependency;
        }

        [BurstCompile]
        private struct RestoreJob : IJob
        {
            public NativeQueue<VehicleLeanSystem.Leaned> m_Leaned;
            public ComponentLookup<InterpolatedTransform> m_Transforms;

            public void Execute()
            {
                while (m_Leaned.TryDequeue(out VehicleLeanSystem.Leaned entry))
                {
                    if (!m_Transforms.TryGetComponent(entry.vehicle, out InterpolatedTransform transform) || !transform.m_Rotation.Equals(entry.leaned)) continue;
                    transform.m_Rotation = entry.upright;
                    m_Transforms[entry.vehicle] = transform;
                }
            }
        }
    }
}
