using System.Collections.Generic;
using Colossal.Logging;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Signals
{
    /// <summary>
    /// Keeps traffic light programs valid when their junction changes. Runs on junctions with
    /// a program that change this frame (<see cref="ChangedJunctions"/>), and when one is removed:
    ///
    ///   - the junction can no longer have lights (too few roads, a roundabout) or became a
    ///     crossing with a waterway: the program goes. A train or metro track that is built through
    ///     it, or taken away, is a road added or removed as below. Lights that were only taken away are back by now
    ///     (TrafficLightChoiceSystem);
    ///   - a road was removed: the lights stored for it go, with one log line; a program left
    ///     with nothing green goes too. After a split they name the road's piece by now, and
    ///     after a join the joined road, whichever way it runs (JunctionCarryOver);
    ///   - a road was added: its vehicle lights are red in every step until the player sets
    ///     them, and its crossing follows the vehicle lights where the program has crossings
    ///     that do; one log line;
    ///   - a road was turned round or made again as another type (<see cref="Redirect"/>): the
    ///     vehicle lights of traffic it no longer brings in go as those of a removed road do, and
    ///     where traffic drives in from it that did not before it counts as an added road, and
    ///     the player is told that it has no green yet;
    ///   - a group whose leader went is led by its first remaining member.
    ///
    /// Modification5: after NetComponentsSystem (Modification4) has added or removed the
    /// node's TrafficLights and the lanes are rebuilt, before the Cleanup that destroys
    /// what is Deleted. Main thread, and only on frames where such a junction changes.
    /// Nothing here touches lanes, and nothing has to be rebuilt for it: TrafficLightProgramSystem
    /// reads the stored lights anew each time it sets the signals.
    /// </summary>
    public partial class TrafficLightProgramValidationSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        private EntityQuery _changedQuery;
        private EntityQuery _allQuery;
        private EntityQuery _changedRoads;
        private readonly HashSet<Entity> _junctions = new HashSet<Entity>();
        private readonly List<SignalApproach> _approaches = new List<SignalApproach>();
        private readonly HashSet<Entity> _roads = new HashSet<Entity>();
        private readonly HashSet<Entity> _dropped = new HashSet<Entity>();
        private readonly List<(Entity node, Entity road, SignalVehicles before, SignalVehicles after)> _redirected
            = new List<(Entity node, Entity road, SignalVehicles before, SignalVehicles after)>();

        protected override void OnCreate()
        {
            base.OnCreate();
            _changedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLightProgram>() },
                Any = new[] { ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Temp>() },
            });
            _allQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLightProgram>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            _changedRoads = GetEntityQuery(ChangedJunctions.Roads);
            RequireAnyForUpdate(_changedQuery, _allQuery);
        }

        /// <summary>From JunctionCarryOver, earlier in the frame: a road the program has lights for
        /// brings other kinds of vehicles into the junction than before.</summary>
        public void Redirect(Entity node, Entity road, SignalVehicles before, SignalVehicles after) => _redirected.Add((node, road, before, after));

        protected override void OnUpdate()
        {
            ChangedJunctions.Collect(EntityManager, _changedQuery, _changedRoads, _allQuery, _junctions);
            if (_junctions.Count > 0)
            {
                foreach (Entity node in _junctions)
                {
                    if (EntityManager.HasComponent<Deleted>(node)) continue;
                    Validate(node);
                }
                RepairGroups();
            }
            _redirected.Clear();
        }

        private void Validate(Entity node)
        {
            var em = EntityManager;
            if (!TrafficLightProgramUtils.CanHaveProgram(em, node))
            {
                TrafficLightProgramUtils.Remove(em, node, "the junction has no traffic lights of its own any more");
                // Applied: a tool of the game changed the junction this frame. Without it the
                // lights went for another reason, which is no road change.
                if (em.HasComponent<Applied>(node)) DroppedSettings.Add(DroppedKind.TrafficLightProgram);
                return;
            }

            _roads.Clear();
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!em.HasComponent<Edge>(edge) || em.HasComponent<Deleted>(edge)) continue;
                var ends = em.GetComponentData<Edge>(edge);
                if (ends.m_Start == node || ends.m_End == node) _roads.Add(edge);
            }

            // Roads whose vehicle lights went, and roads that drive in now and have none yet.
            int cleared = 0, unlit = 0;
            for (int i = 0; i < _redirected.Count; i++)
            {
                var (junction, road, before, after) = _redirected[i];
                if (junction != node || !_roads.Contains(road)) continue;
                if (TrafficLightProgramUtils.KeepVehicleLights(em, node, road, before, after) && (before & ~after) != 0) cleared++;
                // Buses can go by the car lights the road has already.
                var entering = after & ~before;
                if (entering != SignalVehicles.None && !TrafficLightProgramUtils.HasGreen(em, node, road, entering)) unlit++;
            }

            _dropped.Clear();
            bool anyGreen = false;
            var lights = em.GetBuffer<TrafficLightStepLight>(node);
            for (int i = lights.Length - 1; i >= 0; i--)
            {
                if (!_roads.Contains(lights[i].edge))
                {
                    _dropped.Add(lights[i].edge);
                    lights.RemoveAt(i);
                }
                else if (lights[i].step != TrafficLightProgram.kSnapshotStep && lights[i].lights.AnyGreen)
                {
                    anyGreen = true;
                }
            }

            var program = em.GetComponentData<TrafficLightProgram>(node);
            if (_dropped.Count + cleared > 0)
            {
                log.Info($"traffic light program at node {node.Index}: {_dropped.Count} road(s) removed or replaced and {cleared} driven the other way, their lights dropped");
                if (!anyGreen)
                {
                    TrafficLightProgramUtils.Remove(em, node, "no light is green in any step after a road changed");
                    DroppedSettings.Add(DroppedKind.TrafficLightProgram);
                    return;
                }
                DroppedSettings.Add(DroppedKind.TrafficLightRoad, _dropped.Count + cleared);
            }
            int roads = _roads.Count;
            // A road that took the place of another counts too.
            int added = roads - (program.approachCount - _dropped.Count) + unlit;
            if (added > 0 && program.approachCount > 0)
            {
                TrafficLightProgramUtils.FollowOnAddedRoads(em, node, _roads);
                log.Info($"traffic light program at node {node.Index}: {added} road(s) added, their vehicle lights red in every step until set");
            }
            DroppedSettings.Add(DroppedKind.TrafficLightGreen, unlit);
            if (program.approachCount != roads)
            {
                program.approachCount = (byte)System.Math.Min(255, roads);
                em.SetComponentData(node, program);
            }
        }

        /// <summary>A member whose leader is gone, has no program or follows someone else
        /// itself: the members of that old leader are regrouped under the first of them.</summary>
        private void RepairGroups()
        {
            var em = EntityManager;
            using var nodes = _allQuery.ToEntityArray(Allocator.Temp);
            var heirs = new Dictionary<Entity, Entity>();
            for (int i = 0; i < nodes.Length; i++)
            {
                Entity node = nodes[i];
                var program = em.GetComponentData<TrafficLightProgram>(node);
                Entity leader = program.leader;
                if (leader == Entity.Null) continue;
                bool valid = leader != node && em.Exists(leader) && !em.HasComponent<Deleted>(leader)
                             && em.HasComponent<TrafficLightProgram>(leader)
                             && em.GetComponentData<TrafficLightProgram>(leader).leader == Entity.Null;
                if (valid) continue;
                if (heirs.TryGetValue(leader, out Entity heir))
                {
                    program.leader = heir;
                }
                else
                {
                    heirs[leader] = node;
                    program.leader = Entity.Null;
                    log.Info($"traffic light group of node {leader.Index}: now led by node {node.Index}");
                }
                em.SetComponentData(node, program);
            }
        }
    }
}
