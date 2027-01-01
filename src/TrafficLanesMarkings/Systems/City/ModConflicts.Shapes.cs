using System;
using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Common;
using Game.Net;
using Game.SceneFlow;
using Game.Tools;
using TrafficLanesMarkings.Systems.Lanes;
using TrafficLanesMarkings.Systems.Tool;
using TrafficLanesMarkings.Utilities;
using Unity.Collections;
using Unity.Entities;

namespace TrafficLanesMarkings.Systems.City
{
    /// <summary>
    /// Node Controller, and the player's choice about it (<see cref="TLMSetting.OtherModShapes"/>).
    /// Both mods work their values into the roads' curves, so until the player has chosen both run.
    ///
    /// "Keep Node Controller": only the Junction Shape tool goes, and pressing its key says why.
    /// Shapes made with it earlier are in the roads and stay.
    ///
    /// "Let TLM do it": the game's GeometrySystem, which Node Controller switched off, is switched
    /// on again and Node Controller's copy off, in one call of the watchdog at the start of a
    /// frame, so no frame has both at work, or neither. That holds in a running city, so no restart
    /// is needed. Its systems for stretched and twisted roads go off as well and its tool is
    /// closed. The roads they had changed are marked for a rebuild, once per change and once per
    /// loaded city. What Node Controller worked into the curves stays, as the road's own shape:
    /// TLM has no numbers for it. Dragged corners, stretch and twist are lost for the session.
    ///
    /// The way back would mean switching the game's GeometrySystem off, which TLM does not do:
    /// that choice counts from the next start of the game.
    /// </summary>
    public static partial class ModConflicts
    {
        // Set by Scan.
        private static KnownMod s_ShapeMod;
        private static ExecutableAsset s_ShapeAsset;

        private static bool s_ShapesSettled;
        private static bool s_ShapesFailed;
        // It is installed and shapes junctions this session.
        private static bool s_ShapeModRuns;
        // The choice that is in force. AskMe: none yet, both run.
        private static TLMSetting.OtherModShapesEnum s_ShapesInForce = TLMSetting.OtherModShapesEnum.AskMe;

        private static bool s_ShapesTaken;
        private static bool s_RebuildShapes = true;
        private static ComponentSystemBase s_Geometry;
        private static readonly List<ComponentSystemBase> s_OtherShapes = new List<ComponentSystemBase>();
        private static ComponentSystemBase s_OtherShapeTool;
        private static ToolSystem s_ShapeToolSystem;
        private static DefaultToolSystem s_ShapeDefaultTool;

        private static TLMSetting.OtherModShapesEnum ShapesChoice => Mod.Settings?.OtherModShapes ?? TLMSetting.OtherModShapesEnum.AskMe;

        /// <summary>Whether the mod runs, and the question if that is the choice. Once per
        /// session.</summary>
        private static void SettleShapes()
        {
            if (s_ShapesSettled) return;
            s_ShapesSettled = true;
            if (s_ShapeAsset == null) return;
            if (!s_ShapeAsset.isLoaded)
            {
                log.Info($"mod check: {s_ShapeMod.title} is installed but did not load");
                return;
            }
            s_ShapeModRuns = true;
            log.Info($"mod check: {s_ShapeMod.title} shapes junctions. The player's choice: {ShapesChoice}");
            if (ShapesChoice == TLMSetting.OtherModShapesEnum.AskMe) AskShapes(DisplayName(s_ShapeAsset));
        }

        /// <summary>Every look of the watchdog, at the start of a frame: carries out the choice
        /// when it is another than the one in force, from the dialog or the options.</summary>
        private static void FollowShapesChoice()
        {
            if (s_ShapesFailed || !s_ShapeModRuns) return;
            try
            {
                TLMSetting.OtherModShapesEnum choice = ShapesChoice;
                if (choice != s_ShapesInForce && choice != TLMSetting.OtherModShapesEnum.AskMe && !s_ShapesTaken)
                {
                    s_ShapesInForce = choice;
                    if (choice == TLMSetting.OtherModShapesEnum.TLM)
                    {
                        Unblock(new[] { JunctionShapeToolSystem.kToolKey });
                        TakeOverShapes();
                    }
                    else
                    {
                        Block(new[] { JunctionShapeToolSystem.kToolKey });
                        log.Info($"[TLM] User selected that {s_ShapeMod.title} shapes junctions: the Junction Shape tool is off.");
                    }
                }
                if (!s_ShapesTaken) return;
                KeepShapes();
                RebuildShapesOnce();
            }
            catch (Exception e)
            {
                // Kept in here: the watchdog over the lanes must not stop because of it. Once: it
                // would come back every frame.
                s_ShapesFailed = true;
                log.Error(e, "mod check: changing who shapes junctions failed");
            }
        }

