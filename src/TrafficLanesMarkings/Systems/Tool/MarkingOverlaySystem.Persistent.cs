using Game.Common;
using Game.Net;
using Game.Rendering;
using Game.Tools;
using Unity.Entities;
using UnityEngine;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Utilities;
using static TrafficLanesMarkings.Systems.Tool.OverlayPalette;

namespace TrafficLanesMarkings.Systems.Tool
{
    // The persistent overlay: the ring the tool puts around junctions with markings of the player's,
    // and the kerbs of the roads that have any, in the same colour.
    public partial class MarkingOverlaySystem
    {
        private const int kMaxChanged = 120;

        private EntityQuery _changedQuery;
        private NearbyChanges _changed;

        private bool IsPersistent => _uiSystem.ToolboxOpen && PersistentOverlays.IsOn(MarkingNodeToolSystem.kToolKey);

        /// <param name="active">Whether the tool is active: what it draws itself is then left out.</param>
        private void DrawChanged(OverlayRenderSystem.Buffer buf, bool active)
        {
            var camera = Camera.main;
            if (camera == null) return;
            if (_changed == null)
            {
                _changed = new NearbyChanges(owner => MarkingClipboardUtils.CanCopy(EntityManager, owner), kMaxChanged);
                _changedQuery = GetEntityQuery(new EntityQueryDesc
                {
                    Any = new[]
                    {
                        ComponentType.ReadOnly<MarkingLine>(), ComponentType.ReadOnly<MarkingArea>(), ComponentType.ReadOnly<MarkingPointOffset>(),
                        ComponentType.ReadOnly<MarkingOverride>(), ComponentType.ReadOnly<MarkingApproach>(), ComponentType.ReadOnly<MarkingEdgeLine>(),
                        ComponentType.ReadOnly<MarkingSymbol>(),
                    },
                    None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
                });
            }
            _changed.Refresh(EntityManager, _changedQuery, camera.transform.position);
            for (int i = 0; i < _changed.Entities.Count; i++)
            {
                Entity owner = _changed.Entities[i];
                if (active && IsDrawnByTool(owner)) continue;
                if (EntityManager.HasComponent<Node>(owner)) DrawNodeRing(buf, owner, kColNodeHasPairsRing, kNodeHasPairsDiameter, kNodeHasPairsOutlineWidth);
                else DrawRoadOutline(buf, owner, kColNodeHasPairsRing);
            }
        }

        /// <summary>The selected junction or road, the road under the cursor, and the junctions with
        /// lines, which the active tool rings whether or not the switch is on.</summary>
        private bool IsDrawnByTool(Entity owner)
            => owner == _tool.SelectedNode || owner == _tool.SelectedEdge || owner == _tool.HoveredEdge
               || (EntityManager.HasComponent<Node>(owner) && HasLines(owner));
    }
}
