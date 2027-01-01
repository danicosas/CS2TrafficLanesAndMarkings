using System;
using Colossal.IO.AssetDatabase;
using TrafficLanesMarkings.Systems.Lanes;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Traffic Manager (StarsSail) switches the game's CarNavigationSystem off and runs a copy of
    /// its own in the same place. TLM replaces no car navigation, so it leaves the copy running
    /// and tells the player, once per session; nothing is asked. The copy is the game's system
    /// with the mod's lane rules added to the choice of a lane, and it lacks the same check that
    /// <see cref="StalePathGuardSystem"/> works around, so a guard is put before it.
    /// </summary>
    public static partial class ModConflicts
    {
        private static bool s_CarNavigationSettled;

        /// <summary>Once per session, as soon as every mod has loaded: before the game updates its
        /// world for the first time, so the guard is in its place from the first step.</summary>
        private static void SettleCarNavigation()
        {
            if (s_CarNavigationSettled) return;
            s_CarNavigationSettled = true;
            try
            {
                foreach (var mod in s_LightMods)
                {
                    string typeName = mod.Key.carNavigation;
                    if (typeName == null || !mod.Value.isLoaded) continue;
                    Type type = mod.Value.assembly.GetType(typeName, false);
                    ComponentSystemBase copy = type != null ? s_World.GetExistingSystemManaged(type) : null;
                    if (copy == null)
                    {
                        log.Warn($"mod check: {typeName} not found, {mod.Key.title} may have changed; TLM cannot tell whether it runs its own car navigation");
                        continue;
                    }
                    if (!copy.Enabled)
                    {
                        log.Info($"mod check: the car navigation of '{mod.Key.title}' is switched off in its options");
                        continue;
                    }
                    StalePathGuardSystem.CoverCopy(s_World, copy);
                    log.Info($"mod check: '{mod.Key.title}' runs its own car navigation, {typeName}: left running, StalePathGuardBeforeCopySystem registered before it");
                    string name = DisplayName(mod.Value);
                    Show(Lookup("CarNavigation.Title").Replace("{MOD}", name), Lookup("CarNavigation.Body").Replace("{MOD}", Escape(name)));
                }
            }
            catch (Exception e)
            {
                // Kept in here: the watchdog over the lanes must not stop because of it.
                log.Error(e, "mod check: the check for another mod's car navigation failed");
            }
        }
    }
}
