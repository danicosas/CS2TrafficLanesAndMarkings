using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.Mathematics;
using Game.Prefabs;
using Game.Rendering;
using UnityEngine;
using Surface = Colossal.AssetPipeline.Surface;

namespace TrafficLanesMarkings.Systems.Prefabs
{
    /// <summary>One decal mesh made from a picture that ships with the mod.</summary>
    internal struct DecalRecipe
    {
        /// <summary>Name of the render prefab, and of its files. Must be unique in the game.</summary>
        public string name;
        /// <summary>PNG file with an alpha channel, 8 bits per channel.</summary>
        public string picture;
        /// <summary>Material template of the game's material library: 'CurvedDecal' follows a lane
        /// and repeats the picture along it, 'DefaultDecal' stretches one picture over the lane.</summary>
        public string template;
        /// <summary>Size in metres of one picture: across the line, depth of the projection, along
        /// the line.</summary>
        public Vector3 size;
        public float smoothness;
        /// <summary>Decals with a higher number are drawn over those with a lower one.</summary>
        public int drawOrder;
        public DecalLayers layers;
        /// <summary>The decal replaces the relief and shine of the road under it.</summary>
        public bool coversRelief;
        /// <summary>For a 'CurvedDecal': how many patterns one picture has when the game is to fit a
        /// whole number of them to each line, or 0.</summary>
        public int patterns;
        /// <summary>For a 'CurvedDecal': how far, in metres, the box reaches over the ends of a
        /// line, as the game's unbroken lines do, so that two lines meet without a gap.</summary>
        public float endOverlap;
    }

    /// <summary>
    /// Turns a picture into a render prefab, with the game's own import and asset calls: texture,
    /// surface (material) and geometry (the box a decal is projected from) become assets of
    /// <c>database</c>, which must be registered in AssetDatabase.global, because a render prefab
    /// finds its surface and geometry there by id. Main thread only.
    /// </summary>
    internal static class DecalMeshBuilder
    {
        public static RenderPrefab Build(ILocalAssetDatabase database, string pictureFolder, in DecalRecipe recipe)
        {
            TextureAsset texture = PictureAssets.ImportTexture(database, recipe.name, Path.Combine(pictureFolder, recipe.picture));
            SurfaceAsset surface = SaveSurface(database, recipe, texture);
            GeometryAsset geometry = SaveGeometry(database, recipe, out int vertexCount);

            var prefab = ScriptableObject.CreateInstance<RenderPrefab>();
            prefab.name = recipe.name;
            prefab.geometryAsset = geometry;
            prefab.surfaceAssets = new[] { surface };
            prefab.bounds = new Bounds3(recipe.size * -0.5f, recipe.size * 0.5f);
            prefab.meshCount = 1;
            prefab.vertexCount = vertexCount;
            // Not the real count but the value the replaced decals had: the game reads it only to
            // judge from how far away a mesh is drawn (RenderPrefab.GetIndexCountForLOD).
            prefab.indexCount = 1;

            var decal = prefab.AddComponent<DecalProperties>();
            decal.m_LayerMask = recipe.layers;
            decal.m_RendererPriority = recipe.drawOrder;
            if (recipe.patterns != 0 || recipe.endOverlap != 0f)
            {
                var curve = prefab.AddComponent<CurveProperties>();
                curve.m_TilingCount = recipe.patterns;
                curve.m_SmoothingDistance = recipe.endOverlap;
            }
            return prefab;
        }

        // Like the texture (PictureAssets), each asset is written to its file and unloaded again:
        // the game loads it from there when the mesh is first drawn.

        private static SurfaceAsset SaveSurface(ILocalAssetDatabase database, in DecalRecipe recipe, TextureAsset texture)
        {
            using (var surface = new Surface(recipe.name, recipe.template))
            {
                surface.AddProperty("_Metallic", 0f);
                surface.AddProperty("_Smoothness", recipe.smoothness);
                surface.AddProperty("_DrawOrder", (float)recipe.drawOrder);
                surface.AddProperty("colossal_DecalLayerMask", (float)(int)recipe.layers);
                surface.AddProperty("colossal_MeshSize", new Vector4(recipe.size.x, recipe.size.y, recipe.size.z, 0f));
                surface.AddProperty("colossal_TextureArea", new Vector4(0f, 0f, 1f, 1f));
                if (recipe.coversRelief)
                {
                    surface.AddProperty("_NormalOpacity", 1f);
                    surface.AddProperty("_MetallicOpacity", 1f);
                }
                var asset = database.AddAsset<SurfaceAsset, Surface>(AssetDataPath.Create(recipe.name), surface);
                asset.UpdateTexture("_BaseColorMap", texture);
                asset.Save(force: false, saveTextures: false, vt: false);
                asset.Unload();
                return asset;
            }
        }

        private static GeometryAsset SaveGeometry(ILocalAssetDatabase database, in DecalRecipe recipe, out int vertexCount)
            => SaveGeometry(database, recipe.name, CreateBox(recipe.size), out vertexCount);

        internal static GeometryAsset SaveGeometry(ILocalAssetDatabase database, string name, Mesh mesh, out int vertexCount)
        {
            var asset = database.AddAsset<GeometryAsset, Mesh[]>(AssetDataPath.Create(name), new[] { mesh });
            vertexCount = asset.GetVertexCount(0);
            asset.Save();
            // Destroys the mesh as well.
            asset.Unload();
            return asset;
        }

        // The sides of the box: which way each one faces, and its second axis.
        private static readonly (Vector3 normal, Vector3 up)[] kBoxSides =
        {
            (Vector3.up, Vector3.forward), (Vector3.down, Vector3.forward),
            (Vector3.left, Vector3.up), (Vector3.right, Vector3.up),
            (Vector3.forward, Vector3.up), (Vector3.back, Vector3.up),
        };

        /// <summary>A box around <paramref name="centre"/> with four corners of its own per side.
        /// Each side shows the whole picture, or with <paramref name="pictureM"/> pictures of that
        /// size in metres, side by side.</summary>
        internal static Mesh CreateBox(Vector3 size, Vector3 centre = default, float pictureM = 0f)
        {
            var vertices = new Vector3[kBoxSides.Length * 4];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[kBoxSides.Length * 6];
            for (int side = 0; side < kBoxSides.Length; side++)
            {
                var (normal, up) = kBoxSides[side];
                Vector3 right = Vector3.Cross(normal, up);
                int first = side * 4;
                for (int corner = 0; corner < 4; corner++)
                {
                    float r = corner < 2 ? -0.5f : 0.5f;
                    float u = corner == 1 || corner == 2 ? 0.5f : -0.5f;
                    vertices[first + corner] = Vector3.Scale(normal * 0.5f + right * r + up * u, size) + centre;
                    normals[first + corner] = normal;
                    uvs[first + corner] = pictureM > 0f
                        ? new Vector2(Mathf.Abs(Vector3.Dot(right, size)) * r, Mathf.Abs(Vector3.Dot(up, size)) * u) / pictureM
                        : new Vector2(0.5f - r, 0.5f - u);
                }
                int t = side * 6;
                triangles[t] = first;
                triangles[t + 1] = first + 1;
                triangles[t + 2] = first + 2;
                triangles[t + 3] = first;
                triangles[t + 4] = first + 2;
                triangles[t + 5] = first + 3;
            }
            var mesh = new Mesh { vertices = vertices, normals = normals, uv = uvs, triangles = triangles };
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
