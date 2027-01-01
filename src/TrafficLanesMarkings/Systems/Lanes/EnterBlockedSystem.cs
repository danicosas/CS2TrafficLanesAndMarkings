using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Policies;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;
using CarLane = Game.Net.CarLane;
using SubLane = Game.Net.SubLane;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// "Enter a blocked junction" (<see cref="JunctionRuleFlags.EnterBlocked"/>). Before a vehicle
    /// drives into a junction the game makes it wait until there is room behind the junction
    /// (CarLaneSpeedIterator.IterateNextLane, CheckSpace). It does so only when the lane the
    /// vehicle comes from is flagged as leading into a junction (CarLaneFlags.Approach): for any
    /// other lane it puts the flags that call for the check aside. LaneOverlapSystem sets that flag
    /// on a road's lanes, with the turns they lead to, each time they are built.
    ///
    /// So this takes the flag off the lanes of a road with the rule, after that system, and the
    /// turns with it: path-finding counts a lane with turns and without the flag as a turn
    /// (PathUtils), and a vehicle that looks for room takes such a lane for the next junction.
    /// Giving way goes by the lanes inside the junction, which stay as they are; so do the
    /// indicators.
    ///
    /// The same flag makes vehicles obey lights and stop signs, so the rule rests where the lanes
    /// have either. It also rests while the Junction Restrictions feature is switched off: the
    /// switch has the junctions built again, which gives their lanes the flags back.
    ///
    /// ModificationEnd. Idle unless lanes were built. Needs nothing of TLM's lane system.
    /// </summary>
    public partial class EnterBlockedSystem : GameSystemBase
    {
        // What LaneOverlapSystem copies to a road's lane from the junction lanes it leads into.
        private const CarLaneFlags kTaken = CarLaneFlags.Approach | CarLaneFlags.Forward | CarLaneFlags.Yield | CarLaneFlags.RightOfWay
            | CarLaneFlags.TurnLeft | CarLaneFlags.TurnRight | CarLaneFlags.GentleTurnLeft | CarLaneFlags.GentleTurnRight
            | CarLaneFlags.UTurnLeft | CarLaneFlags.UTurnRight;
        // Lanes the rule does not touch.
        private const CarLaneFlags kLeft = CarLaneFlags.Stop | CarLaneFlags.TrafficLights | CarLaneFlags.LevelCrossing
            | CarLaneFlags.Roundabout | CarLaneFlags.Twoway;

        private EntityQuery _ruledJunctions;
        private EntityQuery _builtLanes;
        private bool _due;
        // The lanes without the flag, and what was taken off them.
        private Dictionary<Entity, CarLaneFlags> _taken = new Dictionary<Entity, CarLaneFlags>();
        private Dictionary<Entity, CarLaneFlags> _kept = new Dictionary<Entity, CarLaneFlags>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _ruledJunctions = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<JunctionRule>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _builtLanes = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<CarLane>(), ComponentType.ReadOnly<EdgeLane>(), ComponentType.ReadOnly<Updated>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        // The game works the flags of every lane out anew after a load.
        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            _taken.Clear();
            _due = true;
        }

        protected override void OnUpdate()
        {
            if (!_due && _builtLanes.IsEmptyIgnoreFilter) return;
            _due = false;
            _kept.Clear();
            if (CitySettingsSystem.IsOn(Feature.JunctionRestrictions) && !_ruledJunctions.IsEmptyIgnoreFilter)
            {
                using var nodes = _ruledJunctions.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) Apply(nodes[i]);
            }
            (_taken, _kept) = (_kept, _taken);
        }

        private void Apply(Entity node)
        {
            var rules = EntityManager.GetBuffer<JunctionRule>(node, isReadOnly: true);
            bool any = false;
            for (int i = 0; i < rules.Length && !any; i++) any = (rules[i].flags & JunctionRuleFlags.EnterBlocked) != 0;
            if (!any || !JunctionRuleUtils.CanEnterBlocked(EntityManager, node)) return;
            for (int i = 0; i < rules.Length; i++)
            {
                Entity edge = rules[i].edge;
                if ((rules[i].flags & JunctionRuleFlags.EnterBlocked) == 0 || !EntityManager.HasComponent<Edge>(edge) || !EntityManager.HasBuffer<SubLane>(edge)) continue;
                float end = EntityManager.GetComponentData<Edge>(edge).m_End == node ? 1f : 0f;
                var lanes = EntityManager.GetBuffer<SubLane>(edge, isReadOnly: true);
                for (int l = 0; l < lanes.Length; l++)
                {
                    Entity lane = lanes[l].m_SubLane;
                    if (!EntityManager.HasComponent<CarLane>(lane) || !EntityManager.HasComponent<EdgeLane>(lane)) continue;
                    // Only lanes that lead to this junction: traffic drives towards delta y.
                    if (EntityManager.GetComponentData<EdgeLane>(lane).m_EdgeDelta.y != end) continue;
                    Take(lane);
                }
            }
        }

        private void Take(Entity lane)
        {
            var carLane = EntityManager.GetComponentData<CarLane>(lane);
            if ((carLane.m_Flags & kLeft) != 0) return;
            if ((carLane.m_Flags & CarLaneFlags.Approach) == 0)
            {
                // Done before, and not built since.
                if (_taken.TryGetValue(lane, out var before)) _kept[lane] = before;
                return;
            }
            _kept[lane] = carLane.m_Flags & kTaken;
            carLane.m_Flags &= ~kTaken;
            EntityManager.SetComponentData(lane, carLane);
        }

        /// <summary>The flags of a road's lane as the game set them, with what this system took
        /// off.</summary>
        public CarLaneFlags FlagsOf(Entity lane)
        {
            var flags = EntityManager.GetComponentData<CarLane>(lane).m_Flags;
            return _taken.TryGetValue(lane, out var taken) ? flags | taken : flags;
        }

        /// <summary>For <see cref="EnterBlockedRestoreSystem"/>: puts the flags back until this
        /// system runs again in the same frame.</summary>
        internal void GiveBack()
        {
            if (_taken.Count == 0) return;
            foreach (var pair in _taken)
            {
                if (!EntityManager.Exists(pair.Key) || !EntityManager.HasComponent<CarLane>(pair.Key) || EntityManager.HasComponent<Deleted>(pair.Key)) continue;
                var carLane = EntityManager.GetComponentData<CarLane>(pair.Key);
                carLane.m_Flags |= pair.Value;
                EntityManager.SetComponentData(pair.Key, carLane);
            }
            _taken.Clear();
            _due = true;
        }
    }

    /// <summary>
    /// The game also reads the turns of a road's lanes to choose the arrows painted on them. It
    /// does that mostly when the road is built, when <see cref="EnterBlockedSystem"/> has not yet
    /// taken them off, but also for standing roads when the policies of a district or the city
    /// change (SecondaryObjectSystem), and <see cref="LaneArrowPaintSystem"/> looks at standing
    /// roads after a load. In those frames the lanes get their flags back first.
    ///
    /// Modification4B, before LaneOverlapSystem, the first to work with them.
    /// </summary>
    public partial class EnterBlockedRestoreSystem : GameSystemBase
    {
        private EnterBlockedSystem _enterBlocked;
        private EntityQuery _policyChanges;
        private EntityQuery _changedDistricts;

        protected override void OnCreate()
        {
            base.OnCreate();
            _enterBlocked = World.GetOrCreateSystemManaged<EnterBlockedSystem>();
            _policyChanges = GetEntityQuery(ComponentType.ReadOnly<Modify>());
            _changedDistricts = GetEntityQuery(ComponentType.ReadOnly<Game.Areas.ChangedDistrict>());
        }

        protected override void OnUpdate()
        {
            bool isReading = LaneArrowPaintSystem.IsRegistered && World.GetExistingSystemManaged<LaneArrowPaintSystem>()?.IsReading == true;
            if (isReading || !_policyChanges.IsEmptyIgnoreFilter || !_changedDistricts.IsEmptyIgnoreFilter) _enterBlocked.GiveBack();
        }
    }
}
