using System;
using System.Reflection;
using Game;
using Game.Common;
using Game.Pathfind;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Guards against a crash in the game's own CarNavigationSystem (seen 2026-12-11, crash dump
    /// read back to CarNavigationSystem.cs:675-683 and 1598 of the 1.7.0f1 decompile).
    ///
    /// A car that has no current lane and has just received a route is put straight onto the
    /// route's first lane, without the "does this lane still exist" check the game makes
    /// everywhere else. Routes are worked out in the background, so that lane can have been
    /// rebuilt in the meantime; the car then reads a destroyed entity and the game dies.
    /// Any road edit can open that window. TLM opens it more often, because every change to a
    /// junction's lane rules rebuilds lanes there.
    ///
    /// Before CarNavigationSystem runs, this drops a freshly delivered route whose first
    /// element no longer exists and marks it obsolete; the vehicle's own AI then asks for a new
    /// route, exactly as it does when a road is bulldozed under its route.
    ///
    /// Mod.cs registers it before CarNavigationSystem in GameSimulation and LoadSimulation.
    ///
    /// When another mod runs its own copy of CarNavigationSystem, registered before the game's as
    /// well, the order of this guard and that copy is mod load order (UpdateSystem.Refresh sorts
    /// both by the moment they were registered). With the other mod first the copy would run
    /// before the guard and put cars on destroyed lanes. So <see cref="CoverCopy"/> puts a guard
    /// before the copy itself, which holds in either order.
    /// </summary>
    public partial class StalePathGuardSystem : GameSystemBase
    {
        private EntityQuery _query;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private BufferTypeHandle<PathElement> _pathElementType;
        private EntityStorageInfoLookup _entityInfo;
        private NativeReference<int> _dropped;
        private JobHandle _lastJob;
        private int _reported;

        /// <summary>Puts a guard right before another mod's copy of CarNavigationSystem, and
        /// switches this one off when the game's own system is off: it has nothing left to guard.
        /// The copy's type is only known at run time, hence the reflection on the game's public
        /// UpdateBefore.</summary>
        public static void CoverCopy(World world, ComponentSystemBase copy)
        {
            var updateSystem = world.GetOrCreateSystemManaged<UpdateSystem>();
            MethodInfo updateBefore = Array.Find(typeof(UpdateSystem).GetMethods(), method => method.Name == "UpdateBefore" && method.GetGenericArguments().Length == 2)
                .MakeGenericMethod(typeof(StalePathGuardBeforeCopySystem), copy.GetType());
            updateBefore.Invoke(updateSystem, new object[] { SystemUpdatePhase.GameSimulation });
            updateBefore.Invoke(updateSystem, new object[] { SystemUpdatePhase.LoadSimulation });
            if (!world.GetOrCreateSystemManaged<CarNavigationSystem>().Enabled)
                world.GetOrCreateSystemManaged<StalePathGuardSystem>().Enabled = false;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadWrite<PathOwner>(),
                    ComponentType.ReadWrite<PathElement>(),
                    ComponentType.ReadOnly<CarCurrentLane>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: false);
            _pathElementType = GetBufferTypeHandle<PathElement>(isReadOnly: false);
            _entityInfo = GetEntityStorageInfoLookup();
            _dropped = new NativeReference<int>(Allocator.Persistent);
            RequireForUpdate(_query);
        }

        protected override void OnDestroy()
        {
            _lastJob.Complete();
            _dropped.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            // Last step's job. Usually finished; when the game runs several steps in one frame this waits for it.
            _lastJob.Complete();
            if (_dropped.Value != _reported)
            {
                Mod.log.Info($"stale route guard: {_dropped.Value - _reported} vehicle route(s) started on a lane that no longer exists and were sent back for a new route ({_dropped.Value} this session)");
                _reported = _dropped.Value;
            }

            _pathOwnerType.Update(this);
            _pathElementType.Update(this);
            _entityInfo.Update(this);
            var job = new GuardJob
            {
                m_PathOwnerType = _pathOwnerType,
                m_PathElementType = _pathElementType,
                m_EntityInfo = _entityInfo,
                m_Dropped = _dropped,
            };
            _lastJob = JobChunkExtensions.Schedule(job, _query, Dependency);
            Dependency = _lastJob;
        }

        [BurstCompile]
        private struct GuardJob : IJobChunk
        {
            public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            public BufferTypeHandle<PathElement> m_PathElementType;
            [ReadOnly] public EntityStorageInfoLookup m_EntityInfo;
            public NativeReference<int> m_Dropped;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<PathOwner> owners = chunk.GetNativeArray(ref m_PathOwnerType);
                BufferAccessor<PathElement> paths = chunk.GetBufferAccessor(ref m_PathElementType);
                for (int i = 0; i < owners.Length; i++)
                {
                    PathOwner owner = owners[i];
                    if ((owner.m_State & PathFlags.Updated) == 0) continue;
                    DynamicBuffer<PathElement> path = paths[i];
                    if (path.Length <= owner.m_ElementIndex || owner.m_ElementIndex < 0) continue;
                    if (m_EntityInfo.Exists(path[owner.m_ElementIndex].m_Target)) continue;

                    path.Clear();
                    owner.m_ElementIndex = 0;
                    owner.m_State = (owner.m_State & ~PathFlags.Updated) | PathFlags.Obsolete;
                    owners[i] = owner;
                    m_Dropped.Value++;
                }
            }
        }
    }

    /// <summary>
    /// The same guard, for another mod's copy of CarNavigationSystem
    /// (<see cref="StalePathGuardSystem.CoverCopy"/>). A system of its own, because one system
    /// registered in two places waits on the main thread, at its second turn, for the job of its
    /// first (SystemState.BeforeOnUpdate).
    /// </summary>
    public partial class StalePathGuardBeforeCopySystem : StalePathGuardSystem
    {
    }
}
