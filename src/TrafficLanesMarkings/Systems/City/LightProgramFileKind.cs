using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Net;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Signals;
using TrafficLanesMarkings.Utilities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Manual and Timed Traffic Lights in a <see cref="CityFile"/>, one entry per junction: the
    /// junctions and roads as in <see cref="TrafficRules"/>, then for each program
    ///   program NODE manual|timed 0|1 LEADER ROADS      1: it runs; LEADER is the junction whose
    ///                                                   group it is in, -1 for its own; ROADS is
    ///                                                   how many roads the junction has
    ///   step MIN MAX CHANGE SENSITIVITY NAME            as <see cref="TrafficLightStep"/>, in
    ///                                                   order; the name can be missing
    ///   light EDGE STEP CARS BUSES TRAMS OWN            as <see cref="TrafficLightStepLight"/>
    /// The numbers behind CHANGE and those of a light are TLM's own saved enums.
    ///
    /// A program goes on as a copy is pasted (TrafficLightProgramUtils.PasteSaved), so the junction
    /// needs traffic lights and the same roads. It takes the place of the one that is there, and
    /// the junction leaves the group it is in; the file's groups are formed again as the tool forms
    /// them.
    /// </summary>
    internal sealed class LightProgramFileKind : ICityFileKind
    {
        private const string kProgram = "program";
        private const string kStep = "step";
        private const string kLight = "light";
        private const string kManual = "manual";
        private const string kTimed = "timed";

        public string Key => "programs";
        public int Version => 1;
        public bool TiedToPlace => true;

        public int Collect(CityFileContext context, StringBuilder text)
        {
            EntityManager em = context.em;
            var places = new TrafficRules();
            var records = new StringBuilder();
            var approaches = new List<SignalApproach>();
            int count = 0, unread = 0;
            using var nodes = context.Find(new[] { ComponentType.ReadOnly<Node>(), ComponentType.ReadOnly<TrafficLightProgram>() });
            // Leaders first: a member joins a group that is there.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    Entity node = nodes[i];
                    Entity leader = TrafficLightProgramUtils.LeaderOf(em, node);
                    if (leader == node != (pass == 0)) continue;
                    if (!TrafficLightProgramUtils.CollectApproaches(em, node, approaches))
                    {
                        unread++;
                        continue;
                    }
                    TrafficLightProgram program = TrafficLightProgramUtils.Get(em, node);
                    bool manual = program.kind == TrafficLightProgramKind.Manual;
                    bool running = !manual && TrafficLightProgramUtils.Get(em, leader).Has(TrafficLightProgramFlags.Running);
                    records.Append(kProgram).Append(' ').Append(places.NodeId(em, node)).Append(' ').Append(manual ? kManual : kTimed)
                        .Append(' ').Append(running ? 1 : 0).Append(' ').Append(leader == node ? -1 : places.NodeId(em, leader))
                        .Append(' ').Append(approaches.Count).Append('\n');

                    var steps = em.GetBuffer<TrafficLightStep>(node, isReadOnly: true);
                    for (int s = 0; s < steps.Length; s++)
                    {
                        records.Append(kStep).Append(' ').Append(steps[s].minSeconds).Append(' ').Append(steps[s].maxSeconds)
                            .Append(' ').Append((int)steps[s].change).Append(' ').Append(steps[s].sensitivity.ToString("R", CultureInfo.InvariantCulture))
                            .Append(' ').Append(steps[s].name.ToString().Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
                    }
                    var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
                    for (int l = 0; l < lights.Length; l++)
                    {
                        // What the signals showed when a step was left; nothing of the player's.
                        if (lights[l].step == TrafficLightProgram.kSnapshotStep) continue;
                        int edge = places.EdgeId(em, context.prefabs, lights[l].edge);
                        if (edge < 0) continue;
                        records.Append(kLight).Append(' ').Append(edge).Append(' ').Append((int)lights[l].step);
                        RoadLights road = lights[l].lights;
                        records.Append(' ').Append((int)road.green.cars).Append(' ').Append((int)road.green.buses)
                            .Append(' ').Append((int)road.green.trams).Append(' ').Append((int)road.own).Append('\n');
                    }
                    count++;
                }
            }
            if (unread > 0) Mod.log.Warn($"city file: the traffic light programs of {unread} junctions whose lights could not be read were left out");
            places.AppendPlaces(text);
            text.Append(records);
            return count;
        }

        public ICityFileEntries Open(CityFileContext context, IReadOnlyList<string> lines)
        {
            var places = new TrafficRules();
            var programs = new List<Program>();
            CityFile.ReadLines(lines, line =>
            {
                if (!places.TryReadPlace(line)) ReadRecord(line, programs);
            });
            return new Entries(context, places, programs);
        }

        private static void ReadRecord(string line, List<Program> programs)
        {
            // A step's name comes last and may have spaces in it.
            string[] t = line.Split(new[] { ' ' }, 6);
            if (t[0] == kProgram)
            {
                if (t[2] != kManual && t[2] != kTimed) throw new FormatException();
                programs.Add(new Program
                {
                    node = I(t[1]),
                    kind = t[2] == kManual ? TrafficLightProgramKind.Manual : TrafficLightProgramKind.Timed,
                    running = I(t[3]) != 0,
                    leader = I(t[4]),
                    saved = new TrafficLightClipboard { approaches = I(t[5]) },
                });
                return;
            }
            if (programs.Count == 0) throw new FormatException();
            Program program = programs[programs.Count - 1];
            List<TrafficLightStep> steps = program.saved.steps;
            switch (t[0])
            {
                case kStep:
                    if (steps.Count >= TrafficLightProgram.kMaxSteps) throw new FormatException();
                    float sensitivity = float.Parse(t[4], NumberStyles.Float, CultureInfo.InvariantCulture);
                    if (float.IsNaN(sensitivity)) throw new FormatException();
                    int min = math.clamp(I(t[1]), 1, TrafficLightProgramUtils.kMaxSeconds);
                    int change = I(t[3]);
                    var step = new TrafficLightStep
                    {
                        minSeconds = (ushort)min,
                        maxSeconds = (ushort)math.clamp(I(t[2]), min, TrafficLightProgramUtils.kMaxSeconds),
                        change = change >= 0 && change <= (int)TrafficLightStepChange.NoWait ? (TrafficLightStepChange)change : TrafficLightStepChange.MoreWaiting,
                        sensitivity = StepChange.SnapSensitivity(sensitivity),
                    };
                    if (t.Length > 5) step.name.CopyFromTruncated(t[5]);
                    steps.Add(step);
                    break;
                case kLight:
                    int at = I(t[2]);
                    if (at < 0 || at >= steps.Count) throw new FormatException();
                    string[] l = line.Split(' ');
                    var road = new RoadLights { own = (SignalVehicles)I(l[6]) & SignalVehicles.Transit };
                    road.green.cars = (SignalMovements)I(l[3]) & SignalMovements.Stored;
                    road.green.buses = (SignalMovements)I(l[4]) & SignalMovements.Vehicles;
                    road.green.trams = (SignalMovements)I(l[5]) & SignalMovements.Vehicles;
                    program.lights.Add((I(l[1]), (byte)at, road));
                    break;
                default:
                    throw new FormatException();
            }
        }

        private static int I(string token) => int.Parse(token, NumberStyles.Integer, CultureInfo.InvariantCulture);

        private sealed class Program
        {
            public int node;
            public TrafficLightProgramKind kind;
            public bool running;
            public int leader;
            /// <summary>Its lights are filled in when the junction is known.</summary>
            public TrafficLightClipboard saved;
            public readonly List<(int edge, byte step, RoadLights roadLights)> lights = new List<(int, byte, RoadLights)>();
        }

        private sealed class Entries : ICityFileEntries
        {
            private readonly EntityManager _em;
            private readonly TrafficRulesImporter _finder;
            private readonly List<Program> _programs;
            private readonly List<SignalApproach> _approaches = new List<SignalApproach>();
            // The file's junctions whose program is on this city now.
            private readonly HashSet<int> _placed = new HashSet<int>();

            public int Count => _programs.Count;
            public int Matching { get; }

            public Entries(CityFileContext context, TrafficRules places, List<Program> programs)
            {
                _em = context.em;
                _programs = programs;
                using var nodes = context.FindNodes();
                _finder = new TrafficRulesImporter(context.em, context.prefabs, context.leftHandTraffic, places, nodes);
                for (int i = 0; i < programs.Count; i++)
                    if (_finder.NodeOf(programs[i].node) != Entity.Null) Matching++;
            }

            public void BeginBatch()
            {
            }

            public bool Apply(int index)
            {
                Program program = _programs[index];
                Entity node = _finder.NodeOf(program.node);
                if (node == Entity.Null || program.saved.steps.Count == 0 || !TryNameLights(node, program)) return false;
                Entity leader = _placed.Contains(program.leader) ? _finder.NodeOf(program.leader) : Entity.Null;
                bool alone = leader == Entity.Null;
                if (!TrafficLightProgramUtils.PasteSaved(_em, node, program.saved, program.kind, program.running && alone)) return false;
                _placed.Add(program.node);
                if (alone) return true;

                GroupResult joined = TrafficLightProgramUtils.AddToGroup(_em, leader, node);
                // Joining stops a group; without one the junction runs by itself.
                if (program.running)
                    TrafficLightProgramUtils.SetRun(_em, joined == GroupResult.Joined ? leader : node, TrafficLightProgramFlags.Running, true);
                return true;
            }

            /// <summary>Names the roads of the program's lights by their order at the junction, as
            /// a copy does. False when the junction has no lights now or other roads than in the
            /// file: the lights would be on the wrong ones.</summary>
            private bool TryNameLights(Entity node, Program program)
            {
                if (!TrafficLightProgramUtils.CollectApproaches(_em, node, _approaches) || _approaches.Count != program.saved.approaches) return false;
                program.saved.rails = TrafficLightProgramUtils.RailCount(_approaches);
                program.saved.lights.Clear();
                for (int i = 0; i < program.lights.Count; i++)
                {
                    var (road, step, roadLights) = program.lights[i];
                    Entity edge = _finder.EdgeOf(road);
                    int approach = edge == Entity.Null ? -1 : _approaches.FindIndex(a => a.edge == edge);
                    if (approach < 0) return false;
                    program.saved.lights.Add((step, approach, roadLights));
                }
                return true;
            }
        }
    }
}
