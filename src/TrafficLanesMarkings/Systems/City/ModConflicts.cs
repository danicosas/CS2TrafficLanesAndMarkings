using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Other mods and the game systems TLM replaces. Two checks:
    ///
    /// By behaviour (reliable). Each game system TLM disables and replaces is claimed with
    /// <see cref="Claim{TVanilla,TCustom}"/> in Mod.cs. A system someone else has already
    /// disabled is not claimed, and the caller leaves the job to that mod, unless the player
    /// chose that TLM builds the lanes (<see cref="TLMSetting.OtherModLanes"/>). From then on
    /// the watchdog (ModConflicts.Watchdog.cs) looks every frame whether TLM's copy is still
    /// the one that does the job.
    ///
    /// By name (best effort): <see cref="kKnownMods"/>.
    ///
    /// The rule behind all of it: for each replaced system exactly one of the game's, TLM's and
    /// another mod's runs. Two lane builders at once crash the game natively; with none, roads
    /// get no lanes.
    /// </summary>
    public static partial class ModConflicts
    {
        private static readonly ILog log = Mod.log;

        public enum Reaction
        {
            /// <summary>A message; everything keeps running.</summary>
            SoftWarning,
            /// <summary>TLM leaves lane building to the game for this session, as with the
            /// hidden UseVanillaLaneSystem setting, unless the player chose that TLM builds the
            /// lanes.</summary>
            StopLaneSystem,
            /// <summary>TLM registers nothing this session.</summary>
            StopAll,
            /// <summary>Who runs the traffic lights is the player's choice
            /// (ModConflicts.Lights.cs).</summary>
            TrafficLights,
            /// <summary>TLM does the mod's job and switches its systems off
            /// (ModConflicts.TownRoadLane.cs).</summary>
            TakeOver,
            /// <summary>Who shapes junctions is the player's choice
            /// (ModConflicts.Shapes.cs).</summary>
            JunctionShapes,
        }

        private struct KnownMod
        {
            public string assembly;
            public string title;
            public Reaction reaction;
            public string reason;
            // For a mod that runs the traffic lights, all by full type name. The systems that run
            // them (its own options may have them switched off), the one that sets junctions up
            // first:
            public string[] lightSystems;
            // Systems that only serve those, and go off with them when TLM takes over:
            public string[] lightHelpers;
            // Its light tools, and the component on the junctions set up in it:
            public string[] lightTools;
            public string lightMark;
            // Its own copy of the game's CarNavigationSystem (ModConflicts.TrafficManager.cs).
            public string carNavigation;
            // For a mod that shapes junctions, by full type name as well. Its systems that change
            // the finished roads, the copy of the game's GeometrySystem first; its tool; and the
            // components on the roads they change.
            public string[] shapeSystems;
            public string shapeTool;
            public string[] shapeMarks;
        }

        // Matched against ModManager.ModInfo.asset.name, the mod's assembly name. [V] = name
        // confirmed, [?] = believed, not confirmed against the mod itself.
        //   TownRoadLane [V]: the mod this one is forked from; replaces SecondaryLaneSystem.
        //     TLM takes the job over from it, always.
        //   Traffic [V] (krzychu124): name confirmed from its project file (Traffic.csproj, no
        //     AssemblyName override). Replaces LaneSystem; the behaviour check also catches a
        //     LaneSystem that was disabled before TLM loaded.
        //   C2VM.TrafficLightsEnhancement [V]: name confirmed from its project file
        //     (AssemblyName). Replaces TrafficLightInitializationSystem and TrafficLightSystem.
        //     TLM replaces neither; its programs and turn on red write signals after them.
        //   TrafficManager [V] (StarsSail): name confirmed from its project file (AssemblyName).
        //     Replaces TrafficLightInitializationSystem and runs the lights of the junctions set
        //     up in it; replaces no lane system.
        //   TrafficLightManager.Code [V] (StarsSail, the older mod): name confirmed from its
        //     project file (AssemblyName). Replaces the same two systems as Traffic Lights
        //     Enhancement, in the same way.
        //   C2VM.TrafficToolEssentials [V]: name confirmed from its project file (AssemblyName).
        //     Made from Traffic Lights Enhancement; replaces the same two systems in the same way
        //     (Mod.cs, SystemSetup and SetCompatibilityMode). Its green wave (SyncGroupSystem) has
        //     no update of its own, the second light system calls it. Its other tools (depot
        //     zones, Lane Guard) do not touch the lights and stay.
        // Left running when TLM takes the lights over, because they do not touch the lights: the
        // panels (the game switches them on again at each load), and what keeps the mod's saved
        // data readable (TLEDataMigrationSystem; Traffic Light Manager's group validation).
        // Traffic Manager's group validation does go off: it gives lanes a signal that the
        // game's set-up then knows nothing of, and such a lane would stay red.
        // The original Traffic Lights Enhancement (0.2.30) has the same assembly name but other
        // type names and no tool of its own: TLM does not take over from it, both run.
        //   NodeController [V] (bruceyboy24804): name confirmed from its project file
        //     (NodeController.csproj, no AssemblyName override) and its store build, the type names
        //     from both. Switches the game's GeometrySystem off (Mod.cs) and runs a copy of it with
        //     dragged corners added; two more systems of its own stretch, twist and roll roads.
        //     Offset, shift, rotation and slope it writes into the roads' curves, as TLM does.
        // Considered and not listed: Road Builder (no system both mods replace is known).
        private static readonly KnownMod[] kKnownMods =
        {
            new KnownMod
            {
                assembly = kTownRoadLane, title = "Town Road Lane", reaction = Reaction.TakeOver,
                reason = "Both mods replace the game's lane-marking system. TLM does the job.",
            },
            new KnownMod
            {
                assembly = "Traffic", title = "Traffic", reaction = Reaction.StopLaneSystem,
                reason = "Both mods build the game's traffic lanes and only one can.",
            },
            new KnownMod
            {
                assembly = "C2VM.TrafficLightsEnhancement", title = "Traffic Lights Enhancement", reaction = Reaction.TrafficLights,
                reason = "It runs its own traffic light system.",
                lightSystems = new[]
                {
                    "C2VM.TrafficLightsEnhancement.Systems.TrafficLightSystems.Initialisation.PatchedTrafficLightInitializationSystem",
                    "C2VM.TrafficLightsEnhancement.Systems.TrafficLightSystems.Simulation.PatchedTrafficLightSystem",
                },
                // Runs the clock of its junction groups.
                lightHelpers = new[] { "C2VM.TrafficLightsEnhancement.Systems.TrafficGroupSystem" },
                // The second sets which lanes are green in a phase; only newer versions have it.
                lightTools = new[]
                {
                    "C2VM.TrafficLightsEnhancement.Systems.Tool.ToolSystem",
                    "C2VM.TrafficLightsEnhancement.Systems.Tool.LaneEditToolSystem",
                },
                lightMark = "C2VM.TrafficLightsEnhancement.Components.CustomTrafficLights",
            },
            new KnownMod
            {
                assembly = "TrafficManager", title = "Traffic Manager", reaction = Reaction.TrafficLights,
                reason = "It runs its own traffic light system.",
                lightSystems = new[]
                {
                    "TrafficManager.Systems.Net.PatchedTrafficLightInitializationSystem",
                    "TrafficManager.Systems.Simulation.TrafficLightMemberSystem",
                    "TrafficManager.Systems.Simulation.TrafficLightGroupSystem",
                },
                // The second counts the cars that pass its lights, on the junction itself.
                lightHelpers = new[]
                {
                    "TrafficManager.Systems.Validation.TrafficLightGroupValidationSystem",
                    "TrafficManager.Systems.Simulation.CarTrackSystem",
                },
                lightTools = new[] { "TrafficManager.Systems.Tool.TrafficLightToolSystem" },
                lightMark = "TrafficManager.Components.TrafficLightMember",
                carNavigation = "TrafficManager.Systems.Simulation.PatchedCarNavigationSystem",
            },
            new KnownMod
            {
                assembly = "TrafficLightManager.Code", title = "Traffic Light Manager", reaction = Reaction.TrafficLights,
                reason = "It runs its own traffic light system.",
                lightSystems = new[]
                {
                    "TrafficLightManager.Code.Systems.Initialization.PatchedTrafficLightInitializationSystem",
                    "TrafficLightManager.Code.Systems.Simulation.PatchedTrafficLightSystem",
                    "TrafficLightManager.Code.Systems.Simulation.TrafficLightGroupSystem",
                },
                // Counts the cars that pass its lights, on the junction itself.
                lightHelpers = new[] { "TrafficLightManager.Code.Systems.Simulation.CarTrackSystem" },
                lightTools = new[] { "TrafficLightManager.Code.Systems.Tool.ToolSystem" },
                lightMark = "TrafficLightManager.Code.Components.CustomTrafficLights",
            },
            new KnownMod
            {
                assembly = "C2VM.TrafficToolEssentials", title = "Traffic Tool Essentials", reaction = Reaction.TrafficLights,
                reason = "It runs its own traffic light system.",
                lightSystems = new[]
                {
                    "C2VM.TrafficToolEssentials.Systems.TrafficLightSystems.Initialisation.PatchedTrafficLightInitializationSystem",
                    "C2VM.TrafficToolEssentials.Systems.TrafficLightSystems.Simulation.PatchedTrafficLightSystem",
                },
                lightHelpers = Array.Empty<string>(),
                lightTools = new[] { "C2VM.TrafficToolEssentials.Systems.Tool.ToolSystem" },
                lightMark = "C2VM.TrafficToolEssentials.Components.CustomTrafficLights",
            },
            new KnownMod
            {
                assembly = "NodeController", title = "Node Controller", reaction = Reaction.JunctionShapes,
                reason = "It shapes junctions as well, with its own copy of the game's road geometry system.",
                shapeSystems = new[]
                {
                    "NodeController.Main.Systems.NcGeometrySystem",
                    "NodeController.Main.Systems.NcStretchSystem",
                    "NodeController.Main.Systems.NcBankingSystem",
                },
                shapeTool = "NodeController.Main.Tools.NodeControllerTool",
                shapeMarks = new[]
                {
                    "NodeController.Domain.Components.NcCornerOffset",
                    "NodeController.Domain.Components.NcStretch",
                    "NodeController.Domain.Components.NcTwist",
                    "NodeController.Domain.Components.NcCompositionOverride",
                },
            },
        };

        /// <summary>What a replaced system does, for the messages. Lanes and Routes are covered
        /// by the player's choice; Markings is not.</summary>
        public enum Job
        {
            Markings,
            Lanes,
            Routes,
        }

        private sealed class Replacement
        {
            public Job job;
            public ComponentSystemBase vanilla;
            // Where the game runs its own system: a mod's replacement is registered there too.
            public SystemUpdatePhase phase;
            public Type custom;
            public string[] toolKeys;
            // False: left to another mod when TLM loaded; TLM's copy does not exist.
            public bool claimed;
            // For a job that was left: the mod it was left to, when that is known by then.
            public string leftTo;
            public bool leftReported;
            // What TLM wants its copy to be. Written wherever TLM itself switches the copy, so a
            // copy that is off while this is true was switched off by someone else.
            public bool intended;
            // TLM's copy and its OnUpdate, resolved by the watchdog.
            public ComponentSystemBase copy;
            public MethodInfo update;
            public readonly List<Lookalike> lookalikes = new List<Lookalike>();
        }

        private static readonly List<Replacement> s_Jobs = new List<Replacement>();
        private static readonly HashSet<string> s_BlockedTools = new HashSet<string>();
        private static readonly List<string> s_SoftWarnings = new List<string>();
        private static bool s_Scanned;
        private static string s_LaneModName;
        private static int s_SoftWarningsShown;

        /// <summary>A known mod asks for all of TLM to stay off; set by <see cref="Scan"/>.</summary>
        public static bool StopAll { get; private set; }

        /// <summary>A known mod builds the lanes itself. TLM leaves the job to it, unless the
        /// player chose otherwise (<see cref="TlmBuildsLanes"/>).</summary>
        public static bool StopLaneSystem { get; private set; }

        /// <summary>The player's choice for when another mod builds the lanes too.</summary>
        private static TLMSetting.OtherModLanesEnum Choice => Mod.Settings?.OtherModLanes ?? TLMSetting.OtherModLanesEnum.AskMe;

        /// <summary>The player chose that TLM builds the lanes whatever other mods do.</summary>
        public static bool TlmBuildsLanes => Choice == TLMSetting.OtherModLanesEnum.TLM;

        /// <summary>Why <see cref="StopAll"/> or <see cref="StopLaneSystem"/> is set.</summary>
        public static string StopReason { get; private set; } = "";

        /// <summary>Tools taken away for this session because the system they depend on is
        /// not TLM's to run. Feature switches are separate (CityFeatures).</summary>
        public static bool IsToolBlocked(string toolKey) => s_BlockedTools.Contains(toolKey);

        /// <summary>False while another pass paints the markings of the lanes: TLM's stood down for
        /// it, or could not claim the job. Its tool is blocked exactly then.</summary>
        public static bool TlmPaintsMarkings => !IsToolBlocked(TrafficLanesMarkings.Systems.Tool.MarkingNodeToolSystem.kToolKey);

        /// <summary>Looks through the installed mods for the known ones. ModManager lists
        /// every mod before it loads the first, so load order does not matter.</summary>
        public static void Scan()
        {
            if (s_Scanned) return;
            s_Scanned = true;
            foreach (var info in GameManager.instance.modManager)
            {
                if (info.asset == null) continue;
                string name = info.asset.name;
                for (int i = 0; i < kKnownMods.Length; i++)
                {
                    KnownMod known = kKnownMods[i];
                    if (!string.Equals(name, known.assembly, StringComparison.OrdinalIgnoreCase)) continue;
                    log.Warn($"mod check: '{known.title}' ({name}) is installed: {known.reaction}. {known.reason}");
                    string line = $"{known.title}: {known.reason}";
                    switch (known.reaction)
                    {
                        case Reaction.StopAll:
                            StopAll = true;
                            StopReason = line;
                            break;
                        case Reaction.StopLaneSystem:
                            StopLaneSystem = true;
                            s_LaneModName = DisplayName(info.asset);
                            if (!StopAll) StopReason = line;
                            break;
                        case Reaction.TakeOver:
                            s_TownRoadLane = info.asset;
                            break;
                        case Reaction.TrafficLights:
                            s_LightMods.Add(new KeyValuePair<KnownMod, ExecutableAsset>(known, info.asset));
                            break;
                        case Reaction.JunctionShapes:
                            s_ShapeMod = known;
                            s_ShapeAsset = info.asset;
                            break;
                        default:
                            s_SoftWarnings.Add(line);
                            break;
                    }
                }
            }
        }

        /// <summary>True while nobody has disabled the game system: it is free to replace.</summary>
        public static bool IsFree<TVanilla>(World world) where TVanilla : ComponentSystemBase
            => world.GetOrCreateSystemManaged<TVanilla>().Enabled;

        /// <summary>Disables the game's <typeparamref name="TVanilla"/> so that TLM's
        /// <typeparamref name="TCustom"/> can run in its place, and puts the pair under the
        /// watchdog. Returns false, and touches nothing, when the system is already disabled:
        /// another mod has replaced it. The player's choice "TLM builds them" claims a lane job
        /// even then, and the markings job is claimed even then when Town Road Lane is installed;
        /// the watchdog switches the other mod's system off once every mod has loaded. <paramref name="toolKeys"/> are the tools that need TLM's copy.</summary>
        public static bool Claim<TVanilla, TCustom>(World world, Job job, SystemUpdatePhase phase, params string[] toolKeys)
            where TVanilla : ComponentSystemBase
            where TCustom : ComponentSystemBase
        {
            TVanilla vanilla = world.GetOrCreateSystemManaged<TVanilla>();
            if (!vanilla.Enabled)
            {
                if (job == Job.Markings ? !TownRoadLaneInstalled : !TlmBuildsLanes)
                {
                    log.Warn($"mod check: {typeof(TVanilla).Name} was already disabled when TLM loaded; another mod has replaced it, {typeof(TCustom).Name} is not used");
                    if (job == Job.Markings)
                        s_SoftWarnings.Add($"The game's {typeof(TVanilla).Name} was already switched off by another mod, so the TLM tools that need it are off for this session.");
                    else
                        AddJob<TCustom>(vanilla, job, phase, toolKeys, false);
                    Block(toolKeys);
                    return false;
                }
                log.Warn($"mod check: {typeof(TVanilla).Name} was already disabled when TLM loaded; claimed anyway, {(job == Job.Markings ? "TLM takes priority over Town Road Lane" : "the player chose that TLM builds the lanes")}");
            }
            vanilla.Enabled = false;
            AddJob<TCustom>(vanilla, job, phase, toolKeys, true);
            log.Info($"vanilla {typeof(TVanilla).Name} disabled, replaced by {typeof(TCustom).Name}");
            return true;
        }

        /// <summary>Leaves lane building to the known mod that <see cref="Scan"/> found. The
        /// player is asked about it once every mod has loaded, if that is the choice.</summary>
        public static void LeaveLanes<TVanilla, TCustom>(World world, SystemUpdatePhase phase)
            where TVanilla : ComponentSystemBase
            where TCustom : ComponentSystemBase
        {
            log.Warn($"another mod ({s_LaneModName}) replaces {typeof(TVanilla).Name}: left to it, TLM lane tools will not work this session. The player's choice: {Choice}");
            AddJob<TCustom>(world.GetOrCreateSystemManaged<TVanilla>(), Job.Lanes, phase, Array.Empty<string>(), false).leftTo = s_LaneModName;
        }

        private static Replacement AddJob<TCustom>(ComponentSystemBase vanilla, Job job, SystemUpdatePhase phase, string[] toolKeys, bool claimed)
        {
            var replacement = new Replacement
            {
                job = job,
                vanilla = vanilla,
                phase = phase,
                custom = typeof(TCustom),
                toolKeys = toolKeys,
                claimed = claimed,
                intended = claimed,
            };
            s_Jobs.Add(replacement);
            return replacement;
        }

        private static void Block(string[] toolKeys)
        {
            for (int i = 0; i < toolKeys.Length; i++) s_BlockedTools.Add(toolKeys[i]);
        }

        private static void Unblock(string[] toolKeys)
        {
            for (int i = 0; i < toolKeys.Length; i++) s_BlockedTools.Remove(toolKeys[i]);
        }

        /// <summary>Reports, once a city is running, the systems of other mods that look like a
        /// replacement of a claimed one by their name only: a name is not proof, so nothing is
        /// done about them.</summary>
        internal static void ReportLookalikes()
        {
            for (int i = 0; i < s_Jobs.Count; i++)
            {
                Replacement job = s_Jobs[i];
                if (!job.claimed) continue;
                string vanillaName = job.vanilla.GetType().Name;
                for (int j = 0; j < job.lookalikes.Count; j++)
                {
                    Lookalike lookalike = job.lookalikes[j];
                    if (lookalike.isBuilder) continue;
                    Type type = lookalike.system.GetType();
                    log.Warn($"mod check: system {type.FullName} from {type.Assembly.GetName().Name} looks like a replacement of {vanillaName} (registered in {job.phase}: {lookalike.inPhase})");
                    s_SoftWarnings.Add($"The mod '{type.Assembly.GetName().Name}' seems to replace the game's {vanillaName} as well ({type.Name}). If roads or traffic misbehave, remove one of the two mods.");
                }
            }
            ShowSoftWarnings();
        }

        /// <summary>One dialog with the warnings collected since the last call, so each is
        /// shown once per session and never again when another city loads.</summary>
        public static void ShowSoftWarnings()
        {
            if (s_SoftWarningsShown >= s_SoftWarnings.Count) return;
            string text = string.Join("\n\n", s_SoftWarnings.GetRange(s_SoftWarningsShown, s_SoftWarnings.Count - s_SoftWarningsShown));
            s_SoftWarningsShown = s_SoftWarnings.Count;
            Show("Traffic, Lanes & Markings: other mods", text);
        }

        // GameManager.InitializeUI runs before the mods load, so appBindings exists, and
        // ErrorDialogManager queues the dialog until it can be shown.
        public static void Show(string title, string message)
        {
            GameManager.instance.userInterface.appBindings.ShowErrorDialog(new ErrorDialog
            {
                severity = ErrorDialog.Severity.Warning,
                actions = ErrorDialog.ActionBits.Continue,
                localizedTitle = LocalizedString.Value(title),
                localizedMessage = LocalizedString.Value(message),
            });
        }
    }

    /// <summary>Has the watchdog look at the moments of a load that matter, so nothing is left
    /// to its own timing there, and reports the lookalikes once, when the first city of the
    /// session has finished loading. Created in Mod.cs; it has no update of its own.</summary>
    public partial class ModConflictSystem : GameSystemBase
    {
        private bool _reported;

        protected override void OnUpdate()
        {
        }

        // Before the game reads the city: LoadGameSystem is only switched on after this.
        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            ModConflicts.Watch(patches: true, atLoad: true);
        }

        // The city has been read, and Modification4, where its lanes are built, runs right after
        // this in the same frame. Catches what another mod did in its own OnGamePreload.
        protected override void OnGameLoaded(Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);
            ModConflicts.CityRead();
            ModConflicts.Watch(patches: true, atLoad: true);
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            ModConflicts.Watch(patches: true, atLoad: true);
            if (_reported || !mode.IsGame()) return;
            _reported = true;
            ModConflicts.ReportLookalikes();
        }
    }
}
