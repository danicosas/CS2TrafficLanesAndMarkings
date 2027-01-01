using System.Collections.Generic;
using Unity.Entities;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Utilities
{
    // Lights of their own for buses and trams (RoadLights.own). A road has them in every step
    // or in none, like the separate lights of a vehicle type in Traffic Manager: President
    // Edition; what they show is set per step (ToggleLight).
    public static partial class TrafficLightProgramUtils
    {
        /// <summary>Per approach, the kinds of vehicles that have lights of their own in the
        /// junction's program; none without a program.</summary>
        private static SignalVehicles[] OwnLights(EntityManager em, Entity node, List<SignalApproach> approaches)
        {
            var own = new SignalVehicles[approaches.Count];
            if (!em.HasBuffer<TrafficLightStepLight>(node)) return own;
            var lights = em.GetBuffer<TrafficLightStepLight>(node, isReadOnly: true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].step == TrafficLightProgram.kSnapshotStep) continue;
                int a = IndexOf(approaches, lights[i].edge.Index);
                if (a >= 0) own[a] |= lights[i].lights.own;
            }
            return own;
        }

        /// <summary>Gives buses or trams lights of their own on one road, or on every road of the
        /// junction that can have them with <paramref name="edge"/> Entity.Null, or has them follow
        /// the car lights again. As in Traffic Manager: President Edition
        /// (CustomSegmentLights.Housekeeping), new ones show in every step what the car lights
        /// show, and what was set stays stored while they are off: switched on again, the road
        /// has it back, with red in steps added in between.</summary>
        public static void SetOwnLights(EntityManager em, Entity node, Entity edge, SignalVehicles vehicles, bool on)
        {
            var approaches = new List<SignalApproach>();
            if (!HasProgram(em, node) || !CollectApproaches(em, node, approaches)) return;
            Entity leader = LeaderOf(em, node);
            int count = StepCount(em, node);
            for (int a = 0; a < approaches.Count; a++)
            {
                var approach = approaches[a];
                if ((edge != Entity.Null && approach.edge != edge) || (on && (approach.CanOwn & vehicles) == 0)) continue;
                var ways = approach.ways.Of(vehicles) & SignalMovements.Vehicles;
                bool stored = false;
                for (int step = 0; step < count; step++) stored |= (GetLights(em, node, (byte)step, approach.edge).green.Of(vehicles) & ways) != 0;
                for (int step = 0; step < count; step++)
                {
                    var lights = GetLights(em, node, (byte)step, approach.edge);
                    if (lights.Owns(vehicles) == on) continue;
                    // New ones that start as the car lights change nothing that is on show.
                    if (!on || stored) LeaveShownStep(em, leader, Get(em, leader).step);
                    lights.own = on ? lights.own | vehicles : lights.own & ~vehicles;
                    if (on && !stored) lights.green.Set(vehicles, lights.green.cars & ways);
                    SetLights(em, node, (byte)step, approach.edge, lights);
                }
            }
            log.Debug($"traffic light program: node {node.Index} {(edge == Entity.Null ? "every road" : $"edge {edge.Index}")}: {vehicles} on {(on ? "their own" : "the car")} lights");
        }

        /// <summary>Roads of the junction where these vehicles can have lights of their own, and
        /// on how many of them they do.</summary>
        public static (int can, int own) CountOwnLights(EntityManager em, Entity node, List<SignalApproach> approaches, SignalVehicles vehicles)
        {
            var own = OwnLights(em, node, approaches);
            int canCount = 0, ownCount = 0;
            for (int a = 0; a < approaches.Count; a++)
            {
                if ((approaches[a].CanOwn & vehicles) == 0) continue;
                canCount++;
                if ((own[a] & vehicles) != 0) ownCount++;
            }
            return (canCount, ownCount);
        }
    }
}
