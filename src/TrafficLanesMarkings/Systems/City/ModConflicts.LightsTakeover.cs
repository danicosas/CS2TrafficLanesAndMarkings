using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Common;
using Game.Net;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using TrafficLanesMarkings.Utilities;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// "TLM runs them": the traffic lights go back from another mod to the game's own two systems,
    /// on which TLM's manual and timed lights build.
    ///
    /// The known light mods switch the game's systems off, or replace the private query of each
    /// so that it skips the junctions set up in the mod. Both are undone: the queries are built
    /// again as the game's OnCreate does (TrafficLightInitializationSystem.cs:731,
    /// TrafficLightSystem.cs:739) and the systems switched on, and only then are the mod's
    /// switched off, so the lights are never without a system.
    ///
    /// All of it happens in one call of the watchdog, at the start of a frame, before the game
    /// updates any system: no frame has both at work, or neither. That holds in a running city as
    /// well, so no restart is needed. The junctions set up in the mod keep its signal groups until
    /// they are rebuilt, so they are marked for that, once per city.
    /// </summary>
    public static partial class ModConflicts
    {
        // The light mods that run their traffic lights this session.
        private static readonly List<KeyValuePair<KnownMod, ExecutableAsset>> s_RunningLightMods = new List<KeyValuePair<KnownMod, ExecutableAsset>>();

        // Filled by the takeover: what stays on, what stays off, the tools that are closed, and
        // the components by which the mods mark their junctions.
        private static readonly List<ComponentSystemBase> s_GameLights = new List<ComponentSystemBase>();
        private static readonly List<ComponentSystemBase> s_OtherLights = new List<ComponentSystemBase>();
        private static readonly List<ComponentSystemBase> s_OtherLightTools = new List<ComponentSystemBase>();
        private static readonly List<ComponentType> s_OtherLightMarks = new List<ComponentType>();
        private static ToolSystem s_ToolSystem;
        private static DefaultToolSystem s_DefaultTool;

        private static bool s_TakeLights;
        private static bool s_LightsTaken;
        private static bool s_RebuildLights = true;

        /// <summary>Another city was read: its junctions have to be rebuilt as well.</summary>
        internal static void CityRead() => s_RebuildLights = true;

        /// <summary>Every look of the watchdog: takes the lights over when that was chosen, and
        /// keeps it that way. Traffic Lights Enhancement's compatibility option, for one,
        /// switches the game's systems off again at any time.</summary>
        private static void KeepLights()
        {
            if (!s_TakeLights && !s_LightsTaken) return;
            try
            {
                if (s_TakeLights)
                {
                    s_TakeLights = false;
                    TakeOverLights();
                    if (!s_LightsTaken) return;
                }
                // The game's on before the other mod's off.
                for (int i = 0; i < s_GameLights.Count; i++)
                {
                    if (s_GameLights[i].Enabled) continue;
                    s_GameLights[i].Enabled = true;
                    log.Info($"[TLM] User selected that TLM runs the traffic lights: switched on the game's system {s_GameLights[i].GetType().FullName}.");
                }
                for (int i = 0; i < s_OtherLights.Count; i++)
                {
                    if (!s_OtherLights[i].Enabled) continue;
                    s_OtherLights[i].Enabled = false;
                    log.Info($"[TLM] User selected that TLM runs the traffic lights: stood down conflicting system {s_OtherLights[i].GetType().FullName}.");
                }
                // A tool cannot be stood down: the game switches the active one on every frame
                // (ToolSystem.ToolUpdate). It is closed before it gets its first update from a
                // click; the mods close their panel themselves when their tool is left.
                if (s_OtherLightTools.Contains(s_ToolSystem.activeTool))
                {
                    if (s_Reported.Add($"closed {s_ToolSystem.activeTool.GetType().FullName}"))
                        log.Info($"[TLM] User selected that TLM runs the traffic lights: closed the tool {s_ToolSystem.activeTool.GetType().FullName}, now and whenever it is opened.");
                    s_ToolSystem.activeTool = s_DefaultTool;
                }
                if (s_RebuildLights && GameManager.instance.gameMode.IsGameOrEditor() && !GameManager.instance.isGameLoading)
                {
                    s_RebuildLights = false;
                    RebuildOtherLights();
                }
            }
            catch (Exception e)
            {
                // Kept in here, as in SettleLights. Once: it would come back every frame.
                s_LightsTaken = false;
                log.Error(e, "mod check: taking over the traffic lights failed");
            }
        }

        /// <summary>Looks everything up first and changes nothing when a part is missing. All
        /// mods or none: they share the game's two systems, so giving those back to the game for
        /// one mod would put two systems on the junctions of the other.</summary>
        private static void TakeOverLights()
        {
            var missing = new List<string>();
            var setUp = s_World.GetOrCreateSystemManaged<TrafficLightInitializationSystem>();
            var run = s_World.GetOrCreateSystemManaged<TrafficLightSystem>();
            FieldInfo setUpQuery = QueryField(setUp, "m_TrafficLightsQuery", missing);
            FieldInfo runQuery = QueryField(run, "m_TrafficLightQuery", missing);
            foreach (var mod in s_RunningLightMods)
            {
                Assembly assembly = mod.Value.assembly;
                foreach (string typeName in mod.Key.lightSystems) FindSystem(assembly, typeName, s_OtherLights, missing);
                foreach (string typeName in mod.Key.lightHelpers) FindSystem(assembly, typeName, s_OtherLights, missing);
                // Not every version has every tool; none at all means it works differently.
                var missingTools = new List<string>();
                foreach (string typeName in mod.Key.lightTools) FindSystem(assembly, typeName, s_OtherLightTools, missingTools);
                if (missingTools.Count == mod.Key.lightTools.Length) missing.AddRange(missingTools);
                Type mark = assembly.GetType(mod.Key.lightMark, false);
                if (mark == null) missing.Add(mod.Key.lightMark);
                else s_OtherLightMarks.Add(ComponentType.ReadOnly(mark));
            }
            if (missing.Count > 0)
            {
                string name = LightModNames();
                log.Warn($"mod check: TLM does not take the traffic lights over from {name}, both keep running. Not found: {string.Join(", ", missing)}");
                Show(Lookup("Lights.Failed.Title"), Lookup("Lights.Failed.Body").Replace("{MOD}", Escape(name)));
                return;
            }

            s_ToolSystem = s_World.GetOrCreateSystemManaged<ToolSystem>();
            s_DefaultTool = s_World.GetOrCreateSystemManaged<DefaultToolSystem>();
            EntityQuery setUpOriginal = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<TrafficLights>()
                .WithAny<Updated>()
                .Build(setUp);
            EntityQuery runOriginal = new EntityQueryBuilder(Allocator.Temp)
                .WithAllRW<TrafficLights>()
                .WithAll<UpdateFrame>()
                .WithNone<Deleted, Destroyed, Temp>()
                .Build(run);
            setUpQuery.SetValue(setUp, setUpOriginal);
            runQuery.SetValue(run, runOriginal);
            log.Info($"[TLM] User selected that TLM runs the traffic lights: gave {setUp.GetType().FullName} and {run.GetType().FullName} the game's own junction lists back.");
            s_GameLights.Add(setUp);
            s_GameLights.Add(run);
            s_LightsTaken = true;
        }

        private static FieldInfo QueryField(ComponentSystemBase system, string name, List<string> missing)
        {
            FieldInfo field = system.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(EntityQuery)) missing.Add($"{system.GetType().FullName}.{name}");
            return field;
        }

        private static void FindSystem(Assembly assembly, string typeName, List<ComponentSystemBase> found, List<string> missing)
        {
            Type type = assembly.GetType(typeName, false);
            ComponentSystemBase system = type != null ? s_World.GetExistingSystemManaged(type) : null;
            if (system != null) found.Add(system);
            else missing.Add(typeName);
        }

        /// <summary>Has the game set up the junctions of the other mods again. The mods' own
        /// components stay on them, untouched.</summary>
        private static void RebuildOtherLights()
        {
            EntityManager em = s_World.EntityManager;
            int count = 0;
            foreach (ComponentType mark in s_OtherLightMarks)
            {
                using EntityQuery query = em.CreateEntityQuery(new EntityQueryDesc
                {
                    All = new[] { ComponentType.ReadOnly<TrafficLights>(), mark },
                    None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                });
                using NativeArray<Entity> nodes = query.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < nodes.Length; i++) em.MarkUpdated(nodes[i]);
                count += nodes.Length;
            }
            log.Info($"mod check: {count} junctions set up in {LightModNames()} go back to the game's normal lights");
        }

        private static string LightModNames() => string.Join(" + ", s_RunningLightMods.ConvertAll(mod => DisplayName(mod.Value)));
    }
}
