using System;
using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game.Prefabs;
using Game.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>
    /// TLM's own fill looks (style slots 1-6 and 14): one surface prefab per picture in the mod's
    /// Pictures folder, drawn with the game's own area material. The other fill looks are copies
    /// of the game's surfaces. Added by <see cref="VanillaSurfaceLateClone"/>, at the time it
    /// explains.
    /// </summary>
    internal static class FillSurfaces
    {
        private static readonly ILog log = Mod.log;

        // Prefab names are saved with the fill areas that use them, so they must never change.
        public const string kJunctionBox = "TrafficLanesMarkings Junction Box Surface";
        public const string kWhiteStripesDense = "TrafficLanesMarkings White Stripes Dense Surface";
        public const string kWhiteStripesSparse = "TrafficLanesMarkings White Stripes Sparse Surface";
        public const string kYellowStripesDense = "TrafficLanesMarkings Yellow Stripes Dense Surface";
        public const string kGreenBikeLane = "TrafficLanesMarkings Green Bike Lane Surface";
        public const string kRedBusLane = "TrafficLanesMarkings Red Bus Lane Surface";
        public const string kAsphalt = "TrafficLanesMarkings Asphalt Surface";

        private struct FillRecipe
        {
            public string name;
            public string picture;
            /// <summary>Second picture with the slopes of the surface, or null for flat paint.</summary>
            public string relief;
            /// <summary>Metres one picture covers, in both directions.</summary>
            public float tile;
            public float smoothness;
            /// <summary>Surfaces with a higher number are drawn over those with a lower one. The
            /// game keeps it between -199 and -1 (AreaBatchSystem.GetRendererPriority).</summary>
            public int priority;
            public DecalLayers layers;
            /// <summary>How much of the relief of the road under it is replaced, 0 to 1.</summary>
            public float coversRelief;
            public float2 edgeFade;
            public float2 edgeNoise;
        }

        private const DecalLayers kGround = DecalLayers.Terrain | DecalLayers.Roads;

        // Sizes and material values of the surfaces these replace, so that existing cities keep
        // their look.
        private static readonly FillRecipe[] kRecipes =
        {
            Paint(kJunctionBox, "JunctionBox.png", 1f / 0.36f, 0.3f, -1, kGround | DecalLayers.Buildings | DecalLayers.Other),
            Paint(kWhiteStripesDense, "WhiteStripesDense.png", 0.8535f, 0.05f, -10, DecalLayers.Roads),
            Paint(kWhiteStripesSparse, "WhiteStripesSparse.png", 2.56f, 0.05f, -10, DecalLayers.Roads),
            Paint(kYellowStripesDense, "YellowStripesDense.png", 0.8535f, 0.05f, -10, DecalLayers.Roads),
            LanePaint(kGreenBikeLane, "GreenBikeLane.png"),
            LanePaint(kRedBusLane, "RedBusLane.png"),
            // Under every other fill, as a piece of road.
            new()
            {
                name = kAsphalt, picture = "Asphalt.png", relief = "AsphaltRelief.png", tile = 2.538f,
                smoothness = 0.1f, priority = -90, layers = kGround, coversRelief = 1f,
                edgeFade = new float2(1f, 0f), edgeNoise = new float2(0.5f, 0.5f),
            },
        };

        private static FillRecipe Paint(string name, string picture, float tile, float smoothness, int priority, DecalLayers layers) => new()
        {
            name = name, picture = picture, tile = tile, smoothness = smoothness, priority = priority, layers = layers,
            coversRelief = 1f, edgeFade = new float2(1f, 0f), edgeNoise = new float2(0.5f, 0.5f),
        };

        // Thin even paint: the grain of the road stays visible through it.
        private static FillRecipe LanePaint(string name, string picture) => new()
        {
            name = name, picture = picture, tile = 1f, smoothness = 0.1f, priority = -5, layers = kGround,
            coversRelief = 0f, edgeFade = new float2(0.5f, 0.5f), edgeNoise = new float2(0f, 1f),
        };

        public static void Create(PrefabSystem prefabSystem)
        {
            if (!PictureAssets.TryOpen(out var database, out string folder)) return;
            int built = 0;
            foreach (var recipe in kRecipes)
            {
                // Without its surface a fill is drawn as concrete (MarkingAreaEmissionSystem).
                try
                {
                    if (prefabSystem.AddPrefab(Build(database, folder, recipe))) built++;
                }
                catch (Exception e) { log.Error(e, $"FillSurfaces: '{recipe.name}' could not be made from {recipe.picture}"); }
            }
            log.Info($"FillSurfaces: {built} of {kRecipes.Length} fill surfaces made");
        }

        private static SurfacePrefab Build(ILocalAssetDatabase database, string folder, in FillRecipe recipe)
        {
            var prefab = ScriptableObject.CreateInstance<SurfacePrefab>();
            prefab.name = recipe.name;
            // Only the tint of the area while a tool shows it.
            prefab.m_Color = new Color(1f, 1f, 1f, 0.05f);

            // m_Material stays empty: the game then takes its own area material and the values
            // below (AreaBatchSystem.UpdatePrefabs).
            var area = prefab.AddComponent<RenderedArea>();
            area.m_BaseColorMap = PictureAssets.ImportTexture(database, recipe.name, Path.Combine(folder, recipe.picture));
            if (recipe.relief != null)
                area.m_NormalMap = PictureAssets.ImportTexture(database, recipe.name + " Relief", Path.Combine(folder, recipe.relief), relief: true);
            area.m_Roundness = 0f;
            area.m_RendererPriority = recipe.priority;
            area.m_DecalLayerMask = recipe.layers;
            area.m_Metallic = 0f;
            area.m_Smoothness = recipe.smoothness;
            area.m_NormalOpacity = recipe.coversRelief;
            area.m_UVScale = 1f / recipe.tile;
            area.m_EdgeNormal = 0f;
            area.m_EdgeFadeRange = recipe.edgeFade;
            area.m_EdgeNoise = recipe.edgeNoise;
            return prefab;
        }
    }
}