        /// <summary>Looks everything up first and changes nothing when a part is missing.</summary>
        private static void TakeOverShapes()
        {
            var missing = new List<string>();
            var tools = new List<ComponentSystemBase>();
            s_OtherShapes.Clear();
            foreach (string typeName in s_ShapeMod.shapeSystems) FindSystem(s_ShapeAsset.assembly, typeName, s_OtherShapes, missing);
            FindSystem(s_ShapeAsset.assembly, s_ShapeMod.shapeTool, tools, missing);
            if (missing.Count > 0)
            {
                string name = DisplayName(s_ShapeAsset);
                log.Warn($"mod check: TLM does not take junction shaping over from {name}, both keep running. Not found: {string.Join(", ", missing)}");
                Show(Lookup("Shapes.Failed.Title"), Lookup("Shapes.Failed.Body").Replace("{MOD}", Escape(name)));
                return;
            }
            s_OtherShapeTool = tools[0];
            s_Geometry = s_World.GetOrCreateSystemManaged<GeometrySystem>();
            s_ShapeToolSystem = s_World.GetOrCreateSystemManaged<ToolSystem>();
            s_ShapeDefaultTool = s_World.GetOrCreateSystemManaged<DefaultToolSystem>();
            s_RebuildShapes = true;
            s_ShapesTaken = true;
        }

        /// <summary>Every look while TLM has the job: the game's geometry system on before the
        /// other mod's systems off, and its tool closed.</summary>
        private static void KeepShapes()
        {
            if (!s_Geometry.Enabled)
            {
                s_Geometry.Enabled = true;
                // It was told of the city while it was off, so it now builds every road once.
                s_World.GetExistingSystemManaged<JunctionHeightSystem>()?.CheckAll();
                log.Info($"[TLM] User selected that TLM shapes junctions: switched on the game's system {s_Geometry.GetType().FullName}.");
            }
            for (int i = 0; i < s_OtherShapes.Count; i++)
            {
                if (!s_OtherShapes[i].Enabled) continue;
                s_OtherShapes[i].Enabled = false;
                log.Info($"[TLM] User selected that TLM shapes junctions: stood down conflicting system {s_OtherShapes[i].GetType().FullName}.");
            }
            // As with the light tools in KeepLights: a tool cannot be stood down, so it is closed
            // before it gets its first update from a click.
            if (s_ShapeToolSystem.activeTool != s_OtherShapeTool) return;
            if (s_Reported.Add($"closed {s_OtherShapeTool.GetType().FullName}"))
                log.Info($"[TLM] User selected that TLM shapes junctions: closed the tool {s_OtherShapeTool.GetType().FullName}, now and whenever it is opened.");
            s_ShapeToolSystem.activeTool = s_ShapeDefaultTool;
        }

        /// <summary>Has the junctions at the roads the other mod's systems had changed built again
        /// by the game, as soon as a city is running. The mod's own components stay on them,
        /// untouched.</summary>
        private static void RebuildShapesOnce()
        {
            if (!s_RebuildShapes || !GameManager.instance.gameMode.IsGameOrEditor() || GameManager.instance.isGameLoading) return;
            s_RebuildShapes = false;
            var marks = new List<ComponentType>();
            foreach (string typeName in s_ShapeMod.shapeMarks)
            {
                Type type = s_ShapeAsset.assembly.GetType(typeName, false);
                if (type != null) marks.Add(ComponentType.ReadOnly(type));
                else log.Warn($"mod check: {typeName} not found, roads changed with it are rebuilt only when something else changes them");
            }
            if (marks.Count == 0) return;
            EntityManager em = s_World.EntityManager;
            using EntityQuery query = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>() },
                Any = marks.ToArray(),
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using NativeArray<Edge> edges = query.ToComponentDataArray<Edge>(Allocator.Temp);
            var nodes = new HashSet<Entity>();
            for (int i = 0; i < edges.Length; i++)
            {
                nodes.Add(edges[i].m_Start);
                nodes.Add(edges[i].m_End);
            }
            foreach (Entity node in nodes)
            {
                if (em.HasBuffer<ConnectedEdge>(node)) TrafficLightUtils.MarkJunctionUpdated(em, node);
            }
            log.Info($"mod check: {edges.Length} roads changed by {s_ShapeMod.title} are built again");
        }

        private static void AskShapes(string name)
        {
            var text = new List<string> { "Shapes.When", "Shapes.Body", "Shapes.IfMod", "Shapes.IfTlm", "Shapes.Lost", "Shapes.Where" };
            s_Choices.Enqueue(new ChoiceDialog
            {
                title = Lookup("Shapes.Title"),
                message = string.Join("\n\n", text.ConvertAll(key => Lookup(key).Replace("{MOD}", Escape(name)))),
                keep = Lookup("Shapes.Button.Keep").Replace("{MOD}", name),
                other = Lookup("Shapes.Button.Tlm"),
                answer = OnShapesChoice,
            });
        }

        // Carried out by the watchdog's next look, at the start of a frame: a click comes in the
        // middle of one.
        private static void OnShapesChoice(int button)
        {
            Mod.Settings.OtherModShapes = button == kKeepButton ? TLMSetting.OtherModShapesEnum.OtherMod : TLMSetting.OtherModShapesEnum.TLM;
            Mod.Settings.Apply();
            log.Info($"mod check: the player chose {Mod.Settings.OtherModShapes} for shaping junctions");
        }

        /// <summary>The player asked for a tool that is not there (its key, or its button in the
        /// options): says why, when it is the Junction Shape tool and the player's own
        /// choice.</summary>
        internal static void ExplainMissingTool(string toolKey)
        {
            if (toolKey != JunctionShapeToolSystem.kToolKey || !IsToolBlocked(toolKey) || s_ShapeAsset == null) return;
            Show(Lookup("Shapes.ToolOff.Title"), Lookup("Shapes.ToolOff.Body").Replace("{MOD}", Escape(DisplayName(s_ShapeAsset))));
        }
    }
}
