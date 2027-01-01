using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.UI;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Lanes
{
    /// <summary>
    /// Keeps lane connectors, lane arrows and priority signs honest when roads change under
    /// them. Connectors and arrows name a lane by its edge and its index in that edge's lane
    /// layout; when the edge is bulldozed, joined to another or upgraded to another layout, that
    /// name no longer means the lane the player picked, and the entry is dropped. A priority
    /// sign or junction rule names only its road and is dropped when that road no longer meets
    /// the junction. The lanes it covered go back to the game's connections. What named a road
    /// that was split or joined names the new road by now: <see cref="SegmentRuleSystem"/>
    /// runs first.
    ///
    /// Runs on junctions that change this frame (<see cref="ChangedJunctions"/>), in the same
    /// phase as <see cref="CustomLaneSystem"/> and before it, so the lane system never sees a
    /// stale connector. The road's new composition was assigned one phase earlier
    /// (Modification3). A junction that lost entries and that the game did not tag is tagged
    /// here: the lane system builds only tagged junctions, and would leave its lanes as the
    /// dropped entries made them.
    ///
    /// Also while the game or another mod builds the lanes: it reads TLM's settings and the roads,
    /// no lanes, and the rule "enter a blocked junction" counts then as well. Nothing is tagged in
    /// that case, because no lane follows from the entries and the other lane system has run by now.
    /// </summary>
    public partial class LaneConnectorValidationSystem : GameSystemBase
    {
        private EntityQuery _updatedQuery;
        private EntityQuery _allQuery;
        private EntityQuery _changedRoads;
        private readonly HashSet<Entity> _junctions = new HashSet<Entity>();

        protected override void OnCreate()
        {
            base.OnCreate();
            var settings = new[] { ComponentType.ReadOnly<LaneConnector>(), ComponentType.ReadOnly<LaneArrow>(), ComponentType.ReadOnly<PrioritySign>(), ComponentType.ReadOnly<JunctionRule>() };
            var notTempDeleted = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() };
            _updatedQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<Updated>() },
                Any = settings,
                None = notTempDeleted,
            });
            _allQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Node>() },
                Any = settings,
                None = notTempDeleted,
            });
            _changedRoads = GetEntityQuery(ChangedJunctions.Roads);
            RequireForUpdate(_allQuery);
        }

        protected override void OnUpdate()
        {
            ChangedJunctions.Collect(EntityManager, _updatedQuery, _changedRoads, _allQuery, _junctions);
            foreach (Entity node in _junctions)
            {
                int removed = LaneConnectorUtils.RemoveStale(EntityManager, node);
                if (removed == 0) continue;
                if (TLMUISystem.TlmBuildsLanes()) EntityManager.MarkUpdated(node);
                Mod.log.Info($"lane rules: node {node.Index}: {removed} dropped, their road was removed or its lanes changed");
            }
        }
    }
}
