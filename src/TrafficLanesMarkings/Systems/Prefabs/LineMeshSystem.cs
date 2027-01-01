using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.Logging;
using Game;
using Game.Prefabs;
using Game.Rendering;
using UnityEngine;
using TrafficLanesMarkings.Components;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// Makes TLM's own line meshes from the pictures in the mod's Pictures folder, so that
    /// <see cref="EdgeLineCloneSystem"/>, <see cref="ParkingLineCloneSystem"/> and
    /// <see cref="CrosswalkCloneSystem"/> find them by name like the game's meshes, with no other mod installed. The pictures are drawn by
    /// tools/make-line-pictures.py. With them the meshes of <see cref="SymbolPictures"/> for
    /// <see cref="SymbolCloneSystem"/>.
    ///
    /// Runs once per session, in the first PrefabUpdate. It has to come before the game's
    /// MeshSystem, which sets up a mesh prefab only while it is tagged Created: the tag is gone
    /// at the end of the frame. The clone systems run later in the same phase.
    /// </summary>
    public partial class LineMeshSystem : GameSystemBase
    {
        private static readonly ILog log = Mod.log;

        // Render prefab names. The clones are what a city saves, not these.
        public const string kWhiteSolid = "TrafficLanesMarkings White Solid Mesh";
        public const string kWhiteDashed = "TrafficLanesMarkings White Dashed Mesh";
        public const string kYellowSolid = "TrafficLanesMarkings Yellow Solid Mesh";
        public const string kYellowDashed = "TrafficLanesMarkings Yellow Dashed Mesh";
        public const string kBlueSolid = "TrafficLanesMarkings Blue Solid Mesh";
        public const string kBlueDashed = "TrafficLanesMarkings Blue Dashed Mesh";
        public const string kCurb = "TrafficLanesMarkings Curb Mesh";
        public const string kWhiteTick = "TrafficLanesMarkings White Tick Mesh";
        public const string kYellowTick = "TrafficLanesMarkings Yellow Tick Mesh";
        public const string kSolidDashed = "TrafficLanesMarkings Solid Dashed Mesh";
        public const string kDoubleDashed = "TrafficLanesMarkings Double Dashed Mesh";
        public const string kUnevenDashed = "TrafficLanesMarkings Uneven Dashed Mesh";
        public const string kZigZag = "TrafficLanesMarkings Zigzag Mesh";
        public const string kPavement = "TrafficLanesMarkings Pavement Mesh";
        public const string kCrosswalkZebra = "TrafficLanesMarkings Crosswalk Zebra Mesh";
        public const string kCrosswalkZebraStuds = "TrafficLanesMarkings Crosswalk Zebra Studs Mesh";
        public const string kCrosswalkDoubleZebra = "TrafficLanesMarkings Crosswalk Double Zebra Mesh";
        public const string kCrosswalkLadder = "TrafficLanesMarkings Crosswalk Ladder Mesh";
        public const string kCrosswalkParallelLines = "TrafficLanesMarkings Crosswalk Parallel Lines Mesh";
        public const string kCrosswalkSolid = "TrafficLanesMarkings Crosswalk Solid Mesh";
        public const string kCrosswalkChessBoard = "TrafficLanesMarkings Crosswalk Chess Board Mesh";

        /// <summary>Width of the crosswalk patterns: that of the game's crosswalk lane and of the
        /// mesh it paints a crosswalk with. A crosswalk of another width scales the pattern
        /// (<see cref="CrosswalkCloneSystem.ScaledTo"/>).</summary>
        public const float kCrosswalkWidthM = 2f;

        private const DecalLayers kPaintLayers = DecalLayers.Terrain | DecalLayers.Roads;

        // Sizes and material values of the decals these replace, so that existing cities keep
        // their look. Yellow is a little less shiny than white and blue.
        private static readonly DecalRecipe[] kRecipes =
        {
            Line(kWhiteSolid, "WhiteSolid.png", 1f, 0.4f),
            Line(kWhiteDashed, "WhiteDashed.png", 2f, 0.4f),
            Line(kYellowSolid, "YellowSolid.png", 1f, 0.3f),
            Line(kYellowDashed, "YellowDashed.png", 2f, 0.3f),
            Line(kBlueSolid, "BlueSolid.png", 1f, 0.4f),
            Line(kBlueDashed, "BlueDashed.png", 2f, 0.4f),
            // Drawn over every line that ends at it.
            new()
            {
                name = kCurb, picture = "Curb.png", template = "CurvedDecal", size = new Vector3(0.6251237f, 2f, 3.182448f),
                smoothness = 0.05f, drawOrder = 112, layers = kPaintLayers | DecalLayers.Buildings, coversRelief = true,
            },
            Tick(kWhiteTick, "WhiteTick.png", 0.4f),
            Tick(kYellowTick, "YellowTick.png", 0.3f),
            Crosswalk(kCrosswalkZebra, "CrosswalkZebra.png", 1f),
            Crosswalk(kCrosswalkZebraStuds, "CrosswalkZebraStuds.png", 1f),
            Crosswalk(kCrosswalkDoubleZebra, "CrosswalkDoubleZebra.png", 1f),
            Crosswalk(kCrosswalkLadder, "CrosswalkLadder.png", 1f),
            Crosswalk(kCrosswalkParallelLines, "CrosswalkParallelLines.png", 1f),
            Crosswalk(kCrosswalkSolid, "CrosswalkSolid.png", 1f),
            Crosswalk(kCrosswalkChessBoard, "CrosswalkChessBoard.png", 2f),
        };

        // The styles without a picture of their own among those of the mod: drawn as LineLookMesh draws
        // a line with settings of its own.
        private static readonly (string name, MarkingStyle style)[] kDrawnStyles =
        {
            (kSolidDashed, MarkingStyle.SolidDashed),
            (kDoubleDashed, MarkingStyle.DoubleDashed),
            (kUnevenDashed, MarkingStyle.UnevenDashed),
            (kZigZag, MarkingStyle.ZigZag),
            (kPavement, MarkingStyle.Pavement),
        };

        private static DecalRecipe Line(string name, string picture, float length, float smoothness) => new()
        {
            name = name, picture = picture, template = "CurvedDecal", size = new Vector3(1f, 0.5f, length),
            smoothness = smoothness, drawOrder = 3, layers = kPaintLayers,
        };

        // The paint of the white lines, as wide as a crosswalk.
        private static DecalRecipe Crosswalk(string name, string picture, float length) => new()
        {
            name = name, picture = picture, template = "CurvedDecal", size = new Vector3(kCrosswalkWidthM, 0.5f, length),
            smoothness = 0.4f, drawOrder = 3, layers = kPaintLayers,
        };

        private static DecalRecipe Tick(string name, string picture, float smoothness) => new()
        {
            name = name, picture = picture, template = "DefaultDecal", size = new Vector3(1f, 0.5f, 1f),
            smoothness = smoothness, drawOrder = 2, layers = kPaintLayers,
        };

        protected override void OnUpdate()
        {
            Enabled = false;
            // Without a mesh the clones that want it keep the game's own (LaneCloning.PickMesh).
            try { BuildMeshes(); }
            catch (Exception e) { log.Error(e, "LineMeshSystem failed"); }
        }

        private void BuildMeshes()
        {
            if (!PictureAssets.TryOpen(out var database, out string pictures)) return;

            var prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            int built = 0;
            List<DecalRecipe> recipes = kRecipes.Concat(SymbolPictures.Recipes()).ToList();
            foreach (var recipe in recipes)
            {
                try
                {
                    if (prefabSystem.AddPrefab(DecalMeshBuilder.Build(database, pictures, recipe))) built++;
                }
                catch (Exception e) { log.Error(e, $"LineMeshSystem: '{recipe.name}' could not be made from {recipe.picture}"); }
            }
            foreach (var (name, style) in kDrawnStyles)
            {
                try
                {
                    if (prefabSystem.AddPrefab(LineLookMesh.Build(database, name, style, default))) built++;
                }
                catch (Exception e) { log.Error(e, $"LineMeshSystem: '{name}' could not be made"); }
            }
            log.Info($"LineMeshSystem: {built} of {recipes.Count + kDrawnStyles.Length} line and symbol meshes made");
        }
    }
}
