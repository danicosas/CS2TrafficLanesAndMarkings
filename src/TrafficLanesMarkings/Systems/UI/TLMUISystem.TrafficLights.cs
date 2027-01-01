using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.UI
{
    // The Timed Traffic Lights window (mods/traffic-lights-panel.tsx): the selected
    // junction's program, its run state and the measurement of the adaptive timing. What
    // the player picks lives in TimedTrafficLightToolSystem; the program in the node's
    // components. This publishes both and passes the window's buttons on to the tool.
    public partial class TLMUISystem
    {
        private ValueBindingHelper<TimedLightsVM> _timedLights;
        private ValueBindingHelper<ToolboxLayoutVM> _timedLightsLayout;
        private ulong _lastTimedLightsHash;
        private TimedTrafficLightToolSystem _timedTool;
        private SignalHeadSystem _signalHeads;
        private readonly List<Entity> _groupScratch = new List<Entity>();
        private readonly List<SignalApproach> _approachScratch = new List<SignalApproach>();
        private readonly List<TurnLight> _turnLightScratch = new List<TurnLight>();

        private void CreateTrafficLightBindings()
        {
            _timedTool = World.GetOrCreateSystemManaged<TimedTrafficLightToolSystem>();
            _signalHeads = World.GetOrCreateSystemManaged<SignalHeadSystem>();
            _timedLights = CreateBinding("GetTimedLights", new TimedLightsVM());
            _timedLightsLayout = CreateBinding("GetTimedLightsLayout", ParseSpeedPaletteLayout(Mod.Settings?.TimedLightsLayout));
            CreateTrigger<int>("TlCreate", preset => _timedTool.CreateProgram((TrafficLightPreset)preset));
            CreateTrigger("TlConvert", () => _timedTool.ConvertManual());
            CreateTrigger<int>("TlSelectStep", index => _timedTool.SelectStep(index));
            CreateTrigger<bool>("TlSetFollow", on => _timedTool.SetFollow(on));
            CreateTrigger<bool>("TlAddStep", scramble => _timedTool.AddStep(scramble));
            CreateTrigger<int>("TlRemoveStep", index => _timedTool.RemoveStep(index));
            CreateTrigger<int, int>("TlMoveStep", (index, direction) => _timedTool.MoveStep(index, direction));
            CreateTrigger<int, string>("TlRenameStep", (index, name) => _timedTool.RenameStep(index, name));
            CreateTrigger<int, int, int>("TlSetStepTimes", (index, min, max) => _timedTool.SetStepTimes(index, min, max));
            CreateTrigger<int, int>("TlSetStepChange", (index, change) => _timedTool.SetStepChange(index, (TrafficLightStepChange)change));
            // In thousandths, as whole numbers.
            CreateTrigger<int, int>("TlSetStepSensitivity", (index, thousandths) => _timedTool.SetStepSensitivity(index, thousandths / 1000f));
            CreateTrigger("TlSetCrossingsAuto", () => _timedTool.SetCrossingsAuto());
            // SignalVehicles: Buses or Trams.
            CreateTrigger<int, bool>("TlSetOwnLights", (vehicles, on) => _timedTool.SetOwnLights((SignalVehicles)vehicles, on));
            CreateTrigger<bool>("TlSetRunning", on => _timedTool.SetRunning(on));
            CreateTrigger<bool>("TlSetTest", on => _timedTool.SetTest(on));
            CreateTrigger("TlSkip", () => _timedTool.Skip());
            CreateTrigger<bool>("TlSetGroupMode", on => _timedTool.SetGroupMode(on));
            CreateTrigger("TlLeaveGroup", () => _timedTool.LeaveGroup());
            CreateTrigger("TlCopy", () => _timedTool.Copy());
            CreateTrigger("TlPaste", () => _timedTool.Paste());
            CreateTrigger<int>("TlRotate", direction => _timedTool.Rotate(direction));
            CreateTrigger("TlRemove", () => _timedTool.RemoveProgram());
            // Sent once when a drag of the window ends.
            CreateTrigger<int, int>("SetTimedLightsLayout", OnSetTimedLightsLayout);
        }

        /// <summary>Stores the window position in UI pixels, as the Speed Limits window does.</summary>
        private void OnSetTimedLightsLayout(int x, int y)
        {
            var vm = new ToolboxLayoutVM { x = System.Math.Max(0, x), y = System.Math.Max(0, y) };
            if (Mod.Settings != null)
            {
                Mod.Settings.TimedLightsLayout = PlaceText(vm);
                Mod.Settings.Apply();
            }
            _timedLightsLayout.Value = vm;
        }

        private void RefreshTimedLights()
        {
            var tool = _timedTool;
            bool active = tool != null && tool.IsActive;
            Entity node = active ? tool.Selected : Entity.Null;
            var em = EntityManager;
            bool selected = node != Entity.Null && em.Exists(node);

            var h = Fnv1a.Create();
            h.Add(active);
            h.Add(selected);
            if (selected)
            {
                h.Add(node);
                h.Add(tool.Revision);
                h.Add(tool.EditStep);
                h.Add(tool.Follow);
                // Ends on its own after a few seconds, which the next frame's hash picks up.
                h.Add(tool.RemoveArmed);
                h.Add(tool.GroupMode);
                h.Add(tool.Clipboard != null);
                h.Add(TlmBuildsLanes());
                // The traffic lights on the posts follow an edit a moment later.
                h.Add(_signalHeads.Version);
                if (TrafficLightProgramUtils.HasProgram(em, node))
                {
                    var program = TrafficLightProgramUtils.Get(em, node);
                    var timeline = TrafficLightProgramUtils.Get(em, TrafficLightProgramUtils.LeaderOf(em, node));
                    h.Add((int)program.kind);
                    h.Add((int)timeline.flags);
                    h.Add(timeline.step);
                    h.Add(timeline.nextStep);
                    h.Add((int)timeline.phase);
                    // Tenths of a second: enough for the clock in the window.
                    h.Add(timeline.frames / (TrafficLightProgramSystem.kFramesPerSecond / 10));
                    h.Add(timeline.wait);
                    h.Add(timeline.flow);
                }
            }
            if (h.Value == _lastTimedLightsHash) return;
            _lastTimedLightsHash = h.Value;
            _timedLights.Value = selected ? BuildTimedLights(node) : new TimedLightsVM { active = active };
        }

        /// <summary>False while the game's or another mod's lane system builds the lanes: nothing
        /// that CustomLaneSystem applies works then. The pedestrian crossings of a level crossing get
        /// no lights, for example (CustomLaneSystem.LevelCrossing.cs).</summary>
        internal static bool TlmBuildsLanes()
        {
            var lanes = World.DefaultGameObjectInjectionWorld?.GetExistingSystemManaged<CustomLaneSystem>();
            return lanes != null && lanes.Enabled;
        }

        private TimedLightsVM BuildTimedLights(Entity node)
        {
            var em = EntityManager;
            var tool = _timedTool;
            var vm = new TimedLightsVM
            {
                active = true,
                selected = true,
                editStep = tool.EditStep,
                groupMode = tool.GroupMode,
                hasClipboard = tool.Clipboard != null,
            };
            TrafficLightProgramUtils.CollectApproaches(em, node, _approachScratch);
            vm.approaches = _approachScratch.Count;
            vm.trains = TrafficLightProgramUtils.RailCount(_approachScratch) > 0;
            vm.trainsUnlit = vm.trains && !TlmBuildsLanes();
            vm.canPaste = TrafficLightProgramUtils.CanPaste(em, node, tool.Clipboard);
            if (!TrafficLightProgramUtils.HasProgram(em, node)) return vm;

            var program = TrafficLightProgramUtils.Get(em, node);
            vm.state = program.kind == TrafficLightProgramKind.Manual ? "manual" : "timed";
            if (program.kind != TrafficLightProgramKind.Timed) return vm;

            Entity leader = TrafficLightProgramUtils.LeaderOf(em, node);
            var timeline = TrafficLightProgramUtils.Get(em, leader);
            TrafficLightProgramUtils.CollectGroup(em, leader, _groupScratch);
            vm.groupSize = _groupScratch.Count;
            vm.inGroup = _groupScratch.Count > 1;
            vm.running = (timeline.flags & TrafficLightProgramFlags.Running) != 0;
            vm.test = (timeline.flags & TrafficLightProgramFlags.Test) != 0;
            vm.follow = tool.Follow && (vm.running || vm.test);
            vm.removeArmed = tool.RemoveArmed;
            vm.currentStep = timeline.step == TrafficLightProgram.kSnapshotStep ? -1 : timeline.step;
            vm.nextStep = timeline.nextStep;
            vm.phase = (int)timeline.phase;
            vm.elapsed = timeline.frames / (float)TrafficLightProgramSystem.kFramesPerSecond;
            vm.wait = timeline.wait;
            vm.flow = timeline.flow;

            var steps = em.GetBuffer<TrafficLightStep>(node, isReadOnly: true);
            if (vm.currentStep >= 0 && vm.currentStep < steps.Length && timeline.phase == TrafficLightPhase.Green)
            {
                var current = steps[vm.currentStep];
                vm.ending = current.maxSeconds > current.minSeconds && vm.elapsed >= current.minSeconds && StepChange.IsMet(current, vm.wait, vm.flow);
            }
            for (int a = 0; a < _approachScratch.Count; a++) vm.crossings |= (_approachScratch[a].movements & SignalMovements.Pedestrian) != 0;
            vm.crossingsAuto = TrafficLightProgramUtils.AreCrossingsAuto(em, node, _approachScratch);
            (vm.busRoads, vm.busOwn) = TrafficLightProgramUtils.CountOwnLights(em, node, _approachScratch, SignalVehicles.Buses);
            (vm.tramRoads, vm.tramOwn) = TrafficLightProgramUtils.CountOwnLights(em, node, _approachScratch, SignalVehicles.Trams);
            for (int a = 0; a < _approachScratch.Count; a++) vm.tramsShareLane |= _approachScratch[a].tramsShareLane;
            vm.turnRoads = math.countbits(TrafficLightProgramUtils.CollectTurnLights(em, node, _approachScratch, _turnLightScratch));
            vm.addedLights = _signalHeads.AddedAt(node);
            vm.turnsShare = _signalHeads.IsIncompleteAt(node);
            var shown = TrafficLightProgramUtils.ShownLights(em, node, _approachScratch, tool.LeftHandTraffic);
            vm.steps = new TimedStepVM[steps.Length];
            for (int i = 0; i < steps.Length; i++)
            {
                int green = 0;
                var lights = shown[i];
                for (int l = 0; l < lights.Length; l++)
                {
                    green += math.countbits((int)(lights[l].green.cars & SignalMovements.All));
                    if (lights[l].Owns(SignalVehicles.Buses)) green += math.countbits((int)lights[l].green.buses);
                    if (lights[l].Owns(SignalVehicles.Trams)) green += math.countbits((int)lights[l].green.trams);
                }
                vm.steps[i] = new TimedStepVM
                {
                    name = steps[i].name.ToString(),
                    min = steps[i].minSeconds,
                    max = steps[i].maxSeconds,
                    green = green,
                    change = (int)steps[i].change,
                    sensitivity = steps[i].sensitivity,
                };
            }
            return vm;
        }
    }
}
