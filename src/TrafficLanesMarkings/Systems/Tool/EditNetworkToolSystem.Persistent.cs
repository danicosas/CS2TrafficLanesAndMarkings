using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: a ring around each road of a building near the camera whose roads the
    // player opened to the tools (Unlock). It is the one thing this tool leaves behind that is not an
    // ordinary road.
    public partial class EditNetworkToolSystem
    {
        private const int kMaxOpenBuildings = 60;

        private EntityQuery _openBuildingQuery;
        private NearbyChanges _openBuildings;
        private readonly List<Entity> _openRoads = new List<Entity>();

        public override void CollectPersistentRings(float3 cameraPosition, List<HoverRing> rings)
        {
            if (_openBuildings == null)
            {
                _openBuildings = new NearbyChanges(IsMarked, kMaxOpenBuildings);
                _openBuildingQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<EditableBuildingRoads>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
            }
            if (_openBuildings.Refresh(EntityManager, _openBuildingQuery, cameraPosition))
            {
                _openRoads.Clear();
                for (int i = 0; i < _openBuildings.Entities.Count; i++) BuildingRoads.Collect(EntityManager, _openBuildings.Entities[i], _openRoads);
            }
            for (int i = 0; i < _openRoads.Count; i++)
            {
                // Ringed by the Unlock mode (CollectUnlockRings).
                if (IsActive && _unlock != 0 && _unlockRoads.Contains(_openRoads[i])) continue;
                if (!EntityManager.HasComponent<Curve>(_openRoads[i]) || !IsInView(EntityManager, _openRoads[i])) continue;
                rings.Add(new HoverRing
                {
                    position = MathUtils.Position(EntityManager.GetComponentData<Curve>(_openRoads[i]).m_Bezier, 0.5f),
                    diameter = RoadWidth(_openRoads[i]),
                    style = HoverRingStyle.Selected,
                });
            }
        }
    }
}
