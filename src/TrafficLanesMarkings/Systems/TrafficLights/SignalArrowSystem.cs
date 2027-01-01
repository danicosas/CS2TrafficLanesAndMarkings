using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using GameTrafficLights = Game.Net.TrafficLights;
using SubObject = Game.Objects.SubObject;
using TrafficLight = Game.Objects.TrafficLight;
using Transform = Game.Objects.Transform;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Works out which arrow each traffic light at a junction shows (<see cref="SignalArrow"/>), from
    /// the lanes whose signal it gives and where these lead, so from the player's lane connectors and
    /// lane arrows too. <see cref="SignalArrowRenderSystem"/> draws it.
    ///
    ///   - A light that shows a part of its road (<see cref="SignalHead"/>): the one turn it is for,
    ///     or the lanes of its ways. One whose ways have different lights stays round.
    ///   - Any other light, whoever runs the junction's lights: the road lanes that drive towards it
    ///     and have one of its signal groups (TrafficLight.m_GroupMask0, LaneSignal.m_GroupMask).
    ///   - Lanes that only bicycles drive count only for a light that has no others. The game leads a
    ///     bicycle lane at the side of the road on more ways than the lanes beside it, and the lane
    ///     tools leave it alone (LaneConnectorUtils.CollectLaneEnds).
    ///   - What a lane shows is every way it leads, as the arrow painted on it: without the ways the
    ///     game forbids, and without a U-turn that it allows but nobody asked for (marked unsafe,
    ///     <see cref="JunctionRuleUtils.AllowsUTurn"/>). A U-turn beside a left or right turn is not
    ///     a way of its own (<see cref="SignalHead.Turn"/>).
    ///   - When all these lanes show the same and there is an arrow for it, the light gets it.
    ///
    /// Only the game's own lights for vehicles get one (<see cref="SignalLenses"/>).
    ///
    /// It follows the junctions the game rebuilds, which every change to a connector, a lane arrow, a
    /// junction rule or the road does, and those whose lights <see cref="SignalHeadSystem"/> has just
    /// divided. After a load and when the option is switched on it looks at every junction with
    /// lights, a batch per frame.
    ///
    /// ModificationEnd: after the game has listed a rebuilt junction's objects (Modification5) and
    /// after SignalHeadSystem (Modification4B), which leaves a junction for the next frame as well
    /// while it is being rebuilt. Main thread, idle while nothing changes. Never on previews (Temp).
    /// </summary>
    public partial class SignalArrowSystem : GameSystemBase
    {
        private const int kJunctionsPerFrame = 64;
        // Metres, squared: lanes through the junction that start this close go on from the same lane.
        private const float kSameStartSq = 0.01f;

        private SignalHeadSystem _signalHeads;
        private CityConfigurationSystem _city;
        private PrefabSystem _prefabSystem;
        private EntityQuery _junctionQuery;
        private EntityQuery _rebuiltQuery;
        private EntityQuery _arrowQuery;

        private readonly HashSet<Entity> _pending = new HashSet<Entity>();
        private bool _on;
        private bool _lookAtAll = true;

        // By prefab: where the lamps are; none for a light that gets no arrow.
        private readonly Dictionary<Entity, (byte first, byte count)> _lenses = new Dictionary<Entity, (byte first, byte count)>();

        private static readonly System.Predicate<SignalLane> s_forBicyclesOnly = lane => lane.bicyclesOnly;
        private static readonly System.Predicate<SignalLane> s_notForBicyclesOnly = lane => !lane.bicyclesOnly;

        // Scratch, reused.
        private readonly List<Entity> _work = new List<Entity>();
        private readonly List<Entity> _lights = new List<Entity>();
        private readonly List<SignalApproach> _approaches = new List<SignalApproach>();
        private readonly List<SignalLane> _lanes = new List<SignalLane>();
        private readonly List<SignalLane> _shown = new List<SignalLane>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _signalHeads = World.GetOrCreateSystemManaged<SignalHeadSystem>();
            _city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _junctionQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<GameTrafficLights>(), ComponentType.ReadOnly<SubObject>() },
                None = notTempDeleted,
            });
            _rebuiltQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<GameTrafficLights>(), ComponentType.ReadOnly<SubObject>(), ComponentType.ReadOnly<Updated>() },
                None = notTempDeleted,
            });
            _arrowQuery = GetEntityQuery(ComponentType.ReadOnly<SignalArrow>());
        }

        protected override void OnGameLoaded(Colossal.Serialization.Entities.Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            // Entity indices are reused between saves, and a load can bring other packs.
            _pending.Clear();
            _lenses.Clear();
            _lookAtAll = true;
        }

        protected override void OnUpdate()
        {
            bool on = Mod.Settings == null || Mod.Settings.SignalArrowsEnabled;
            if (on != _on || _lookAtAll)
            {
                _on = on;
                _lookAtAll = false;
                _pending.Clear();
                if (on) Queue(_junctionQuery);
                else EntityManager.RemoveComponent<SignalArrow>(_arrowQuery);
            }
            if (!on) return;
            if (!_rebuiltQuery.IsEmptyIgnoreFilter) Queue(_rebuiltQuery);
            var divided = _signalHeads.Changed;
            for (int i = 0; i < divided.Count; i++) _pending.Add(divided[i]);
            if (_pending.Count == 0) return;

            _work.Clear();
            _work.AddRange(_pending);
            int done = 0;
            for (int i = 0; i < _work.Count && done < kJunctionsPerFrame; i++)
            {
                Entity node = _work[i];
                bool gone = !EntityManager.Exists(node) || EntityManager.HasComponent<Deleted>(node);
                if (!gone && EntityManager.HasComponent<Updated>(node)) continue;
                _pending.Remove(node);
                if (gone) continue;
                Refresh(node);
                done++;
            }
        }

        private void Queue(EntityQuery query)
        {
            using var nodes = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++) _pending.Add(nodes[i]);
        }

        private void Refresh(Entity node)
        {
            var em = EntityManager;
            _lights.Clear();
            if (!em.HasBuffer<SubObject>(node)) return;
            var objects = em.GetBuffer<SubObject>(node, isReadOnly: true);
            for (int i = 0; i < objects.Length; i++)
            {
                Entity entity = objects[i].m_SubObject;
                if (!em.HasComponent<TrafficLight>(entity) || em.HasComponent<Deleted>(entity)) continue;
                if (LensesOf(entity).count > 0) _lights.Add(entity);
            }
            if (_lights.Count == 0) return;

            _lanes.Clear();
            if (TrafficLightProgramUtils.CollectApproaches(em, node, _approaches))
                TrafficLightProgramUtils.CollectSignalLanes(em, node, _approaches, _lanes);
            for (int i = 0; i < _lights.Count; i++) SetArrow(_lights[i], ArrowOf(node, _lights[i]));
        }

        private (byte first, byte count) LensesOf(Entity light)
        {
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(light).m_Prefab;
            if (_lenses.TryGetValue(prefab, out var lenses)) return lenses;
            if (_prefabSystem.TryGetPrefab(prefab, out PrefabBase asset) && asset != null && SignalLenses.TryGet(asset.name, out byte first, out byte count))
                lenses = (first, count);
            _lenses[prefab] = lenses;
            return lenses;
        }

        private void SetArrow(Entity light, SignalArrowShape shape)
        {
            var em = EntityManager;
            bool has = em.HasComponent<SignalArrow>(light);
            if (shape == SignalArrowShape.None)
            {
                if (has) em.RemoveComponent<SignalArrow>(light);
                return;
            }
            var lenses = LensesOf(light);
            var arrow = new SignalArrow { shape = shape, firstLens = lenses.first, lensCount = lenses.count };
            if (has) em.SetComponentData(light, arrow);
            else em.AddComponentData(light, arrow);
        }

        private SignalArrowShape ArrowOf(Entity node, Entity light)
        {
            _shown.Clear();
            if (EntityManager.HasComponent<SignalHead>(light))
            {
                var head = EntityManager.GetComponentData<SignalHead>(light);
                if (head.Turn != SignalMovements.None) return ShapeOf(head.Turn);
                if (head.mixed) return SignalArrowShape.None;
                CollectLanesOf(head);
            }
            else CollectLanesByGroup(light);
            if (_shown.Exists(s_notForBicyclesOnly)) _shown.RemoveAll(s_forBicyclesOnly);

            var all = SignalMovements.None;
            for (int i = 0; i < _shown.Count; i++)
            {
                var turns = TurnsOf(node, _shown[i]);
                if (i > 0 && turns != all) return SignalArrowShape.None;
                all = turns;
            }
            return ShapeOf(all);
        }

        /// <summary>The lanes of the ways a light is for, into <see cref="_shown"/>.</summary>
        private void CollectLanesOf(in SignalHead head)
        {
            for (int i = 0; i < _lanes.Count; i++)
            {
                var lane = _lanes[i];
                if (_approaches[lane.approach].edge == head.road && (head.ways.Of(lane.vehicles) & lane.movement) != 0) _shown.Add(lane);
            }
        }

        /// <summary>The lanes with a signal group of the light that drive towards it, into
        /// <see cref="_shown"/>.</summary>
        private void CollectLanesByGroup(Entity light)
        {
            int groups = EntityManager.GetComponentData<TrafficLight>(light).m_GroupMask0;
            float2 forward = math.normalizesafe(math.forward(EntityManager.GetComponentData<Transform>(light).m_Rotation).xz);
            for (int i = 0; i < _lanes.Count; i++)
            {
                var lane = _lanes[i];
                // The game gives a light no lanes of a track of its own (SecondaryObjectSystem.cs:2046).
                if (!lane.roadLane || (lane.signal.m_GroupMask & groups) == 0) continue;
                float2 direction = math.normalizesafe(MathUtils.StartTangent(lane.curve).xz);
                if (SignalGeometry.FacesTraffic(forward, direction)) _shown.Add(lane);
            }
        }

        /// <summary>The ways on from the lane that <paramref name="link"/> starts at, by those of
        /// <see cref="_shown"/>.</summary>
        private SignalMovements TurnsOf(Entity node, in SignalLane link)
        {
            SignalMovements turns = SignalMovements.None, any = SignalMovements.None;
            for (int i = 0; i < _shown.Count; i++)
            {
                var other = _shown[i];
                if (other.approach != link.approach || math.distancesq(other.curve.a, link.curve.a) > kSameStartSq) continue;
                any |= other.movement;
                if (IsShownWay(node, other)) turns |= other.movement;
            }
            // Nowhere else to go: then that is what it shows.
            if (turns == SignalMovements.None) turns = any;
            return (turns & (SignalMovements.Left | SignalMovements.Right)) != 0 ? turns & ~SignalMovements.UTurn : turns;
        }

        private bool IsShownWay(Entity node, in SignalLane lane)
        {
            if ((lane.flags & CarLaneFlags.Forbidden) != 0) return false;
            return lane.movement != SignalMovements.UTurn || (lane.flags & CarLaneFlags.Unsafe) == 0
                || JunctionRuleUtils.AllowsUTurn(EntityManager, node, _approaches[lane.approach].edge);
        }

        private SignalArrowShape ShapeOf(SignalMovements turns)
        {
            switch (turns)
            {
                case SignalMovements.Left: return SignalArrowShape.Left;
                case SignalMovements.Right: return SignalArrowShape.Right;
                case SignalMovements.Ahead: return SignalArrowShape.Ahead;
                case SignalMovements.Ahead | SignalMovements.Left: return SignalArrowShape.AheadLeft;
                case SignalMovements.Ahead | SignalMovements.Right: return SignalArrowShape.AheadRight;
                case SignalMovements.UTurn: return _city.leftHandTraffic ? SignalArrowShape.UTurnRight : SignalArrowShape.UTurnLeft;
                default: return SignalArrowShape.None;
            }
        }
    }
}
