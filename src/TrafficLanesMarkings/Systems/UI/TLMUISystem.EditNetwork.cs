using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The Edit Network window (mods/edit-network-panel.tsx): add or remove node, and where the
    // player dragged the window. The mode lives in EditNetworkToolSystem; the window position is
    // kept in the settings like the Speed Limits window's.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<EditNetworkVM> _editNetwork;
        private ValueBindingHelper<ToolboxLayoutVM> _editNetworkLayout;
        private EditNetworkToolSystem _editTool;
        private ulong _lastEditNetworkHash;

        private void CreateEditNetworkBindings()
        {
            _editTool = World.GetOrCreateSystemManaged<EditNetworkToolSystem>();
            _editNetwork = CreateBinding("GetEditNetwork", new EditNetworkVM());
            _editNetworkLayout = CreateBinding("GetEditNetworkLayout", ParseSpeedPaletteLayout(Mod.Settings?.EditNetworkLayout));
            CreateTrigger<bool>("SetEditNetworkRemoveMode", remove => _editTool.SetRemoveMode(remove));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetEditNetworkLayout", OnSetEditNetworkLayout);
        }

        private void OnSetEditNetworkLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = System.Math.Max(0, x), y = System.Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.EditNetworkLayout = $"{vm.x},{vm.y}";
                Mod.Settings.Apply();
            }
            _editNetworkLayout.Value = vm;
        }

        private void RefreshEditNetwork()
        {
            bool active = _editTool.IsActive;
            var h = Fnv1a.Create();
            h.Add(active);
            h.Add(active && _editTool.RemoveMode);
            if (h.Value == _lastEditNetworkHash) return;
            _lastEditNetworkHash = h.Value;
            _editNetwork.Value = new EditNetworkVM { active = active, removeMode = active && _editTool.RemoveMode };
        }
    }
}
