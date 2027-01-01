using System;
using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The Edit Network window (mods/edit-network-panel.tsx): the mode, what Connect, Parallel and
    // Split node build, the button that takes an arrangement back, and where the player dragged the window. The choices live in EditNetworkToolSystem; the window
    // position is kept in the settings like the Speed Limits window's.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<EditNetworkVM> _editNetwork;
        private ValueBindingHelper<ToolboxLayoutVM> _editNetworkLayout;
        private ValueBindingHelper<RoadTypeVM[]> _roadTypes;
        private EditNetworkToolSystem _editTool;
        private PrefabSystem _roadPrefabs;
        private EntityQuery _roadTypeQuery;
        // What the window's list of road types was last filled with; empty until Connect,
        // Parallel or Split node is first opened.
        private List<RoadTypeChoice> _roadChoices = new List<RoadTypeChoice>();
        private bool _roadListShown;
        private ulong _lastEditNetworkHash;

        private void CreateEditNetworkBindings()
        {
            _editTool = World.GetOrCreateSystemManaged<EditNetworkToolSystem>();
            _roadPrefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            _roadTypeQuery = GetEntityQuery(RoadTypeList.Roads);
            _editNetwork = CreateBinding("GetEditNetwork", new EditNetworkVM());
            _editNetworkLayout = CreateBinding("GetEditNetworkLayout", ParseSpeedPaletteLayout(Mod.Settings?.EditNetworkLayout));
            _roadTypes = CreateBinding("GetRoadTypes", Array.Empty<RoadTypeVM>());
            CreateTrigger<int>("SetEditNetworkMode", mode => _editTool.SetMode((EditNetworkMode)mode));
            CreateTrigger<int>("SetConnectShape", shape => _editTool.SetConnectShape((ConnectShape)shape));
            CreateTrigger<int>("SetConnectLoopRadius", metres => _editTool.SetLoopRadius(metres));
            CreateTrigger<bool>("SetConnectLoopOtherSide", otherSide => _editTool.SetLoopOtherSide(otherSide));
            CreateTrigger<int>("SetConnectRoad", id => _editTool.SetConnectRoad(FindRoadChoice(id)));
            CreateTrigger<int>("SetParallelDistance", metres => _editTool.SetParallelDistance(metres));
            CreateTrigger<bool>("SetParallelLeft", left => _editTool.SetParallelLeft(left));
            CreateTrigger<int>("SetParallelRoad", id => _editTool.SetParallelRoad(FindRoadChoice(id)));
            CreateTrigger<int>("SetSplitRoad", id => _editTool.SetSplitRoad(FindRoadChoice(id)));
            CreateTrigger("UndoArrange", () => _editTool.RequestUndoArrange());
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetEditNetworkLayout", OnSetEditNetworkLayout);
        }

        /// <summary>The road type with that id. Entity.Null, which stands for none picked, for an
        /// id that is not in the list, such as -1.</summary>
        private Entity FindRoadChoice(int id)
        {
            for (int i = 0; i < _roadChoices.Count; i++)
                if (_roadChoices[i].prefab.Index == id) return _roadChoices[i].prefab;
            return Entity.Null;
        }

        private void OnSetEditNetworkLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = System.Math.Max(0, x), y = System.Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.EditNetworkLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _editNetworkLayout.Value = vm;
        }

        private void RefreshEditNetwork()
        {
            bool active = _editTool.IsActive;
            RefreshRoadTypes(active && (_editTool.Mode == EditNetworkMode.Connect || _editTool.Mode == EditNetworkMode.Parallel || _editTool.Mode == EditNetworkMode.SplitNode));

            var vm = new EditNetworkVM { active = active };
            if (active)
            {
                vm.mode = (int)_editTool.Mode;
                vm.shape = (int)_editTool.ConnectShape;
                vm.loopRadius = _editTool.LoopRadius;
                vm.loopOtherSide = _editTool.LoopOtherSide;
                if (_editTool.ConnectRoad != Entity.Null) vm.road = _editTool.ConnectRoad.Index;
                vm.parallelDistance = _editTool.ParallelDistance;
                vm.parallelLeft = _editTool.ParallelLeft;
                if (_editTool.ParallelRoad != Entity.Null) vm.parallelRoad = _editTool.ParallelRoad.Index;
                if (_editTool.SplitRoad != Entity.Null) vm.splitRoad = _editTool.SplitRoad.Index;
                vm.canUndoArrange = _editTool.CanUndoArrange;
            }
            var h = Fnv1a.Create();
            h.Add(vm.active);
            h.Add(vm.mode);
            h.Add(vm.shape);
            h.Add(vm.loopRadius);
            h.Add(vm.loopOtherSide);
            h.Add(vm.road);
            h.Add(vm.parallelDistance);
            h.Add(vm.parallelLeft);
            h.Add(vm.parallelRoad);
            h.Add(vm.splitRoad);
            h.Add(vm.canUndoArrange);
            if (h.Value == _lastEditNetworkHash) return;
            _lastEditNetworkHash = h.Value;
            _editNetwork.Value = vm;
        }

        /// <summary>Reads the road types anew each time their list comes on screen: the player
        /// unlocks roads, and road packs add some. A picked type that is not offered any more,
        /// such as one still locked in the city loaded now, goes back to that of the
        /// first end, the stretch or the widest road that moves.</summary>
        private void RefreshRoadTypes(bool shown)
        {
            if (shown == _roadListShown) return;
            _roadListShown = shown;
            if (!shown) return;
            _roadChoices = RoadTypeList.Collect(EntityManager, _roadPrefabs, _roadTypeQuery);
            if (!_roadChoices.Exists(road => road.prefab == _editTool.ConnectRoad)) _editTool.SetConnectRoad(Entity.Null);
            if (!_roadChoices.Exists(road => road.prefab == _editTool.ParallelRoad)) _editTool.SetParallelRoad(Entity.Null);
            if (!_roadChoices.Exists(road => road.prefab == _editTool.SplitRoad)) _editTool.SetSplitRoad(Entity.Null);
            var vms = new RoadTypeVM[_roadChoices.Count];
            for (int i = 0; i < vms.Length; i++)
                vms[i] = new RoadTypeVM { id = _roadChoices[i].prefab.Index, name = _roadChoices[i].name, icon = _roadChoices[i].icon };
            _roadTypes.Value = vms;
        }
    }
}
