using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The Junction Shape window (mods/junction-shape-panel.tsx): the road ends of the selected
    // junction with their values, and where the player dragged the window. The selection lives in
    // JunctionShapeToolSystem, which also carries out what the window's buttons ask for; the
    // window position is kept in the settings like the Speed Limits window's.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<JunctionShapeVM> _junctionShape;
        private ValueBindingHelper<ToolboxLayoutVM> _junctionShapeLayout;
        private JunctionShapeToolSystem _shapeTool;
        private ulong _lastJunctionShapeHash;

        private void CreateJunctionShapeBindings()
        {
            _shapeTool = World.GetOrCreateSystemManaged<JunctionShapeToolSystem>();
            _junctionShape = CreateBinding("GetJunctionShape", new JunctionShapeVM());
            _junctionShapeLayout = CreateBinding("GetJunctionShapeLayout", ParseSpeedPaletteLayout(Mod.Settings?.JunctionShapeLayout));
            // Road (JunctionShapeEndVM.id), value (RoadEndValue), and what it becomes in tenths of
            // a metre, degree or percent, or of the number of a RoadEndLevel.
            CreateTrigger<int, int, int>("SetRoadEndValue", (road, kind, tenths) => _shapeTool.SetValue(road, (RoadEndValue)kind, tenths / 10f));
            CreateTrigger("ResetJunctionShape", () => _shapeTool.RequestReset());
            // A JunctionTypeKind.
            CreateTrigger<int>("SetJunctionType", kind => _shapeTool.RequestType((JunctionTypeKind)kind));
            // A JunctionShapeAction; the roads it is for are the ones selected with the second.
            CreateTrigger<int>("RunJunctionShapeAction", action => _shapeTool.Request((JunctionShapeAction)action));
            CreateTrigger<int>("PickRoadEnd", road => _shapeTool.TogglePick(road));
            CreateTrigger<int>("SetHoveredRoadEnd", road => _shapeTool.SetHoveredRow(road));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetJunctionShapeLayout", OnSetJunctionShapeLayout);
        }

        private void OnSetJunctionShapeLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = System.Math.Max(0, x), y = System.Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.JunctionShapeLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _junctionShapeLayout.Value = vm;
        }

        private void RefreshJunctionShape()
        {
            bool active = _shapeTool.IsActive;
            var ends = _shapeTool.Ends;
            var rights = _shapeTool.Rights;
            var h = Fnv1a.Create();
            h.Add(active);
            if (active)
            {
                h.Add(_shapeTool.Selected);
                h.Add((int)_shapeTool.NodeType);
                h.Add(_shapeTool.NodeTypeChosen);
                for (int i = 0; i < _shapeTool.NodeTypes.Count; i++) h.Add((int)_shapeTool.NodeTypes[i]);
                h.Add(rights.offset);
                h.Add(rights.rotation);
                h.Add(rights.shape);
                h.Add(rights.level);
                h.Add(ends.Count);
                for (int i = 0; i < ends.Count; i++)
                {
                    h.Add(ends[i].edge);
                    h.Add((int)ends[i].locked);
                    h.Add(ends[i].values.offset);
                    h.Add(ends[i].values.shift);
                    h.Add(ends[i].values.rotation);
                    h.Add(ends[i].distance);
                    h.Add(ends[i].minOffset);
                    h.Add(ends[i].maxOffset);
                    h.Add((int)ends[i].values.level);
                    h.Add(ends[i].slope);
                    h.Add(ends[i].baseSlope);
                    h.Add(ends[i].canMeet);
                    h.Add(ends[i].values.stretch);
                    h.Add(ends[i].values.twist);
                    h.Add(PickedAs(ends[i].edge));
                }
            }
            if (h.Value == _lastJunctionShapeHash) return;
            _lastJunctionShapeHash = h.Value;

            var vm = new JunctionShapeVM
            {
                active = active,
                changed = active && _shapeTool.NodeTypeChosen,
                type = (int)_shapeTool.NodeType,
                types = new int[active ? _shapeTool.NodeTypes.Count : 0],
                canRotate = rights.rotation,
                canShape = rights.shape,
                canLevel = rights.level,
                ends = new JunctionShapeEndVM[active ? ends.Count : 0],
            };
            for (int i = 0; i < vm.types.Length; i++) vm.types[i] = (int)_shapeTool.NodeTypes[i];
            for (int i = 0; i < vm.ends.Length; i++)
            {
                var end = ends[i];
                bool offsetSet = end.values.offset > 0f;
                vm.ends[i] = new JunctionShapeEndVM
                {
                    id = end.edge.Index,
                    locked = end.locked == RoadEndLock.Owned ? "owned" : (end.locked == RoadEndLock.Fixed ? "fixed" : ""),
                    // At the end of a road there is no junction to sit back from, as in the first
                    // game's Node Controller.
                    hasOffset = rights.offset && (ends.Count > 1 || offsetSet),
                    offsetSet = offsetSet,
                    offset = end.distance,
                    minOffset = end.minOffset,
                    maxOffset = end.maxOffset,
                    shift = end.values.shift,
                    rotation = end.values.rotation,
                    picked = PickedAs(end.edge),
                    level = (int)end.values.level,
                    canMeet = end.canMeet,
                    slope = end.slope,
                    baseSlope = end.baseSlope,
                    stretch = 100f + end.values.stretch,
                    twist = end.values.twist,
                };
                vm.changed |= !end.values.IsDefault;
            }
            _junctionShape.Value = vm;
        }

        /// <summary>1 or 2 for a road selected in the window, 0 for the others.</summary>
        private int PickedAs(Entity road)
        {
            var picked = _shapeTool.Picked;
            for (int i = 0; i < picked.Count; i++)
            {
                if (picked[i] == road) return i + 1;
            }
            return 0;
        }
    }
}
