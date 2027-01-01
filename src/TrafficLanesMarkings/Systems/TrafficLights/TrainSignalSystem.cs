using System.Collections.Generic;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using SubObject = Game.Objects.SubObject;
using TrackLane = Game.Net.TrackLane;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>A train signal as the Train Signals tool shows it.</summary>
    public struct TrainSignalView
    {
        public TrainSignalSite site;
        /// <summary>It shows stop.</summary>
        public bool stop;
        /// <summary>The player holds the trains there.</summary>
        public bool held;
    }

    /// <summary>
    /// Puts up the signals at train and metro junctions and before stations: one for each track
    /// that leads there. They come by themselves, with the tracks (<see cref="TrainSignalPlanJob"/>),
    /// and are worked out anew once the tracks have been left alone for a moment. While the player
    /// holds trains anywhere that is done at once as well, after a load too: the reservation that
    /// holds a train lapses within thirty-two frames of the simulation, and new tracks have none.
    ///
    /// The game has no model of a rail signal; its only lamps for traffic are its road lights and
    /// the barriers of level crossings and drawbridges. A post is therefore the game's own small
    /// traffic light, one head on a short pole, in the look of the city's theme
    /// (<see cref="SignalHeadPrefabs"/>). It shows red or green
    /// (<see cref="TrainSignalStateSystem"/>). It belongs to the track it stands beside like every
    /// object the game puts there itself, so it is drawn in tunnels as that is, and goes with it;
    /// not to the junction, whose lights the game's cycle and TLM's programs run. The game takes
    /// it away when it rebuilds the track; it is put back with the next look at the tracks.
    ///
    /// Nothing of this is saved (<see cref="TrainSignalSaveSystem"/>) but which tracks the player
    /// holds (<see cref="TrainSignalHold"/>). A hold whose track is gone, has changed or has no
    /// signal any more is dropped here, and the player is told. JunctionCarryOver hands it over when
    /// the track is split or joined.
    ///
    /// Modification4B, after the game has placed its own objects there and listed the lanes of the
    /// roads and their overlaps, after a load as well (LaneReferencesSystem, LaneOverlapSystem;
    /// SystemOrder.cs:178-186), and before the systems of Modification5 that list and draw new
    /// objects. The simulation comes later in the frame (LateUpdate, SystemOrder.cs:74). Main
    /// thread, with the search in a job; idle while no train or metro track changes.
    /// </summary>
    public partial class TrainSignalSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Frames without a change before the tracks are looked at, as in Railway Signals.
        private const int kSettleFrames = 20;
        private const float kInPlace = 0.05f;
        private const float kSameTurn = 0.9999f;

        private CityConfigurationSystem _city;
        private SignalHeadPrefabs _prefabs;
        private EntityQuery _trackQuery;
        private EntityQuery _changedTrackQuery;
        private EntityQuery _postQuery;
        private EntityQuery _holdQuery;
        private RailNetwork _network;
        private TrainSignalPlan _plan;
        // The job that reads the plan and writes what the signals show.
        private JobHandle _job;

        // From the start of a load to its end the old city's entities are still around.
        private bool _loading;
        private bool _on;
        private bool _changed;
        private int _settle;
        private int _posts;
        private int _seenHolds;
        private bool _noModelLogged;

        /// <summary>True in a city without train signals.</summary>
        public bool IsEmpty => _plan.m_Sites.Length == 0;

        /// <summary>For TrainSignalStateSystem's job; see <see cref="SetJob"/>.</summary>
        public TrainSignalPlan Plan => _plan;

        /// <summary>The job that uses the plan from now on.</summary>
        public void SetJob(JobHandle job) => _job = job;

        public void CompleteJob()
        {
            _job.Complete();
            _job = default;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _prefabs = new SignalHeadPrefabs(World);
            _plan = TrainSignalPlan.Create();
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _trackQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<TrackLane>(), ComponentType.ReadOnly<Lane>(), ComponentType.ReadOnly<Curve>(),
                    ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Owner>(),
                },
                None = notTempDeleted,
            });
            _changedTrackQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrackLane>(), ComponentType.ReadOnly<PrefabRef>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _postQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrainSignalPost>() },
                None = notTempDeleted,
            });
            _holdQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<TrainSignalHold>() },
                None = notTempDeleted,
            });
            _network = new RailNetwork
            {
                m_LaneData = GetComponentLookup<Lane>(isReadOnly: true),
                m_TrackLaneData = GetComponentLookup<TrackLane>(isReadOnly: true),
                m_EdgeLaneData = GetComponentLookup<EdgeLane>(isReadOnly: true),
                m_CurveData = GetComponentLookup<Curve>(isReadOnly: true),
                m_OwnerData = GetComponentLookup<Owner>(isReadOnly: true),
                m_EdgeData = GetComponentLookup<Edge>(isReadOnly: true),
                m_PrefabRefData = GetComponentLookup<PrefabRef>(isReadOnly: true),
                m_PrefabTrackData = GetComponentLookup<TrackLaneData>(isReadOnly: true),
                m_ConnectedEdges = GetBufferLookup<ConnectedEdge>(isReadOnly: true),
                m_SubLanes = GetBufferLookup<Game.Net.SubLane>(isReadOnly: true),
                m_LaneOverlaps = GetBufferLookup<LaneOverlap>(isReadOnly: true),
            };
        }

        protected override void OnDestroy()
        {
            CompleteJob();
            _plan.Dispose();
            base.OnDestroy();
        }

        // The city's entities go with it, the posts among them.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            _loading = true;
            Forget();
        }

        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _loading = false;
            Forget();
            _prefabs.Forget();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            _loading = false;
        }

        private void Forget()
        {
            CompleteJob();
            _plan.Clear();
            _posts = 0;
            _on = false;
            _changed = false;
        }

        protected override void OnUpdate()
        {
            if (_loading || GameManager.instance.isGameLoading) return;
            bool on = GameManager.instance.gameMode.IsGame() && CitySettingsSystem.HasCity && CitySettingsSystem.IsOn(Feature.TrainSignals);
            if (!on)
            {
                if (!_on) return;
                TakeDown();
                Forget();
                return;
            }
            if (!_on || HaveTracksChanged() || (!_changed && _postQuery.CalculateEntityCountWithoutFiltering() != _posts))
            {
                _on = true;
                _changed = true;
                _settle = kSettleFrames;
                // A held train must not get away meanwhile.
                if (!_holdQuery.IsEmptyIgnoreFilter) Rebuild(settled: false);
                return;
            }
            if (_changed && --_settle <= 0)
            {
                _changed = false;
                Rebuild(settled: true);
            }
            else if (_seenHolds != TrainSignalUtils.Version)
            {
                ReadHolds();
            }
        }

        private bool HaveTracksChanged()
        {
            if (_changedTrackQuery.IsEmptyIgnoreFilter) return false;
            using var prefabs = _changedTrackQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp);
            for (int i = 0; i < prefabs.Length; i++)
            {
                Entity prefab = prefabs[i].m_Prefab;
                if (EntityManager.HasComponent<TrackLaneData>(prefab) && TrainCrossing.IsTrain(EntityManager.GetComponentData<TrackLaneData>(prefab).m_TrackTypes)) return true;
            }
            return false;
        }

        /// <summary>Works everything out from the tracks. Holds are only dropped when the tracks have
        /// <paramref name="settled"/>: a change can take the game several frames.</summary>
        private void Rebuild(bool settled)
        {
            CompleteJob();
            // The posts that stand, by the track they stand for.
            var standing = new Dictionary<DirectedTrack, Entity>();
            for (int i = 0; i < _plan.m_Sites.Length; i++)
                if (_plan.m_Posts[i] != Entity.Null) standing[_plan.m_Sites[i].approach] = _plan.m_Posts[i];

            CompleteDependency();
            _network.Update(this);
            using (var tracks = _trackQuery.ToEntityArray(Allocator.TempJob))
            {
                IJobExtensions.Run(new TrainSignalPlanJob
                {
                    m_Tracks = tracks,
                    m_Network = _network,
                    m_LeftHandTraffic = _city.leftHandTraffic,
                    m_Plan = _plan,
                });
            }
            int kept = PutUp(standing);
            if (settled) DropLostHolds();
            log.Debug($"train signals: {_plan.m_Sites.Length} places, {_posts} posts, {kept} of them left standing");
            ReadHolds();
        }

        /// <summary>Gives every signal its post: the one that stands there already, or a new one.
        /// The rest of <paramref name="standing"/> goes. Returns how many stayed.</summary>
        private int PutUp(Dictionary<DirectedTrack, Entity> standing)
        {
            _posts = 0;
            int kept = 0;
            Entity prefab = IsEmpty ? Entity.Null : _prefabs.Choose(Entity.Null, 0f, 0f);
            if (!IsEmpty && prefab == Entity.Null && !_noModelLogged)
            {
                _noModelLogged = true;
                log.Info("train signals: no traffic light found to put up as a signal, the signals have no posts. Logged once per session");
            }
            for (int i = 0; i < _plan.m_Sites.Length; i++)
            {
                TrainSignalSite site = _plan.m_Sites[i];
                Entity post = Entity.Null;
                if (standing.TryGetValue(site.approach, out Entity there) && IsInPlace(there, site, prefab))
                {
                    post = there;
                    standing.Remove(site.approach);
                    kept++;
                }
                // SecondaryObjectReferencesSystem needs the list, and the composition says how high
                // the track lies.
                else if (prefab != Entity.Null && EntityManager.HasBuffer<SubObject>(site.edge) && EntityManager.HasComponent<Composition>(site.edge))
                {
                    Entity composition = EntityManager.GetComponentData<Composition>(site.edge).m_Edge;
                    post = RoadObjects.Make(EntityManager, site.edge, prefab, new Transform(site.position, site.rotation),
                        RoadObjects.ElevationOf(EntityManager, site.edge, composition, 0f));
                    EntityManager.AddComponent<TrainSignalPost>(post);
                }
                if (post != Entity.Null) _posts++;
                _plan.m_Posts.Add(post);
                _plan.m_Held.Add(false);
                _plan.m_Stop.Add(true);
            }
            foreach (Entity post in standing.Values) Remove(post);
            return kept;
        }

        private bool IsInPlace(Entity post, in TrainSignalSite site, Entity prefab)
        {
            if (!EntityManager.Exists(post) || EntityManager.HasComponent<Deleted>(post)) return false;
            if (EntityManager.GetComponentData<PrefabRef>(post).m_Prefab != prefab || EntityManager.GetComponentData<Owner>(post).m_Owner != site.edge) return false;
            Transform transform = EntityManager.GetComponentData<Transform>(post);
            return math.distancesq(transform.m_Position, site.position) < kInPlace * kInPlace
                   && math.abs(math.dot(transform.m_Rotation.value, site.rotation.value)) > kSameTurn;
        }

        private void Remove(Entity post)
        {
            if (EntityManager.Exists(post) && !EntityManager.HasComponent<Deleted>(post)) RoadObjects.Remove(EntityManager, post);
        }

        private void TakeDown()
        {
            using var posts = _postQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < posts.Length; i++) Remove(posts[i]);
        }

        /// <summary>Takes over which signals the player holds, and has the signals show it at once,
        /// also while the game is paused.</summary>
        private void ReadHolds()
        {
            _seenHolds = TrainSignalUtils.Version;
            CompleteJob();
            for (int i = 0; i < _plan.m_Sites.Length; i++)
            {
                TrainSignalSite site = _plan.m_Sites[i];
                _plan.m_Held[i] = TrainSignalUtils.IsHeld(EntityManager, site.node, site.edge, site.lane);
            }
            World.GetOrCreateSystemManaged<TrainSignalStateSystem>().Update();
        }

        /// <summary>Drops the holds of tracks that are gone, have changed or have no signal any
        /// more.</summary>
        private void DropLostHolds()
        {
            if (_holdQuery.IsEmptyIgnoreFilter) return;
            var tracks = new HashSet<(Entity node, Entity edge, byte lane)>();
            for (int i = 0; i < _plan.m_Sites.Length; i++) tracks.Add((_plan.m_Sites[i].node, _plan.m_Sites[i].edge, _plan.m_Sites[i].lane));
            using var nodes = _holdQuery.ToEntityArray(Allocator.Temp);
            for (int n = 0; n < nodes.Length; n++)
            {
                var holds = EntityManager.GetBuffer<TrainSignalHold>(nodes[n]);
                for (int i = holds.Length - 1; i >= 0; i--)
                {
                    TrainSignalHold hold = holds[i];
                    if (tracks.Contains((nodes[n], hold.edge, hold.lane)) && LaneConnectorUtils.Signature(EntityManager, hold.edge, ConnectorKinds.Track) == hold.signature) continue;
                    holds.RemoveAt(i);
                    DroppedSettings.Add(DroppedKind.TrainSignal);
                    log.Info($"train signals: node {nodes[n].Index}: a held signal was dropped, its track was removed or changed");
                }
                if (holds.Length == 0) EntityManager.RemoveComponent<TrainSignalHold>(nodes[n]);
            }
        }

        // ----- for the tool ---------------------------------------------------------------

        public bool HasSignals(Entity node)
        {
            if (node == Entity.Null) return false;
            for (int i = 0; i < _plan.m_Sites.Length; i++)
                if (_plan.m_Sites[i].node == node) return true;
            return false;
        }

        /// <summary>Whether a track that leads to the junction can be held there. Also true as long as
        /// that is not known: without the feature, and until the signals are worked out after a
        /// change to the tracks.</summary>
        public bool CanHold(Entity node, Entity edge, byte lane)
        {
            if (!_on || _changed) return true;
            for (int i = 0; i < _plan.m_Sites.Length; i++)
            {
                TrainSignalSite site = _plan.m_Sites[i];
                if (site.node == node && site.edge == edge && site.lane == lane) return true;
            }
            return false;
        }

        /// <summary>Lists the signals of one junction.</summary>
        public void Collect(Entity node, List<TrainSignalView> into)
        {
            into.Clear();
            CompleteJob();
            for (int i = 0; i < _plan.m_Sites.Length; i++)
                if (_plan.m_Sites[i].node == node) into.Add(View(i));
        }

        /// <summary>Lists the held signals within <paramref name="distance"/> metres.</summary>
        public void CollectHeld(float3 position, float distance, List<TrainSignalView> into)
        {
            into.Clear();
            CompleteJob();
            for (int i = 0; i < _plan.m_Sites.Length; i++)
                if (_plan.m_Held[i] && math.distancesq(_plan.m_Sites[i].position, position) < distance * distance) into.Add(View(i));
        }

        private TrainSignalView View(int index)
            => new TrainSignalView { site = _plan.m_Sites[index], stop = _plan.m_Stop[index], held = _plan.m_Held[index] };
    }
}
