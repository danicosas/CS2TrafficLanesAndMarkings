using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.City;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: the icon of each junction near the camera whose lights the player added
    // or took away. A junction with a program is left to Manual and Timed Traffic Lights,
    // except while another mod runs the lights: those two tools are away then and draw nothing.
    public partial class TrafficLightToolSystem
    {
        private EntityQuery _changedQuery;
        private NearbyChanges _changed;

        private void CollectChangedLights(float3 cameraPosition, List<WorldIcon> icons)
        {
            if (!PersistentOverlays.IsOn(kToolKey)) return;
            if (_changed == null)
            {
                _changed = new NearbyChanges(HasChangedLights, kMaxIcons);
                _changedQuery = GetEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<Node>() },
                    Any = new[] { ComponentType.ReadOnly<TrafficLightChoice>(), ComponentType.ReadOnly<Upgraded>() },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
            }
            _changed.Refresh(EntityManager, _changedQuery, cameraPosition);
            for (int i = 0; i < _changed.Entities.Count; i++)
            {
                Entity node = _changed.Entities[i];
                var state = TrafficLightUtils.GetState(EntityManager, node);
                if (state != JunctionLightState.On && state != JunctionLightState.Off) continue;
                if (!ModConflicts.ProgramsStoodDown && KeepsLights(node, state)) continue;
                icons.Add(new WorldIcon { id = node.Index, position = EntityManager.GetComponentData<Node>(node).m_Position, kind = IconFor(state) });
            }
        }

        /// <summary>The game drops a flag that only repeats what it does anyway; the choice is then in
        /// TLM's own record alone. Lights the city's policy took away are not the player's.</summary>
        private bool HasChangedLights(Entity node)
        {
            if (TrafficLightUtils.HasPlayerChoice(EntityManager, node)) return true;
            if (!EntityManager.HasComponent<Upgraded>(node)) return false;
            var general = EntityManager.GetComponentData<Upgraded>(node).m_Flags.m_General;
            return (general & CompositionFlags.General.TrafficLights) != 0
                   || ((general & CompositionFlags.General.RemoveTrafficLights) != 0
                       && TrafficLightUtils.GetChoice(EntityManager, node) != TrafficLightChoiceKind.PolicyOff);
        }
    }
}
