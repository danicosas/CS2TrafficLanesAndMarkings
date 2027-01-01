using System;
using System.Collections.Generic;
using Unity.Entities;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    /// <summary>The Roundabout builder window; mirrored by RoundaboutVM in hooks/useRoundabout.ts.
    /// <c>radius</c>: metres; <c>road</c>: an id of the list GetRingRoads, or -1 for the suggested
    /// type; <c>suggested</c>: the name of that type, empty while no junction is under the cursor or
    /// picked; <c>followGround</c>: the ring lies on the ground instead of level; <c>leftOut</c>:
    /// tool keys of the parts the last roundabout did not get because they are switched off;
    /// <c>noLanes</c>: those it did not get because TLM does not build the lanes;
    /// <c>skipped</c>: the rules left out at some of its junctions; <c>noRoomForApron</c>: the road
    /// of its ring has no room for the painted apron.</summary>
    public class RoundaboutVM
    {
        public bool active;
        public int radius;
        public int road = -1;
        public string suggested = "";
        public bool followGround;
        public string[] leftOut = Array.Empty<string>();
        public LeftOutVM noLanes = new LeftOutVM();
        public AdjustSkipVM[] skipped = Array.Empty<AdjustSkipVM>();
        public bool noRoomForApron;
    }

    // The Roundabout builder window (mods/roundabout-panel.tsx): the radius, the height and the road
    // type of the ring, and where the player dragged the window. The choices live in
    // RoundaboutToolSystem; the window position is kept in the settings like the Speed Limits
    // window's.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<RoundaboutVM> _roundabout;
        private ValueBindingHelper<ToolboxLayoutVM> _roundaboutLayout;
        private ValueBindingHelper<RoadTypeVM[]> _ringRoads;
        private RoundaboutToolSystem _roundaboutTool;
        private RoundaboutSetupSystem _roundaboutSetup;
        // Which state of the tool's list the window has.
        private int _ringRoadsRevision;
        private ulong _lastRoundaboutHash;

        private void CreateRoundaboutBindings()
        {
            _roundaboutTool = World.GetOrCreateSystemManaged<RoundaboutToolSystem>();
            _roundaboutSetup = World.GetOrCreateSystemManaged<RoundaboutSetupSystem>();
            _roundabout = CreateBinding("GetRoundabout", new RoundaboutVM());
            _roundaboutLayout = CreateBinding("GetRoundaboutLayout", ParseSpeedPaletteLayout(Mod.Settings?.RoundaboutLayout));
            _ringRoads = CreateBinding("GetRingRoads", Array.Empty<RoadTypeVM>());
            CreateTrigger<int>("SetRoundaboutRadius", metres => _roundaboutTool.SetRadius(metres));
            CreateTrigger<int>("SetRoundaboutRoad", id => _roundaboutTool.SetRoad(FindRingRoad(id)));
            CreateTrigger<bool>("SetRoundaboutFollowGround", follow => _roundaboutTool.SetFollowGround(follow));
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetRoundaboutLayout", OnSetRoundaboutLayout);
        }

        /// <summary>The road type with that id. Entity.Null, which stands for the suggested one, for
        /// an id that is not in the list, such as -1.</summary>
        private Entity FindRingRoad(int id)
        {
            var roads = _roundaboutTool.RoadChoices;
            for (int i = 0; i < roads.Count; i++)
                if (roads[i].prefab.Index == id) return roads[i].prefab;
            return Entity.Null;
        }

        private void OnSetRoundaboutLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = Math.Max(0, x), y = Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.RoundaboutLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _roundaboutLayout.Value = vm;
        }

        private void RefreshRoundabout()
        {
            var tool = _roundaboutTool;
            bool active = tool.IsActive;
            var h = Fnv1a.Create();
            h.Add(active);
            if (active)
            {
                RefreshRingRoads();
                h.Add(tool.Radius);
                h.Add(tool.PickedRoad.Index);
                h.Add(tool.SuggestedRoad.Index);
                h.Add(tool.FollowGround);
                h.Add(_ringRoadsRevision);
                List<string> leftOut = _roundaboutSetup.LeftOut;
                for (int i = 0; i < leftOut.Count; i++) h.Add(leftOut[i].GetHashCode());
                foreach (var skip in _roundaboutSetup.Skipped)
                {
                    h.Add((int)skip.Key);
                    h.Add(skip.Value);
                }
                h.Add(_roundaboutSetup.NoRoomForApron);
            }
            if (h.Value == _lastRoundaboutHash) return;
            _lastRoundaboutHash = h.Value;

            var vm = new RoundaboutVM { active = active };
            if (active)
            {
                vm.radius = tool.Radius;
                if (tool.PickedRoad != Entity.Null) vm.road = tool.PickedRoad.Index;
                vm.suggested = tool.SuggestedRoad == Entity.Null ? "" : tool.RoadChoices.Find(road => road.prefab == tool.SuggestedRoad).name ?? "";
                vm.followGround = tool.FollowGround;
                vm.leftOut = PartsSwitchedOff(_roundaboutSetup.LeftOut);
                vm.noLanes = PartsWithoutLanes(_roundaboutSetup.LeftOut);
                vm.skipped = DescribeSkips(_roundaboutSetup.Skipped);
                vm.noRoomForApron = _roundaboutSetup.NoRoomForApron;
            }
            _roundabout.Value = vm;
        }

        private void RefreshRingRoads()
        {
            if (_ringRoadsRevision == _roundaboutTool.RoadsRevision) return;
            _ringRoadsRevision = _roundaboutTool.RoadsRevision;
            var roads = _roundaboutTool.RoadChoices;
            var vms = new RoadTypeVM[roads.Count];
            for (int i = 0; i < vms.Length; i++)
                vms[i] = new RoadTypeVM { id = roads[i].prefab.Index, name = roads[i].name, icon = roads[i].icon };
            _ringRoads.Value = vms;
        }
    }
}
