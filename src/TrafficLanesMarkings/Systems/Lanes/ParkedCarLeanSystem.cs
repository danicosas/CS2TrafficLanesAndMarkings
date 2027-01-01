using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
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
    /// Junction Shape: the same for parked cars as <see cref="VehicleLeanSystem"/> does for driving
    /// ones, as in the mod Road Banking (its ParkedCarRollSystem). A parked car has no place of its
    /// own to be drawn at, only the real one, <see cref="Transform"/>, which the simulation reads
    /// and which is saved. So it leans only while the game's BatchDataSystem takes the places over
    /// for drawing; <see cref="ParkedCarLeanRestoreSystem"/> puts it back right after.
    ///
    /// The game stands a parked car level with the middle of its lane; beside it, on a road that
    /// leans, the ground is higher or lower.
    /// </summary>
    public partial class ParkedCarLeanSystem : GameSystemBase
    {
        /// <summary>A car that was moved: from where, and to where.</summary>
        internal struct Leaned
        {
            public Entity vehicle;
            public Transform upright;
            public Transform leaned;
        }

        private JunctionHeightSystem _heights;
        private PreCullingSystem _preCulling;
        private EntityQuery _query;
        private EntityTypeHandle _entityType;
        private ComponentTypeHandle<CullingInfo> _cullingInfoType;
        private ComponentTypeHandle<ParkedCar> _parkedCarType;
        private ComponentTypeHandle<Transform> _transformType;
        private ComponentLookup<ParkedCar> _parkedCars;
        private ComponentLookup<Controller> _controllers;
        private ComponentLookup<Curve> _curves;
        private RoadLeanReader _leans;

        /// <summary>As in <see cref="VehicleLeanSystem"/>.</summary>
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
                All = new[] { ComponentType.ReadOnly<ParkedCar>(), ComponentType.ReadWrite<Transform>(), ComponentType.ReadOnly<CullingInfo>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _entityType = GetEntityTypeHandle();
            _cullingInfoType = GetComponentTypeHandle<CullingInfo>(isReadOnly: true);
            _parkedCarType = GetComponentTypeHandle<ParkedCar>(isReadOnly: true);
            _transformType = GetComponentTypeHandle<Transform>(isReadOnly: false);
            _parkedCars = GetComponentLookup<ParkedCar>(isReadOnly: true);
            _controllers = GetComponentLookup<Controller>(isReadOnly: true);
            _curves = GetComponentLookup<Curve>(isReadOnly: true);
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
            _parkedCarType.Update(this);
            _transformType.Update(this);
            _parkedCars.Update(this);
            _controllers.Update(this);
            _curves.Update(this);
            _leans.Update(ref CheckedStateRef);
            var job = new LeanJob
            {
                m_EntityType = _entityType,
                m_CullingInfoType = _cullingInfoType,
                m_ParkedCarType = _parkedCarType,
                m_TransformType = _transformType,
                m_CullingData = _preCulling.GetCullingData(readOnly: true, out JobHandle cullingJob),
                m_ParkedCars = _parkedCars,
                m_Controllers = _controllers,
                m_Curves = _curves,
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
            [ReadOnly] public ComponentTypeHandle<ParkedCar> m_ParkedCarType;
            public ComponentTypeHandle<Transform> m_TransformType;
            [ReadOnly] public NativeList<PreCullingData> m_CullingData;
            [ReadOnly] public ComponentLookup<ParkedCar> m_ParkedCars;
            [ReadOnly] public ComponentLookup<Controller> m_Controllers;
            [ReadOnly] public ComponentLookup<Curve> m_Curves;
            public RoadLeanReader m_Leans;
            public NativeQueue<Leaned>.ParallelWriter m_Leaned;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<CullingInfo> cullingInfos = chunk.GetNativeArray(ref m_CullingInfoType);
                NativeArray<ParkedCar> parked = chunk.GetNativeArray(ref m_ParkedCarType);
                NativeArray<Transform> transforms = chunk.GetNativeArray(ref m_TransformType);
                for (int i = 0; i < entities.Length; i++)
                {
                    if (!IsDrawn(entities[i], cullingInfos[i].m_CullingIndex)) continue;
                    Entity lane = parked[i].m_Lane;
                    bool ownLane = lane != Entity.Null;
                    // A trailer stands where the vehicle does that pulls it.
                    if (!ownLane && m_Controllers.TryGetComponent(entities[i], out Controller controller)
                        && m_ParkedCars.TryGetComponent(controller.m_Controller, out ParkedCar puller)) lane = puller.m_Lane;
                    Transform upright = transforms[i];
                    if (!m_Leans.TryGetForLane(lane, upright.m_Position, out float2 lean)) continue;
                    Transform moved = upright;
                    moved.m_Rotation = math.mul(TiltOf(lean), upright.m_Rotation);
                    if (ownLane && m_Curves.TryGetComponent(lane, out Curve curve))
                    {
                        float3 middle = MathUtils.Position(curve.m_Bezier, parked[i].m_CurvePosition);
                        moved.m_Position.y += math.dot(upright.m_Position.xz - middle.xz, lean);
                    }
                    transforms[i] = moved;
                    m_Leaned.Enqueue(new Leaned { vehicle = entities[i], upright = upright, leaned = moved });
                }
            }

            /// <summary>Turns something level so that it lies on the leaning ground, whichever way
            /// it points.</summary>
            private static quaternion TiltOf(float2 lean)
            {
                float2 up = math.normalizesafe(lean);
                return quaternion.AxisAngle(new float3(-up.y, 0f, up.x), math.atan(math.length(lean)));
            }

            private bool IsDrawn(Entity entity, int index)
            {
                if (index <= 0 || index >= m_CullingData.Length) return false;
                const PreCullingFlags kLooked = PreCullingFlags.NearCamera | PreCullingFlags.Temp | PreCullingFlags.Relative;
                PreCullingData data = m_CullingData[index];
                return data.m_Entity == entity && (data.m_Flags & kLooked) == PreCullingFlags.NearCamera;
            }
        }
    }

    /// <summary>Right after the game has taken over where everything is drawn: puts the cars
    /// <see cref="ParkedCarLeanSystem"/> leaned back.</summary>
    public partial class ParkedCarLeanRestoreSystem : GameSystemBase
    {
        private ParkedCarLeanSystem _leanSystem;
        private ComponentLookup<Transform> _transforms;

        protected override void OnCreate()
        {
            base.OnCreate();
            _leanSystem = World.GetOrCreateSystemManaged<ParkedCarLeanSystem>();
            _transforms = GetComponentLookup<Transform>(isReadOnly: false);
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
            public NativeQueue<ParkedCarLeanSystem.Leaned> m_Leaned;
            public ComponentLookup<Transform> m_Transforms;

            public void Execute()
            {
                while (m_Leaned.TryDequeue(out ParkedCarLeanSystem.Leaned entry))
                {
                    if (m_Transforms.TryGetComponent(entry.vehicle, out Transform transform) && transform.Equals(entry.leaned)) m_Transforms[entry.vehicle] = entry.upright;
                }
            }
        }
    }
}
