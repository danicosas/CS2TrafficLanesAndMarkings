using System;
using TrafficLanesMarkings.Systems.Tool;

namespace TrafficLanesMarkings.Systems.UI
{
    // The guide of a tool: a card with a few lines on what it does, shown by the UI
    // (mods/tool-guide.tsx) the first time the tool is opened, as the first game's Traffic Manager
    // does. A guide counts as seen once it is on screen, and goes away with its button or with the
    // tool. Which guides were seen is kept in the mod settings, not with the city.
    public partial class TLMUISystem
    {
        // ToolKey of the tool whose guide is on screen, or empty.
        private ValueBindingHelper<string> _toolGuide;
        private string _guide = "";
        private string _guideLastTool = "";

        private void CreateGuideBindings()
        {
            _toolGuide = CreateBinding("GetToolGuide", "");
            // The guide's "Got it" button.
            CreateTrigger("CloseToolGuide", () => _guide = "");
        }

        private void RefreshToolGuide()
        {
            var settings = Mod.Settings;
            bool enabled = settings != null && settings.ToolGuidesEnabled;
            string tool = _toolSystem.activeTool is TLMToolSystemBase active ? active.ToolKey : "";
            if (tool != _guideLastTool)
            {
                _guideLastTool = tool;
                _guide = "";
                if (enabled && tool != "" && !IsGuideSeen(settings, tool))
                {
                    _guide = tool;
                    settings.SeenToolGuides = settings.SeenToolGuides == "" ? tool : settings.SeenToolGuides + "," + tool;
                    settings.Apply();
                }
            }
            if (!enabled) _guide = "";
            if (_toolGuide.Value != _guide) _toolGuide.Value = _guide;
        }

        private static bool IsGuideSeen(TLMSetting settings, string tool) => Array.IndexOf(settings.SeenToolGuides.Split(','), tool) >= 0;
    }
}
