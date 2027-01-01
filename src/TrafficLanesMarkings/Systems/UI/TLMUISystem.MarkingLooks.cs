using System.Collections.Generic;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Topology;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>A line style as the panel offers it: its settings with the values it is drawn with by
    /// itself (LineLooks.ToText).</summary>
    public class LineStyleVM
    {
        public int style;
        public string settings = "";
    }

    // The colour, width and settings of a line: the panel sends a whole look as text
    // (LineLooks.ToText), of the next lines, of a drawn line or, in the MarkingRoads part, of one of
    // the game's lines along a road.
    public partial class TLMUISystem
    {
        private void CreateMarkingLookBindings()
        {
            var styles = new LineStyleVM[LineLooks.StyleCount];
            for (int i = 0; i < styles.Length; i++) styles[i] = new LineStyleVM { style = i, settings = LineLooks.ToText(LineLooks.DefaultsOf(i)) };
            CreateBinding("GetLineStyles", styles);
            CreateTrigger<string>("SetCurrentLook", OnSetCurrentLook);
            CreateTrigger<int, string>("SetLineLook", OnSetLineLook);
        }

        /// <summary>A look from the panel, for a line painted in these styles.</summary>
        private static bool TryReadLook(string command, string text, out MarkingLineLook look, params int[] styles)
        {
            if (LineLooks.TryParse(text, out look))
            {
                look = LineLooks.Tidy(look, styles);
                return true;
            }
            log.Warn($"{command} ignored — '{text}' is not a line's look");
            return false;
        }

        private void OnSetCurrentLook(string text)
        {
            if (TryReadLook("SetCurrentLook", text, out var look, (int)_tool.CurrentStyle)) _tool.SetCurrentLook(look);
        }

        /// <summary>Sets the look of a drawn line, for all its parts.</summary>
        private void OnSetLineLook(int lineIndex, string text)
        {
            if (!TryGetSelectedBuffer<MarkingLine>("SetLineLook", out var node, out var lines) || !IsInRange(lines, lineIndex)) return;
            var line = lines[lineIndex];
            // A part can be painted in a style of its own.
            var styles = new List<int> { line.style };
            if (EntityManager.HasBuffer<MarkingSegment>(node))
            {
                foreach (var part in EntityManager.GetBuffer<MarkingSegment>(node, isReadOnly: true))
                    if (part.lineIndex == lineIndex) styles.Add(part.style);
            }
            if (!TryReadLook("SetLineLook", text, out line.look, styles.ToArray())) return;
            lines[lineIndex] = line;
            // As for another style (OnSetLineStyle): the parts stay, and the line is painted again.
            if (EntityManager.HasComponent<MarkingTopologyState>(node))
                EntityManager.SetComponentData(node, new MarkingTopologyState { linesHash = 0 });
            EntityManager.MarkUpdated(node);
            log.Debug($"UI: set line#{lineIndex} look → '{LineLooks.ToText(line.look)}'");
        }
    }
}
