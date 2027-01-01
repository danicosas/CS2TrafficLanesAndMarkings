using System.Collections.Generic;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Geometry;
using TrafficLanesMarkings.Systems.Emission;
using TrafficLanesMarkings.Systems.Prefabs;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The marking panel's settings beyond lines and areas: the junction's automatic / manual
    // switch, the crosswalk style per approach, the offset of the picked dot, and line fills.
    public partial class TLMUISystem
    {
        // Approach row hovered in the panel (-1 = none); MarkingOverlaySystem draws its cap.
        private int _uiHoveredApproach = -1;
        public int UIHoveredApproachIndex => _uiHoveredApproach;

        private readonly List<Entity> _markingApproachScratch = new List<Entity>(8);
        private static readonly List<CrosswalkPaint.Crossing> s_crossingScratch = new List<CrosswalkPaint.Crossing>(8);

        // The panel's choices for a crosswalk besides a CrosswalkStyle value, whose 0 is the
        // game's own paint; mirrored by CROSSWALK_NONE in crosswalkStyles.tsx.
        private const int kCrosswalkNone = -1;

        private CrosswalkCloneSystem _crosswalkClones;

        private void CreateMarkingRuleBindings()
        {
            _crosswalkClones = World.GetOrCreateSystemManaged<CrosswalkCloneSystem>();
            CreateTrigger<int>("SetAutoMode", OnSetAutoMode);
            CreateTrigger<int, int>("SetApproachCrosswalk", OnSetApproachCrosswalk);
            CreateTrigger<int>("SetHoveredApproach", OnSetHoveredApproach);
            CreateTrigger<int>("SetSourceDotOffset", OnSetSourceDotOffset);
            CreateTrigger<int, int>("SetAreaFillKind", OnSetAreaFillKind);
            CreateTrigger<int, int>("SetAreaFillAngle", OnSetAreaFillAngle);
            CreateTrigger<int, int>("SetAreaFillSpacing", OnSetAreaFillSpacing);
            CreateTrigger<int, int>("SetAreaFillLineStyle", OnSetAreaFillLineStyle);
            CreateMarkingIslandBindings();
        }

        /// <summary>The roads the game paints a crosswalk across at the junction, in ConnectedEdge
        /// order: the panel's approach rows and the overlay's highlight use the same list. Without
        /// paths and tracks: a crosswalk only ever crosses a road.</summary>
        public static void CollectApproachEdges(EntityManager em, Entity node, List<Entity> into)
        {
            into.Clear();
            if (node == Entity.Null || !em.HasBuffer<ConnectedEdge>(node)) return;
            CrosswalkPaint.CollectCrossings(em, node, s_crossingScratch);
            var connected = em.GetBuffer<ConnectedEdge>(node, isReadOnly: true);
            for (int i = 0; i < connected.Length; i++)
            {
                Entity edge = connected[i].m_Edge;
                if (!em.HasComponent<Road>(edge)) continue;
                for (int c = 0; c < s_crossingScratch.Count; c++)
                {
                    if (s_crossingScratch[c].road != edge) continue;
                    into.Add(edge);
                    break;
                }
            }
        }

        private static int GetCrosswalkChoice(EntityManager em, Entity node, Entity edge)
        {
            if (!em.HasBuffer<MarkingApproach>(node)) return (int)CrosswalkStyle.GamePaint;
            var setting = CrosswalkPaint.SettingOf(em.GetBuffer<MarkingApproach>(node, isReadOnly: true), edge);
            return (setting.flags & MarkingApproachFlags.HideCrosswalkPaint) != 0 ? kCrosswalkNone : (int)setting.crosswalk;
        }

        private MarkingAutoMode GetAutoMode(Entity node)
            => node != Entity.Null && EntityManager.HasComponent<MarkingNodeSettings>(node)
                ? EntityManager.GetComponentData<MarkingNodeSettings>(node).autoMode
                : MarkingAutoMode.Automatic;

        private void HashMarkingRules(ref Fnv1a h, Entity node)
        {
            h.Add((int)GetAutoMode(node));
            h.Add(AutoMarkingSystem.GlobalOn);
            CollectApproachEdges(EntityManager, node, _markingApproachScratch);
            h.Add(_markingApproachScratch.Count);
            for (int i = 0; i < _markingApproachScratch.Count; i++)
            {
                h.Add(_markingApproachScratch[i]);
                h.Add(GetCrosswalkChoice(EntityManager, node, _markingApproachScratch[i]));
            }
            bool hasDot = _tool.TryGetSourceDot(out var dot);
            h.Add(hasDot);
            if (hasDot) h.Add(_tool.GetShownOffset(dot));
        }

        private void FillMarkingRules(PanelStateVM vm, Entity node)
        {
            vm.autoMode = (int)GetAutoMode(node);
            vm.autoGlobalOn = AutoMarkingSystem.GlobalOn;
            CollectApproachEdges(EntityManager, node, _markingApproachScratch);
            vm.approaches = new ApproachVM[_markingApproachScratch.Count];
            for (int i = 0; i < _markingApproachScratch.Count; i++)
            {
                vm.approaches[i] = new ApproachVM
                {
                    approachIndex = i,
                    crosswalk = GetCrosswalkChoice(EntityManager, node, _markingApproachScratch[i]),
                };
            }
            var styles = _crosswalkClones.Paintable;
            vm.crosswalkStyles = new int[styles.Count];
            for (int i = 0; i < styles.Count; i++) vm.crosswalkStyles[i] = (int)styles[i];
            vm.hasSourceDot = _tool.TryGetSourceDot(out var dot);
            vm.sourceDotOffsetM = vm.hasSourceDot ? _tool.GetShownOffset(dot) : 0f;
        }

        /// <summary>0 automatic, 1 manual. AutoMarkingSystem sees the change through its change
        /// filter and repaints the junction.</summary>
        private void OnSetAutoMode(int mode)
        {
            if (!TryGetSelectedNode("SetAutoMode", out var node)) return;
            var value = mode == 1 ? MarkingAutoMode.Manual : MarkingAutoMode.Automatic;
            if (EntityManager.HasComponent<MarkingNodeSettings>(node))
                EntityManager.SetComponentData(node, new MarkingNodeSettings { autoMode = value });
            else
                EntityManager.AddComponentData(node, new MarkingNodeSettings { autoMode = value });
            log.Debug($"UI: node#{node.Index} markings from traffic rules → {value}");
        }

        /// <summary>Sets the crosswalk paint across one road: the game's own, none or one of TLM's
        /// patterns; the crossing and its pedestrian lane stay. The node is rebuilt so
        /// CrosswalkPaintSystem and AutoMarkingSystem see the change.</summary>
        private void OnSetApproachCrosswalk(int approachIndex, int choice)
        {
            if (!TryGetSelectedNode("SetApproachCrosswalk", out var node)) return;
            if (choice < kCrosswalkNone || choice > (int)CrosswalkStyle.ChessBoard) return;
            CollectApproachEdges(EntityManager, node, _markingApproachScratch);
            if (approachIndex < 0 || approachIndex >= _markingApproachScratch.Count) return;
            Entity edge = _markingApproachScratch[approachIndex];
            if (GetCrosswalkChoice(EntityManager, node, edge) == choice) return;

            if (!EntityManager.HasBuffer<MarkingApproach>(node)) EntityManager.AddBuffer<MarkingApproach>(node);
            var approaches = EntityManager.GetBuffer<MarkingApproach>(node);
            int found = -1;
            for (int i = 0; i < approaches.Length; i++)
                if (approaches[i].edge == edge) { found = i; break; }
            var setting = found >= 0 ? approaches[found] : new MarkingApproach { edge = edge };
            bool none = choice == kCrosswalkNone;
            setting.flags = none ? setting.flags | MarkingApproachFlags.HideCrosswalkPaint : setting.flags & ~MarkingApproachFlags.HideCrosswalkPaint;
            setting.crosswalk = none ? CrosswalkStyle.GamePaint : (CrosswalkStyle)choice;
            if (found >= 0) approaches.RemoveAt(found);
            if (setting.HasSetting) approaches.Add(setting);
            // Settings of roads no longer at the junction go with any edit; those of a road that
            // only lost its crosswalk stay.
            for (int i = approaches.Length - 1; i >= 0; i--)
                if (!LaneConnectorUtils.EdgeMeetsNode(EntityManager, node, approaches[i].edge)) approaches.RemoveAt(i);
            if (approaches.Length == 0) EntityManager.RemoveComponent<MarkingApproach>(node);
            EntityManager.MarkUpdated(node);
            log.Debug($"UI: node#{node.Index} approach {approachIndex} (edge #{edge.Index}) crosswalk → {(none ? "none" : setting.crosswalk.ToString())}");
        }

        private void OnSetHoveredApproach(int approachIndex)
        {
            _uiHoveredApproach = approachIndex;
        }

        /// <summary>Offset of the picked dot, in centimetres from the panel.</summary>
        private void OnSetSourceDotOffset(int centimetres)
        {
            _tool.SetSourceDotOffset(centimetres / 100f);
        }

        /// <summary>Applies an edit to one area's fill and has the node rebuilt: the stripe
        /// keys stay the same when only their geometry changes, so the old stripes must go
        /// with the node's lanes (see MarkingFillEmissionSystem).</summary>
        private void EditAreaFill(string command, int areaIndex, System.Func<MarkingArea, MarkingArea> edit)
        {
            if (!TryGetSelectedBuffer<MarkingArea>(command, out var node, out var areas) || !IsInRange(areas, areaIndex)) return;
            var after = edit(areas[areaIndex]);
            // It can be an island now, or one of another shape.
            if (!_tool.ChangeDrawing(() =>
            {
                var all = EntityManager.GetBuffer<MarkingArea>(node);
                all[areaIndex] = after;
            }, () => EditAreaFill(command, areaIndex, edit))) return;
            if (EntityManager.HasComponent<MarkingAreaTopologyState>(node))
                EntityManager.SetComponentData(node, new MarkingAreaTopologyState { combinedHash = 0 });
            EntityManager.MarkUpdated(node);
            log.Debug($"UI: {command} area#{areaIndex} on node#{node.Index} → kind={after.fillKind} angle={after.fillAngleDeg:0} spacing={after.fillSpacingM:0.0} style={(MarkingStyle)after.fillLineStyle}");
        }

        private void OnSetAreaFillKind(int areaIndex, int kind)
        {
            var value = (MarkingFillKind)math.clamp(kind, 0, (int)MarkingFillKind.Island);
            EditAreaFill("SetAreaFillKind", areaIndex, a =>
            {
                if (value == MarkingFillKind.Island) a.MakeIsland(a.islandSurface);
                a.fillKind = value;
                // Areas from before version 2 of the buffer, or drawn without the defaults.
                if (a.fillSpacingM <= 0f) a.fillSpacingM = MarkingArea.kDefaultFillSpacingM;
                if (a.fillAngleDeg <= 0f) a.fillAngleDeg = MarkingArea.kDefaultFillAngleDeg;
                return a;
            });
        }

        private void OnSetAreaFillAngle(int areaIndex, int degrees)
            => EditAreaFill("SetAreaFillAngle", areaIndex, a => { a.fillAngleDeg = math.clamp(degrees, 10, 170); return a; });

        /// <summary>Spacing in decimetres from the panel.</summary>
        private void OnSetAreaFillSpacing(int areaIndex, int decimetres)
            => EditAreaFill("SetAreaFillSpacing", areaIndex, a =>
            {
                a.fillSpacingM = math.clamp(decimetres / 10f, MarkingArea.kMinFillSpacingM, MarkingArea.kMaxFillSpacingM);
                return a;
            });

        private void OnSetAreaFillLineStyle(int areaIndex, int style)
            => EditAreaFill("SetAreaFillLineStyle", areaIndex, a => { a.fillLineStyle = style; return a; });
    }
}
