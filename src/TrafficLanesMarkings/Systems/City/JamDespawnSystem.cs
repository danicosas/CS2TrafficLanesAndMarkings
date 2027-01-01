using Game;
using Game.Common;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using TrafficLanesMarkings.Utilities;
using Ambulance = Game.Vehicles.Ambulance;
using FireEngine = Game.Vehicles.FireEngine;
using PoliceCar = Game.Vehicles.PoliceCar;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Toggle despawn, and which kinds of traffic may despawn when jammed (PolicyId.Despawn
    /// and ProtectedTypes). No game system is switched off or replaced.
    ///
    /// The game removes jammed traffic in two steps. StuckMovingObjectSystem puts
    /// PathFlags.Stuck on whatever waits in a loop of vehicles, or behind a hundred of them;
    /// the vehicle's or resident's own AI reads the mark on its next turn and ends the trip
    /// (VehicleUtils.PathfindFailed, VehicleUtils.cs:129). This takes the mark off again in
    /// between, for the kinds that are protected. The rest of what the game's system does,
    /// asking cars to make room at crossings (StuckMovingObjectSystem.cs:86-98), stays.
    ///
    /// Registered with UpdateAfter&lt;this, StuckMovingObjectSystem&gt; and with the same
    /// update interval, so it runs in the same frames right after it (UpdateSystem.cs, as
    /// TrafficLightProgramSystem), and looks only at the objects the game's system just looked
    /// at. Every AI system comes earlier in the phase (SystemOrder.cs:326-364, the mark at
    /// 541) and first reads in the next frame. The job writes PathOwner, so it is ordered
    /// after the game's job.
    ///
    /// ResidentAISystem sets the same mark on someone who has to leave a vehicle without a
    /// route (ResidentAISystem.cs:1750). That is no jam, and is left alone: only an object
    /// whose blocker is one the game's system would act on is touched.
    ///
    /// Left alone as well is the mark on a train held up by a parked train, and on a fire,
    /// police or medical helicopter held up by a parked vehicle. There the game removes the
    /// parked one, takes the mark off itself and keeps the one that waits
    /// (TransportTrainAISystem.cs:342-361, FireAircraftAISystem.cs:335-354,
    /// PoliceAircraftAISystem.cs:378-397, MedicalAircraftAISystem.cs:183-202); without the
    /// mark it would wait for good.
    /// </summary>
    public partial class JamDespawnSystem : GameSystemBase
    {
        /// <summary>StuckMovingObjectSystem.GetUpdateInterval.</summary>
        public const int kFramesPerUpdate = 4;
        /// <summary>A blocker at least this fast does not count as standing
        /// (StuckMovingObjectSystem.cs:99).</summary>
        public const byte kStandingSpeed = 6;

        private SimulationSystem _simulationSystem;
        private EntityQuery _query;
        private ComponentTypeHandle<PathOwner> _pathOwnerType;
        private ComponentTypeHandle<Blocker> _blockerType;
        private ComponentTypeHandle<PrefabRef> _prefabRefType;
        private ComponentLookup<TrainData> _trainData;
        private ComponentLookup<ParkedTrain> _parkedTrains;
        private ComponentLookup<ParkedCar> _parkedCars;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => kFramesPerUpdate;

        /// <summary>The group of objects StuckMovingObjectSystem looks at in this frame
        /// (StuckMovingObjectSystem.OnUpdate).</summary>
        public static UpdateFrame GroupOf(uint frameIndex) => new UpdateFrame((frameIndex >> 2) % 16);

        /// <summary>The kinds the game may not remove from a jam in this city.</summary>
        private static TrafficTypes Protected
            => CitySettingsSystem.IsSet(PolicyId.Despawn) ? (TrafficTypes)CitySettingsSystem.Get(PolicyId.ProtectedTypes) : TrafficTypes.OnTheWay;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            // Created here, not in OnUpdate: the system's job dependencies are worked out from
            // the types it has asked for before the update starts.
            _query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadWrite<PathOwner>(), ComponentType.ReadOnly<Blocker>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<UpdateFrame>(),
                },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
            _pathOwnerType = GetComponentTypeHandle<PathOwner>(isReadOnly: false);
            _blockerType = GetComponentTypeHandle<Blocker>(isReadOnly: true);
            _prefabRefType = GetComponentTypeHandle<PrefabRef>(isReadOnly: true);
            _trainData = GetComponentLookup<TrainData>(isReadOnly: true);
            _parkedTrains = GetComponentLookup<ParkedTrain>(isReadOnly: true);
            _parkedCars = GetComponentLookup<ParkedCar>(isReadOnly: true);
        }

        protected override void OnUpdate()
        {
            TrafficTypes kept = Protected;
            if (kept == TrafficTypes.None) return;

            _pathOwnerType.Update(this);
            _blockerType.Update(this);
            _prefabRefType.Update(this);
            _trainData.Update(this);
            _parkedTrains.Update(this);
            _parkedCars.Update(this);
            _query.ResetFilter();
            _query.SetSharedComponentFilter(GroupOf(_simulationSystem.frameIndex));
            var job = new ClearStuckJob
            {
                m_PathOwnerType = _pathOwnerType,
                m_BlockerType = _blockerType,
                m_PrefabRefType = _prefabRefType,
                m_TrainData = _trainData,
                m_ParkedTrains = _parkedTrains,
                m_ParkedCars = _parkedCars,
                m_Protected = kept,
            };
            Dependency = JobChunkExtensions.ScheduleParallel(job, _query, Dependency);
        }

        [BurstCompile]
        private struct ClearStuckJob : IJobChunk
        {
            public ComponentTypeHandle<PathOwner> m_PathOwnerType;
            [ReadOnly] public ComponentTypeHandle<Blocker> m_BlockerType;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> m_PrefabRefType;
            [ReadOnly] public ComponentLookup<TrainData> m_TrainData;
            [ReadOnly] public ComponentLookup<ParkedTrain> m_ParkedTrains;
            [ReadOnly] public ComponentLookup<ParkedCar> m_ParkedCars;
            public TrafficTypes m_Protected;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                TrafficTypes type = TrafficTypeUtils.OnTheWay(chunk);
                bool rail = type == TrafficTypes.Trains;
                if (!rail && (m_Protected & type) == 0) return;
                bool rescueAircraft = chunk.Has<Aircraft>() && (chunk.Has<FireEngine>() || chunk.Has<PoliceCar>() || chunk.Has<Ambulance>());

                NativeArray<PathOwner> owners = chunk.GetNativeArray(ref m_PathOwnerType);
                NativeArray<Blocker> blockers = chunk.GetNativeArray(ref m_BlockerType);
                NativeArray<PrefabRef> prefabRefs = chunk.GetNativeArray(ref m_PrefabRefType);
                for (int i = 0; i < owners.Length; i++)
                {
                    PathOwner owner = owners[i];
                    if ((owner.m_State & PathFlags.Stuck) == 0) continue;
                    Blocker blocker = blockers[i];
                    if (blocker.m_Blocker == Entity.Null || blocker.m_Type == BlockerType.Temporary || blocker.m_MaxSpeed >= kStandingSpeed) continue;
                    // The game removes the parked one, not this one.
                    if (rail && m_ParkedTrains.HasComponent(blocker.m_Blocker)) continue;
                    if (rescueAircraft && m_ParkedCars.HasComponent(blocker.m_Blocker)) continue;
                    if (rail && m_TrainData.TryGetComponent(prefabRefs[i].m_Prefab, out TrainData train) && (m_Protected & TrafficTypeUtils.Rail(train)) == 0) continue;
                    owner.m_State &= ~PathFlags.Stuck;
                    owners[i] = owner;
                }
            }
        }
    }
}
