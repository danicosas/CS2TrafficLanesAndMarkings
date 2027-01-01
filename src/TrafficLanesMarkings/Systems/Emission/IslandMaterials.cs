using System.IO;
using Colossal.Logging;
using Game.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using TrafficLanesMarkings.Components;
using TrafficLanesMarkings.Systems.Prefabs;

namespace TrafficLanesMarkings.Systems.Emission
{
    /// <summary>
    /// The looks of raised islands. The first game's Intersection Marking Tool takes them from the theme
    /// of the map; here grass, ruined (bare earth) and cliff (rock) are the ground textures of the
    /// city's theme, which the game keeps for its terrain (TerrainMaterialSystem), and the kerb,
    /// pavement and gravel are TLM's own pictures. All on the game's default material, as the signs of
    /// RoadSignRenderSystem. Main thread only.
    /// </summary>
    internal sealed class IslandMaterials
    {
        private static readonly ILog log = Mod.log;

        private const string kShader = "BH/SG_DefaultShader";
        // The game's ground textures repeat this often over its largest map, whose side this is.
        private const float kTerrainSizeM = 16000f;
        // A tile of ground when the theme does not say.
        private const float kGroundTileM = 6f;
        /// <summary>Metres one picture of the kerb covers, both ways: one stone is a metre long
        /// (tools/make-line-pictures.py).</summary>
        public const float kKerbTileM = 1f;

        private struct Look
        {
            /// <summary>TLM's own picture and the metres it covers, or null.</summary>
            public string picture;
            public float tile;
            /// <summary>For a ground texture of the theme, the shader values in which the game keeps it
            /// and how often it repeats (TerrainMaterialSystem.ShaderID).</summary>
            public int ground;
            public int groundTiling;
            /// <summary>For a theme without that texture.</summary>
            public Color colour;
            public float smoothness;
        }

        // By IslandSurface.
        private static readonly Look[] kLooks =
        {
            new Look { picture = "IslandPavement.png", tile = 2f, smoothness = 0.2f },
            Ground("Grass", new Color(0.22f, 0.31f, 0.13f), 0f),
            new Look { picture = "IslandGravel.png", tile = 2f, smoothness = 0.05f },
            Ground("Dirt", new Color(0.35f, 0.28f, 0.21f), 0f),
            Ground("Rock", new Color(0.42f, 0.40f, 0.37f), 0.05f),
        };

        private static Look Ground(string name, Color colour, float smoothness) => new Look
        {
            ground = Shader.PropertyToID($"colossal_Terrain{name}Diffuse"),
            groundTiling = Shader.PropertyToID($"_Terrain{name}TextureTiling"),
            colour = colour,
            smoothness = smoothness,
        };

        private readonly Material[] _surfaces = new Material[kLooks.Length];
        private readonly Texture[] _textures = new Texture[kLooks.Length];

        public Material Kerb { get; private set; }

        private static int IndexOf(IslandSurface surface) => (int)surface < kLooks.Length ? (int)surface : (int)IslandSurface.Pavement;

        public Material Of(IslandSurface surface) => _surfaces[IndexOf(surface)];

        /// <summary>Pictures of this surface in a metre.</summary>
        public static float PicturesPerMetre(IslandSurface surface)
        {
            Look look = kLooks[IndexOf(surface)];
            if (look.picture != null) return 1f / look.tile;
            float tiling = Shader.GetGlobalVector(look.groundTiling).x;
            return tiling > 0f && !float.IsInfinity(tiling) ? tiling / kTerrainSizeM : 1f / kGroundTileM;
        }

        /// <summary>False, with an error in the log, when it cannot be done.</summary>
        public bool TryMake()
        {
            if (Kerb != null) return true;
            var shader = Shader.Find(kShader);
            if (shader == null)
            {
                log.Error($"IslandMaterials: the game has no shader '{kShader}', raised islands are not drawn");
                return false;
            }
            if (!PictureAssets.TryOpen(out _, out string folder)) return false;
            for (int i = 0; i < kLooks.Length; i++)
            {
                Look look = kLooks[i];
                _textures[i] = look.picture != null ? LoadRepeating(folder, look.picture) : null;
                _surfaces[i] = Make(shader, _textures[i], look.colour, look.smoothness);
            }
            Kerb = Make(shader, LoadRepeating(folder, "IslandKerb.png"), default, 0.2f);
            return true;
        }

        /// <summary>The ground textures of the theme the city has now: the game loads them after the
        /// city, and others for another city.</summary>
        public void FollowTheme()
        {
            for (int i = 0; i < kLooks.Length; i++)
            {
                if (kLooks[i].picture != null) continue;
                Texture texture = Shader.GetGlobalTexture(kLooks[i].ground);
                // The game's stand-in for a missing texture has hardly any pixels.
                if (texture != null && texture.width <= 4) texture = null;
                if (texture == _textures[i]) continue;
                _textures[i] = texture;
                Paint(_surfaces[i], texture, kLooks[i].colour);
            }
        }

        public void Destroy()
        {
            for (int i = 0; i < _surfaces.Length; i++)
            {
                // The ground textures are the game's.
                if (kLooks[i].picture != null && _textures[i] != null) Object.Destroy(_textures[i]);
                if (_surfaces[i] != null) Object.Destroy(_surfaces[i]);
                _textures[i] = null;
                _surfaces[i] = null;
            }
            if (Kerb == null) return;
            Texture stones = Kerb.GetTexture("_BaseColorMap");
            if (stones != Texture2D.whiteTexture) Object.Destroy(stones);
            Object.Destroy(Kerb);
            Kerb = null;
        }

        private static Texture2D LoadRepeating(string folder, string picture)
        {
            Texture2D texture = PictureAssets.LoadPicture(Path.Combine(folder, picture));
            if (texture == null) return null;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.anisoLevel = 8;
            return texture;
        }

        private static Material Make(Shader shader, Texture picture, Color colour, float smoothness)
        {
            var material = new Material(shader) { name = "TrafficLanesMarkings Island", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            Paint(material, picture, colour);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", smoothness);
            // No paint on the ground reaches it: crosswalks, lines and fills end at the kerb.
            material.SetFloat("colossal_DecalLayerMask", math.asfloat((int)DecalLayers.Vehicles));
            HDMaterial.ValidateMaterial(material);
            return material;
        }

        private static void Paint(Material material, Texture picture, Color colour)
        {
            material.SetTexture("_BaseColorMap", picture != null ? picture : Texture2D.whiteTexture);
            material.SetColor("_BaseColor", picture != null ? Color.white : colour.a > 0f ? colour : new Color(0.55f, 0.55f, 0.53f));
        }
    }
}
