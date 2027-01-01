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
    /// well, so no restart is needed. <see cref="HandBackLights"/> undoes it in the same way: every
    /// system and query goes back to what it was.
    ///
    /// A junction keeps the signal groups of whoever set it up last until it is rebuilt, and a mod
    /// with a city-wide pattern has set up junctions that do not carry its mark. So every junction
    /// with lights is marked for a rebuild, once per change and once per loaded city.
    /// </summary>
    public static partial class ModConflicts
    {
        // The light mods that run their traffic lights this session.
        private static readonly List<KeyValuePair<KnownMod, ExecutableAsset>> s_RunningLightMods = new List<KeyValuePair<KnownMod, ExecutableAsset>>();

        // The private query of the game's set-up system. The mods' copies of it have it as well.
        private const string kSetUpQuery = "m_TrafficLightsQuery";

        /// <summary>A query the takeover replaced, and what it was.</summary>
        private struct ReplacedQuery
        {
            public ComponentSystemBase system;
            public FieldInfo field;
            public object before;
        }

        // Filled by the takeover: what stays on, what stays off, the tools that are closed.
        private static readonly List<ComponentSystemBase> s_GameLights = new List<ComponentSystemBase>();
        private static readonly List<ComponentSystemBase> s_OtherLights = new List<ComponentSystemBase>();
        private static readonly List<ComponentSystemBase> s_OtherLightTools = new List<ComponentSystemBase>();
        // What handing back restores: the queries, and whether each of the systems above is on.
        private static readonly List<ReplacedQuery> s_ReplacedQueries = new List<ReplacedQuery>();
        private static readonly Dictionary<ComponentSystemBase, bool> s_LightsBefore = new Dictionary<ComponentSystemBase, bool>();
        // Whether the other mods ran only their own junctions when the game's systems were last
        // seen on or off by their doing.
        private static bool s_OwnOnlyBefore;
        private static ToolSystem s_ToolSystem;
        private static DefaultToolSystem s_DefaultTool;

        private static bool s_LightsTaken;
        private static bool s_RebuildLights = true;

        /// <summary>Another city was read: its junctions have to be rebuilt as well.</summary>
        internal static void CityRead() => s_RebuildLights = s_RebuildShapes = true;

        /// <summary>Every look of the watchdog while TLM has the lights: keeps it that way. Traffic
        /// Lights Enhancement's compatibility option, for one, switches the game's systems off
        /// again at any time. Such a switch is what the other mod wants, so it is remembered for
        /// handing back.</summary>
        private static void KeepLights()
        {
            // The game's on before the other mod's off.
            for (int i = 0; i < s_GameLights.Count; i++)
            {
                if (s_GameLights[i].Enabled) continue;
                s_LightsBefore[s_GameLights[i]] = false;
                s_OwnOnlyBefore = OthersRunOnlyTheirOwn();
                s_GameLights[i].Enabled = true;
                log.Info($"[TLM] User selected that TLM runs the traffic lights: switched on the game's system {s_GameLights[i].GetType().FullName}.");
            }
            for (int i = 0; i < s_OtherLights.Count; i++)
            {
                if (!s_OtherLights[i].Enabled) continue;
                s_LightsBefore[s_OtherLights[i]] = true;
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
        }

        /// <summary>Looks everything up first and changes nothing when a part is missing. All
        /// mods or none: they share the game's two systems, so giving those back to the game for
        /// one mod would put two systems on the junctions of the other.</summary>
        private static void TakeOverLights()
        {
            ForgetTakeover();
            var missing = new List<string>();
            var setUp = s_World.GetOrCreateSystemManaged<TrafficLightInitializationSystem>();
            var run = s_World.GetOrCreateSystemManaged<TrafficLightSystem>();
            FieldInfo setUpQuery = QueryField(setUp, kSetUpQuery, missing);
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
                if (assembly.GetType(mod.Key.lightMark, false) == null) missing.Add(mod.Key.lightMark);
            }
            if (missing.Count > 0)
            {
                string name = LightModNames();
                log.Warn($"mod check: TLM does not take the traffic lights over from {name}, both keep running. Not found: {string.Join(", ", missing)}");
                Show(Lookup("Lights.Failed.Title"), Lookup("Lights.Failed.Body").Replace("{MOD}", Escape(name)));
                return;
            }

            s_OwnOnlyBefore = OthersRunOnlyTheirOwn();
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
            s_ReplacedQueries.Add(new ReplacedQuery { system = setUp, field = setUpQuery, before = setUpQuery.GetValue(setUp) });
            s_ReplacedQueries.Add(new ReplacedQuery { system = run, field = runQuery, before = runQuery.GetValue(run) });
            setUpQuery.SetValue(setUp, setUpOriginal);
            runQuery.SetValue(run, runOriginal);
            log.Info($"[TLM] User selected that TLM runs the traffic lights: gave {setUp.GetType().FullName} and {run.GetType().FullName} the game's own junction lists back.");
            s_GameLights.Add(setUp);
            s_GameLights.Add(run);
            foreach (ComponentSystemBase system in s_GameLights) s_LightsBefore[system] = system.Enabled;
            foreach (ComponentSystemBase system in s_OtherLights) s_LightsBefore[system] = system.Enabled;
            s_LightsTaken = true;
        }

        /// <summary>Undoes <see cref="TakeOverLights"/>, in one call as well: the other mods'
        /// systems on, the game's queries as they were, and the game's systems off where they
        /// were. A mod whose compatibility option was switched on in the meantime runs only its
        /// own junctions, so the game's systems stay on for the others. If it did so already while
        /// they were off, that is how the player set the mod up, and they go off again.</summary>
        private static void HandBackLights()
        {
            string name = LightModNames();
            bool gameStays = !s_OwnOnlyBefore && OthersRunOnlyTheirOwn();
            foreach (ComponentSystemBase system in s_OtherLights)
            {
                if (!s_LightsBefore[system]) continue;
                system.Enabled = true;
                log.Info($"[TLM] User selected {LightsChoice} for the traffic lights: gave them back to {name}, switched on {system.GetType().FullName}.");
            }
            foreach (ReplacedQuery query in s_ReplacedQueries) query.field.SetValue(query.system, query.before);
            foreach (ComponentSystemBase system in s_GameLights)
            {
                if (s_LightsBefore[system] || gameStays) continue;
                system.Enabled = false;
                log.Info($"[TLM] User selected {LightsChoice} for the traffic lights: gave them back to {name}, switched off the game's system {system.GetType().FullName}.");
            }
            ForgetTakeover();
        }

        private static void ForgetTakeover()
        {
            s_LightsTaken = false;
            s_OwnOnlyBefore = false;
            s_GameLights.Clear();
            s_OtherLights.Clear();
            s_OtherLightTools.Clear();
            s_ReplacedQueries.Clear();
            s_LightsBefore.Clear();
        }

        private static bool OthersRunOnlyTheirOwn() => s_RunningLightMods.Exists(mod => RunsOnlyItsOwn(mod.Key, mod.Value.assembly));

        /// <summary>Whether the mod sets up only the junctions that carry its mark, and leaves the
        /// rest to the game. The mods keep that in the query of their own set-up system, also
        /// while it is switched off (SetCompatibilityMode).</summary>
        private static bool RunsOnlyItsOwn(KnownMod known, Assembly assembly)
        {
            ComponentSystemBase setUp = s_World.GetExistingSystemManaged(assembly.GetType(known.lightSystems[0], false));
            var missing = new List<string>();
            FieldInfo field = QueryField(setUp, kSetUpQuery, missing);
            if (missing.Count > 0) return false;
            var query = (EntityQuery)field.GetValue(setUp);
            // Never made: the mod's own options have the system switched off.
            if (query == default(EntityQuery)) return false;
            ComponentType mark = ComponentType.ReadOnly(assembly.GetType(known.lightMark, false));
            foreach (EntityQueryDesc desc in query.GetEntityQueryDescs())
            {
                foreach (ComponentType part in desc.All)
                {
                    if (part.TypeIndex == mark.TypeIndex) return true;
                }
            }
            return false;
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

        /// <summary>Has every junction with traffic lights set up again, by whoever runs the lights
        /// now, as soon as a city is running. The other mods' own components stay on them,
        /// untouched.</summary>
        private static void RebuildLightsOnce()
        {
            if (!s_RebuildLights || !GameManager.instance.gameMode.IsGameOrEditor() || GameManager.instance.isGameLoading) return;
            s_RebuildLights = false;
            EntityManager em = s_World.EntityManager;
            using EntityQuery query = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<TrafficLights>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using NativeArray<Entity> nodes = query.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < nodes.Length; i++) em.MarkUpdated(nodes[i]);
            log.Info($"mod check: {nodes.Length} junctions with traffic lights are set up again, the choice for the lights is {s_LightsInForce}");
        }

        private static string LightModNames() => string.Join(" + ", s_RunningLightMods.ConvertAll(mod => DisplayName(mod.Value)));
    }
}
