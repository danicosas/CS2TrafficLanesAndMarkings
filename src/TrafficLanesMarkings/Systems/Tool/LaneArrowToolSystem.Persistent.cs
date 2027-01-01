using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // For the persistent overlay, drawn by LaneArrowOverlaySystem: the lanes near the camera whose
    // arrows the player set.
    public partial class LaneArrowToolSystem
    {
        // As for the summary of Lane Connectors.
        private const int kMaxChangedJunctions = 40;

        /// <summary>A lane with arrows of the player's.</summary>
        public struct SummaryLane
        {
            public Entity node;
            public LaneEnd end;
            public ArrowDirection directions;
        }

        private EntityQuery _changedQuery;
        private NearbyChanges _changed;
        private readonly List<SummaryLane> _summary = new List<SummaryLane>();
        private readonly List<LaneEnd> _summaryEnds = new List<LaneEnd>();
        private readonly List<LaneLink> _summaryLinks = new List<LaneLink>();
        private readonly List<ArrowLane> _summaryLanes = new List<ArrowLane>();

        /// <summary>Works whether or not the tool is active. A lane with lane connectors is left out:
        /// they decide there.</summary>
        public IReadOnlyList<SummaryLane> GetSummary(float3 cameraPosition)
        {
            if (_changed == null)
            {
                _changed = new NearbyChanges(HasArrows, kMaxChangedJunctions);
                _changedQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<LaneArrow>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
            }
            if (!_changed.Refresh(EntityManager, _changedQuery, cameraPosition)) return _summary;

            _summary.Clear();
            for (int n = 0; n < _changed.Entities.Count; n++)
            {
                Entity node = _changed.Entities[n];
                if (!LaneConnectorUtils.CollectLaneEnds(EntityManager, node, _summaryEnds)) continue;
                LaneConnectorUtils.CollectLinks(EntityManager, node, _summaryEnds, _summaryLinks);
                LaneArrowUtils.Collect(EntityManager, node, _summaryEnds, _summaryLinks, _summaryLanes);
                for (int i = 0; i < _summaryLanes.Count; i++)
                {
                    if (!_summaryLanes[i].isSet || _summaryLanes[i].locked) continue;
                    _summary.Add(new SummaryLane { node = node, end = _summaryEnds[_summaryLanes[i].end], directions = _summaryLanes[i].current });
                }
            }
            return _summary;
        }

        private bool HasArrows(Entity node) => EntityManager.GetBuffer<LaneArrow>(node, isReadOnly: true).Length > 0;
    }
}
