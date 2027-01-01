using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;

namespace TrafficLanesMarkings.Systems.UI
{
    // The marking panel's raised islands (MarkingFillKind.Island): the island look for the next fill,
    // and the surface, height, kerb width and corner radius of a drawn one. What an island does to
    // lanes is checked where the drawing changes (MarkingNodeToolSystem.ChangeDrawing).
    public partial class TLMUISystem
    {
        private void CreateMarkingIslandBindings()
        {
            CreateTrigger<int>("SetCurrentIsland", surface => _tool.SetCurrentIsland(surface));
            CreateTrigger<int, int>("SetAreaIslandSurface", OnSetAreaIslandSurface);
            CreateTrigger<int, int>("SetAreaIslandHeight", OnSetAreaIslandHeight);
            CreateTrigger<int, int>("SetAreaKerbWidth", OnSetAreaKerbWidth);
            CreateTrigger<int, int>("SetAreaCornerRadius", OnSetAreaCornerRadius);
            // The names in the message of the tool that is open (TLMToolSystemBase.MessageDetail).
            CreateBinding("GetMessageDetail", () => _toolSystem.activeTool is TLMToolSystemBase tool ? tool.MessageDetail : "");
        }

        private void OnSetAreaIslandSurface(int areaIndex, int surface)
        {
            if (surface < 0 || surface > (int)IslandSurface.Cliff) return;
            EditAreaFill("SetAreaIslandSurface", areaIndex, a => { a.MakeIsland((IslandSurface)surface); return a; });
        }

        // The lengths come from the panel in centimetres.

        private void OnSetAreaIslandHeight(int areaIndex, int centimetres)
            => EditAreaFill("SetAreaIslandHeight", areaIndex, a =>
            {
                a.islandHeightM = math.clamp(centimetres / 100f, MarkingArea.kMinIslandHeightM, MarkingArea.kMaxIslandHeightM);
                return a;
            });

        private void OnSetAreaKerbWidth(int areaIndex, int centimetres)
            => EditAreaFill("SetAreaKerbWidth", areaIndex, a =>
            {
                a.kerbWidthM = math.clamp(centimetres / 100f, 0f, MarkingArea.kMaxKerbWidthM);
                return a;
            });

        private void OnSetAreaCornerRadius(int areaIndex, int centimetres)
            => EditAreaFill("SetAreaCornerRadius", areaIndex, a =>
            {
                a.cornerRadiusM = math.clamp(centimetres / 100f, 0f, MarkingArea.kMaxCornerRadiusM);
                return a;
            });
    }
}
