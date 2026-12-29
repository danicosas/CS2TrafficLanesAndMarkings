using System;
using Colossal.IO.AssetDatabase;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Town Road Lane, the mod TLM is forked from: TLM does its job and always takes priority.
    /// Nothing is asked. Its copy of the lane-marking system is switched off by the watchdog as a
    /// second builder (<see cref="Resolve"/>), whichever of the two mods loaded first; the systems
    /// below, once, as soon as every mod has loaded. The game updates its world only after that
    /// and after all prefabs have loaded (GameManager.shouldUpdateWorld), so none of them has run.
    /// </summary>
    public static partial class ModConflicts
    {
        private const string kTownRoadLane = "TownRoadLane";

        private static readonly string[] kTownRoadLaneSystems =
        {
            // Hang Town Road Lane's edge and parking lines on the same game lanes as TLM's own do.
            // Whatever paints the lanes would then paint both.
            "TownRoadLane.Systems.Prefabs.EdgeLineCloneSystem",
            "TownRoadLane.Systems.Prefabs.ParkingLineCloneSystem",
            // Draw the lines and fills made with its tool. The lines need the prefabs of the first
            // system above; without them this one would try again every frame.
            "TownRoadLane.Systems.Emission.MarkingSegmentEmissionSystem",
            "TownRoadLane.Systems.Emission.MarkingAreaEmissionSystem",
            // The only way into its tool, from the key (Ctrl+M, the same as TLM's) and its button.
            "TownRoadLane.Systems.Tool.MarkingToolHotkeySystem",
        };

        private static ExecutableAsset s_TownRoadLane;
        private static bool s_TownRoadLaneSettled;

        /// <summary>Set by <see cref="Scan"/>.</summary>
        public static bool TownRoadLaneInstalled => s_TownRoadLane != null;

        /// <summary>Once per session: switches the systems off and tells the player.</summary>
        private static void StandDownTownRoadLane()
        {
            if (s_TownRoadLaneSettled || s_TownRoadLane == null) return;
            s_TownRoadLaneSettled = true;
            if (!s_TownRoadLane.isLoaded)
            {
                log.Info("mod check: Town Road Lane is installed but did not load");
                return;
            }
            foreach (string typeName in kTownRoadLaneSystems)
            {
                Type type = s_TownRoadLane.assembly.GetType(typeName, false);
                ComponentSystemBase system = type != null ? s_World.GetExistingSystemManaged(type) : null;
                if (system == null) log.Warn($"mod check: {typeName} not found, Town Road Lane may have changed; its lines may show next to TLM's");
                else if (!system.Enabled) log.Warn($"mod check: {typeName} was already off; if it has run, its lines may show next to TLM's");
                else SwitchOffTownRoadLane(system);
            }
            Show(Lookup("TownRoadLane.Title"), Lookup("TownRoadLane.Body"));
        }

        /// <summary>Switches off Town Road Lane's builder of this job. True when one was on.</summary>
        private static bool SwitchOffTownRoadLane(Replacement job)
        {
            bool any = false;
            for (int i = 0; i < job.lookalikes.Count; i++)
            {
                Lookalike rival = job.lookalikes[i];
                if (!rival.isBuilder || !rival.system.Enabled || rival.system.GetType().Assembly.GetName().Name != kTownRoadLane) continue;
                SwitchOffTownRoadLane(rival.system);
                any = true;
            }
            return any;
        }

        private static void SwitchOffTownRoadLane(ComponentSystemBase system)
        {
            system.Enabled = false;
            log.Info($"[TLM] TLM takes priority over Town Road Lane: stood down conflicting system {system.GetType().FullName}.");
        }
    }
}
